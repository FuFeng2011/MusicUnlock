using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace MusicUnlock.Core;

internal static class Ncm
{
    private static readonly byte[] Magic = "CTENFDAM"u8.ToArray();
    private static readonly byte[] CoreKey = Convert.FromHexString("687A4852416D736F356B496E62617857");
    private static readonly byte[] MetaKey = Convert.FromHexString("2331346C6A6B5F215C5D2630553C2728");

    public static bool HasMagic(byte[] data) => data.Length >= 8 && data.AsSpan(0, 8).SequenceEqual(Magic);

    private static byte[] Unpad(byte[] s)
    {
        if (s.Length == 0) return s;
        int keep = s.Length - s[^1];
        if (keep <= 0) return Array.Empty<byte>();
        return s[..keep];
    }

    private static byte[] AesEcbDecrypt(byte[] key, byte[] cipher)
    {
        using var aes = Aes.Create();
        aes.Key = key;
        return aes.DecryptEcb(cipher, PaddingMode.None);
    }

    private static byte[] BuildKeyBox(byte[] key)
    {
        int kl = key.Length;
        if (kl == 0) throw new MusicUnlockException("NCM 密钥损坏，请重新下载后再试。");
        byte[] box = new byte[256];
        for (int i = 0; i < 256; i++) box[i] = (byte)i;
        int c = 0, last = 0, ki = 0;
        for (int i = 0; i < 256; i++)
        {
            byte swap = box[i];
            c = (swap + last + key[ki]) & 0xFF;
            ki++; if (ki >= kl) ki = 0;
            box[i] = box[c];
            box[c] = swap;
            last = c;
        }
        byte[] mask = new byte[256];
        for (int i = 0; i < 256; i++)
        {
            int j = (i + 1) & 0xFF;
            mask[i] = box[(box[j] + box[(box[j] + j) & 0xFF]) & 0xFF];
        }
        return mask;
    }

    private static string? JsonString(JsonElement obj, string name)
    {
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(name, out var v)) return null;
        return v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    }

    private static string ElementText(JsonElement a) => a.ValueKind switch
    {
        JsonValueKind.String => a.GetString() ?? "",
        JsonValueKind.Number => a.GetRawText(),
        JsonValueKind.True => "True",
        _ => "",
    };

    private static NcmMeta ParseMeta(byte[] raw)
    {
        string text = Encoding.UTF8.GetString(raw);
        if (text.StartsWith("music:", StringComparison.Ordinal)) text = text[6..];
        try
        {
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return new NcmMeta("", "");
            string title = (JsonString(root, "musicName") ?? JsonString(root, "MusicName") ?? "").Trim();
            JsonElement artists = default;
            bool has = false;
            foreach (string key in new[] { "artist", "artists" })
            {
                if (root.TryGetProperty(key, out var a) && a.ValueKind == JsonValueKind.Array && a.GetArrayLength() > 0)
                {
                    artists = a; has = true; break;
                }
            }
            var parts = new List<string>();
            if (has)
            {
                foreach (var a in artists.EnumerateArray())
                {
                    if (a.ValueKind == JsonValueKind.Array)
                    {
                        if (a.GetArrayLength() > 0) { string t = ElementText(a[0]); if (t.Length > 0) parts.Add(t); }
                    }
                    else
                    {
                        string t = ElementText(a); if (t.Length > 0) parts.Add(t);
                    }
                }
            }
            return new NcmMeta(title, string.Join("、", parts));
        }
        catch (JsonException)
        {
            return new NcmMeta("", "");
        }
    }

    public static DecryptResult Decrypt(byte[] data)
    {
        if (!HasMagic(data)) throw new MusicUnlockException("不是有效的 NCM 文件（头部魔数不符）");
        if (data.Length < 14) throw new MusicUnlockException("NCM 文件不完整，请重新下载后再试。");
        int pos = 10;
        uint keyLen = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(pos));
        pos += 4;
        if (keyLen > (uint)(data.Length - pos)) throw new MusicUnlockException("NCM 文件不完整，请重新下载后再试。");
        byte[] keyChunk = data.AsSpan(pos, (int)keyLen).ToArray();
        pos += (int)keyLen;
        for (int i = 0; i < keyChunk.Length; i++) keyChunk[i] ^= 0x64;
        byte[] keyPlain = Unpad(AesEcbDecrypt(CoreKey, keyChunk));
        byte[] keyData = keyPlain.Length > 17 ? keyPlain[17..] : Array.Empty<byte>();
        byte[] mask = BuildKeyBox(keyData);

        NcmMeta? meta = null;
        byte[]? cover = null;
        try
        {
            if (pos + 4 > data.Length) throw new MusicUnlockException("NCM 文件不完整");
            uint metaLen = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(pos));
            pos += 4;
            if (metaLen > (uint)(data.Length - pos)) throw new MusicUnlockException("NCM 文件不完整");
            byte[] metaChunk = data.AsSpan(pos, (int)metaLen).ToArray();
            pos += (int)metaLen;
            for (int i = 0; i < metaChunk.Length; i++) metaChunk[i] ^= 0x63;
            int colon = Array.IndexOf(metaChunk, (byte)':');
            if (colon >= 0 && colon + 1 <= metaChunk.Length)
            {
                byte[] b64 = metaChunk[(colon + 1)..];
                // Tolerate whitespace/newlines the same way Python's lenient b64decode does.
                byte[] decrypted = Unpad(AesEcbDecrypt(MetaKey, RejectedOrDecoded(b64)));
                meta = ParseMeta(decrypted);
            }
        }
        catch (Exception ex) when (ex is MusicUnlockException or CryptographicException or FormatException)
        {
            meta = new NcmMeta("", "");
        }

        if (pos + 13 <= data.Length)
        {
            try
            {
                pos += 4;
                pos += 5;
                uint coverLen = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(pos));
                pos += 4;
                if (coverLen > 0 && coverLen <= (uint)(data.Length - pos))
                {
                    cover = data.AsSpan(pos, (int)coverLen).ToArray();
                    pos += (int)coverLen;
                }
            }
            catch (Exception)
            {
                cover = null;
            }
        }

        int audioLen = data.Length - pos;
        byte[] outBuf = new byte[audioLen];
        for (int i = 0; i < audioLen; i++) outBuf[i] = (byte)(data[pos + i] ^ mask[(i + 1) & 0xFF]);
        // Newer NetEase NCM files omit the +1 keybox offset. Verify by audio header, not by extension.
        if (AudioSniffer.Sniff(outBuf) is null)
        {
            byte[] shifted = new byte[audioLen];
            for (int i = 0; i < audioLen; i++) shifted[i] = (byte)(data[pos + i] ^ mask[i & 0xFF]);
            if (AudioSniffer.Sniff(shifted) is not null) outBuf = shifted;
        }
        return new DecryptResult(outBuf, AudioSniffer.SniffOrMp3(outBuf), meta, cover);
    }

    private static byte[] RejectedOrDecoded(byte[] b64)
    {
        // .NET's decoder rejects embedded newlines that PyCryptodome tolerated.
        string s = Encoding.ASCII.GetString(b64).Replace("\r", "").Replace("\n", "");
        return Convert.FromBase64String(s);
    }
}
