using System.Buffers.Binary;
using System.Text;

namespace AirPodsBuddy.Transport;

// Stream AAC-ELD access units through a Matroska audio-only segment so a
// normal AAC decoder receives the exact AudioSpecificConfig in CodecPrivate.
public sealed class AacEldMatroska
{
    readonly byte[] config;
    readonly int channels;
    readonly int samplesPerFrame;
    long frames;

    public AacEldMatroska(ReadOnlySpan<byte> audioSpecificConfig)
    {
        if (audioSpecificConfig.Length is < 3 or > 31 ||
            (audioSpecificConfig[0] >> 3) != 31 ||
            ((audioSpecificConfig[0] & 7) << 3 | audioSpecificConfig[1] >> 5) != 7)
            throw new ArgumentException("A bounded AAC-ELD AudioSpecificConfig is required", nameof(audioSpecificConfig));
        int frequencyIndex = (audioSpecificConfig[1] >> 1) & 15;
        channels = (audioSpecificConfig[1] & 1) << 3 | audioSpecificConfig[2] >> 5;
        if (frequencyIndex != 3 || channels is not (1 or 2))
            throw new ArgumentException("Expected mono or stereo AAC-ELD at 48 kHz", nameof(audioSpecificConfig));
        samplesPerFrame = (audioSpecificConfig[2] & 0x10) != 0 ? 480 : 512;
        config = audioSpecificConfig.ToArray();
    }

    public byte[] Header()
    {
        byte[] ebml = Group(0x1a45dfa3, Number(0x4286, 1), Number(0x42f7, 1),
            Number(0x42f2, 4), Number(0x42f3, 8), Text(0x4282, "matroska"), Number(0x4287, 4), Number(0x4285, 2));
        byte[] segment = [0x18, 0x53, 0x80, 0x67, 0x01, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff];
        byte[] info = Group(0x1549a966, Number(0x2ad7b1, 1_000_000),
            Text(0x4d80, "AirPods Buddy"), Text(0x5741, "AirPods Buddy"));
        byte[] frequency = new byte[8];
        BinaryPrimitives.WriteDoubleBigEndian(frequency, UsbAudioMicrophone.SampleRate);
        byte[] audio = Group(0xe1, Element(0xb5, frequency), Number(0x9f, (ulong)channels));
        byte[] track = Group(0xae, Number(0xd7, 1), Number(0x73c5, 1), Number(0x83, 2),
            Text(0x86, "A_AAC"), Element(0x63a2, config), audio);
        return [.. ebml, .. segment, .. info, .. Group(0x1654ae6b, track)];
    }

    public byte[] Wrap(ReadOnlySpan<byte> accessUnit)
    {
        if (accessUnit.Length is < 1 or > 4096) throw new ArgumentOutOfRangeException(nameof(accessUnit));
        long timestamp = frames++ * samplesPerFrame * 1000 / UsbAudioMicrophone.SampleRate;
        var block = new byte[4 + accessUnit.Length];
        block[0] = 0x81; // Track 1, relative timestamp zero.
        block[3] = 0x80; // SimpleBlock keyframe flag for the audio track.
        accessUnit.CopyTo(block.AsSpan(4));
        return Group(0x1f43b675, Number(0xe7, (ulong)timestamp), Element(0xa3, block));
    }

    static byte[] Group(uint id, params byte[][] children) =>
        Element(id, children.SelectMany(child => child).ToArray());

    static byte[] Number(uint id, ulong value) => Element(id, Unsigned(value));

    static byte[] Text(uint id, string value) => Element(id, Encoding.ASCII.GetBytes(value));

    static byte[] Element(uint id, ReadOnlySpan<byte> payload)
    {
        ulong marker = 0x80;
        uint length = (uint)payload.Length;
        while (length >= marker - 1) marker <<= 7;
        return [.. Unsigned(id), .. Unsigned(marker | length), .. payload];
    }

    static byte[] Unsigned(ulong value)
    {
        Span<byte> bytes = stackalloc byte[8];
        BinaryPrimitives.WriteUInt64BigEndian(bytes, value);
        int start = 0;
        while (start < 7 && bytes[start] == 0) start++;
        return bytes[start..].ToArray();
    }
}
