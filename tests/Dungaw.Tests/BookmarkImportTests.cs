using Dungaw.Store;

namespace Dungaw.Tests;

public class BookmarkImportTests
{
    // As Chrome writes it: roots, folders inside folders, a page that isn't on the web.
    const string Chromium = """
        {
          "checksum": "x",
          "roots": {
            "bookmark_bar": {
              "children": [
                { "date_added": "13300000000000000", "name": "News", "type": "url", "url": "https://news.example/" },
                { "children": [
                    { "name": "Docs", "type": "url", "url": "https://docs.example/a" },
                    { "children": [
                        { "name": "Deep", "type": "url", "url": "https://deep.example/" }
                      ], "name": "Projects", "type": "folder" },
                    { "name": "Settings", "type": "url", "url": "chrome://settings/" },
                    { "name": "Script", "type": "url", "url": "javascript:alert(1)" }
                  ], "name": "Work", "type": "folder" }
              ],
              "name": "Bookmarks bar", "type": "folder"
            },
            "other": { "children": [ { "name": "Later", "type": "url", "url": "http://later.example/" } ], "name": "Other bookmarks", "type": "folder" },
            "synced": { "children": [], "name": "Mobile bookmarks", "type": "folder" }
          },
          "version": 1
        }
        """;

    // As Firefox exports it.
    const string Html = """
        <!DOCTYPE NETSCAPE-Bookmark-file-1>
        <META HTTP-EQUIV="Content-Type" CONTENT="text/html; charset=UTF-8">
        <TITLE>Bookmarks</TITLE>
        <H1>Bookmarks Menu</H1>
        <DL><p>
            <DT><A HREF="https://menu.example/" ADD_DATE="1700000000">Menu &amp; more</A>
            <DT><H3 ADD_DATE="1" PERSONAL_TOOLBAR_FOLDER="true">Bookmarks Toolbar</H3>
            <DL><p>
                <DT><A HREF="https://bar.example/?a=1&amp;b=2">On the bar</A>
                <DT><H3>Recipes</H3>
                <DL><p>
                    <DT><A HREF="https://soup.example/">Soup</A>
                    <DT><H3>Desserts</H3>
                    <DL><p>
                        <DT><A HREF="https://cake.example/" ICON="data:image/png;base64,AAA">Cake</A>
                    </DL><p>
                    <DT><A HREF="https://bread.example/">Bread</A>
                </DL><p>
                <DT><A HREF="place:sort=8&maxResults=10">Most visited</A>
            </DL><p>
            <DT><H3 UNFILED_BOOKMARKS_FOLDER="true">Other Bookmarks</H3>
            <DL><p>
                <DT><A HREF="https://other.example/">Other</A>
            </DL><p>
        </DL>
        """;

    [Fact]
    public void Reads_chromium_with_the_nearest_folder()
    {
        var found = BookmarkImport.FromChromium(Chromium);
        Assert.Equal(
            [("https://news.example/", "News", ""), ("https://docs.example/a", "Docs", "Work"),
             ("https://deep.example/", "Deep", "Projects"), ("http://later.example/", "Later", "")],
            found.Select(b => (b.Url, b.Title, b.Folder)));
        // Microseconds since 1601.
        Assert.Equal(2022, found[0].Added.Year);
    }

    [Fact]
    public void Reads_the_html_export_with_the_nearest_folder()
    {
        var found = BookmarkImport.FromHtml(Html);
        Assert.Equal(
            [("https://menu.example/", "Menu & more", ""), ("https://bar.example/?a=1&b=2", "On the bar", ""),
             ("https://soup.example/", "Soup", "Recipes"), ("https://cake.example/", "Cake", "Desserts"),
             ("https://bread.example/", "Bread", "Recipes"), ("https://other.example/", "Other", "")],
            found.Select(b => (b.Url, b.Title, b.Folder)));
        Assert.Equal(new DateTime(2023, 11, 14, 22, 13, 20, DateTimeKind.Utc), found[0].Added);
    }

