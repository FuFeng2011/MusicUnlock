using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;

namespace MusicUnlock.Core;

internal interface IQmc2Cipher { byte[] Decrypt(byte[] data, int offset = 0); }

internal sealed class QmcFooter
{
    public long Size { get; init; }
    public string? Ekey { get; init; }
    public string Ftype { get; init; } = "";
    public Dictionary<string, string> Extra { get; init; } = new();
}

internal static class Qmc
{
    private static readonly byte[] V1StaticKey = Convert.FromHexString(
        "C34AD6CA9067F752D8A166629F5B0900C35E95239F13117ED8923FBC90BB740E" +
        "C347743D90AA3F51D8F411849FDE951DC3C609D59FFA66F9D8F0F7A090A1D6F3" +
        "C3F3D6A190A0F7F0D8F966FA9FD509C6C31D95DE9F8411F4D8513FAA903D7447" +
        "C30E74BB90BC3F92D87E11139F23955EC300095B9F6266A1D852F76790CAD64A");

    public static readonly HashSet<string> QqExts = new(StringComparer.Ordinal)
    {
        "mgg", "mgg0", "mggl", "mgg1", "mflac", "mflac0", "mflac1", "mmp4", "qmcflac", "qmcogg",
        "qmc0", "qmc2", "qmc3", "qmc4", "qmc6", "qmc8", "bkcmp3", "bkcm4a", "bkcflac", "bkcwav",
        "bkcape", "bkcogg", "bkcwma", "tkm", "666c6163", "6d7033", "6f6767", "6d3461", "776176"
    };

    private const int TeaDelta = unchecked((int)0x9E3779B9);
    private static readonly byte[] EkeyV2Prefix = "UVFNdXNpYyBFbmNWMixLZXk6"u8.ToArray();
    private static readonly byte[] EkeyV2Key1 = Convert.FromHexString("3338365A4A592140232A24255E262928");
    private static readonly byte[] EkeyV2Key2 = Convert.FromHexString("2A2A232128232425265E6131635A2C54");
    internal static readonly byte[] EkeySimpleKey = BuildSimpleKey();

    internal static byte[] Transform(byte[] data, int offset, byte[] key)
    {
        byte[] output = (byte[])data.Clone();
        int pos = offset, i = 0, total = data.Length, kl = key.Length;
        while (i < total)
        {
            int take, phase;
            if (pos <= 0x7FFF)
            {
                take = Math.Min(0x8000 - pos, total - i);
                phase = pos % 128;
            }
            else
            {
                int r = pos % 0x7FFF;
                take = Math.Min(0x7FFF - r, total - i);
                phase = r % 128;
            }
            if (take <= 0) break;
            for (int j = 0; j < take; j++) output[i + j] ^= key[(phase + j) % kl];
            i += take;
            pos += take;
        }
        return output;
    }

    public static byte[] V1Decrypt(byte[] data) => Transform(data, 0, V1StaticKey);

    private static ulong TeaEcbDecrypt(ulong block, uint[] k)
    {
        uint y = (uint)(block >> 32), z = (uint)block;
        uint s = unchecked((uint)(TeaDelta * 16));
        for (int round = 0; round < 16; round++)
        {
            uint m1 = unchecked((y << 4) + k[2]) ^ unchecked(s + y) ^ unchecked((y >> 5) + k[3]);
            z = unchecked(z - m1);
            uint m2 = unchecked((z << 4) + k[0]) ^ unchecked(s + z) ^ unchecked((z >> 5) + k[1]);
            y = unchecked(y - m2);
            s = unchecked(s - (uint)TeaDelta);
        }
        return ((ulong)y << 32) | z;
    }

