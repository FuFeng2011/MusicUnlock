using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;

namespace MusicUnlock.Core;

internal static class Kugou
{
    public static readonly byte[] KgmMagic = Convert.FromHexString("7CD532EB86027F4BA8AFA68E0FFF9914");
    public static readonly byte[] VprMagic = Convert.FromHexString("0528BC96E9E45A4391AABDD07AF53631");
    private static readonly byte[] KgmSignature = Convert.FromHexString("3885ED92795FF84CB303614116A01D47");
    private static readonly byte[] VprSignature = Convert.FromHexString("1D5A05340C418D429C83926CAE16FE56");
    private static readonly byte[] SlotKey = "l,/'"u8.ToArray();
    private static readonly byte[] KggMaster = Convert.FromHexString("1D613145B247BF7F3D189672144FE4BF0000000073416C54");
    private static readonly byte[] SqliteHeader = "SQLite format 3\0"u8.ToArray();
    private static readonly object CacheLock = new();
    private static readonly Dictionary<string, (long Ticks, long Size, Dictionary<string, string> Keys)> Cache = new(StringComparer.OrdinalIgnoreCase);

    private static byte[] Md5Swapped(ReadOnlySpan<byte> data)
    {
        byte[] d = MD5.HashData(data);
        for (int i = 0; i < 8; i += 2)
        {
            (d[i], d[14 - i]) = (d[14 - i], d[i]);
            (d[i + 1], d[15 - i]) = (d[15 - i], d[i + 1]);
        }
        return d;
    }

    private static byte[] T2Decrypt(byte[] data, int offset = 0)
    {
        byte[] output = new byte[data.Length];
        int kl = SlotKey.Length;
        for (int i = 0; i < data.Length; i++)
        {
            int v = data[i];
            v = (v ^ ((v << 4) & 0xFF)) & 0xFF;
            v ^= SlotKey[(offset + i) % kl];
            output[i] = (byte)v;
        }
        return output;
    }

    private static byte[] T3Decrypt(byte[] data, byte[] fileKey16, int offset = 0)
    {
        byte[] slot = Md5Swapped(SlotKey);
        byte[] fk = new byte[17];
        byte[] fp = Md5Swapped(fileKey16.AsSpan(0, 16));
        fp.CopyTo(fk, 0);
        fk[16] = 0x6b;
        byte[] output = new byte[data.Length];
        for (int i = 0; i < data.Length; i++)
        {
            int j = offset + i;
            int m = (j ^ (j >> 8) ^ (j >> 16) ^ (j >> 24)) & 0xFF;
            int x = data[i] ^ fk[j % 17];
            x = (x ^ ((x << 4) & 0xFF)) & 0xFF;
            x ^= slot[j % 16];
            x ^= m;
            output[i] = (byte)x;
        }
        return output;
    }

    public static bool IsNewMagic(byte[] data)
    {
        if (data.Length < 16) return false;
        var head = data.AsSpan(0, 16);
        return head.SequenceEqual(KgmMagic) || head.SequenceEqual(VprMagic);
    }

