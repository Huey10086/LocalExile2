using System.Numerics;
using GameServer.Core.Protocol.Login;

namespace GameServer.Core.Tests;

/// <summary>
/// Where the login keys lie in the client's executable. Only the supported client's layout is known: a file with the keys anywhere
/// else is refused, never patched.
/// </summary>
public class ClientLayoutDetectionTests
{
    private const int SpkiLength = 0x346;
    private const int SpkiOffset = 16 + 384 + 384;

    /// <summary>Both static keys before the verify key, as an older client had them (0.5.5f).</summary>
    private static byte[] OlderImage() =>
    [
        .. new byte[16],
        .. RandomStaticPublic(),
        .. Fixed(BigInteger.Pow(2, 267) + 12345, 384),   // a short exponent, 268 bits
        .. SyntheticVerifyKey(),
        .. new byte[0x350 - SpkiLength],
        .. RandomStaticPublic(),
        .. RandomStaticPublic(),
        .. new byte[0x100],
    ];

    /// <summary>Client static private at +0x350 and server static public at +0x4d0.</summary>
    private static byte[] Image(BigInteger clientStaticPrivate, byte[] serverStaticPublic) =>
    [
        .. new byte[SpkiOffset],
        .. SyntheticVerifyKey(),
        .. new byte[0x350 - SpkiLength],
        .. Fixed(clientStaticPrivate, 384),
        .. serverStaticPublic,
        .. new byte[0x100],
    ];

    [Fact]
    public void An_older_clients_layout_is_refused()
    {
        var ex = Assert.Throws<FormatException>(() => ClientImage.Load(OlderImage()));
        Assert.Contains("PoE2 1.0.1", ex.Message);
    }

    [Fact]
    public void Keys_after_the_verify_key_detect_as_1_0_1_and_patch_in_place()
    {
        BigInteger clientStaticPrivate = BigInteger.Pow(2, 267) + 12345;
        byte[] serverStaticPublic = RandomStaticPublic();
        byte[] original = Image(clientStaticPrivate, serverStaticPublic);

        Assert.Equal([ClientLayout.Poe2_101], ClientImage.DetectAll(original));
        var image = ClientImage.Load([.. original]);
        Assert.Equal(clientStaticPrivate, image.ReadClientStaticPrivate());
        Assert.Equal(new BigInteger(serverStaticPublic, isUnsigned: true, isBigEndian: true), image.ReadServerStaticPublic());

        var signing = image.ReadVerifyKey() with { X = 11, Y = BigInteger.Pow(2, 2046) + 7 };
        var keys = new LoginServerKeys(signing, LoginGroups.Static.RandomExponent(),
            LoginGroups.Static.PublicFor(clientStaticPrivate));
        image.Patch(keys);
        image.VerifyPatched(keys);

        var changed = Enumerable.Range(0, original.Length).Where(i => original[i] != image.Bytes[i]).ToList();
        Assert.NotEmpty(changed);
        Assert.All(changed, i => Assert.True(
            (i >= SpkiOffset && i < SpkiOffset + SpkiLength) ||
            (i >= SpkiOffset + 0x4d0 && i < SpkiOffset + 0x4d0 + 384),
            $"byte 0x{i:x} changed outside the verify-key and server-static-public blobs"));
    }

    [Fact]
    public void Operator_can_name_the_layout()
    {
        byte[] image = Image(BigInteger.Pow(2, 267) + 1, RandomStaticPublic());

        Assert.Same(ClientLayout.Poe2_101, ClientImage.Load(image, "poe2 1.0.1").Layout);
        Assert.Same(ClientLayout.Poe2_101, ClientImage.Load(image, "PoE2101").Layout);
        foreach (string other in (string[])["PoE1 3.29.3b", "PoE2 0.5.5f", "PoE2 0.5.9z"])
            Assert.Contains("unknown layout", Assert.Throws<FormatException>(() => ClientImage.Load(image, other)).Message);
    }

    [Fact]
    public void The_supported_build_is_named_and_an_unknown_one_is_reported_as_such()
    {
        var known = Assert.Single(ClientImage.Fingerprint.Known);
        Assert.Equal((86_056_792, "PoE2 1.0.1 (Steam build 27643583)"), (known.Size, known.Build));
        Assert.StartsWith("23fcca71", known.Sha256);

        var unknown = ClientImage.Fingerprint.Of(OlderImage());
        Assert.Null(unknown.Build);
        Assert.Contains("unrecognised build", unknown.ToString());
    }

    /// <summary>A DER SPKI with the client's exact header and length; the values only need the right sizes,
    /// since layout detection never uses them as a DSA key.</summary>
    private static byte[] SyntheticVerifyKey()
    {
        BigInteger p = BigInteger.Pow(2, 2047) + 1, q = BigInteger.Pow(2, 223) + 1;
        BigInteger g = BigInteger.Pow(2, 2046) + 1, y = BigInteger.Pow(2, 2046) + 3;
        byte[] der = ClientImage.EncodeVerifyKey(new DsaKey(p, q, g, y));
        Assert.Equal(SpkiLength, der.Length);
        return der;
    }

    private static byte[] RandomStaticPublic() =>
        Fixed(LoginGroups.Static.PublicFor(LoginGroups.Static.RandomExponent()), 384);

    private static byte[] Fixed(BigInteger v, int length)
    {
        byte[] b = v.ToByteArray(isUnsigned: true, isBigEndian: true);
        return [.. new byte[length - b.Length], .. b];
    }
}
