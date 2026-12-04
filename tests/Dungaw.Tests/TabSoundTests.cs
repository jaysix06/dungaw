namespace Dungaw.Tests;

public sealed class TabSoundTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(-20, 0)]
    [InlineData(2.4, 0)]
    [InlineData(2.6, 5)]
    [InlineData(47, 45)]
    [InlineData(96, 100)]
    [InlineData(103.9, 100)]
    [InlineData(105, 105)]
    [InlineData(152.5, 155)]
    [InlineData(200, 200)]
    [InlineData(260, 200)]
    [InlineData(double.NaN, 100)]
    public void A_slider_position_snaps_to_a_volume(double value, int volume) =>
        Assert.Equal(volume, TabSound.Snap(value));

    [Fact]
    public void Only_full_volume_on_default_is_plain()
    {
        Assert.True(TabSound.Plain.IsPlain);
        Assert.False(new TabSound(100, SoundPreset.BassBoost).IsPlain);
        Assert.False(new TabSound(95, SoundPreset.Default).IsPlain);
    }

    [Theory]
    [InlineData(100, SoundPreset.Default, "")]
    [InlineData(150, SoundPreset.Default, "150%")]
    [InlineData(100, SoundPreset.VoiceBoost, "Voice Boost")]
    [InlineData(60, SoundPreset.BassBoost, "60% · Bass Boost")]
    public void The_tip_says_what_changed(int volume, SoundPreset preset, string tip) =>
        Assert.Equal(tip, new TabSound(volume, preset).Tip);

    [Theory]
    [InlineData(100, SoundPreset.Default, """{"v":1,"p":"flat"}""")]
    [InlineData(150, SoundPreset.BassBoost, """{"v":1.5,"p":"bass"}""")]
    [InlineData(5, SoundPreset.VoiceBoost, """{"v":0.05,"p":"voice"}""")]
    public void The_page_gets_a_gain_and_a_preset(int volume, SoundPreset preset, string json) =>
        Assert.Equal(json, new TabSound(volume, preset).ToJson());
}
