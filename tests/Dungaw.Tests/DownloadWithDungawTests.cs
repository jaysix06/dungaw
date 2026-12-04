using System.Net.Http.Headers;
using Dungaw.Transfers;

namespace Dungaw.Tests;

public sealed class ZoomLevelTests
{
    [Theory]
    [InlineData(1.0, 1.0, 100)]
    [InlineData(1.1, 1.0, 110)]
    [InlineData(1.5, 1.5, 100)]
    [InlineData(1.65, 1.5, 110)]
    [InlineData(2.5, 1.25, 200)]
    [InlineData(0.6666, 1.0, 67)]
    [InlineData(0.333, 1.0, 33)]
    [InlineData(1.17, 1.0, 117)]
    [InlineData(0, 1.0, 100)]
    public void The_percent_snaps_to_the_zoom_steps(double ratio, double scale, int percent) =>
        Assert.Equal(percent, ZoomLevels.Percent(ratio, scale));
}

public sealed class FileNameSuggestionTests
{
    static readonly Uri Url = new("https://files.test/path/My%20File.zip?x=1");

    [Fact]
    public void The_servers_name_comes_first() =>
        Assert.Equal("report.pdf", FileNames.Suggest(Url, new ContentDispositionHeaderValue("attachment") { FileName = "\"report.pdf\"" }, null));

    [Fact]
    public void The_encoded_name_wins_over_the_plain_one() =>
        Assert.Equal("résumé.pdf", FileNames.Suggest(Url,
            ContentDispositionHeaderValue.Parse("attachment; filename=\"resume.pdf\"; filename*=UTF-8''r%C3%A9sum%C3%A9.pdf"), null));

    [Fact]
    public void Else_the_addresss_last_part() =>
        Assert.Equal("My File.zip", FileNames.Suggest(Url, null, "application/zip"));

    [Fact]
    public void An_extension_comes_from_the_type_when_missing() =>
        Assert.Equal("photo.jpg", FileNames.Suggest(new Uri("https://cdn.test/img/photo"), null, "image/jpeg"));

    [Fact]
    public void Nothing_to_go_on_is_download() =>
        Assert.Equal("download", FileNames.Suggest(new Uri("https://cdn.test/"), null, null));

    [Fact]
    public void Characters_Windows_refuses_are_replaced() =>
        Assert.Equal("a_b_c_.txt", FileNames.Clean("a:b*c?.txt"));

    [Fact]
    public void A_path_in_the_header_keeps_only_its_name() =>
        Assert.Equal("evil.exe", FileNames.Clean("..\\..\\Windows\\evil.exe"));

    [Fact]
    public void Reserved_names_are_changed() => Assert.Equal("_CON.txt", FileNames.Clean("CON.txt"));
}

public sealed class FileKindTests
{
    [Theory]
    [InlineData("idm_al.zip", FileKind.Compressed)]
    [InlineData("movie.MP4", FileKind.Video)]
    [InlineData("song.flac", FileKind.Music)]
    [InlineData("photo.webp", FileKind.Pictures)]
    [InlineData("setup.exe", FileKind.Programs)]
    [InlineData("notes.pdf", FileKind.Documents)]
    [InlineData("thing", FileKind.General)]
    public void Kinds_come_from_the_extension(string name, FileKind kind) => Assert.Equal(kind, FileKinds.Of(name));

    [Fact]
    public void A_file_is_described_by_its_extension() => Assert.Equal("ZIP file", FileKinds.Describe("a.zip"));
}

public sealed class RemoteFileAndWholeDownloadTests : IDisposable
{
    readonly string _folder = Path.Combine(Path.GetTempPath(), "dungaw-tests", Guid.NewGuid().ToString("N"));

    public RemoteFileAndWholeDownloadTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    static TransferRequest RequestFor(FakeServer server) => new()
    {
        Url = server.Redirect,
        Handler = server,
        Connections = 1,
        StallTimeout = TimeSpan.FromSeconds(10),
        ProgressEvery = TimeSpan.FromMilliseconds(20),
    };

    [Fact]
    public async Task Inspect_reads_size_name_and_ranges()
    {
        var server = new FakeServer(300 * 1024);
        var file = await RemoteFile.InspectAsync(RequestFor(server));
        Assert.True(file.Ranges);
        Assert.Equal(server.Data.Length, file.Size);
        Assert.Equal("file.bin", file.Name);
        Assert.Equal(server.Final, file.FinalUrl);
    }

    [Fact]
    public async Task Inspect_sees_a_server_without_ranges()
    {
        var server = new FakeServer(300 * 1024) { IgnoreRanges = true };
        var file = await RemoteFile.InspectAsync(RequestFor(server));
        Assert.False(file.Ranges);
        Assert.Equal(server.Data.Length, file.Size);
    }

    [Fact]
    public async Task A_whole_download_gives_an_identical_file()
    {
        var server = new FakeServer(2 * 1024 * 1024 + 11) { IgnoreRanges = true };
        var job = new WholeDownload(RequestFor(server), Path.Combine(_folder, "file.bin"));
        Assert.Equal(TransferState.Completed, await job.Start().WaitAsync(TimeSpan.FromSeconds(30)));
        Assert.Equal(server.Data, await File.ReadAllBytesAsync(job.CompletedPath!));
        Assert.False(File.Exists(job.PartPath));
    }

    [Fact]
    public async Task A_whole_download_keeps_a_taken_name()
    {
        var server = new FakeServer(100 * 1024) { IgnoreRanges = true };
        await File.WriteAllTextAsync(Path.Combine(_folder, "taken.bin"), "mine");
        var job = new WholeDownload(RequestFor(server), Path.Combine(_folder, "taken.bin"));
        await job.Start().WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(Path.Combine(_folder, "taken (1).bin"), job.CompletedPath);
        Assert.Equal("mine", await File.ReadAllTextAsync(Path.Combine(_folder, "taken.bin")));
    }

    [Fact]
    public async Task Cancelling_deletes_the_part_file()
    {
        var server = new FakeServer(4 * 1024 * 1024) { IgnoreRanges = true, ReadDelay = TimeSpan.FromMilliseconds(5) };
        var job = new WholeDownload(RequestFor(server), Path.Combine(_folder, "slow.bin"));
        var run = job.Start();
        while (job.Received == 0) await Task.Delay(10);
        await job.CancelAsync();
        Assert.Equal(TransferState.Canceled, await run);
        Assert.False(File.Exists(job.PartPath));
        Assert.False(File.Exists(Path.Combine(_folder, "slow.bin")));
    }

    [Fact]
    public async Task A_broken_connection_fails_with_a_reason()
    {
        var server = new FakeServer(1024 * 1024) { IgnoreRanges = true, BreakChance = 1 };
        var job = new WholeDownload(RequestFor(server), Path.Combine(_folder, "broken.bin"));
        Assert.Equal(TransferState.Failed, await job.Start().WaitAsync(TimeSpan.FromSeconds(30)));
        Assert.NotNull(job.Problem);
        Assert.False(File.Exists(job.PartPath));
    }
}
