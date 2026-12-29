using System.Text;

namespace MusicUnlock.Core;

internal static class AudioSniffer
{
    private static bool Match(byte[] d, int off, ReadOnlySpan<byte> sig)
    {
        if (off < 0 || off + sig.Length > d.Length) return false;
        return d.AsSpan(off, sig.Length).SequenceEqual(sig);
    }

    internal static int SkipTags(byte[] data)
    {
        int off = 0;
        for (int n = 0; n < 5; n++)
        {
            int avail = Math.Min(32, data.Length - off);
            if (avail <= 0) break;
            ReadOnlySpan<byte> b = data.AsSpan(off, avail);
            if (b.Length >= 10 && b[0] == (byte)'I' && b[1] == (byte)'D' && b[2] == (byte)'3'
                && ((b[6] | b[7] | b[8] | b[9]) & 0x80) == 0)
            {
                off += 10 + ((b[6] << 21) | (b[7] << 14) | (b[8] << 7) | b[9]);
            }
            else if (b.Length >= 16 && b[..8].SequenceEqual("APETAGEX"u8))
            {
                off += 32 + BitConverter.ToInt32(data, off + 12);
            }
            else if (b.Length >= 3 && b[..3].SequenceEqual("TAG"u8))
            {
                off += 128;
            }
            else break;
        }
        return Math.Min(off, data.Length);
    }

    private static bool LooksLikeMp3(ReadOnlySpan<byte> b)
    {
        if (b.Length < 4 || b[0] != 0xFF || (b[1] & 0xE0) != 0xE0) return false;
        int version = (b[1] >> 3) & 3, layer = (b[1] >> 1) & 3;
        return version != 1 && layer != 0 && (b[2] >> 4) != 0 && (b[2] >> 4) != 15 && ((b[2] >> 2) & 3) != 3;
    }

    /// <summary>Identify plaintext audio from its header. Null when unrecognised.</summary>
    public static string? Sniff(byte[] data)
    {
        if (data.Length < 4) return null;
        int off = SkipTags(data);
        ReadOnlySpan<byte> buf = data.AsSpan(off);
        if (buf.Length < 4) return null;
        if (buf[..4].SequenceEqual("fLaC"u8)) return "flac";
        if (buf[..4].SequenceEqual("OggS"u8)) return "ogg";
        if (buf[..4].SequenceEqual("FRM8"u8)) return "dff";
        if (buf[0] == 0x30 && buf[1] == 0x26 && buf[2] == 0xB2 && buf[3] == 0x75) return "wma";
        if (buf[..4].SequenceEqual("RIFF"u8)) return "wav";
        if (buf[..4].SequenceEqual("MAC "u8)) return "ape";
        if (buf[0] == 0x1A && buf[1] == 0x45 && buf[2] == 0xDF && buf[3] == 0xA3) return "mka";
        if (buf.Length < 8) return null;
        uint head = ((uint)buf[0] << 24) | ((uint)buf[1] << 16) | ((uint)buf[2] << 8) | buf[3];
        if ((head & 0xFFF60000) == 0xFFF00000) return "aac";
        if (LooksLikeMp3(buf)) return "mp3";
        if (buf[4] == (byte)'f' && buf[5] == (byte)'t' && buf[6] == (byte)'y' && buf[7] == (byte)'p')
        {
            if (buf.Length < 12) return null;
            ReadOnlySpan<byte> major = buf.Slice(8, 4);
            if (major.SequenceEqual("NDAS"u8) || major.SequenceEqual("M4A "u8) || major[..3].SequenceEqual("M4A"u8)) return "m4a";
            if (major[..3].SequenceEqual("M4B"u8)) return "m4b";
            foreach (byte c in major) if (c < 32 || c >= 127) return null;
            return "mp4";
        }
        return null;
    }

    internal static string SniffOrMp3(byte[] data) => Sniff(data) ?? "mp3";
}
