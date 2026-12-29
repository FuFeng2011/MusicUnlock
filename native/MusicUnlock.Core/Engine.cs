using System.Globalization;
using System.Text;

namespace MusicUnlock.Core;

/// <summary>Local-only decryption engine. All methods are synchronous and thread-safe.</summary>
public static class MusicUnlockEngine
{
    public const string Version = "2.0.0";

    private static readonly HashSet<string> KnownHints;
    private static readonly HashSet<string> FakeSuffixes = new(StringComparer.Ordinal) { "mp3", "flac", "ogg", "m4a", "aac", "wav", "dff" };
    private static readonly char[] BadNameChars = "\\/:*?\"<>|".ToCharArray();

    /// <summary>Input extensions and their product labels, shared by the CLI capability report.</summary>
    public static IReadOnlyDictionary<string, string> InputFormats { get; } = BuildInputFormats();
    public static IReadOnlyList<string> OutputFormats { get; } = new[]
    {
        "flac", "mp3", "ogg", "aac", "m4a", "m4b", "mp4", "wav", "ape", "wma", "mka", "dff"
    };

    static MusicUnlockEngine()
    {
        KnownHints = new HashSet<string>(Qmc.QqExts, StringComparer.Ordinal)
        {
            "ncm", "kgm", "kgma", "kge", "vpr", "kgg", "kwm", "xm", "x2m", "x3m"
        };
    }

    private static (string Root, string Ext) SplitExt(string name)
    {
        int i = name.LastIndexOf('.');
        if (i <= 0) return (name, "");
        string root = name[..i];
        if (root.All(c => c == '.')) return (name, "");
        return (root, name[i..]);
    }

    internal static (string Base, string Hint) NormalizeName(string? name)
    {
        string baseName = Path.GetFileName(name ?? "");
        while (true)
        {
            var (root, ext) = SplitExt(baseName);
            string e = ext.ToLowerInvariant().TrimStart('.');
            if (KnownHints.Contains(e)) return (baseName, e);
            if (FakeSuffixes.Contains(e) && root.Length > 0)
            {
                string inner = SplitExt(root).Ext.ToLowerInvariant().TrimStart('.');
                if (KnownHints.Contains(inner)) { baseName = root; continue; }
            }
            return (baseName, e);
        }
    }

    public static string DetectKind(byte[] data, string name = "")
    {
        string hint = NormalizeName(name).Hint;
        if (Ncm.HasMagic(data)) return "ncm";
        if (Kugou.IsNewMagic(data))
        {
            if (data.Length >= 0x18 && BitConverter.ToUInt32(data, 0x14) == 5) return "kgg";
            return "kgm_new";
        }
        if (Kuwo.HasMagic(data)) return "kwm";
        if (hint == "xm" || Ximalaya.LooksLikeXm(data)) return "xm";
        if (hint == "x2m" || hint == "x3m") return hint;
        if (hint == "kgg") return "kgg";
        if (hint == "kwm") return "kwm";
        if (hint == "kgma" || hint == "vpr" || hint == "kge") return "kgm_new";
        if (Qmc.QqExts.Contains(hint)) return "qmc";
        if (hint != "kgm")
        {
            try
            {
                byte[] tail = data.Length > 1024 ? data[^1024..] : data;
                if (Qmc.ParseFooter(tail) is not null) return "qmc";
            }
            catch (FooterParseException) { }
        }
        return "kgm_legacy";
    }

    /// <summary>Returns the recognized input extension after stripping a disguised suffix, or an empty string.</summary>
    public static string InputExtension(string? name)
    {
        string hint = NormalizeName(name).Hint;
        return InputFormats.ContainsKey(hint) ? hint : "";
    }

