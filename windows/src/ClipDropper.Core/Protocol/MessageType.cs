namespace ClipDropper.Core.Protocol;

public enum MessageType : byte
{
    Hello = 0x01,
    Challenge = 0x02,
    UnknownDevice = 0x03,
    Auth = 0x04,
    Welcome = 0x05,
    Denied = 0x06,
    Pair = 0x10,
    PairOk = 0x11,
    PairFail = 0x12,
    Sealed = 0x20,
}

public enum InnerType : byte
{
    Text = 0x01,
    Offer = 0x02,
    Endpoint = 0x03,
    Ping = 0x04,
    Pong = 0x05,
    Ack = 0x06,
    BlobStart = 0x08,
    BlobData = 0x09,
    BlobEnd = 0x0A,
    Pull = 0x0B,
    Cancel = 0x0C,
}

public enum PairFailReason : byte
{
    NoActivePairing = 1,
    BadProof = 2,
    RateLimited = 3,
}
