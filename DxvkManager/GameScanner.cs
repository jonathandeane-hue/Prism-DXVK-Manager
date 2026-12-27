using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace DxvkManager;

public sealed record Game(string Name, string ExePath, string Api, string Architecture, bool RiskFlag)
{
    public string Folder => Path.GetDirectoryName(ExePath)!;
    public string Summary => $"{Api}  ·  {Architecture}" + (RiskFlag ? "  ·  Review required" : "");
}

public static class GameScanner
{
    private static readonly HashSet<string> Skip = new(StringComparer.OrdinalIgnoreCase)
    { "_CommonRedist", "redist", "redistributables", "support", "tools", "uninstall", "installer", "directx", "node_modules", ".git" };
    private static readonly string[] RiskNames = ["easyanticheat", "easy anti cheat", "battleye", "beservice", "vanguard", "xigncode", "nprotect", "gameguard", "eac_launcher", "start_protected_game"];

    public static IEnumerable<string> DiscoverRoots()
    {
        var steam = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            if (key?.GetValue("SteamPath") is string path) steam.Add(path);
        } catch (Exception) { }
        var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        if (!string.IsNullOrEmpty(pf)) steam.Add(Path.Combine(pf, "Steam"));
        var libraries = new HashSet<string>(steam, StringComparer.OrdinalIgnoreCase);
        foreach (var root in steam)
        {
            try
            {
                var vdf = Path.Combine(root, "steamapps", "libraryfolders.vdf");
                if (!File.Exists(vdf)) continue;
                foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s*\"([^\"]+)\"", RegexOptions.IgnoreCase))
                    libraries.Add(m.Groups[1].Value.Replace(@"\\", @"\"));
            } catch (Exception) { }
        }
        foreach (var lib in libraries)
            foreach (var dir in SafeDirectories(Path.Combine(lib, "steamapps", "common"))) yield return dir;
        foreach (var view in new[] { RegistryView.Registry32, RegistryView.Registry64 })
        {
            var paths = new List<string>();
            try
            {
                using var hive = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                using var games = hive.OpenSubKey(@"SOFTWARE\GOG.com\Games");
                if (games != null)
                    foreach (var name in games.GetSubKeyNames())
                    {
                        using var game = games.OpenSubKey(name);
                        if (game?.GetValue("path") is string path && Directory.Exists(path)) paths.Add(path);
                    }
            } catch (Exception) { }
            foreach (var path in paths) yield return path;
        }
    }

    public static List<Game> Scan(IEnumerable<string> roots)
    {
        var found = new Dictionary<string, Game>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in roots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!Directory.Exists(root) || IsReparse(root)) continue;
            bool risk = HasRisk(root);
            var candidates = new List<Game>();
            var queue = new Queue<(string Path, int Depth)>();
            queue.Enqueue((root, 0));
            int visited = 0;
            while (queue.Count > 0 && visited++ < 3000)
            {
                var (dir, depth) = queue.Dequeue();
                risk |= HasRisk(dir);
                foreach (var exe in SafeFiles(dir, "*.exe"))
                {
                    var stem = Path.GetFileNameWithoutExtension(exe);
                    if (new[] { "unins", "test", "editor", "tool", "server", "crash", "setup", "launcher" }
                        .Any(word => stem.Contains(word, StringComparison.OrdinalIgnoreCase)) ||
                        stem.StartsWith("GUI", StringComparison.OrdinalIgnoreCase)) continue;
                    var info = Inspect(exe);
                    if (info is null) continue;
                    var name = new DirectoryInfo(root).Name + " · " + stem;
                    candidates.Add(new Game(name, exe, info.Value.Api, info.Value.Arch, false));
                }
                if (depth >= 4) continue;
                foreach (var sub in SafeDirectories(dir))
                    if (!Skip.Contains(Path.GetFileName(sub)) && !IsReparse(sub)) queue.Enqueue((sub, depth + 1));
            }
            foreach (var candidate in candidates)
                found[candidate.ExePath] = candidate with { RiskFlag = risk };
        }
        return found.Values.OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static (string Api, string Arch)? Inspect(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            using var pe = new PEReader(stream);
            var headers = pe.PEHeaders;
            var header = headers.PEHeader;
            if (header == null || header.ImportTableDirectory.RelativeVirtualAddress == 0 || pe.HasMetadata) return null;
            var arch = headers.CoffHeader.Machine switch { Machine.I386 => "x32", Machine.Amd64 => "x64", _ => null };
            if (arch == null) return null;
            var reader = pe.GetSectionData(header.ImportTableDirectory.RelativeVirtualAddress).GetReader();
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < 2048 && reader.RemainingBytes >= 20; i++)
            {
                int original = reader.ReadInt32(), time = reader.ReadInt32(), chain = reader.ReadInt32();
                int nameRva = reader.ReadInt32(), thunk = reader.ReadInt32();
                if ((original | time | chain | nameRva | thunk) == 0) break;
                if (nameRva <= 0) continue;
                try
                {
                    var nameReader = pe.GetSectionData(nameRva).GetReader();
                    var bytes = new List<byte>();
                    while (nameReader.RemainingBytes > 0 && bytes.Count < 256)
                    { var b = nameReader.ReadByte(); if (b == 0) break; bytes.Add(b); }
                    names.Add(Encoding.ASCII.GetString(bytes.ToArray()));
                } catch (BadImageFormatException) { }
            }
            string? api = names.Contains("d3d11.dll") ? "D3D11" :
                names.Contains("d3d10.dll") || names.Contains("d3d10_1.dll") || names.Contains("d3d10core.dll") ? "D3D10" :
                names.Contains("d3d9.dll") ? "D3D9" : names.Contains("d3d8.dll") ? "D3D8" : null;
            return api == null ? null : (api, arch);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or BadImageFormatException or ArgumentException or InvalidOperationException) { return null; }
    }

    private static bool HasRisk(string dir) =>
        SafeFiles(dir, "*").Concat(SafeDirectories(dir)).Any(p =>
            RiskNames.Any(n => Path.GetFileName(p).Contains(n, StringComparison.OrdinalIgnoreCase)));
    public static bool IsReparse(string path)
    { try { return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0; } catch { return true; } }
    private static string[] SafeDirectories(string path)
    { try { return Directory.GetDirectories(path); } catch { return []; } }
    private static string[] SafeFiles(string path, string pattern)
    { try { return Directory.GetFiles(path, pattern); } catch { return []; } }
}
