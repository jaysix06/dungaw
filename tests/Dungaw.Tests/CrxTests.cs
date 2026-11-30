using System.Security.Cryptography;
using System.Text;
using Dungaw.Extensions;

namespace Dungaw.Tests;

public class CrxTests
{
    // Builds a CRX3 package the way Chrome does, signed with a fresh key.
    static (byte[] Crx, string Id, byte[] Zip) Build(Func<byte[], byte[]>? tamperSignedMessage = null, RSA? signer = null)
    {
        using var rsa = RSA.Create(2048);
        var spki = rsa.ExportSubjectPublicKeyInfo();
        var id = Crx.IdFromPublicKey(spki);
        var crxId = SHA256.HashData(spki)[..16];
        var zip = Encoding.ASCII.GetBytes("PK\u0003\u0004 pretend zip archive bytes");

        var signedData = Field(1, crxId);
        var message = Encoding.ASCII.GetBytes("CRX3 SignedData\0")
            .Concat(BitConverter.GetBytes((uint)signedData.Length)).Concat(signedData).Concat(zip).ToArray();
        if (tamperSignedMessage is not null) message = tamperSignedMessage(message);
        var signature = (signer ?? rsa).SignData(message, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);

        var proof = Field(1, spki).Concat(Field(2, signature)).ToArray();
        var header = Field(2, proof).Concat(Field(10000, signedData)).ToArray();
        var crx = Encoding.ASCII.GetBytes("Cr24").Concat(BitConverter.GetBytes(3u))
            .Concat(BitConverter.GetBytes((uint)header.Length)).Concat(header).Concat(zip).ToArray();
        return (crx, id, zip);
    }

    static byte[] Field(int number, byte[] value) =>
        Varint((ulong)((number << 3) | 2)).Concat(Varint((ulong)value.Length)).Concat(value).ToArray();

    static byte[] Varint(ulong v)
    {
        var bytes = new List<byte>();
        do { byte b = (byte)(v & 0x7F); v >>= 7; if (v != 0) b |= 0x80; bytes.Add(b); } while (v != 0);
        return bytes.ToArray();
    }

    [Fact]
    public void A_properly_signed_package_gives_its_archive()
    {
        var (crx, id, zip) = Build();
        Assert.True(Crx.IsExtensionId(id));
        Assert.Equal(zip, Crx.Verify(crx, id));
    }

    [Fact]
    public void Unpacking_sets_the_key_so_the_id_matches_and_reads_the_manifest()
    {
        using var rsa = RSA.Create(2048);
        var spki = rsa.ExportSubjectPublicKeyInfo();
        var zipStream = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(zipStream, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
        {
            void Add(string name, string text)
            {
                using var w = new StreamWriter(zip.CreateEntry(name).Open());
                w.Write(text);
            }
            Add("manifest.json", """{ "name": "__MSG_extName__", "version": "1.2", "manifest_version": 3, "default_locale": "en", "action": { "default_popup": "popup.html", "default_icon": { "16": "i16.png", "48": "i48.png" } } }""");
            Add("_locales/en/messages.json", """{ "extName": { "message": "Test Extension" } }""");
            Add("../escape.txt", "should not leave the folder");
        }
        var folder = Path.Combine(Path.GetTempPath(), "dungaw-unpack-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            Unpacker.Unpack(zipStream.ToArray(), spki, folder);
            var manifest = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(folder, "manifest.json")))!;
            Assert.Equal(Convert.ToBase64String(spki), manifest["key"]!.GetValue<string>());
            Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(folder)!, "escape.txt")));
            var info = Unpacker.Read(folder)!;
            Assert.Equal(("Test Extension", "1.2", "popup.html"), (info.Name, info.Version, info.PopupPath));
            Assert.EndsWith("i48.png", info.IconPath);
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    [Fact]
    public void A_changed_archive_is_refused()
    {
        var (crx, id, _) = Build();
        crx[^3] ^= 0xFF;
        Assert.Throws<CrxException>(() => Crx.Verify(crx, id));
    }

    [Fact]
    public void A_package_for_another_extension_is_refused()
    {
        var (crx, _, _) = Build();
        Assert.Throws<CrxException>(() => Crx.Verify(crx, new string('a', 32)));
    }

    [Fact]
    public void A_package_signed_by_a_different_key_is_refused()
    {
        using var other = RSA.Create(2048);
        var (crx, id, _) = Build(signer: other);
        Assert.Throws<CrxException>(() => Crx.Verify(crx, id));
    }

    [Theory]
    [InlineData(new byte[] { 1, 2, 3 })]
    [InlineData(new byte[] { (byte)'C', (byte)'r', (byte)'2', (byte)'4', 2, 0, 0, 0, 0, 0, 0, 0 })]
    public void Not_a_package_or_an_old_format_is_refused(byte[] bytes) =>
        Assert.Throws<CrxException>(() => Crx.Verify(bytes, new string('a', 32)));

    [Theory]
    [InlineData("https://chromewebstore.google.com/detail/bitwarden-password-manager/nngceckbapebfimnlniiiahkandclblb", "nngceckbapebfimnlniiiahkandclblb")]
    [InlineData("https://chrome.google.com/webstore/detail/ublock/cjpalhdlnbpafiamejdnhcphjbkeiagm?hl=en", "cjpalhdlnbpafiamejdnhcphjbkeiagm")]
    [InlineData("nngceckbapebfimnlniiiahkandclblb", "nngceckbapebfimnlniiiahkandclblb")]
    [InlineData("https://example.com/nothing", null)]
    public void Ids_from_store_links(string link, string? id) => Assert.Equal(id, Crx.IdFromLink(link));
}
