using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace MusicUnlock.Core;

internal static class Kuwo
{
    private static readonly byte[] Key = "MoOtOiTvINGwd2E6n0E1i7L5t2IoOoNk"u8.ToArray();
    private static readonly byte[] TumMagic = "yeelion-kuwo-tme"u8.ToArray();
    private static readonly byte[] OlderMagic = "yeelion-kuwo\0\0\0\0"u8.ToArray();

    public static bool HasMagic(byte[] data)
    {
        if (data.Length < 16) return false;
        var head = data.AsSpan(0, 16);
        return head.SequenceEqual(TumMagic) || head.SequenceEqual(OlderMagic);
    }

    public static (byte[] Audio, string Extension) Decrypt(byte[] data)
    {
        if (data.Length < 0x400 || !HasMagic(data)) throw new MusicUnlockException("不是有效的酷我 KWM 文件");
        ulong id = BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(0x18));
        byte[] digits = Encoding.ASCII.GetBytes(id.ToString(CultureInfo.InvariantCulture));
        byte[] mask = new byte[32];
        for (int i = 0; i < 32; i++) mask[i] = (byte)(Key[i] ^ digits[i % digits.Length]);
        byte[] audio = new byte[data.Length - 0x400];
        for (int i = 0; i < audio.Length; i++) audio[i] = (byte)(data[0x400 + i] ^ mask[i & 31]);
        string? ext = AudioSniffer.Sniff(audio);
        if (ext is null) throw new MusicUnlockException("酷我 KWM 解密结果不是可识别的音频");
        return (audio, ext);
    }
}