    public static (byte[] Audio, string Extension) DecryptNew(byte[] data)
    {
        if (!IsNewMagic(data)) throw new MusicUnlockException("不是酷狗新格式文件（头部魔数不符）");
        if (data.Length < 0x3C) throw new MusicUnlockException("酷狗文件不完整，请重新下载后再试。");
        uint off = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0x10));
        uint encType = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0x14));
        byte[] sig = data.AsSpan(0x1C, 16).ToArray();
        byte[] fileKey = data.AsSpan(0x2C, 16).ToArray();
        if (encType == 2) sig = T2Decrypt(sig);
        else if (encType == 3) sig = T3Decrypt(sig, fileKey);
        else throw new MusicUnlockException("不支持的酷狗加密类型 " + encType);
        byte[] expected = data.AsSpan(0, 16).SequenceEqual(KgmMagic) ? KgmSignature : VprSignature;
        if (!sig.AsSpan().SequenceEqual(expected)) throw new MusicUnlockException("文件签名校验失败：可能已损坏或不是酷狗音乐文件");
        if (off > (uint)data.Length) throw new MusicUnlockException("酷狗文件不完整，请重新下载后再试。");
        byte[] audioData = data[(int)off..];
        byte[] audio = encType == 2 ? T2Decrypt(audioData) : T3Decrypt(audioData, fileKey);
        return (audio, AudioSniffer.SniffOrMp3(audio));
    }

    public static (byte[] Audio, string Extension) DecryptLegacy(byte[] data)
    {
        if (data.Length < 45) throw new MusicUnlockException("文件太小，不是有效的旧版 kgm");
        uint headerLenU = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(16));
        if (headerLenU < 45 || headerLenU >= (uint)data.Length) throw new MusicUnlockException("旧版 kgm 头部长度异常");
        int headerLen = (int)headerLenU;
        byte[] key = data.AsSpan(28, 17).ToArray();
        int len = data.Length - headerLen;
        byte[] output = new byte[len];
        byte[] t1 = KugouTables.Table1, t2 = KugouTables.Table2, pre = KugouTables.MaskV2Predef;
        for (int i = 0; i < len; i++)
        {
            int med8 = key[i % 17] ^ data[headerLen + i];
            med8 = (med8 ^ ((med8 & 0x0F) << 4)) & 0xFF;
            int msk8 = 0;
            int offset = i >> 4;
            while (offset >= 0x11)
            {
                msk8 ^= t1[offset % 272];
                offset >>= 4;
                msk8 ^= t2[offset % 272];
                offset >>= 4;
            }
            msk8 = (pre[i % 272] ^ msk8) & 0xFF;
            msk8 = (msk8 ^ ((msk8 & 0x0F) << 4)) & 0xFF;
            output[i] = (byte)(med8 ^ msk8);
        }
        return (output, AudioSniffer.SniffOrMp3(output));
    }

    private static uint IvSeed(uint seed)
    {
        uint v = unchecked(seed * 0x9EF4u - unchecked((seed / 0xCE26u) * 0x7FFFFF07u));
        return (v & 0x80000000u) != 0 ? unchecked(v + 0x7FFFFF07u) : v;
    }

    private static byte[] PageIv(uint page)
    {
        uint p = unchecked(page + 1);
        byte[] buf = new byte[16];
        for (int i = 0; i < 16; i += 4)
        {
            p = IvSeed(p);
            BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(i, 4), p);
        }
        return MD5.HashData(buf);
    }

    private static byte[] PageKey(uint page)
    {
        byte[] mk = (byte[])KggMaster.Clone();
        BinaryPrimitives.WriteUInt32LittleEndian(mk.AsSpan(0x10, 4), page);
        return MD5.HashData(mk);
    }

    private static byte[] PageDecrypt(byte[] cipher, byte[] key, byte[] iv)
    {
        using var aes = Aes.Create();
        aes.Key = key;
        return aes.DecryptCbc(cipher, iv, PaddingMode.None);
    }

    internal static byte[] DecryptKeyDb(byte[] data)
    {
        if (data.AsSpan().StartsWith(SqliteHeader)) return data;
        if (data.Length < 0x400 || data.Length % 0x400 != 0) throw new MusicUnlockException("酷狗密钥库长度异常");
        byte[] buf = (byte[])data.Clone();
        uint o10 = BinaryPrimitives.ReadUInt32LittleEndian(buf.AsSpan(0x10));
        uint o14 = BinaryPrimitives.ReadUInt32LittleEndian(buf.AsSpan(0x14));
        uint v6 = unchecked((((o10 & 0xFF) << 8) | ((o10 & 0xFF00) << 16)) & 0xFFFFFFFFu);
        if (!(o14 == 0x20204000u && unchecked(v6 - 0x200u) <= 0xFE00u && (unchecked(v6 - 1u) & v6) == 0))
            throw new MusicUnlockException("酷狗密钥库格式不符，客户端可能已更换加密方案");
        Buffer.BlockCopy(buf, 0x08, buf, 0x10, 8);
        byte[] first = buf.AsSpan(0x10, 0x3F0).ToArray();
        byte[] p1 = PageDecrypt(first, PageKey(1), PageIv(1));
        Buffer.BlockCopy(p1, 0, buf, 0x10, 0x3F0);
        Buffer.BlockCopy(SqliteHeader, 0, buf, 0, 16);
        int pages = buf.Length / 0x400;
        for (int pg = 2; pg <= pages; pg++)
        {
            int off = (pg - 1) * 0x400;
            byte[] chunk = buf.AsSpan(off, 0x400).ToArray();
            byte[] plain = PageDecrypt(chunk, PageKey((uint)pg), PageIv((uint)pg));
            Buffer.BlockCopy(plain, 0, buf, off, 0x400);
        }
        if (!buf.AsSpan().StartsWith(SqliteHeader)) throw new MusicUnlockException("酷狗密钥库解密失败");
        return buf;
    }

    public static Dictionary<string, string> KugouKeyMap(string? dbPath = null)
    {
        var paths = new List<string?>();
        if (!string.IsNullOrEmpty(dbPath)) paths.Add(dbPath);
        else
        {
            paths.Add(Environment.GetEnvironmentVariable("MUSICUNLOCK_KUGOU_DB"));
            paths.Add(Environment.ExpandEnvironmentVariables(@"%APPDATA%\KuGou8\KGMusicV3.db"));
            paths.Add(Environment.ExpandEnvironmentVariables(@"%APPDATA%\Kugou\KGMusicV3.db"));
            paths.Add(Environment.ExpandEnvironmentVariables(@"%LOCALAPPDATA%\KuGou8\KGMusicV3.db"));
            paths.Add(Environment.ExpandEnvironmentVariables(@"%APPDATA%\KuGou\KGMusicV3.db"));
        }
        string? path = paths.FirstOrDefault(p => !string.IsNullOrEmpty(p) && File.Exists(p));
        if (path is null) throw new MusicUnlockException("这台电脑上没有找到酷狗的密钥库。请先用酷狗把这首歌下载一次，再回来重试。");
        string full = Path.GetFullPath(path);
        FileInfo fi = new(full);
        long ticks = fi.LastWriteTimeUtc.Ticks, size = fi.Length;
        lock (CacheLock)
        {
            if (Cache.TryGetValue(full, out var hit) && hit.Ticks == ticks && hit.Size == size) return hit.Keys;
        }
        byte[] fileBytes = File.ReadAllBytes(full);
        byte[] plain = DecryptKeyDb(fileBytes);
        var keys = new Dictionary<string, string>(StringComparer.Ordinal);
        // READONLY deserialization borrows this buffer: keep it pinned until the connection is disposed.
        GCHandle pin = GCHandle.Alloc(plain, GCHandleType.Pinned);
        try
        {
            using var conn = new SqliteConnection("Data Source=:memory:");
            conn.Open();
            int rc = SQLitePCL.raw.sqlite3_deserialize(conn.Handle, "main", pin.AddrOfPinnedObject(), plain.Length, plain.Length, SQLitePCL.raw.SQLITE_DESERIALIZE_READONLY);
            if (rc != SQLitePCL.raw.SQLITE_OK) throw new MusicUnlockException("酷狗密钥库解密失败，请重新下载歌曲后再试。");
            string[] queries =
            {
                "SELECT EnHash, EnKey FROM DownloadItem WHERE EnKey IS NOT NULL AND EnKey != ''",
                "SELECT EncryptionKeyId, EncryptionKey FROM ShareFileItems WHERE EncryptionKey IS NOT NULL AND EncryptionKey != ''"
            };
            foreach (string query in queries)
            {
                try
                {
                    using var cmd = conn.CreateCommand();
                    cmd.CommandText = query;
                    using var reader = cmd.ExecuteReader();
                    while (reader.Read())
                    {
                        if (reader.IsDBNull(0) || reader.IsDBNull(1)) continue;
                        string k = Convert.ToString(reader.GetValue(0), System.Globalization.CultureInfo.InvariantCulture) ?? "";
                        string v = Convert.ToString(reader.GetValue(1), System.Globalization.CultureInfo.InvariantCulture) ?? "";
                        if (k.Length > 0 && v.Length > 0 && k != "00000000000000000000000000000000") keys[k] = v;
                    }
                }
                catch (SqliteException)
                {
                    // Older or newer clients may expose only one of the two key tables.
                }
            }
        }
        catch (SqliteException ex)
        {
            throw new MusicUnlockException("酷狗密钥库读取失败：" + ex.Message);
        }
        finally
        {
            pin.Free();
        }
        lock (CacheLock) Cache[full] = (ticks, size, keys);
        return keys;
    }

    public static (byte[] Audio, string Extension) DecryptKgg(byte[] data, string? dbPath = null)
    {
        if (data.Length < 0x48 || !IsNewMagic(data)) throw new MusicUnlockException("不是有效的酷狗 KGG/KGM v5 文件");
        uint off = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0x10));
        uint version = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0x14));
        if (version != 5) throw new MusicUnlockException("不是酷狗 KGM v5 文件");
        uint hlen = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0x44));
        if (hlen == 0 || hlen > (uint)(data.Length - 0x48)) throw new MusicUnlockException("KGG 音频哈希长度异常");
        byte[] hashBytes = data.AsSpan(0x48, (int)hlen).ToArray();
        string audioHash = Encoding.UTF8.GetString(hashBytes).TrimEnd('\0');
        var keys = KugouKeyMap(dbPath);
        if (!keys.TryGetValue(audioHash, out string? ekey) || string.IsNullOrEmpty(ekey)) throw new MusicUnlockException("酷狗里没有这首歌的密钥。请先用酷狗把这首歌下载一次，再回来重试。");
        if (off < 0x48 + hlen || off >= (uint)data.Length) throw new MusicUnlockException("KGG 音频偏移异常");
        byte[] master;
        try
        {
            master = Qmc.EkeyDecrypt(ekey.Trim());
        }
        catch (Exception ex)
        {
            throw new MusicUnlockException("酷狗动态密钥解析失败：" + ex.Message);
        }
        byte[] audio = Qmc.MakeQmc2Cipher(master).Decrypt(data[(int)off..], 0);
        string? ext = AudioSniffer.Sniff(audio);
        if (ext is null) throw new MusicUnlockException("KGG 解密结果不是可识别的音频，可能密钥不匹配或文件损坏");
        return (audio, ext);
    }
}
