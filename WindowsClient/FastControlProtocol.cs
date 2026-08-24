using System.Buffers.Binary;

namespace WdaProductionClient;

[Flags]
public enum FastControlFlags : ushort
{
    None = 0,
    NeedsAck = 1,
    HighPriority = 2,
}

public enum FastControlCommand : byte
{
    Hello = 0x01,
    Ping = 0x02,
    Capabilities = 0x03,
    Tap = 0x10,
    DoubleTap = 0x11,
    LongPress = 0x12,
    Swipe = 0x13,
    Drag = 0x14,
    TypeText = 0x20,
    Home = 0x21,
    ActivateApp = 0x22,
    TerminateApp = 0x23,
}

public enum FastControlStatus : ushort
{
    Ok = 0,
    BadMagic = 1,
    BadVersion = 2,
    BadPayload = 3,
    Unsupported = 4,
    ExecutionFailed = 5,
    TooLarge = 6,
    NotReady = 7,
    Unauthorized = 8,
    HandshakeRequired = 9,
    Busy = 10,
}

internal static class FastControlProtocol
{
    public const uint Magic = 0x57444136; // WDA6
    public const byte Version = 1;
    public const int HeaderSize = 24;
    public const int MaxPayloadBytes = 1024 * 1024;

    public static void WriteRequestHeader(Span<byte> destination, FastControlCommand command, FastControlFlags flags, uint requestId, int payloadLength, ulong monotonicNanos)
    {
        if (destination.Length < HeaderSize) throw new ArgumentException("Header buffer too small", nameof(destination));
        BinaryPrimitives.WriteUInt32BigEndian(destination[0..4], Magic);
        destination[4] = Version;
        destination[5] = (byte)command;
        BinaryPrimitives.WriteUInt16BigEndian(destination[6..8], (ushort)flags);
        BinaryPrimitives.WriteUInt32BigEndian(destination[8..12], requestId);
        BinaryPrimitives.WriteUInt32BigEndian(destination[12..16], checked((uint)payloadLength));
        BinaryPrimitives.WriteUInt64BigEndian(destination[16..24], monotonicNanos);
    }

    public static FastControlResponseHeader ParseResponseHeader(ReadOnlySpan<byte> source)
    {
        if (source.Length < HeaderSize) throw new InvalidDataException("Incomplete FastControl response header");
        var magic = BinaryPrimitives.ReadUInt32BigEndian(source[0..4]);
        if (magic != Magic) throw new InvalidDataException($"FastControl magic mismatch: 0x{magic:X8}");
        if (source[4] != Version) throw new InvalidDataException($"Unsupported FastControl version: {source[4]}");
        var payloadLength = BinaryPrimitives.ReadUInt32BigEndian(source[12..16]);
        if (payloadLength > MaxPayloadBytes) throw new InvalidDataException($"FastControl payload too large: {payloadLength}");
        return new FastControlResponseHeader(
            (FastControlCommand)source[5],
            (FastControlStatus)BinaryPrimitives.ReadUInt16BigEndian(source[6..8]),
            BinaryPrimitives.ReadUInt32BigEndian(source[8..12]),
            payloadLength,
            BinaryPrimitives.ReadUInt64BigEndian(source[16..24]));
    }
}

internal readonly record struct FastControlResponseHeader(
    FastControlCommand Command,
    FastControlStatus Status,
    uint RequestId,
    uint PayloadLength,
    ulong ServerExecutionNanos);

public sealed record FastControlResponse(
    FastControlCommand Command,
    FastControlStatus Status,
    uint RequestId,
    TimeSpan ServerExecutionTime,
    ReadOnlyMemory<byte> Payload,
    TimeSpan RoundTripTime)
{
    public bool IsSuccess => Status == FastControlStatus.Ok;
}
