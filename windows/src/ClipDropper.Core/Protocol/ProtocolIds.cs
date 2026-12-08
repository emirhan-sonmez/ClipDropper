namespace ClipDropper.Core.Protocol;

public static class ProtocolIds
{
    public const int Version = 2;
    public static readonly Guid Service = Guid.Parse("26b16ef3-bdc2-4e87-a246-b5f711da04a6");
    public static readonly Guid Info = Guid.Parse("89c5b021-399b-4a70-808d-e635661cc200");
    public static readonly Guid Rx = Guid.Parse("9050329b-66fc-4b96-a270-c429cfac879d");
    public static readonly Guid Tx = Guid.Parse("28aa3bac-a91b-4d3c-956c-f723ec43e818");

    public const int IdSize = 16;
    public const int NonceSize = 16;
    public const int KeySize = 32;
    public const int MacSize = 32;
    public const int TagSize = 16;
    public const int CounterSize = 8;
    public const int SealedKeySize = KeySize + TagSize;
    public const int MaxNameBytes = 64;
    public const int MaxBleTextBytes = 4096;
    public const int BlobChunkSize = 8192;
    public const long MaxBleBlobSize = 50L * 1024 * 1024;
    public const long MaxHttpBlobSize = 4L * 1024 * 1024 * 1024;
}
