using Dungaw.Store;

namespace Dungaw.Tests;

public sealed class JsonStoreTests : IDisposable
{
    readonly string _folder = Directory.CreateTempSubdirectory("dungaw-store").FullName;
    string Bookmarks => Path.Combine(_folder, "bookmarks.json");

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    static List<Bookmark> One(string url) => [new Bookmark { Url = url, Title = url }];
    void Save(string url) => JsonStore.Save(Bookmarks, One(url), StoreJson.Default.ListBookmark);
    List<Bookmark> Load(out LoadOutcome outcome) => JsonStore.Load(Bookmarks, StoreJson.Default.ListBookmark, out outcome);

    [Fact]
    public void What_is_saved_is_read_back_and_has_the_same_copy_beside_it()
    {
        Save("https://a.example/");
        Save("https://b.example/");
        Assert.Equal("https://b.example/", Assert.Single(Load(out var outcome)).Url);
        Assert.Equal(LoadOutcome.Fine, outcome);
        // Nothing taken out lingers in the copy.
        Assert.Equal(File.ReadAllBytes(Bookmarks), File.ReadAllBytes(JsonStore.CopyOf(Bookmarks)));
        Assert.Empty(Directory.GetFiles(_folder, "*.tmp"));
    }

    [Theory]
    [InlineData(new byte[0])]                        // cut to nothing
    [InlineData(new byte[] { 0, 0, 0, 0, 0, 0 })]     // all zeros, as a power cut leaves it
    [InlineData(new byte[] { (byte)'[', (byte)'{' })] // half a file
    public void A_damaged_file_comes_back_from_its_copy(byte[] damaged)
    {
        Save("https://a.example/");
        File.WriteAllBytes(Bookmarks, damaged);

        Assert.Equal("https://a.example/", Assert.Single(Load(out var outcome)).Url);
        Assert.Equal(LoadOutcome.FromCopy, outcome);
        Assert.Equal(damaged, File.ReadAllBytes(JsonStore.BrokenOf(Bookmarks)));

        // Put right on the disk too: the next launch finds nothing wrong.
        Assert.Equal("https://a.example/", Assert.Single(Load(out outcome)).Url);
        Assert.Equal(LoadOutcome.Fine, outcome);
    }

    [Fact]
    public void With_its_copy_damaged_too_it_starts_over_and_keeps_the_damaged_file()
    {
        Save("https://a.example/");
        File.WriteAllText(Bookmarks, "not json");
        File.WriteAllText(JsonStore.CopyOf(Bookmarks), "nor this");
        Assert.Empty(Load(out var outcome));
        Assert.Equal(LoadOutcome.Lost, outcome);
        Assert.Equal("not json", File.ReadAllText(JsonStore.BrokenOf(Bookmarks)));
        // Told once: the next launch starts from nothing, with nothing wrong.
        Assert.Empty(Load(out outcome));
        Assert.Equal(LoadOutcome.Fine, outcome);
    }

    [Fact]
    public void A_damaged_file_from_before_there_were_copies_is_lost_not_a_crash()
    {
        File.WriteAllText(Bookmarks, "not json");
        Assert.Empty(Load(out var outcome));
        Assert.Equal(LoadOutcome.Lost, outcome);
    }

    [Fact]
    public void A_file_deleted_by_hand_stays_deleted()
    {
        Save("https://a.example/");
        File.Delete(Bookmarks);
        Assert.Empty(Load(out var outcome));
        Assert.Equal(LoadOutcome.Fine, outcome);
    }

    [Fact]
    public void A_file_another_program_holds_for_a_moment_is_waited_for()
    {
        Save("https://a.example/");
        var held = new FileStream(Bookmarks, FileMode.Open, FileAccess.Read, FileShare.None);
        var letGo = new Thread(() => { Thread.Sleep(60); held.Dispose(); });
        letGo.Start();
        Assert.Single(Load(out var outcome));
        letGo.Join();
        Assert.Equal(LoadOutcome.Fine, outcome);
    }

    [Fact]
    public void The_notice_names_what_was_put_back_and_what_was_lost()
    {
        var report = new LoadReport();
        report.Add("history", LoadOutcome.Fine);
        Assert.Null(report.Notice);
        report.Add("settings", LoadOutcome.FromCopy);
        report.Add("open tabs", LoadOutcome.FromCopy);
        Assert.Equal("Your settings and open tabs couldn't be read, so Dungaw put back its last copy.", report.Notice);

        var lost = new LoadReport();
        lost.Add("bookmarks", LoadOutcome.Lost);
        Assert.Equal("Your bookmarks couldn't be read and had to start over. The damaged file is kept in Dungaw's data folder.", lost.Notice);
    }
}
