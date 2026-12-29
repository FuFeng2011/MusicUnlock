using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using MusicUnlock.Core;

namespace MusicUnlock.Cli;

internal static class Program
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static int Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        if (args.Length == 0)
        {
            PrintHelp();
            return 2;
        }
        if (args[0] is "-h" or "--help")
        {
            PrintHelp();
            return 0;
        }
        try
        {
            return args[0] switch
            {
                "capabilities" => Capabilities(args[1..]),
                "convert" => ConvertFiles(args[1..]),
                _ => Fail("music-unlock: unknown command: " + args[0]),
            };
        }
        catch (UsageException ex)
        {
            Console.Error.WriteLine("music-unlock " + args[0] + ": error: " + ex.Message);
            return 2;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }

    private static int Fail(string message)
    {
        Console.Error.WriteLine(message);
        return 2;
    }

    private static void PrintHelp()
    {
        Console.Out.WriteLine("用法: music-unlock <command> [options]");
        Console.Out.WriteLine("  capabilities [--json]  查看版本和支持的格式");
        Console.Out.WriteLine("  convert <文件或目录或通配符...> [--output-dir 目录] [--json] [--kugou-db 路径] [--qq-db 路径] [--qq-ekey 密钥]");
    }

    private static int Capabilities(string[] args)
    {
        bool json = false;
        foreach (string a in args)
        {
            if (a == "--json") json = true;
            else if (a is "-h" or "--help") { PrintHelp(); return 0; }
            else throw new UsageException("unrecognized argument: " + a);
        }
        if (json)
        {
            var info = new Dictionary<string, object?>
            {
                ["version"] = MusicUnlockEngine.Version,
                ["input_formats"] = MusicUnlockEngine.InputFormats,
                ["output_formats"] = MusicUnlockEngine.OutputFormats,
                ["engine"] = "C#/.NET native",
            };
            Console.Out.WriteLine(JsonSerializer.Serialize(info, JsonOptions));
        }
        else
        {
            foreach (var pair in MusicUnlockEngine.InputFormats)
                Console.Out.WriteLine(("." + pair.Key).PadRight(15) + pair.Value);
        }
        return 0;
    }

    private static int ConvertFiles(string[] args)
    {
        bool json = false;
        string? outputDir = null, kugouDb = null, qqDb = null, qqEkey = null;
        var inputs = new List<string>();
        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i];
            if (a is "-h" or "--help") { PrintHelp(); return 0; }
            if (a == "--json") { json = true; continue; }
            if (TryReadValue(args, ref i, "--output-dir", a, out string? v)) { outputDir = v; continue; }
            if (TryReadValue(args, ref i, "--kugou-db", a, out v)) { kugouDb = v; continue; }
            if (TryReadValue(args, ref i, "--qq-db", a, out v)) { qqDb = v; continue; }
            if (TryReadValue(args, ref i, "--qq-ekey", a, out v)) { qqEkey = v; continue; }
            if (a.StartsWith("-", StringComparison.Ordinal)) throw new UsageException("unrecognized argument: " + a);
            inputs.Add(a);
        }
        if (inputs.Count == 0) throw new UsageException("the following arguments are required: files");
        string outdir = outputDir ?? DefaultOutputDirectory();
        Directory.CreateDirectory(outdir);
        var options = new DecryptOptions(kugouDb, qqDb, qqEkey);
        var results = new List<Dictionary<string, object?>>();
        foreach (string f in ExpandFiles(inputs))
        {
            if (MusicUnlockEngine.InputExtension(f).Length == 0)
            {
                results.Add(ErrorResult(f, "不支持的文件类型"));
                continue;
            }
            try
            {
                byte[] data = File.ReadAllBytes(f);
                ConversionResult r = MusicUnlockEngine.Convert(data, f, outdir, true, options);
                results.Add(new Dictionary<string, object?>
                {
                    ["file"] = f,
                    ["status"] = "ok",
                    ["out"] = r.OutPath,
                    ["ext"] = r.Extension,
                    ["name"] = r.Name,
                    ["cover"] = r.Cover,
                    ["kind"] = r.Kind,
                });
            }
            catch (MusicUnlockException ex)
            {
                results.Add(ErrorResult(f, ex.Message));
            }
            catch (FileNotFoundException)
            {
                results.Add(ErrorResult(f, "找不到这个文件"));
            }
            catch (DirectoryNotFoundException)
            {
                results.Add(ErrorResult(f, "找不到这个文件所在的文件夹"));
            }
            catch (UnauthorizedAccessException)
            {
                results.Add(ErrorResult(f, "无法读取这个文件，或无法写入输出文件夹"));
            }
            catch (IOException ex)
            {
                results.Add(ErrorResult(f, ex.Message));
            }
            catch (Exception ex)
            {
                results.Add(ErrorResult(f, ex.Message));
            }
        }
        if (json)
        {
            Console.Out.WriteLine(JsonSerializer.Serialize(new Dictionary<string, object?> { ["outputs"] = results }, JsonOptions));
        }
        else
        {
            foreach (var r in results)
            {
                string fileName = Path.GetFileName((string)r["file"]!);
                if ((string)r["status"]! == "ok") Console.Out.WriteLine("OK   " + fileName + " -> " + r["out"]);
                else Console.Out.WriteLine("FAIL " + fileName + " : " + r["error"]);
            }
        }
        return results.All(r => (string)r["status"]! == "ok") ? 0 : 1;
    }

    private static string DefaultOutputDirectory()
    {
        string music = Environment.GetFolderPath(Environment.SpecialFolder.MyMusic);
        if (string.IsNullOrWhiteSpace(music)) music = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Music");
        return Path.Combine(music, "音乐解锁");
    }

    private static Dictionary<string, object?> ErrorResult(string file, string error) => new()
    {
        ["file"] = file,
        ["status"] = "error",
        ["error"] = error,
    };

    private static bool TryReadValue(string[] args, ref int i, string name, string arg, out string? value)
    {
        value = null;
        if (arg == name)
        {
            if (i + 1 >= args.Length) throw new UsageException("argument " + name + ": expected one argument");
            value = args[++i];
            return true;
        }
        if (arg.StartsWith(name + "=", StringComparison.Ordinal))
        {
            value = arg[(name.Length + 1)..];
            return true;
        }
        return false;
    }

    private static List<string> ExpandFiles(IEnumerable<string> args)
    {
        var files = new List<string>();
        foreach (string arg in args)
        {
            if (Directory.Exists(arg))
            {
                var names = Directory.EnumerateFiles(arg).Select(Path.GetFileName).OfType<string>()
                    .Where(n => MusicUnlockEngine.InputExtension(n).Length > 0)
                    .OrderBy(n => n, StringComparer.Ordinal);
                foreach (string name in names) files.Add(Path.Join(arg, name));
            }
            else if (arg.IndexOfAny(new[] { '*', '?', '[' }) >= 0)
            {
                string? dir = Path.GetDirectoryName(arg);
                string root = string.IsNullOrEmpty(dir) ? Directory.GetCurrentDirectory() : dir;
                if (!Directory.Exists(root)) continue;
                string pattern = Path.GetFileName(arg);
                var rx = new Regex("^" + Regex.Escape(pattern).Replace("\\*", ".*").Replace("\\?", ".") + "$",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                var names = Directory.EnumerateFiles(root).Select(Path.GetFileName).OfType<string>()
                    .Where(n => rx.IsMatch(n)).OrderBy(n => n, StringComparer.Ordinal);
                foreach (string name in names) files.Add(Path.Join(root, name));
            }
            else
            {
                files.Add(arg);
            }
        }
        return files;
    }

    private sealed class UsageException : Exception
    {
        public UsageException(string message) : base(message) { }
    }
}