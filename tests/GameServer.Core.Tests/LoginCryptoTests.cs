using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using GameServer.Core.Protocol.Login;

namespace GameServer.Core.Tests;

public class LoginCryptoTests
{
    [Fact]
    public void Salsa20_matches_estream_set1_vector0()
    {
        byte[] key = new byte[32]; key[0] = 0x80;
        byte[] ks = new byte[64];
        new Salsa20(key, new byte[8]).Process(ks);
        Assert.Equal("E3BE8FDD8BECA2E3EA8EF9475B29A6E7003951E1097A5C38D23B7A5FAD9F6844" +
                     "B22C97559E2723C7CBBD3FE4FC8D9A0744652A83E72A9C461876AF4D7EF1A117", Convert.ToHexString(ks));
    }

    [Fact]
    public void Salsa20_keystream_is_continuous_across_calls()
    {
        byte[] key = RandomNumberGenerator.GetBytes(32), iv = RandomNumberGenerator.GetBytes(8);
        byte[] whole = new byte[200], parts = new byte[200];
        new Salsa20(key, iv).Process(whole);
        var s = new Salsa20(key, iv);
        s.Process(parts.AsSpan(0, 3)); s.Process(parts.AsSpan(3, 70)); s.Process(parts.AsSpan(73));
        Assert.Equal(whole, parts);
    }