    [Fact]
    public void Files_are_told_apart_and_only_read()
    {
        var dir = Path.Combine(Path.GetTempPath(), "dungaw-import-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var json = Path.Combine(dir, "Bookmarks");
            var html = Path.Combine(dir, "bookmarks.html");
            File.WriteAllText(json, Chromium);
            File.WriteAllText(html, Html);
            var before = File.GetLastWriteTimeUtc(json);
            Assert.Equal(4, BookmarkImport.FromFile(json).Count);
            Assert.Equal(6, BookmarkImport.FromFile(html).Count);
            Assert.Equal(before, File.GetLastWriteTimeUtc(json));
            Assert.Equal(Chromium, File.ReadAllText(json));

            var other = Path.Combine(dir, "notes.txt");
            File.WriteAllText(other, "just some notes");
            Assert.Throws<InvalidDataException>(() => BookmarkImport.FromFile(other));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Finds_each_browser_profile_by_its_name()
    {
        var root = Path.Combine(Path.GetTempPath(), "dungaw-browsers-" + Guid.NewGuid().ToString("N"));
        var local = Path.Combine(root, "Local");
        var roaming = Path.Combine(root, "Roaming");
        try
        {
            void Profile(string dir) { Directory.CreateDirectory(dir); File.WriteAllText(Path.Combine(dir, "Bookmarks"), Chromium); }
            var chrome = Path.Combine(local, @"Google\Chrome\User Data");
            Profile(Path.Combine(chrome, "Default"));
            Profile(Path.Combine(chrome, "Profile 1"));
            Directory.CreateDirectory(Path.Combine(chrome, "Profile 2")); // no bookmarks: left out
            File.WriteAllText(Path.Combine(chrome, "Local State"),
                """{"profile":{"info_cache":{"Default":{"name":"Personal"},"Profile 1":{"name":"Work"}}}}""");
            Profile(Path.Combine(local, @"Microsoft\Edge\User Data\Default"));
            var helium = Path.Combine(local, @"imput\Helium\User Data");
            Profile(Path.Combine(helium, "Default"));
            Profile(Path.Combine(helium, "Guest Profile")); // Chromium's own: left out
            Profile(Path.Combine(roaming, @"Opera Software\Opera Stable"));

            var found = BookmarkImport.FindSources(local, roaming);
            Assert.Equal(["Chrome — Personal", "Chrome — Work", "Edge", "Helium", "Opera"], found.Select(s => s.Name));
            Assert.All(found, s => Assert.True(File.Exists(s.Path)));
            Assert.Empty(BookmarkImport.FindSources(Path.Combine(root, "nothing"), Path.Combine(root, "nothing")));
        }
        finally { Directory.Delete(root, true); }
    }

    [Theory]
    [InlineData(0, 0, null, "No bookmarks found there.")]
    [InlineData(0, 0, "Edge", "No bookmarks found in Edge.")]
    [InlineData(12, 0, null, "Nothing new: you have all 12 bookmarks already.")]
    [InlineData(214, 214, null, "Added 214 bookmarks.")]
    [InlineData(214, 200, "Chrome", "Added 200 bookmarks from Chrome. Skipped 14 you already had.")]
    public void Outcome_says_what_was_added(int found, int added, string? from, string expected) =>
        Assert.Equal(expected, BookmarkImport.Outcome(found, added, from));

    [Fact]
    public void AddMany_skips_what_is_kept_already_and_changes_once()
    {
        var bookmarks = new Bookmarks();
        bookmarks.Add("https://news.example", "Already here", DateTime.UtcNow);
        int changes = 0;
        bookmarks.Changed += () => changes++;

        var added = bookmarks.AddMany(BookmarkImport.FromChromium(Chromium).Concat(BookmarkImport.FromHtml(Html))
            .Append(new ImportedBookmark("https://DOCS.example/a#part", "Same page", "", DateTime.UtcNow)));
        Assert.Equal(9, added); // 4 + 6, less news.example kept already, less docs.example twice
        Assert.Equal(1, changes);
        Assert.Equal("Already here", bookmarks.Find("https://news.example/")!.Title);
        Assert.Equal("Docs", bookmarks.Find("https://docs.example/a")!.Title);
        Assert.Contains("Desserts", bookmarks.Folders);

        // Nothing new: nothing changes.
        Assert.Equal(0, bookmarks.AddMany(BookmarkImport.FromHtml(Html)));
        Assert.Equal(1, changes);
    }
}
