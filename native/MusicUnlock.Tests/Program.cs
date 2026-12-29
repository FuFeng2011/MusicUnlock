using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MusicUnlock.Core;

namespace MusicUnlock.Tests;

internal sealed class Fixture
{
    public string Id { get; set; } = "";
    public string Asset { get; set; } = "";
    public string SourceName { get; set; } = "";
    public string? ExpectedName { get; set; }
    public string? ExpectedExt { get; set; }
    public string? ExpectedKind { get; set; }
    public string? ExpectedSha256 { get; set; }
    public string? ExpectedCover { get; set; }
    public string? ExpectedError { get; set; }
    public bool RequiresQqDb { get; set; }
    public string? QqEkey { get; set; }
    public bool RequiresKugouDb { get; set; }
}

internal static class Program
{
    private static int _passed, _failed;

    private static int Main()
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        string fixtures = Path.Combine(AppContext.BaseDirectory, "Fixtures");
        string temp = Path.Combine(Path.GetTempPath(), "MusicUnlock.Tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            var manifest = JsonSerializer.Deserialize<List<Fixture>>(File.ReadAllText(Path.Combine(fixtures, "manifest.json")),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new();
            foreach (var item in manifest) Run(item.Id, () => VerifyFixture(item, fixtures, temp));
            Run("version-and-formats", VerifyMetadata);
            Run("no-overwrite-naming", () => VerifyNoOverwrite(manifest.First(x => x.Id == "kwm_0"), fixtures, temp));
            Run("corrupt-input-is-controlled-and-writes-nothing", () => VerifyCorrupt(temp));
        }
        finally
        {
            try { Directory.Delete(temp, true); } catch (Exception) { }
        }
        Console.WriteLine($"NATIVE TESTS: {_passed} passed, {_failed} failed");
        return _failed == 0 ? 0 : 1;
    }

    private static void VerifyFixture(Fixture item, string fixtures, string temp)
    {
        string outDir = Path.Combine(temp, item.Id);
        string asset = Path.Combine(fixtures, item.Asset);
        var options = new DecryptOptions(
            item.RequiresKugouDb ? Path.Combine(fixtures, "kgg_synthetic.db") : null,
            item.RequiresQqDb ? Path.Combine(fixtures, "qq_player_process_db") : null,
            item.QqEkey);
        byte[] data = File.ReadAllBytes(asset);
        if (!string.IsNullOrEmpty(item.ExpectedError))
        {
            try
            {
                MusicUnlockEngine.Convert(data, item.SourceName, outDir, true, options);
                throw new InvalidOperationException("expected a controlled failure");
            }
            catch (MusicUnlockException ex)
            {
                if (!ex.Message.Contains(item.ExpectedError, StringComparison.Ordinal)) throw new InvalidOperationException("wrong error: " + ex.Message);
            }
            if (Directory.Exists(outDir) && Directory.EnumerateFileSystemEntries(outDir).Any()) throw new InvalidOperationException("failure left output behind");
            return;
        }
        ConversionResult result = MusicUnlockEngine.Convert(data, item.SourceName, outDir, true, options);
        Equal(item.ExpectedName, result.Name, "name");
        Equal(item.ExpectedExt, result.Extension, "ext");
        Equal(item.ExpectedKind, result.Kind, "kind");
        Equal(item.ExpectedCover, result.Cover, "cover");
        if (!File.Exists(result.OutPath)) throw new InvalidOperationException("output file missing");
        string hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(result.OutPath))).ToLowerInvariant();
        Equal(item.ExpectedSha256, hash, "sha256");
        if (item.ExpectedCover is not null && !File.Exists(Path.Combine(outDir, item.ExpectedCover))) throw new InvalidOperationException("cover file missing");
    }

    private static void VerifyMetadata()
    {
        Equal("2.0.0", MusicUnlockEngine.Version, "version");
        Equal(39, MusicUnlockEngine.InputFormats.Count, "input formats");
        Equal(12, MusicUnlockEngine.OutputFormats.Count, "output formats");
        foreach (string ext in new[] { "ncm", "kgg", "mflac", "x3m", "qmcflac" })
            if (!MusicUnlockEngine.InputFormats.ContainsKey(ext)) throw new InvalidOperationException("missing input format " + ext);
        Equal("mflac", MusicUnlockEngine.InputExtension("song.mflac"), "plain extension");
        Equal("kgg", MusicUnlockEngine.InputExtension("song.kgg.flac"), "disguised suffix");
        Equal("", MusicUnlockEngine.InputExtension("notes.txt"), "unsupported extension");
    }

    private static void VerifyNoOverwrite(Fixture item, string fixtures, string temp)
    {
        string outDir = Path.Combine(temp, "duplicates");
        byte[] data = File.ReadAllBytes(Path.Combine(fixtures, item.Asset));
        var first = MusicUnlockEngine.Convert(data, item.SourceName, outDir);
        var second = MusicUnlockEngine.Convert(data, item.SourceName, outDir);
        Equal("song.flac", first.Name, "first name");
        Equal("song (2).flac", second.Name, "second name");
        if (SHA256.HashData(File.ReadAllBytes(first.OutPath)).SequenceEqual(SHA256.HashData(File.ReadAllBytes(second.OutPath))) is false) throw new InvalidOperationException("duplicate content differs");
    }

    private static void VerifyCorrupt(string temp)
    {
        string outDir = Path.Combine(temp, "corrupt");
        try
        {
            MusicUnlockEngine.Convert(new byte[] { 1, 2, 3 }, "broken.kgg", outDir);
            throw new InvalidOperationException("corrupt input unexpectedly succeeded");
        }
        catch (MusicUnlockException) { }
        if (Directory.Exists(outDir)) throw new InvalidOperationException("corrupt input created output folder");
    }

    private static void Run(string name, Action body)
    {
        try
        {
            body();
            _passed++;
            Console.WriteLine("[PASS] " + name);
        }
        catch (Exception ex)
        {
            _failed++;
            Console.WriteLine("[FAIL] " + name + " :: " + ex.Message);
        }
    }

    private static void Equal(object? expected, object? actual, string label)
    {
        if (!Equals(expected, actual)) throw new InvalidOperationException($"{label}: expected {expected ?? "null"}, got {actual ?? "null"}");
    }
}