    public static byte[] TeaCbcDecrypt(byte[] ciphertext, byte[] key16)
    {
        uint[] k = new uint[4];
        for (int i = 0; i < 4; i++) k[i] = BinaryPrimitives.ReadUInt32BigEndian(key16.AsSpan(i * 4, 4));
        if (key16.Length != 16) throw new MusicUnlockException("TEA: invalid key length " + key16.Length);
        if (ciphertext.Length % 8 != 0 || ciphertext.Length < 10)
            throw new MusicUnlockException("TEA: invalid cipher length " + ciphertext.Length);
        ulong iv1 = 0, iv2 = 0;
        byte[] output = new byte[ciphertext.Length];
        for (int i = 0; i < ciphertext.Length; i += 8)
        {
            ulong block = BinaryPrimitives.ReadUInt64BigEndian(ciphertext.AsSpan(i, 8));
            ulong next = TeaEcbDecrypt(block ^ iv2, k);
            BinaryPrimitives.WriteUInt64BigEndian(output.AsSpan(i, 8), next ^ iv1);
            iv1 = block; iv2 = next;
        }
        int start = 1 + (output[0] & 7) + 2, end = ciphertext.Length - 7;
        if (start > end) throw new MusicUnlockException("TEA: invalid padding");
        for (int i = end; i < output.Length; i++) if (output[i] != 0) throw new MusicUnlockException("TEA: invalid padding");
        return output[start..end];
    }

    private static byte[] BuildSimpleKey()
    {
        float f01 = (float)0.1;
        byte[] result = new byte[8];
        for (int i = 0; i < 8; i++)
        {
            float p = (float)(i * (double)f01);
            float arg = (float)(106.0 + p);
            float v = (float)Math.Abs(Math.Tan(arg));
            v = (float)(v * 100.0);
            int iv = (int)v;
            result[i] = (byte)Math.Max(0, Math.Min(iv, 255));
        }
        return result;
    }

    private static byte[] EkeyV1(byte[] ekey)
    {
        byte[] raw = Convert.FromBase64String(Encoding.ASCII.GetString(ekey));
        if (raw.Length < 16) throw new MusicUnlockException("EKey 太短或已损坏");
        byte[] header = raw.AsSpan(0, 8).ToArray();
        byte[] cipher = raw.AsSpan(8).ToArray();
        byte[] key = new byte[16];
        for (int i = 0; i < 8; i++) { key[2 * i] = EkeySimpleKey[i]; key[2 * i + 1] = header[i]; }
        byte[] plain = TeaCbcDecrypt(cipher, key);
        return [.. header, .. plain];
    }

    public static byte[] EkeyDecrypt(string ekey) => EkeyDecrypt(Encoding.Latin1.GetBytes(ekey));

    public static byte[] EkeyDecrypt(byte[] ekey)
    {
        if (ekey.AsSpan().StartsWith(EkeyV2Prefix))
        {
            byte[] payload = Convert.FromBase64String(Encoding.ASCII.GetString(ekey.AsSpan(EkeyV2Prefix.Length)));
            payload = TeaCbcDecrypt(TeaCbcDecrypt(payload, EkeyV2Key1), EkeyV2Key2);
            int zero = Array.IndexOf(payload, (byte)0);
            if (zero >= 0) payload = payload[..zero];
            return EkeyV1(payload);
        }
        return EkeyV1(ekey);
    }

    private static byte[] KeyCompress(byte[] key)
    {
        int n = key.Length;
        byte[] output = new byte[128];
        for (int i = 0; i < 128; i++)
        {
            int idx = (int)(((long)i * i + 71214) % n);
            byte k = key[idx];
            int shift = (idx + 4) % 8;
            output[i] = (byte)(((k << shift) | (k >> shift)) & 0xFF);
        }
        return output;
    }

    private static uint Qmc2Hash(byte[] key)
    {
        uint h = 1;
        foreach (byte v in key)
        {
            if (v == 0) continue;
            uint nxt = unchecked(h * v);
            if (nxt == 0 || nxt <= h) break;
            h = nxt;
        }
        return h;
    }

    private static long SegmentKey(long i, int seed, uint hash)
    {
        if (seed == 0) return 0;
        ulong denom = unchecked((ulong)(i + 1) * (ulong)seed);
        return (long)((double)hash / (double)denom * 100.0);
    }

    private sealed class RC4Cipher
    {
        private readonly byte[] state;
        private readonly int n;
        private int i, j;

