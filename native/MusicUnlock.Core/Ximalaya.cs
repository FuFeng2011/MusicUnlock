using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace MusicUnlock.Core;

internal static class Ximalaya
{
    private static int UnsyncSafe(byte[] b, int start)
    {
        if (start < 0 || start + 4 > b.Length) return 0;
        if (((b[start] | b[start + 1] | b[start + 2] | b[start + 3]) & 0x80) != 0) return 0;
        return (b[start] << 21) | (b[start + 1] << 14) | (b[start + 2] << 7) | b[start + 3];
    }

    private static string Id3Text(byte[] span)
    {
        if (span.Length == 0) return "";
        byte enc = span[0];
        ReadOnlySpan<byte> body = span.AsSpan(1);
        string s;
        switch (enc)
        {
            case 0: s = Encoding.Latin1.GetString(body); break;
            case 1:
                if (body.Length >= 2 && body[0] == 0xFF && body[1] == 0xFE) s = new UnicodeEncoding(false, false, true).GetString(body[2..]);
                else if (body.Length >= 2 && body[0] == 0xFE && body[1] == 0xFF) s = new UnicodeEncoding(true, false, true).GetString(body[2..]);
                else throw new MusicUnlockException("XM ID3 文本编码不受支持");
                break;
            case 2: s = new UnicodeEncoding(true, false, true).GetString(body); break;
            case 3: s = new UTF8Encoding(false, true).GetString(body); break;
            default: throw new MusicUnlockException("XM ID3 文本编码不受支持");
        }
        return s.TrimEnd('\0');
    }

    private static Dictionary<string, byte[]> ParseFrames(byte[] data, int tagSize, int extended, bool synch)
    {
        int start = 10 + (extended != 0 ? 4 + extended : 0);
        int end = 10 + tagSize;
        if (end > data.Length || start > end) throw new MusicUnlockException("XM ID3 帧长度异常");
        int pos = start;
        var frames = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        while (pos + 10 <= end)
        {
            if (data[pos] == 0 && data[pos + 1] == 0 && data[pos + 2] == 0 && data[pos + 3] == 0) break;
            int size;
            if (synch) size = UnsyncSafe(data, pos + 4);
            else size = (data[pos + 4] << 24) | (data[pos + 5] << 16) | (data[pos + 6] << 8) | data[pos + 7];
            if (size <= 0 || pos + 10 + size > end) throw new MusicUnlockException("XM ID3 帧长度异常");
            string id = Encoding.Latin1.GetString(data, pos, 4);
            frames[id] = data.AsSpan(pos + 10, size).ToArray();
            pos += 10 + size;
        }
        return frames;
    }

    private static Dictionary<string, byte[]>? FindFrames(byte[] data, int tagSize, byte major, int extended, bool strict)
    {
        foreach (bool synch in (major == 3 ? new[] { true, false } : new[] { true }))
        {
            try
            {
                var cand = ParseFrames(data, tagSize, extended, synch);
                if (cand.ContainsKey("TSIZ") && cand.ContainsKey("TSSE") && cand.ContainsKey("TRCK") && (cand.ContainsKey("TSRC") || cand.ContainsKey("TENC"))) return cand;
            }
            catch (MusicUnlockException) { }
        }
        return null;
    }

    public static bool LooksLikeXm(byte[] data)
    {
        if (data.Length < 20 || data[0] != (byte)'I' || data[1] != (byte)'D' || data[2] != (byte)'3') return false;
        byte major = data[3];
        if (major != 3 && major != 4) return false;
        int tagSize = UnsyncSafe(data, 6);
        if (tagSize == 0 || 10 + (long)tagSize > (long)data.Length + 65536) return false;
        if (10 + tagSize > data.Length) return false;
        return FindFrames(data, tagSize, major, 0, false) is not null;
    }

    private static byte[] Unpad(byte[] raw)
    {
        if (raw.Length == 0) throw new MusicUnlockException("喜马拉雅 XM 解密：PKCS7 填充无效");
        int n = raw[^1];
        if (n < 1 || n > 16 || n > raw.Length) throw new MusicUnlockException("喜马拉雅 XM 解密：PKCS7 填充无效");
        for (int i = raw.Length - n; i < raw.Length; i++) if (raw[i] != n) throw new MusicUnlockException("喜马拉雅 XM 解密：PKCS7 填充无效");
        return raw[..^n];
    }

    private static byte[] DecryptCbc(byte[] key, byte[] iv, byte[] cipher)
    {
        using var aes = Aes.Create();
        aes.Key = key;
        return aes.DecryptCbc(cipher, iv, PaddingMode.None);
    }

