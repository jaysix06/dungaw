using System.Numerics;
using System.Text;

namespace Dungaw.Shield;

/// A fixed set of host names in one block of memory. The lists name about a
/// hundred thousand, kept for as long as Dungaw runs: as strings they took three
/// times the room, and every garbage collection had each of them to visit.
public sealed class HostSet
{
    /// Each name as its length, then its letters, one after the other.
    readonly byte[] _names;
    /// Where in _names a name starts, plus one, by its hash; 0 is an empty place.
    readonly int[] _places = [];
    /// Names that don't fit that: not plain ASCII, or over 255 letters.
    readonly HashSet<string> _others = new(StringComparer.Ordinal);

    public int Count { get; }

    public HostSet(IReadOnlySet<string> hosts)
    {
        Count = hosts.Count;
        int bytes = 0, packed = 0;
        foreach (var host in hosts)
            if (Fits(host)) { bytes += host.Length + 1; packed++; }
            else _others.Add(host);
        _names = new byte[bytes];
        if (packed == 0) return;
        // Always at least a third empty, so a search ends soon.
        _places = new int[BitOperations.RoundUpToPowerOf2((uint)(packed + packed / 2 + 1))];
        int at = 0;
        foreach (var host in hosts)
        {
            if (!Fits(host)) continue;
            int place = PlaceOf(host);
            while (_places[place] != 0) place = (place + 1) & (_places.Length - 1);
            _places[place] = at + 1;
            _names[at] = (byte)host.Length;
            Encoding.ASCII.GetBytes(host, _names.AsSpan(at + 1));
            at += host.Length + 1;
        }
    }

    public bool Contains(ReadOnlySpan<char> host)
    {
        if (_places.Length > 0)
            for (int place = PlaceOf(host); _places[place] != 0; place = (place + 1) & (_places.Length - 1))
            {
                int at = _places[place] - 1;
                if (_names[at] == host.Length && Ascii.Equals(_names.AsSpan(at + 1, host.Length), host)) return true;
            }
        return _others.Count > 0 && _others.GetAlternateLookup<ReadOnlySpan<char>>().Contains(host);
    }

    static bool Fits(string host) => host.Length <= byte.MaxValue && Ascii.IsValid(host);

    int PlaceOf(ReadOnlySpan<char> host) => string.GetHashCode(host) & (_places.Length - 1);
}