        public RC4Cipher(byte[] key)
        {
            n = key.Length;
            state = new byte[n];
            for (int x = 0; x < n; x++) state[x] = (byte)(x & 255);
            int jj = 0;
            for (int x = 0; x < n; x++)
            {
                jj = (jj + state[x] + key[x % n]) % n;
                (state[x], state[jj]) = (state[jj], state[x]);
            }
        }

        public byte Next()
        {
            i = (i + 1) % n;
            j = (j + state[i]) % n;
            (state[i], state[j]) = (state[j], state[i]);
            return state[(state[i] + state[j]) % n];
        }
    }

    private sealed class Qmc2Map : IQmc2Cipher
    {
        private readonly byte[] key;
        public Qmc2Map(byte[] key) { this.key = KeyCompress(key); }
        public byte[] Decrypt(byte[] data, int offset = 0) => Transform(data, offset, key);
    }

    private sealed class Qmc2Rc4 : IQmc2Cipher
    {
        private const int Seg = 0x1400, First = 0x80;
        private readonly byte[] key;
        private readonly uint hash;
        private readonly byte[] stream;

        public Qmc2Rc4(byte[] key)
        {
            this.key = key;
            hash = Qmc2Hash(key);
            var rc4 = new RC4Cipher(key);
            stream = new byte[0x1600];
            for (int i = 0; i < stream.Length; i++) stream[i] = rc4.Next();
        }

        private void FirstBytes(byte[] buf, int start, int length, long offset)
        {
            int n = key.Length;
            for (int j = 0; j < length; j++)
            {
                long o = offset + j;
                int idx = (int)(SegmentKey(o, key[(int)(o % n)], hash) % n);
                buf[start + j] ^= key[idx];
            }
        }

        private void OtherBytes(byte[] buf, int start, int length, long offset)
        {
            int n = key.Length;
            long seg = offset / Seg, block = offset % Seg;
            long skip = SegmentKey(seg, key[(int)(seg % n)], hash) & 0x1FF;
            int src = (int)(skip + block);
            for (int j = 0; j < length; j++)
            {
                byte s = src + j < stream.Length ? stream[src + j] : (byte)0;
                buf[start + j] ^= s;
            }
        }

        public byte[] Decrypt(byte[] data, int offset = 0)
        {
            byte[] output = (byte[])data.Clone();
            int n = output.Length, start = 0, pos = offset;
            if (pos < First)
            {
                int take = Math.Min(First - pos, n - start);
                FirstBytes(output, start, take, pos);
                start += take; pos += take;
            }
            if (pos % Seg != 0)
            {
                int take = Math.Min(Seg - (pos % Seg), n - start);
                OtherBytes(output, start, take, pos);
                start += take; pos += take;
            }
            while (start < n)
            {
                int take = Math.Min(Seg, n - start);
                OtherBytes(output, start, take, pos);
                start += take; pos += take;
            }
            return output;
        }
    }

    public static IQmc2Cipher MakeQmc2Cipher(byte[] key)
    {
        if (key.Length == 0) throw new MusicUnlockException("QQ 音乐主密钥为空");
        return key.Length <= 300 ? new Qmc2Map(key) : new Qmc2Rc4(key);
    }

    private static bool B64Text(ReadOnlySpan<byte> s)
    {
        foreach (byte c in s)
        {
            if (!((c >= (byte)'A' && c <= (byte)'Z') || (c >= (byte)'a' && c <= (byte)'z') || (c >= (byte)'0' && c <= (byte)'9') || c == (byte)'+' || c == (byte)'/' || c == (byte)'=')) return false;
        }
        return true;
    }

    private static string ReadUtf16Le(ReadOnlySpan<byte> data, int start, int length)
    {
        var sb = new StringBuilder();
        int end = Math.Min(start + length, data.Length);
        for (int i = start; i + 1 < end; i += 2)
        {
            byte lo = data[i], hi = data[i + 1];
            if (lo == 0 && hi == 0) break;
            if (hi == 0 && lo > 0 && lo < 128) sb.Append((char)lo);
            else break;
        }
        return sb.ToString();
    }