    public static DecryptResult Decrypt(byte[] data, string name = "", DecryptOptions? options = null)
    {
        options ??= new DecryptOptions();
        string kind = DetectKind(data, name);
        switch (kind)
        {
            case "ncm": return Ncm.Decrypt(data);
            case "kgg":
                {
                    var (audio, ext) = Kugou.DecryptKgg(data, options.KugouDbPath);
                    return new DecryptResult(audio, ext, null, null);
                }
            case "kgm_new":
                {
                    var (audio, ext) = Kugou.DecryptNew(data);
                    return new DecryptResult(audio, ext, null, null);
                }
            case "kwm":
                {
                    var (audio, ext) = Kuwo.Decrypt(data);
                    return new DecryptResult(audio, ext, null, null);
                }
            case "xm": return Ximalaya.Decrypt(data);
            case "x2m":
            case "x3m":
                {
                    var (audio, ext) = Ximalaya.DecryptMobile(data, kind);
                    return new DecryptResult(audio, ext, null, null);
                }
            case "qmc":
                {
                    string? ekey = options.QqEkey;
                    if (string.IsNullOrEmpty(ekey)) ekey = Environment.GetEnvironmentVariable("MUSICUNLOCK_QQ_EKEY");
                    string? keyDb = options.QqDbPath;
                    if (string.IsNullOrEmpty(keyDb)) keyDb = Environment.GetEnvironmentVariable("MUSICUNLOCK_QQ_DB");
                    var (audio, ext) = Qmc.Decrypt(data, name, ekey, keyDb);
                    return new DecryptResult(audio, ext, null, null);
                }
            default:
                {
                    var (audio, ext) = Kugou.DecryptLegacy(data);
                    return new DecryptResult(audio, ext, null, null);
                }
        }
    }

    public static string SafeFileName(string title)
    {
        if (string.IsNullOrEmpty(title)) return "未命名";
        var sb = new StringBuilder(title.Length);
        foreach (char ch in title)
        {
            if (ch < 32 || ch == 0x7f) sb.Append(' ');
            else sb.Append(ch);
        }
        string s = sb.ToString();
        foreach (char bad in BadNameChars) s = s.Replace(bad, ' ');
        s = string.Join(" ", s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return s.Length == 0 ? "未命名" : s;
    }

    private static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);

    private static Dictionary<string, string> BuildInputFormats()
    {
        var formats = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["ncm"] = "网易云音乐 (NCM)",
            ["kgm"] = "酷狗音乐 (KGM 新旧格式)",
            ["kgma"] = "酷狗音乐 (KGMA 新格式)",
            ["kge"] = "酷狗音乐 (KGE / KGM v3)",
            ["vpr"] = "酷狗音乐 (VPR)",
            ["kgg"] = "酷狗音乐 (KGG / KGM v5 动态密钥)",
            ["kwm"] = "酷我音乐 (KWM)",
            ["xm"] = "喜马拉雅 (XM 桌面版)",
            ["x2m"] = "喜马拉雅 (X2M 映射算法)",
            ["x3m"] = "喜马拉雅 (X3M 映射算法)",
        };
        foreach (string ext in Qmc.QqExts.OrderBy(x => x, StringComparer.Ordinal))
            formats[ext] = "QQ 音乐 (QMC v1/v2、MFLAC、MGG 等)";
        return formats;
    }

    public static string UniquePath(string path)
    {
        if (!Exists(path)) return path;
        var (root, ext) = SplitExt(path);
        int n = 2;
        string candidate;
        while (Exists(candidate = $"{root} ({n}){ext}")) n++;
        return candidate;
    }

    /// <summary>Decrypts and writes the audio (and optional cover) into <paramref name="outDir"/>.</summary>
    public static ConversionResult Convert(byte[] data, string srcName, string outDir, bool saveCover = true, DecryptOptions? options = null)
    {
        var (baseName, extHint) = NormalizeName(srcName);
        DecryptResult r = Decrypt(data, srcName, options);
        string stem = SplitExt(baseName).Root;
        string title = r.Meta?.Title.Trim() ?? "";
        string artists = r.Meta?.Artist ?? "";
        string name = SafeFileName(title.Length > 0 ? title + " - " + artists : stem);
        Directory.CreateDirectory(outDir);
        string outPath = UniquePath(Path.Combine(outDir, name + "." + r.Extension));
        File.WriteAllBytes(outPath, r.Audio);
        string? coverName = null;
        if (saveCover && r.Cover is { Length: > 0 })
        {
            string cext = r.Cover.Length >= 3 && r.Cover[0] == 0xFF && r.Cover[1] == 0xD8 && r.Cover[2] == 0xFF ? "jpg" : "png";
            string coverPath = UniquePath(Path.Combine(outDir, name + ".cover." + cext));
            File.WriteAllBytes(coverPath, r.Cover);
            coverName = Path.GetFileName(coverPath);
        }
        string kind = KnownHints.Contains(extHint) && !Qmc.QqExts.Contains(extHint) ? extHint : DetectKind(data, srcName);
        return new ConversionResult(outPath, r.Extension, Path.GetFileName(outPath), coverName, kind);
    }
}