    private static byte[] LenientBase64(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (char c in text) if (!char.IsWhiteSpace(c)) sb.Append(c);
        return Convert.FromBase64String(sb.ToString());
    }

    private static byte[] LenientHex(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (char c in text) if (!char.IsWhiteSpace(c)) sb.Append(c);
        return Convert.FromHexString(sb.ToString());
    }

    public static DecryptResult Decrypt(byte[] data)
    {
        if (data.Length < 10 || data[0] != (byte)'I' || data[1] != (byte)'D' || data[2] != (byte)'3') throw new MusicUnlockException("不是有效的喜马拉雅 XM（缺少 ID3 头）");
        byte major = data[3], flags = data[5];
        if ((major != 3 && major != 4) || (flags & 0x80) != 0) throw new MusicUnlockException("不支持的 XM ID3 版本或标志");
        int tagSize = UnsyncSafe(data, 6);
        long originL = 10L + tagSize + ((flags & 0x10) != 0 ? 10 : 0);
        if (tagSize == 0 || originL > data.Length) throw new MusicUnlockException("XM ID3 头长度异常");
        int origin = (int)originL;
        int extended = 0;
        if ((flags & 0x40) != 0)
        {
            extended = UnsyncSafe(data, 10);
            if (extended < 6 || extended > 10) throw new MusicUnlockException("XM ID3 扩展头异常");
        }
        var frames = FindFrames(data, tagSize, major, extended, true);
        if (frames is null) throw new MusicUnlockException("XM 缺少必要的 ID3 密钥帧，或帧格式不受支持");
        try
        {
            string Text(string id) => Id3Text(frames[id]);
            if (!int.TryParse(Text("TSIZ"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int size) || size < 0) throw new FormatException("TSIZ");
            byte[] header = LenientBase64(Text("TSSE"));
            byte[] iv = LenientHex(Text(frames.ContainsKey("TENC") ? "TENC" : "TSRC"));
            byte[] keyText = Encoding.Latin1.GetBytes(Text("TRCK"));
            if (iv.Length != 16 || (long)origin + size > data.Length) throw new MusicUnlockException("XM IV 或密文长度异常");
            byte[] key2 = Encoding.ASCII.GetBytes("123456781234567812345678");
            int copy = Math.Min(keyText.Length, 24);
            Array.Copy(keyText, 0, key2, key2.Length - copy, copy);
            byte[] key1 = Encoding.ASCII.GetBytes("ximalayaximalayaximalayaximalaya");
            byte[] first = DecryptCbc(key1, iv, data.AsSpan(origin, size).ToArray());
            byte[] pwd = Unpad(first);
            byte[] second = DecryptCbc(key2, key2[..16], LenientBase64(Encoding.Latin1.GetString(pwd)));
            pwd = Unpad(second);
            byte[] payload = LenientBase64(Encoding.Latin1.GetString(pwd));
            byte[] output = new byte[header.Length + payload.Length];
            Buffer.BlockCopy(header, 0, output, 0, header.Length);
            Buffer.BlockCopy(payload, 0, output, header.Length, payload.Length);
            return new DecryptResult(output, AudioSniffer.SniffOrMp3(output), null, null);
        }
        catch (MusicUnlockException) { throw; }
        catch (Exception ex) when (ex is FormatException or CryptographicException or ArgumentException or DecoderFallbackException or OverflowException)
        {
            throw new MusicUnlockException("喜马拉雅 XM 解密失败：" + ex.Message);
        }
    }

    public static (byte[] Audio, string Extension) DecryptMobile(byte[] data, string ext)
    {
        ext = ext.ToLowerInvariant().TrimStart('.');
        if ((ext != "x2m" && ext != "x3m") || data.Length < 1024) throw new MusicUnlockException("不是有效的喜马拉雅 X2M/X3M 文件");
        ushort[] table = ext == "x2m" ? XimalayaMaps.X2M : XimalayaMaps.X3M;
        byte[] key = ext == "x2m" ? Encoding.ASCII.GetBytes("xmly") : Encoding.ASCII.GetBytes("3989d111aad5613940f4fc44b639b292");
        byte[] audio = (byte[])data.Clone();
        for (int i = 0; i < 1024; i++) audio[i] = (byte)(data[table[i]] ^ key[i % key.Length]);
        string? kind = AudioSniffer.Sniff(audio);
        if (kind is null) throw new MusicUnlockException("喜马拉雅 " + ext.ToUpperInvariant() + " 解密结果不是可识别的音频");
        return (audio, kind);
    }
}
