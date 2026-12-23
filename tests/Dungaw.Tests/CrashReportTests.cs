namespace Dungaw.Tests;

public class CrashReportTests
{
    const string App = @"C:\Users\someone\AppData\Local\DungawBrowser\current\Dungaw.exe";
    const string Id = "0b69ae45-9106-4735-9a7d-ad7f447679fd";

    /// As Windows 11 writes it (a real one, from the address bar's crash in 1.1.31).
    const string Xml = $"""
        <Event xmlns='http://schemas.microsoft.com/win/2004/08/events/event'><System><Provider Name='Application Error'/><EventID>1000</EventID><TimeCreated SystemTime='2026-12-23T05:46:25.9915975Z'/></System><EventData><Data Name='AppName'>Dungaw.exe</Data><Data Name='AppVersion'>1.1.31.0</Data><Data Name='AppTimeStamp'>6b2a7572</Data><Data Name='ModuleName'>Microsoft.UI.Xaml.dll</Data><Data Name='ModuleVersion'>3.3.0.0</Data><Data Name='ModuleTimeStamp'>18990113</Data><Data Name='ExceptionCode'>c000027b</Data><Data Name='FaultingOffset'>00000000003d1a49</Data><Data Name='ProcessId'>0x50c8</Data><Data Name='ProcessCreationTime'>0x1dd92a0cc6322a8</Data><Data Name='AppPath'>{App}</Data><Data Name='ModulePath'>x</Data><Data Name='IntegratorReportId'>{Id}</Data><Data Name='PackageFullName'></Data><Data Name='PackageRelativeAppId'></Data></EventData></Event>
        """;

    static CrashReport Report => CrashReport.Parse(Xml)!;

    [Fact]
    public void Reads_windows_record()
    {
        Assert.Equal(new DateTime(2026, 12, 23, 5, 46, 25, DateTimeKind.Utc), Report.AtUtc, TimeSpan.FromSeconds(1));
        Assert.Equal(("1.1.31.0", "Microsoft.UI.Xaml.dll", "c000027b", "3d1a49", 20680, App, Id),
            (Report.Version, Report.Module, Report.Code, Report.Offset, Report.ProcessId, Report.AppPath, Report.Id));
    }

    [Theory]
    [InlineData("")]
    [InlineData("<Event>")]
    [InlineData("<Event><System/></Event>")]
    public void Anything_else_is_none(string xml) => Assert.Null(CrashReport.Parse(xml));

    [Fact]
    public void An_entry_says_where_and_what_came_before()
    {
        var entry = Report.Entry("Windows", ["13:46:25.100 suggestions shown"], null);
        Assert.Contains("0xc000027b in Microsoft.UI.Xaml.dll + 0x3d1a49", entry);
        Assert.Contains("Just before:\n   13:46:25.100 suggestions shown\n", entry);
        Assert.DoesNotContain("Memory dump", entry);
        Assert.EndsWith("\n\n", entry);
    }

    [Fact]
    public void A_run_that_never_closed_is_noted_and_one_that_did_is_not()
    {
        Assert.Null(CrashReport.Unexplained([], DateTime.Now, "1.0.0", "Windows"));
        Assert.Null(CrashReport.Unexplained(["10:00:00.000 started", "10:00:01.000 closed"], DateTime.Now, "1.0.0", "Windows"));
        Assert.Contains("   10:00:00.000 started\n",
            CrashReport.Unexplained(["10:00:00.000 started"], DateTime.Now, "1.0.0", "Windows"));
    }

    [Fact]
    public void Each_is_logged_once_and_only_this_programs()
    {
        var other = Report with { AppPath = @"C:\elsewhere\Dungaw.exe", Id = "another-programs" };
        var earlier = Report with { AtUtc = Report.AtUtc.AddHours(-1), Id = "an-earlier-one" };
        Assert.Equal([earlier, Report], CrashReport.Missing([Report, other, earlier, Report], App.ToUpperInvariant(), ""));
        Assert.Equal([earlier], CrashReport.Missing([Report, earlier], App, Report.Entry("Windows", [], null)));
    }
}