    [Fact]
    public void Dsa_sha1_p1363_interoperates_with_platform_dsa()
    {
        using var dsa = DSA.Create(1024);
        var prm = dsa.ExportParameters(includePrivateParameters: true);
        static BigInteger B(byte[] b) => new(b, isUnsigned: true, isBigEndian: true);
        var key = new DsaKey(B(prm.P!), B(prm.Q!), B(prm.G!), B(prm.Y!), B(prm.X!));
        byte[] msg = Encoding.ASCII.GetBytes("server ephemeral key");

        byte[] ours = key.Sign(msg);
        Assert.True(dsa.VerifyData(msg, ours, HashAlgorithmName.SHA1, DSASignatureFormat.IeeeP1363FixedFieldConcatenation));

        byte[] theirs = dsa.SignData(msg, HashAlgorithmName.SHA1, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        Assert.True(key.Verify(msg, theirs));
        theirs[^1] ^= 1;
        Assert.False(key.Verify(msg, theirs));
    }

    [Fact]
    public void Groups_are_safe_primes_with_order_q_generators()
    {
        foreach (var g in new[] { LoginGroups.Static, LoginGroups.Ephemeral })
        {
            Assert.Equal(g.P, 2 * g.Q + 1);
            Assert.True(BigInteger.ModPow(g.G, g.Q, g.P).IsOne);
        }
        Assert.Equal(384, LoginGroups.Static.ElementLength);
        Assert.Equal(128, LoginGroups.Ephemeral.ElementLength);
    }

    [Fact]
    public void Handshake_round_trip_with_synthetic_keys()
    {
        using var dsa = DSA.Create(1024);
        var prm = dsa.ExportParameters(true);
        static BigInteger B(byte[] b) => new(b, isUnsigned: true, isBigEndian: true);
        var signing = new DsaKey(B(prm.P!), B(prm.Q!), B(prm.G!), B(prm.Y!), B(prm.X!));
        BigInteger clientStaticPriv = LoginGroups.Static.RandomExponent();
        var keys = new LoginServerKeys(signing, LoginGroups.Static.RandomExponent(), LoginGroups.Static.PublicFor(clientStaticPriv));

        var client = new ClientHandshake(clientStaticPriv, keys.ServerStaticPublic, signing with { X = null });
        AssertSessionWorks(client, new ServerHandshake(keys));
    }

    [Fact]
    public void Tampered_server_key_is_rejected_by_client()
    {
        using var dsa = DSA.Create(1024);
        var prm = dsa.ExportParameters(true);
        static BigInteger B(byte[] b) => new(b, isUnsigned: true, isBigEndian: true);
        var signing = new DsaKey(B(prm.P!), B(prm.Q!), B(prm.G!), B(prm.Y!), B(prm.X!));
        BigInteger a = LoginGroups.Static.RandomExponent();
        var keys = new LoginServerKeys(signing, LoginGroups.Static.RandomExponent(), LoginGroups.Static.PublicFor(a));
        var client = new ClientHandshake(a, keys.ServerStaticPublic, signing with { X = null });

        KeyExchange.TryDecode(client.Hello(), out var hello, out _);
        var (reply, _) = new ServerHandshake(keys).Respond(hello!);
        reply[10] ^= 1; // inside the server's public value
        KeyExchange.TryDecode(reply, out var r, out _);
        Assert.Throws<CryptographicException>(() => client.Complete(r!));
    }

    // Client 1.0.1's order: verify key, gap to +0x350, client static private (a short exponent), server static public.
    private static byte[] KeysAfter(byte[] clientStaticPrivate, byte[] serverStaticPublic)
    {
        byte[] spki = SyntheticVerifyKey();
        return [.. new byte[16], .. spki, .. new byte[0x350 - spki.Length], .. clientStaticPrivate, .. serverStaticPublic, .. new byte[0x100]];
    }

    [Fact]
    public void Does_not_take_a_short_exponent_that_is_a_subgroup_element_for_the_server_static_public()
    {
        // Half of all values are subgroup elements (p = 2q + 1), short exponents included: a square always is.
        BigInteger shortExponent = BigInteger.Pow(2, 266);
        Assert.True(LoginGroups.Static.IsValidElement(shortExponent));
        byte[] key = Fixed(shortExponent, 384);

        Assert.True(ClientLayout.Poe2_101.Fits(KeysAfter(key, RandomStaticPublic()), 16));
        Assert.False(ClientLayout.Poe2_101.Fits(KeysAfter(key, key), 16));
    }

    [Fact]
    public void Does_not_take_a_full_size_value_for_the_short_client_static_private() =>
        Assert.False(ClientLayout.Poe2_101.Fits(KeysAfter(RandomStaticPublic(), RandomStaticPublic()), 16));

    [Fact]
    public void Unknown_layout_names_the_layouts_that_were_tried()
    {
        byte[] spki = SyntheticVerifyKey();
        byte[] image = [.. new byte[0x400], .. spki, .. new byte[0x800]];

        var ex = Assert.Throws<FormatException>(() => ClientImage.Load(image));

        Assert.Contains(ClientLayout.Poe2_101.Name, ex.Message);
    }

    [Fact]
    public void Rejects_obsolete_layout()
    {
        BigInteger clientStaticPriv = LoginGroups.Static.RandomExponent();
        byte[] spki = SyntheticVerifyKey();
        byte[] image = [.. new byte[16], .. spki, .. new byte[0x350 - spki.Length], .. Fixed(clientStaticPriv, 384),
            .. Fixed(LoginGroups.Static.PublicFor(LoginGroups.Static.RandomExponent()), 384), .. new byte[0x100]];

        Assert.Throws<FormatException>(() => ClientImage.Load(image));
    }

    /// <summary>A DER SPKI with the client's exact header and length (p 2048 bits, q 224, g and y 2047); the values
    /// only need the right sizes, since layout detection never uses them as a DSA key.</summary>
    private static byte[] SyntheticVerifyKey()
    {
        BigInteger p = BigInteger.Pow(2, 2047) + 1, q = BigInteger.Pow(2, 223) + 1;
        BigInteger g = BigInteger.Pow(2, 2046) + 1, y = BigInteger.Pow(2, 2046) + 3;
        byte[] der = ClientImage.EncodeVerifyKey(new DsaKey(p, q, g, y));
        Assert.Equal(ClientImage.DefaultVerifyKeyLength, der.Length);
        return der;
    }


    private static byte[] RandomStaticPublic() =>
        Fixed(LoginGroups.Static.PublicFor(LoginGroups.Static.RandomExponent()), 384);

    private static byte[] Fixed(BigInteger v, int length)
    {
        byte[] b = v.ToByteArray(isUnsigned: true, isBigEndian: true);
        return [.. new byte[length - b.Length], .. b];
    }

    private static void AssertSessionWorks(ClientHandshake client, ServerHandshake server)
    {
        byte[] helloBytes = client.Hello();
        Assert.Equal(6 + 128, helloBytes.Length);
        Assert.True(KeyExchange.TryDecode(helloBytes, out var hello, out int used));
        Assert.Equal(helloBytes.Length, used);
        Assert.Empty(hello!.Signature);

        var (replyBytes, serverCiphers) = server.Respond(hello);
        Assert.True(KeyExchange.TryDecode(replyBytes, out var reply, out _));
        var clientCiphers = client.Complete(reply!);

        foreach (string text in new[] { "first client packet", "second" })
        {
            byte[] wire = Encoding.ASCII.GetBytes(text);
            clientCiphers.Send.Process(wire);
            serverCiphers.Receive.Process(wire);
            Assert.Equal(text, Encoding.ASCII.GetString(wire));
        }
        byte[] down = Encoding.ASCII.GetBytes("server to client");
        serverCiphers.Send.Process(down);
        clientCiphers.Receive.Process(down);
        Assert.Equal("server to client", Encoding.ASCII.GetString(down));
    }
}