    public static QmcFooter? ParseFooter(byte[] tail)
    {
        if (tail.Length < 8) return null;
        ReadOnlySpan<byte> t = tail;
        if (t.EndsWith("STag"u8) || t.EndsWith("QTag"u8))
        {
            string ftype = t.EndsWith("STag"u8) ? "STag" : "QTag";
            byte[] footer = tail[..^4];
            byte[] payload = footer[..^4];
            ReadOnlySpan<byte> sizeBytes = footer.AsSpan(footer.Length - 4);
            uint n = BinaryPrimitives.ReadUInt32BigEndian(sizeBytes);
            if ((long)n > payload.Length) throw new FooterParseException(ftype + " 长度不一致");
            string text = Encoding.UTF8.GetString(payload, payload.Length - (int)n, (int)n);
            string[] parts = text.Split(',');
            if (parts.Length != 3) throw new FooterParseException(ftype + " CSV 格式错误");
            if (ftype == "STag")
            {
                string rid = parts[0], ver = parts[1], mid = parts[2];
                if (ver != "2" || rid.Length == 0 || !rid.All(char.IsDigit)) throw new FooterParseException("STag 字段非法");
                return new QmcFooter { Size = n + 8, Ekey = null, Ftype = ftype, Extra = new() { ["resource_id"] = rid, ["media_mid"] = mid } };
            }
            else
            {
                string ekey = parts[0], rid = parts[1], ver = parts[2];
                if (ver != "2" || rid.Length == 0 || !rid.All(char.IsDigit) || !B64Text(Encoding.ASCII.GetBytes(ekey))) throw new FooterParseException("QTag 字段非法");
                return new QmcFooter { Size = n + 8, Ekey = ekey, Ftype = ftype, Extra = new() { ["resource_id"] = rid } };
            }
        }
        if (t.EndsWith("musicex\0"u8))
        {
            byte[] payload = tail[..^8];
            if (payload.Length < 8) throw new FooterParseException("MusicEx 版本不支持");
            if (BinaryPrimitives.ReadUInt32LittleEndian(payload.AsSpan(payload.Length - 4)) != 1) throw new FooterParseException("MusicEx 版本不支持");
            ReadOnlySpan<byte> data = payload.AsSpan(0, payload.Length - 4);
            uint n = BinaryPrimitives.ReadUInt32LittleEndian(data[^4..]);
            if (n != 0xC0) throw new FooterParseException("MusicEx 长度非法");
            ReadOnlySpan<byte> inner = data[..^4];
            int take = Math.Min((int)(n - 0x10), inner.Length);
            inner = inner[^take..];
            return new QmcFooter
            {
                Size = n, Ekey = null, Ftype = "PcV2MusicEx",
                Extra = new() { ["media_mid"] = ReadUtf16Le(inner, 12, 60), ["media_filename"] = ReadUtf16Le(inner, 72, 100) }
            };
        }
        byte[] pcPayload = tail[..^4];
        uint pn = BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(tail.Length - 4));
        if (pn > 0x500) return null;
        if (pn > pcPayload.Length) throw new FooterParseException("PCv1 长度不一致");
        ReadOnlySpan<byte> ekeySpan = pcPayload.AsSpan(pcPayload.Length - (int)pn);
        int nul = ekeySpan.IndexOf((byte)0);
        if (nul >= 0) ekeySpan = ekeySpan[..nul];
        if (ekeySpan.Length == 0 || !B64Text(ekeySpan)) throw new FooterParseException("PCv1 EKey 非法");
        return new QmcFooter { Size = pn + 4, Ekey = Encoding.Latin1.GetString(ekeySpan), Ftype = "PcV1Legacy" };
    }

    public static string? LookupEkey(string keyDb, params string?[] names)
    {
        var cands = new List<string>();
        foreach (string? raw in names)
        {
            if (string.IsNullOrEmpty(raw)) continue;
            string trimmed = raw.Trim();
            if (trimmed.Length == 0) continue;
            foreach (string x in new[] { trimmed, Path.GetFileName(trimmed) })
            {
                if (!string.IsNullOrEmpty(x) && !cands.Contains(x)) cands.Add(x);
            }
        }
        if (cands.Count == 0 || !File.Exists(keyDb)) return null;
        try
        {
            var csb = new SqliteConnectionStringBuilder { DataSource = Path.GetFullPath(keyDb), Mode = SqliteOpenMode.ReadOnly, Pooling = false };
            using var conn = new SqliteConnection(csb.ToString());
            conn.Open();
            var tables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT name FROM sqlite_master WHERE type='table'";
                using var r = cmd.ExecuteReader();
                while (r.Read()) if (!r.IsDBNull(0)) tables.Add(r.GetString(0));
            }
            foreach (var (table, pathCol, keyCol) in new[] { ("audio_file_ekey_table", "file_path", "ekey"), ("EKeyFileInfo", "filePath", "eKey"), ("p2p_cache_info_table", "file_id", "ekey") })
            {
                if (!tables.Contains(table)) continue;
                using var cmd = conn.CreateCommand();
                cmd.CommandText = $"SELECT {pathCol}, {keyCol} FROM {table}";
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    if (r.IsDBNull(0) || r.IsDBNull(1)) continue;
                    string path = Convert.ToString(r.GetValue(0), System.Globalization.CultureInfo.InvariantCulture) ?? "";
                    string ekey = Convert.ToString(r.GetValue(1), System.Globalization.CultureInfo.InvariantCulture) ?? "";
                    if (path.Length == 0 || ekey.Length == 0) continue;
                    string basename = Path.GetFileName(path);
                    if (cands.Contains(basename) || cands.Any(c => c.Length >= 8 && path.Contains(c, StringComparison.Ordinal))) return ekey.Trim();
                }
            }
        }
        catch (SqliteException)
        {
            return null;
        }
        catch (IOException)
        {
            return null;
        }
        return null;
    }

    public static (byte[] Audio, string Extension) Decrypt(byte[] data, string name = "", string? ekey = null, string? keyDb = null)
    {
        QmcFooter? footer = null;
        try { footer = ParseFooter(data.Length <= 1024 ? data : data[^1024..]); }
        catch (FooterParseException) { footer = null; }
        if (footer is not null)
        {
            string? k = !string.IsNullOrEmpty(footer.Ekey) ? footer.Ekey : ekey;
            if (string.IsNullOrEmpty(k) && !string.IsNullOrEmpty(keyDb))
            {
                k = LookupEkey(keyDb, name, footer.Extra.GetValueOrDefault("media_filename"), footer.Extra.GetValueOrDefault("media_mid"));
            }
            if (!string.IsNullOrEmpty(k))
            {
                byte[] output;
                try
                {
                    int audioLen = data.Length - (int)footer.Size;
                    if (audioLen < 0) throw new MusicUnlockException("文件长度不足");
                    output = MakeQmc2Cipher(EkeyDecrypt(k)).Decrypt(data[..audioLen], 0);
                }
                catch (Exception ex)
                {
                    throw new MusicUnlockException("QQ 音乐密钥或密文无效：" + ex.Message);
                }
                string? ext = AudioSniffer.Sniff(output);
                if (ext is null) throw new MusicUnlockException("QQ 音乐解密结果不是可识别的音频，可能密钥不匹配或文件损坏");
                return (output, ext);
            }
            byte[] v1Out = V1Decrypt(data);
            string? v1Ext = AudioSniffer.Sniff(v1Out);
            if (v1Ext is not null) return (v1Out, v1Ext);
            throw new QQKeyMissingException("这个 QQ 音乐文件里没有自带密钥。请用 QQ 音乐把这首歌下载一次，再回来重试。");
        }
        byte[] plain = V1Decrypt(data);
        string? e = AudioSniffer.Sniff(plain);
        if (e is null) throw new MusicUnlockException("不是有效的 QMC 文件，或文件已损坏");
        return (plain, e);
    }
}
