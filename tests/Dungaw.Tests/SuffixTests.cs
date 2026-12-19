using System.Globalization;
using System.Text.RegularExpressions;

namespace Dungaw.Tests;

/// Domains.Site against the Public Suffix List's own test cases (Data/test_psl.txt,
/// from github.com/publicsuffix/list, public domain).
public partial class SuffixTests
{
    [GeneratedRegex(@"^checkPublicSuffix\((null|'([^']*)'), (null|'([^']*)')\);")]
    private static partial Regex Case();

    public static IEnumerable<object?[]> OfficialCases()
    {
        var idn = new IdnMapping();
        var path = Path.Combine(AppContext.BaseDirectory, "Data", "test_psl.txt");
        foreach (var line in File.ReadLines(path))
        {
            var m = Case().Match(line);
            if (!m.Success || !m.Groups[2].Success) continue; // null input
            var input = m.Groups[2].Value;
            // A leading dot or an empty label isn't a host Dungaw is ever handed.
            if (input.StartsWith('.') || input.Contains("..")) continue;
            // As Domains.HostOf hands hosts over: lower case, in punycode.
            var host = idn.GetAscii(input).ToLowerInvariant();
            var expected = m.Groups[4].Success ? idn.GetAscii(m.Groups[4].Value).ToLowerInvariant() : null;
            yield return [line, host, expected];
        }
    }

    [Theory]
    [MemberData(nameof(OfficialCases))]
    public void Matches_the_lists_own_tests(string line, string host, string? expected)
    {
        _ = line;
        // The list's null: the host is itself a public suffix, with no site of its own.
        // Domains.Site gives the host back then, and its suffix is all of it.
        if (expected is null) Assert.Equal(host, Domains.PublicSuffix(host));
        else Assert.Equal(expected, Domains.Site(host));
    }

    [Fact]
    public void There_are_official_cases_to_run() => Assert.True(OfficialCases().Count() > 60);

    [Theory]
    [InlineData("news.bbc.co.uk", "bbc.co.uk")]
    [InlineData("alice.github.io", "alice.github.io")]
    [InlineData("a.b.example.com", "example.com")]
    [InlineData("www.ck", "www.ck")]            // exception to *.ck
    [InlineData("a.b.ck", "a.b.ck")]            // wildcard: b.ck is a suffix
    [InlineData("city.kawasaki.jp", "city.kawasaki.jp")]
    [InlineData("foo.city.kawasaki.jp", "city.kawasaki.jp")]
    [InlineData("shop.example.com.au", "example.com.au")]
    [InlineData("example.unknowntld", "example.unknowntld")]
    [InlineData("192.168.1.1", "192.168.1.1")]
    public void Sites(string host, string site) => Assert.Equal(site, Domains.Site(host));

    [Fact]
    public void Third_party_follows_the_list()
    {
        Assert.True(Domains.IsThirdParty("alice.blogspot.com", "bob.blogspot.com"));
        Assert.False(Domains.IsThirdParty("cdn.example.co.jp", "www.example.co.jp"));
        Assert.True(Domains.IsThirdParty("example.co.jp", "other.co.jp"));
        Assert.Equal("example.*", Domains.EntityOf("www.example.co.uk"));
    }
}
