using System.Text.Json;
using Dungaw.Store;

namespace Dungaw.Tests;

public class SpaceProfileTests
{
    [Fact]
    public void A_session_from_before_keeps_the_first_space_signed_in_and_separates_the_rest()
    {
        var spaces = new List<SavedSpace> { new() { Id = "aaaa1111" }, new() { Id = "bbbb2222" }, new() { Id = "cccc3333" } };
        SessionState.AssignProfiles(spaces);
        Assert.Equal(["default", "space-bbbb2222", "space-cccc3333"], spaces.Select(s => s.Profile));
    }

    [Fact]
    public void Profiles_already_given_are_kept()
    {
        var spaces = new List<SavedSpace>
        {
            new() { Id = "aaaa1111", Profile = "space-aaaa1111" },
            new() { Id = "bbbb2222", Profile = "default" },
            new() { Id = "cccc3333" },
        };
        SessionState.AssignProfiles(spaces);
        Assert.Equal(["space-aaaa1111", "default", "space-cccc3333"], spaces.Select(s => s.Profile));
    }

    [Fact]
    public void The_old_single_row_becomes_a_space_on_the_shared_profile()
    {
        var state = JsonSerializer.Deserialize<SessionState>("""{"Tabs":[{"Url":"https://example.com"}]}""")!;
        var spaces = state.SpacesOrMigrated();
        SessionState.AssignProfiles(spaces);
        Assert.Equal("default", Assert.Single(spaces).Profile);
    }

    [Fact]
    public void A_space_keeps_its_profile_through_saving()
    {
        var json = JsonSerializer.Serialize(new SessionState { Spaces = [new() { Id = "bbbb2222", Profile = "space-bbbb2222" }] });
        Assert.Equal("space-bbbb2222", JsonSerializer.Deserialize<SessionState>(json)!.Spaces[0].Profile);
    }
}

public class SpaceLockTests
{
    [Fact]
    public void A_lock_opens_with_its_secret_only()
    {
        var pin = SpaceLock.Make(SpaceLock.Pin, "4821");
        Assert.True(pin.Matches("4821"));
        Assert.False(pin.Matches("4822"));
        Assert.False(pin.Matches(""));
        Assert.DoesNotContain("4821", JsonSerializer.Serialize(pin));
    }

    [Fact]
    public void The_same_secret_hashes_differently_each_time()
    {
        Assert.NotEqual(SpaceLock.Make(SpaceLock.Password, "hunter22").Hash, SpaceLock.Make(SpaceLock.Password, "hunter22").Hash);
    }

    [Theory]
    [InlineData("pin", "123", "123", "At least 4 digits")]
    [InlineData("pin", "12a4", "12a4", "Digits only")]
    [InlineData("pin", "1234567890123", "1234567890123", "At most 12 digits")]
    [InlineData("pin", "1234", "1235", "The two don't match")]
    [InlineData("pin", "1234", "1234", null)]
    [InlineData("password", "abc", "abc", "At least 4 characters")]
    [InlineData("password", "open sesame", "open sesame", null)]
    public void New_secrets_are_checked(string kind, string secret, string again, string? problem) =>
        Assert.Equal(problem, SpaceLock.Problem(kind, secret, again));

    [Fact]
    public void A_private_space_without_a_profile_never_takes_the_shared_one()
    {
        var spaces = new List<SavedSpace> { new() { Id = "pppp0001", Private = true }, new() { Id = "hhhh0002" } };
        SessionState.AssignProfiles(spaces);
        Assert.Equal(["privatespace-pppp0001", "default"], spaces.Select(s => s.Profile));
    }

    [Fact]
    public void Private_and_lock_survive_saving()
    {
        var json = JsonSerializer.Serialize(new SessionState { Spaces = [new() { Private = true, Lock = SpaceLock.Make("pin", "0000") }] });
        var back = JsonSerializer.Deserialize<SessionState>(json)!.Spaces[0];
        Assert.True(back.Private);
        Assert.True(back.Lock!.Matches("0000"));
    }
}
