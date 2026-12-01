using System.Security.Cryptography;
using System.Text;

namespace Dungaw.Extensions;

public sealed class CrxException(string message) : Exception(message);

/// Chrome extension packages (CRX3), as the Chrome Web Store serves them. Before
/// anything is unpacked, the package must be signed by the key its extension id
/// is made from: the id is the first 16 bytes of SHA-256 of that public key,
/// written with the letters a to p.
public static class Crx
{
    static readonly byte[] Magic = "Cr24"u8.ToArray();
    static readonly byte[] SignedDataPrefix = "CRX3 SignedData\0"u8.ToArray();

    /// "abcdefghijklmnopabcdefghijklmnop": 32 letters a-p.
    public static bool IsExtensionId(string id) => id.Length == 32 && id.All(c => c is >= 'a' and <= 'p');

    /// The extension id from a Chrome Web Store link ("…/detail/name/<id>") or the id itself.
    public static string? IdFromLink(string text)
    {
        var t = text.Trim();
        if (IsExtensionId(t)) return t;
        if (!Uri.TryCreate(t, UriKind.Absolute, out var uri)) return null;
        foreach (var segment in uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries).Reverse())
            if (IsExtensionId(segment)) return segment;
        return null;
    }

    public static string IdFromPublicKey(byte[] subjectPublicKeyInfo)
    {
        return Letters(SHA256.HashData(subjectPublicKeyInfo).AsSpan(0, 16));
    }

    /// Chrome's way of writing an extension id: each half-byte as a letter, a to p.
    static string Letters(ReadOnlySpan<byte> bytes)
    {
        var sb = new StringBuilder(bytes.Length * 2);
        foreach (var b in bytes) sb.Append((char)('a' + (b >> 4))).Append((char)('a' + (b & 0xF)));
        return sb.ToString();
    }

    /// The zip archive inside a CRX3 package, after checking it's signed by the key
    /// behind expectedId. Throws CrxException otherwise.
    public static byte[] Verify(byte[] crx, string expectedId) => VerifyWithKey(crx, expectedId).Archive;

    /// As Verify, also giving the developer's public key (for the unpacked
    /// manifest's "key", which keeps the extension's id the same as in Chrome).
    public static (byte[] Archive, byte[] PublicKey) VerifyWithKey(byte[] crx, string expectedId)
    {
        if (crx.Length < 12 || !crx.AsSpan(0, 4).SequenceEqual(Magic)) throw new CrxException("Not a Chrome extension package.");
        uint version = BitConverter.ToUInt32(crx, 4);
        if (version != 3) throw new CrxException($"Package format {version} isn't supported (only CRX3).");
        uint headerSize = BitConverter.ToUInt32(crx, 8);
        if (12L + headerSize > crx.Length) throw new CrxException("The package is cut short.");
        var header = crx.AsSpan(12, (int)headerSize).ToArray();
        var archive = crx.AsSpan(12 + (int)headerSize).ToArray();

        var proofs = new List<(byte[] Key, byte[] Signature)>();
        byte[]? signedHeaderData = null;
        foreach (var (field, value) in Fields(header))
        {
            if (field == 2) // sha256_with_rsa
            {
                byte[]? key = null, sig = null;
                foreach (var (f, v) in Fields(value))
                {
                    if (f == 1) key = v;
                    else if (f == 2) sig = v;
                }
                if (key is not null && sig is not null) proofs.Add((key, sig));
            }
            else if (field == 10000) signedHeaderData = value;
        }
        if (signedHeaderData is null) throw new CrxException("The package has no signed header.");
        byte[]? crxId = null;
        foreach (var (f, v) in Fields(signedHeaderData)) if (f == 1) crxId = v;
        if (crxId is null || crxId.Length != 16) throw new CrxException("The package doesn't name its extension.");
        var declaredId = Letters(crxId);
        if (declaredId != expectedId) throw new CrxException("The package is for a different extension.");

        // What the signatures cover: a prefix, the signed header's length and bytes, then the archive.
        var message = new byte[SignedDataPrefix.Length + 4 + signedHeaderData.Length + archive.Length];
        SignedDataPrefix.CopyTo(message, 0);
        BitConverter.GetBytes((uint)signedHeaderData.Length).CopyTo(message, SignedDataPrefix.Length);
        signedHeaderData.CopyTo(message, SignedDataPrefix.Length + 4);
        archive.CopyTo(message, SignedDataPrefix.Length + 4 + signedHeaderData.Length);

        foreach (var (key, signature) in proofs)
        {
            if (IdFromPublicKey(key) != expectedId) continue; // the store's own key; ours is the developer's
            using var rsa = RSA.Create();
            try { rsa.ImportSubjectPublicKeyInfo(key, out _); }
            catch (CryptographicException) { continue; }
            if (rsa.VerifyData(message, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
                return (archive, key);
            throw new CrxException("The package's signature doesn't match its contents.");
        }
        throw new CrxException("The package isn't signed by its extension's key.");
    }

    /// Length-delimited fields of a protobuf message (the only kind a CRX header has).
    static IEnumerable<(int Field, byte[] Value)> Fields(byte[] message)
    {
        int pos = 0;
        while (pos < message.Length)
        {
            ulong key = Varint(message, ref pos);
            int field = (int)(key >> 3), wire = (int)(key & 7);
            switch (wire)
            {
                case 0: Varint(message, ref pos); break;
                case 2:
                    int length = checked((int)Varint(message, ref pos));
                    if (length < 0 || pos + length > message.Length) throw new CrxException("The package header is damaged.");
                    yield return (field, message.AsSpan(pos, length).ToArray());
                    pos += length;
                    break;
                case 5: pos += 4; break;
                case 1: pos += 8; break;
                default: throw new CrxException("The package header is damaged.");
            }
        }
    }

    static ulong Varint(byte[] data, ref int pos)
    {
        ulong result = 0;
        for (int shift = 0; shift < 64; shift += 7)
        {
            if (pos >= data.Length) throw new CrxException("The package header is damaged.");
            byte b = data[pos++];
            result |= (ulong)(b & 0x7F) << shift;
            if ((b & 0x80) == 0) return result;
        }
        throw new CrxException("The package header is damaged.");
    }
}
