using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace SnapKit;

/// <summary>
/// Pure-C# 16-bit stereo PCM mixer for combining optional system loopback + microphone streams
/// cleanly into a single synchronized AAC-ready PCM buffer.
/// </summary>
public static class AudioMixer
{
    public const int SampleRate = 48000;
    public const int Channels = 2;
    public const int BitsPerSample = 16;
    public const int BlockAlign = Channels * (BitsPerSample / 8); // 4 bytes per stereo frame
    public const int BytesPerSecond = SampleRate * BlockAlign;

    public static byte[] MixPcm16(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b, int targetBytes)
    {
        int aligned = (Math.Max(0, targetBytes) / BlockAlign) * BlockAlign;
        var output = new byte[aligned];
        int sampleCount = aligned / 2;

        if (BitConverter.IsLittleEndian)
        {
            var sa = MemoryMarshal.Cast<byte, short>(a.Slice(0, a.Length & ~1));
            var sb = MemoryMarshal.Cast<byte, short>(b.Slice(0, b.Length & ~1));
            var dst = MemoryMarshal.Cast<byte, short>(output.AsSpan());
            int minLen = Math.Min(sampleCount, Math.Min(sa.Length, sb.Length));
            int s = 0;
            for (; s < minLen; s++)
                dst[s] = (short)Math.Clamp(sa[s] + sb[s], short.MinValue, short.MaxValue);
            for (; s < sampleCount; s++)
            {
                int va = s < sa.Length ? sa[s] : 0;
                int vb = s < sb.Length ? sb[s] : 0;
                dst[s] = (short)Math.Clamp(va + vb, short.MinValue, short.MaxValue);
            }
            return output;
        }

        for (int s = 0; s < sampleCount; s++)
        {
            int byteOffset = s * 2;
            int va = byteOffset + 1 < a.Length ? BinaryPrimitives.ReadInt16LittleEndian(a.Slice(byteOffset, 2)) : 0;
            int vb = byteOffset + 1 < b.Length ? BinaryPrimitives.ReadInt16LittleEndian(b.Slice(byteOffset, 2)) : 0;
            int sum = Math.Clamp(va + vb, short.MinValue, short.MaxValue);
            BinaryPrimitives.WriteInt16LittleEndian(output.AsSpan(byteOffset, 2), (short)sum);
        }

        return output;
    }

    public static int BytesForMilliseconds(int milliseconds)
    {
        long frames = (long)Math.Round(SampleRate * (Math.Max(1, milliseconds) / 1000.0));
        return checked((int)Math.Max(BlockAlign, frames * BlockAlign));
    }
}
