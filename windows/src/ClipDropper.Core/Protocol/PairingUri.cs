namespace ClipDropper.Core.Protocol;

public static class PairingUri
{
    public static string Build(ReadOnlySpan<byte> pcId, string pcName, ReadOnlySpan<byte> pairSecret, ReadOnlySpan<byte> certFingerprint) =>
        $"clipdropper://pair?v={ProtocolIds.Version}&pc={Hex.Encode(pcId)}&n={Uri.EscapeDataString(pcName)}&s={B64Url.Encode(pairSecret)}&fp={B64Url.Encode(certFingerprint)}";
}
