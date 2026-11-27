namespace AirPodsBuddy.Beta;

// Wire facts from the public AirPods microphone captures documented in
// LibrePods PR 655. This parser is independent of its implementation.
public static class AapMicrophoneProtocol
{
    static ReadOnlySpan<byte> AudioPrefix => [4, 0, 4, 0, 0x58, 0, 1, 0];

    public static byte[] Start => Convert.FromHexString("04000400580000000900000182000000049600");
    public static byte[] Stop => Convert.FromHexString("040004005800000002000301");
    public static byte[] AudioSpecificConfig => Convert.FromHexString("F8E63000");

    public static bool IsAudio(ReadOnlySpan<byte> packet) => packet.StartsWith(AudioPrefix);

    public static IReadOnlyList<ReadOnlyMemory<byte>> DecodeAccessUnits(ReadOnlyMemory<byte> packet)
    {
        if (packet.Length is <= 22 or > 4096 || !IsAudio(packet.Span)) return [];
        var frames = new List<ReadOnlyMemory<byte>>();
        var remaining = packet[22..];
        while (!remaining.IsEmpty)
        {
            // The per-frame header holds a timestamp and one byte of payload length.
            if (remaining.Length < 5) return [];
            int length = remaining.Span[4];
            if (length == 0 || length > remaining.Length - 5) return [];
            frames.Add(remaining.Slice(5, length));
            remaining = remaining[(5 + length)..];
        }
        return frames;
    }
}
