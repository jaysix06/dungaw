namespace Dungaw.Tests;

public class ReleaseNotesTests
{
    static readonly IReadOnlyList<Release> All = ReleaseNotes.Parse("""
        // comments are allowed
        [
          { "version": "1.1.0", "added": ["a"] },
          { "version": "1.2.0", "date": "2026-12-04", "changed": ["c"], "optimized": ["o"] },
          { "version": "1.1.4", "added": ["b"] },
          { "version": "1.3.0", "added": ["not out yet"] },
          { "version": "nonsense", "added": ["x"] },
          { "version": "1.0.9" },
        ]
        """);

    static string[] Versions(IEnumerable<Release> r) => r.Select(x => x.Version).ToArray();

    [Fact]
    public void Parse_sorts_newest_first_and_drops_bad_or_empty_entries()
    {
        Assert.Equal(["1.3.0", "1.2.0", "1.1.4", "1.1.0"], Versions(All));
        Assert.Equal(new DateOnly(2026, 12, 4), All[1].Day);
        Assert.Empty(ReleaseNotes.Parse("not json"));
    }

    [Fact]
    public void After_an_update_every_version_since_the_last_seen_shows()
    {
        Assert.Equal(["1.2.0", "1.1.4"], Versions(ReleaseNotes.ToShow(All, "1.1.0", "1.2.0", firstRun: false)));
        Assert.Equal(["1.2.0"], Versions(ReleaseNotes.ToShow(All, "1.1.4", "1.2.0", firstRun: false)));
    }

    [Fact]
    public void Nothing_shows_on_a_first_run_or_without_an_update()
    {
        Assert.Empty(ReleaseNotes.ToShow(All, null, "1.2.0", firstRun: true));
        Assert.Empty(ReleaseNotes.ToShow(All, "1.2.0", "1.2.0", firstRun: false));
        // Run an older build after a newer one: nothing.
        Assert.Empty(ReleaseNotes.ToShow(All, "1.3.0", "1.2.0", firstRun: false));
    }

    [Fact]
    public void An_update_from_before_the_card_shows_only_the_running_version()
    {
        Assert.Equal(["1.2.0"], Versions(ReleaseNotes.ToShow(All, null, "1.2.0", firstRun: false)));
    }

    [Fact]
    public void Up_to_leaves_out_versions_not_out_yet()
    {
        Assert.Equal(["1.2.0", "1.1.4", "1.1.0"], Versions(ReleaseNotes.UpTo(All, "1.2.0")));
    }

    [Fact]
    public void Versions_compare_as_numbers()
    {
        Assert.True(ReleaseNotes.VersionOf("1.10.0") > ReleaseNotes.VersionOf("1.9.0"));
        Assert.Equal(ReleaseNotes.VersionOf("v1.2"), ReleaseNotes.VersionOf("1.2.0"));
        Assert.Null(ReleaseNotes.VersionOf(""));
    }

    [Fact]
    public void The_shipped_notes_file_reads()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "Dungaw", "ReleaseNotes.json");
        var notes = ReleaseNotes.Parse(File.ReadAllText(path));
        Assert.NotEmpty(notes);
    }
}
