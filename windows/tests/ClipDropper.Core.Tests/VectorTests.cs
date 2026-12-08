using System.Text.Json;
using ClipDropper.Core.Crypto;
using ClipDropper.Core.Protocol;

namespace ClipDropper.Core.Tests;

public sealed class VectorTests
{
    private static readonly byte[] PcId = Vectors.Input("pcId");
    private static readonly byte[] DeviceId = Vectors.Input("deviceId");
    private static readonly byte[] PairSecret = Vectors.Input("pairSecret");
    private static readonly byte[] DeviceKey = Vectors.Input("deviceKey");
    private static readonly byte[] NonceI = Vectors.Input("nonceI");
    private static readonly byte[] NonceP = Vectors.Input("nonceP");
    private static readonly byte[] CertFp = Vectors.Input("certFp");
    private static readonly string DeviceName = Vectors.Str("inputs", "deviceName");
    private static readonly string PcName = Vectors.Str("inputs", "pcName");

    [Fact]
    public void VectorFileIsFoundInRepository()
    {
        Assert.True(File.Exists(Vectors.FilePath));
        Assert.EndsWith(Path.Combine("protocol", "test-vectors.json"), Vectors.FilePath);
    }

    [Fact]
    public void QrUriMatches() =>
        Assert.Equal(Vectors.Str("qr"), PairingUri.Build(PcId, PcName, PairSecret, CertFp));

    [Fact]
    public void ProofMatches() =>
        Assert.Equal(Vectors.Bytes("pair", "proof"), ProtocolCrypto.PairProof(PairSecret, PcId, DeviceId, NonceI));

    [Fact]
    public void PairKeyMatches() =>
        Assert.Equal(Vectors.Bytes("pair", "pairKey"), ProtocolCrypto.PairKey(PairSecret, NonceI, NonceP));

    [Fact]
    public void SealedKeyMatches()
    {
        var pairKey = ProtocolCrypto.PairKey(PairSecret, NonceI, NonceP);
        Assert.Equal(Vectors.Bytes("pair", "sealedKey"), ProtocolCrypto.SealDeviceKey(pairKey, PcId, DeviceId, DeviceKey));
    }

    [Fact]
    public void SealedKeyOpensToDeviceKey()
    {
        var pairKey = ProtocolCrypto.PairKey(PairSecret, NonceI, NonceP);
        Assert.Equal(DeviceKey, ProtocolCrypto.OpenDeviceKey(pairKey, PcId, DeviceId, Vectors.Bytes("pair", "sealedKey")));
    }

    [Fact]
    public void PairMessageMatches()
    {
        var proof = ProtocolCrypto.PairProof(PairSecret, PcId, DeviceId, NonceI);
        var message = PlainMessages.Pair(DeviceId, NonceI, proof, DeviceName);
        Assert.Equal(Vectors.Bytes("pair", "pairMessage"), message);
        Assert.True(PlainMessages.TryParsePair(message, out var parsed));
        Assert.Equal(DeviceId, parsed.DeviceId);
        Assert.Equal(NonceI, parsed.NonceI);
        Assert.Equal(proof, parsed.Proof);
        Assert.Equal(DeviceName, parsed.DeviceName);
    }

    [Fact]
    public void PairOkMessageMatches() =>
        Assert.Equal(Vectors.Bytes("pair", "pairOkMessage"), PlainMessages.PairOk(NonceP, Vectors.Bytes("pair", "sealedKey")));

    [Fact]
    public void HelloMessageMatches()
    {
        var hello = PlainMessages.Hello(DeviceId, NonceI);
        Assert.Equal(Vectors.Bytes("auth", "helloMessage"), hello);
        Assert.True(PlainMessages.TryParseHello(hello, out var parsed));
        Assert.Equal(DeviceId, parsed.DeviceId);
        Assert.Equal(NonceI, parsed.NonceI);
    }

    [Fact]
    public void ChallengeMessageMatches() =>
        Assert.Equal(Vectors.Bytes("auth", "challengeMessage"), PlainMessages.Challenge(NonceP));

    [Fact]
    public void AuthMacMatches() =>
        Assert.Equal(Vectors.Bytes("auth", "auth"), ProtocolCrypto.AuthMac(DeviceKey, DeviceId, NonceI, NonceP));

    [Fact]
    public void WelcomeMacMatches() =>
        Assert.Equal(Vectors.Bytes("auth", "welcome"), ProtocolCrypto.WelcomeMac(DeviceKey, DeviceId, NonceI, NonceP));

    [Fact]
    public void SessionKeysMatch()
    {
        var keys = ProtocolCrypto.DeriveSessionKeys(DeviceKey, NonceI, NonceP);
        Assert.Equal(Vectors.Bytes("session", "kI2P"), keys.IphoneToPc);
        Assert.Equal(Vectors.Bytes("session", "kP2I"), keys.PcToIphone);
    }

    [Fact]
    public void HttpAuthorizationMatches() =>
        Assert.Equal(Vectors.Str("http", "authorization"), ProtocolCrypto.AuthorizationHeader(DeviceKey, DeviceId));

