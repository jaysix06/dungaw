using System.Globalization;

namespace Dungaw;

/// How a tab's sound is shaped: Default leaves it as the page made it.
public enum SoundPreset { Default, VoiceBoost, BassBoost }

/// One tab's volume (0-200%, 100 as the page made it) and tone. Plain means the
/// page is left alone: nothing is put into it.
public readonly record struct TabSound(int Volume, SoundPreset Preset)
{
    public const int Max = 200;
    public static TabSound Plain => new(100, SoundPreset.Default);

    public bool IsPlain => Volume == 100 && Preset == SoundPreset.Default;

    /// A slider position as a volume: kept to 0-200, in fives, and 100 when it's that close.
    public static int Snap(double value)
    {
        if (double.IsNaN(value)) return 100;
        double clamped = Math.Clamp(value, 0, Max);
        if (Math.Abs(clamped - 100) <= 4) return 100;
        return (int)(Math.Round(clamped / 5, MidpointRounding.AwayFromZero) * 5);
    }

    public static string Name(SoundPreset preset) => preset switch
    {
        SoundPreset.VoiceBoost => "Voice Boost",
        SoundPreset.BassBoost => "Bass Boost",
        _ => "Default",
    };

    /// "150%", "Voice Boost", or both: what's changed, in a few words ("" when plain).
    public string Tip
    {
        get
        {
            if (IsPlain) return "";
            if (Preset == SoundPreset.Default) return $"{Volume}%";
            return Volume == 100 ? Name(Preset) : $"{Volume}% · {Name(Preset)}";
        }
    }

    /// The settings the page script reads: volume as a gain, and the preset.
    public string ToJson() => string.Create(CultureInfo.InvariantCulture,
        $"{{\"v\":{Volume / 100.0},\"p\":\"{Preset switch { SoundPreset.VoiceBoost => "voice", SoundPreset.BassBoost => "bass", _ => "flat" }}\"}}");
}