    public static TheoryData<int> SealedIndexes()
    {
        var data = new TheoryData<int>();
        for (var i = 0; i < Vectors.Json.GetProperty("sealed").GetArrayLength(); i++)
        {
            data.Add(i);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(SealedIndexes))]
    public void SealedMessageEncrypts(int index)
    {
        var (key, counter, inner, expected) = SealedVector(index);
        var keys = ProtocolCrypto.DeriveSessionKeys(DeviceKey, NonceI, NonceP);
        using var channel = key == "kI2P" ? SealedChannel.ForIphone(keys) : SealedChannel.ForPc(keys);
        byte[] message = [];
        for (ulong i = 1; i <= counter; i++)
        {
            message = channel.Seal(inner);
        }
        Assert.Equal(expected, message);
    }

    [Theory]
    [MemberData(nameof(SealedIndexes))]
    public void SealedMessageDecrypts(int index)
    {
        var (key, counter, inner, message) = SealedVector(index);
        var keys = ProtocolCrypto.DeriveSessionKeys(DeviceKey, NonceI, NonceP);
        using var receiver = key == "kI2P" ? SealedChannel.ForPc(keys) : SealedChannel.ForIphone(keys);
        Assert.Equal(OpenStatus.Ok, receiver.TryOpen(message, out var opened));
        Assert.Equal(inner, opened);
        Assert.Equal(counter, receiver.LastReceivedCounter);
    }

    [Fact]
    public void SealedSequenceUsesConsecutiveCounters()
    {
        var keys = ProtocolCrypto.DeriveSessionKeys(DeviceKey, NonceI, NonceP);
        using var pc = SealedChannel.ForPc(keys);
        Assert.Equal(Convert.FromHexString(SealedHex(1, "message")), pc.Seal(Convert.FromHexString(SealedHex(1, "inner"))));
        Assert.Equal(Convert.FromHexString(SealedHex(2, "message")), pc.Seal(Convert.FromHexString(SealedHex(2, "inner"))));
    }

    [Fact]
    public void OfferJsonMatchesVectorInner()
    {
        var inner = Convert.FromHexString(SealedHex(1, "inner"));
        Assert.Equal((byte)InnerType.Offer, inner[0]);
        var offer = InnerCodec.DecodeOffer(inner.AsSpan(1));
        Assert.NotNull(offer);
        Assert.Equal("image", offer.Kind);
        Assert.Equal("Screenshot 2026-12-08.png", offer.Name);
        Assert.Equal(123456, offer.Size);
        Assert.Equal(inner, InnerCodec.Offer(InnerType.Offer, offer));
    }

    [Fact]
    public void TextVectorDecodes()
    {
        var inner = Convert.FromHexString(SealedHex(0, "inner"));
        Assert.Equal((byte)InnerType.Text, inner[0]);
        Assert.Equal(inner, InnerCodec.Text(InnerCodec.DecodeText(inner.AsSpan(1))));
    }

    [Fact]
    public void FragmentationMatches()
    {
        var fragmentation = Vectors.Json.GetProperty("fragmentation");
        var mtu = fragmentation.GetProperty("mtu").GetInt32();
        var chunk = fragmentation.GetProperty("chunk").GetInt32();
        Assert.Equal(chunk, Fragmenter.ChunkSizeForMtu(mtu));
        var message = Convert.FromHexString(fragmentation.GetProperty("message").GetString()!);
        var expected = fragmentation.GetProperty("fragments").EnumerateArray().Select(e => Convert.FromHexString(e.GetString()!)).ToList();
        var actual = Fragmenter.Split(message, chunk);
        Assert.Equal(expected.Count, actual.Count);
        for (var i = 0; i < expected.Count; i++)
        {
            Assert.Equal(expected[i], actual[i]);
        }
    }

    [Fact]
    public void FragmentsReassembleToMessage()
    {
        var fragmentation = Vectors.Json.GetProperty("fragmentation");
        var message = Convert.FromHexString(fragmentation.GetProperty("message").GetString()!);
        using var reassembler = new Reassembler();
        byte[] assembled = [];
        var statuses = new List<ReassemblyStatus>();
        foreach (var fragment in fragmentation.GetProperty("fragments").EnumerateArray())
        {
            statuses.Add(reassembler.Push(Convert.FromHexString(fragment.GetString()!), out assembled));
        }
        Assert.Equal([ReassemblyStatus.Incomplete, ReassemblyStatus.Incomplete, ReassemblyStatus.Incomplete, ReassemblyStatus.Complete], statuses);
        Assert.Equal(message, assembled);
    }

    [Fact]
    public void FragmentationMessageOpensWithCounterThree()
    {
        var message = Convert.FromHexString(Vectors.Str("fragmentation", "message"));
        var keys = ProtocolCrypto.DeriveSessionKeys(DeviceKey, NonceI, NonceP);
        using var iphone = SealedChannel.ForIphone(keys);
        Assert.Equal(OpenStatus.Ok, iphone.TryOpen(message, out var inner));
        Assert.Equal(3UL, iphone.LastReceivedCounter);
        Assert.Equal(new string('x', 600), InnerCodec.DecodeText(inner.AsSpan(1)));
    }

    private static string SealedHex(int index, string field) =>
        Vectors.Json.GetProperty("sealed")[index].GetProperty(field).GetString()!;

    private static (string Key, ulong Counter, byte[] Inner, byte[] Message) SealedVector(int index)
    {
        var element = Vectors.Json.GetProperty("sealed")[index];
        return (
            element.GetProperty("key").GetString()!,
            element.GetProperty("counter").GetUInt64(),
            Convert.FromHexString(element.GetProperty("inner").GetString()!),
            Convert.FromHexString(element.GetProperty("message").GetString()!));
    }
}
