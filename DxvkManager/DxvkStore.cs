using System.Formats.Tar;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DxvkManager;

public sealed record Package(string Version, string Folder, string NotesUrl);
public sealed record FileEntry(string Name, string? BackupName, string? OriginalHash, string InstalledHash);
public sealed record InstallRecord(string ExePath, string Version, DateTime Created, List<FileEntry> Files, bool Restored);

public sealed class DxvkStore
{
    private static readonly HttpClient Http = CreateClient();
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private static readonly HashSet<string> DllNames = new(StringComparer.OrdinalIgnoreCase)
        { "d3d8.dll", "d3d9.dll", "d3d10core.dll", "d3d11.dll", "dxgi.dll" };
    public string Root { get; }
    public DxvkStore(string? root = null) => Root = root ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PrismDxvkManager");
    private string Cache => Path.Combine(Root, "packages");
    private string Installs => Path.Combine(Root, "installs");
    private string LogFile => Path.Combine(Root, "activity.log");

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("PrismDxvkManager/1.0");
        return client;
    }

    public Package? Cached()
    {
        try
        {
            var file = Path.Combine(Cache, "current.json");
            if (!File.Exists(file)) return null;
            var p = JsonSerializer.Deserialize<Package>(File.ReadAllText(file));
            return p != null && Directory.Exists(p.Folder) &&
                Directory.Exists(Path.Combine(p.Folder, "x32")) && Directory.Exists(Path.Combine(p.Folder, "x64")) ? p : null;
        } catch { return null; }
    }

    public async Task<Package> DownloadLatest()
    {
        using var response = await Http.GetAsync("https://api.github.com/repos/doitsujin/dxvk/releases/latest");
        response.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = doc.RootElement;
        var version = root.GetProperty("tag_name").GetString() ?? throw new IOException("Missing release version.");
        if (!Regex.IsMatch(version, @"^v?[0-9][a-zA-Z0-9._-]{0,40}$")) throw new IOException("Unexpected release tag.");
        var asset = root.GetProperty("assets").EnumerateArray().FirstOrDefault(a =>
            (a.GetProperty("name").GetString() ?? "").EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase) &&
            !(a.GetProperty("name").GetString() ?? "").Contains("source", StringComparison.OrdinalIgnoreCase));
        if (asset.ValueKind == JsonValueKind.Undefined) throw new IOException("No DXVK archive in the latest release.");
        var url = asset.GetProperty("browser_download_url").GetString()!;
        if (!url.StartsWith("https://github.com/doitsujin/dxvk/releases/download/", StringComparison.Ordinal))
            throw new IOException("Unexpected download source.");
        var notes = root.GetProperty("html_url").GetString() ?? "https://github.com/doitsujin/dxvk/releases";
        using var archive = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
        archive.EnsureSuccessStatusCode();
        if (archive.Content.Headers.ContentLength > 150_000_000) throw new IOException("Archive is too large.");
        using var data = new MemoryStream();
        using (var input = await archive.Content.ReadAsStreamAsync())
        {
            var buf = new byte[81920];
            int n;
            while ((n = await input.ReadAsync(buf)) > 0)
            {
                if (data.Length + n > 150_000_000) throw new IOException("Archive is too large.");
                data.Write(buf, 0, n);
            }
        }
        if (asset.TryGetProperty("digest", out var digest) && digest.ValueKind == JsonValueKind.String &&
            digest.GetString() is string expected && expected.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) &&
            !Convert.ToHexString(SHA256.HashData(data.ToArray())).Equals(expected[7..], StringComparison.OrdinalIgnoreCase))
            throw new IOException("The archive checksum did not match GitHub's digest.");
        Directory.CreateDirectory(Cache);
        var folder = Path.Combine(Cache, version + "-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(Path.Combine(folder, "x32"));
        Directory.CreateDirectory(Path.Combine(folder, "x64"));
        data.Position = 0;
        using (var gzip = new GZipStream(data, CompressionMode.Decompress, true))
        using (var tar = new TarReader(gzip))
        {
            TarEntry? entry;
            while ((entry = tar.GetNextEntry()) != null)
            {
                var parts = entry.Name.Replace('\\', '/').Split('/');
                if (parts.Length < 2 || entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile)) continue;
                var arch = parts[^2]; var name = parts[^1];
                if (arch is not ("x32" or "x64") || !DllNames.Contains(name) || entry.Length > 80_000_000 || entry.DataStream == null) continue;
                using var output = new FileStream(Path.Combine(folder, arch, name), FileMode.CreateNew, FileAccess.Write);
                entry.DataStream.CopyTo(output);
            }
        }
        foreach (var arch in new[] { "x32", "x64" })
            if (!File.Exists(Path.Combine(folder, arch, "d3d9.dll")) ||
                !File.Exists(Path.Combine(folder, arch, "d3d11.dll")) ||
                !File.Exists(Path.Combine(folder, arch, "dxgi.dll")))
                throw new IOException("The archive is missing required DXVK files.");
        var package = new Package(version, folder, notes);
        WriteJson(Path.Combine(Cache, "current.json"), package);
        Log($"Downloaded DXVK {version}");
        return package;
    }

    private static string[] Required(string api) => api switch
    {
        "D3D8" => ["d3d8.dll", "d3d9.dll"],
        "D3D9" => ["d3d9.dll"],
        "D3D10" => ["d3d10core.dll", "d3d11.dll", "dxgi.dll"],
        "D3D11" => ["d3d11.dll", "dxgi.dll"],
        _ => throw new IOException("Unsupported graphics API.")
    };
    public string[] FilesFor(Game game) => Required(game.Api);
    private static string Hash(string path)
    { using var file = File.OpenRead(path); return Convert.ToHexString(SHA256.HashData(file)); }
    private static void CopyAtomically(string source, string target)
    {
        var temp = target + ".prism-" + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.Copy(source, temp, false);
            File.Move(temp, target, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
    private static void WriteJson<T>(string path, T value)
    {
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(value, Json));
        File.Move(temp, path, true);
    }
    private static void CheckFolder(string folder)
    {
        var dir = new DirectoryInfo(Path.GetFullPath(folder));
        while (dir != null)
        {
            if (GameScanner.IsReparse(dir.FullName)) throw new IOException("Linked folders are not supported for installation.");
            dir = dir.Parent;
        }
        if (!Directory.Exists(folder)) throw new DirectoryNotFoundException(folder);
        if (Path.GetFullPath(folder).StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows) + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase)) throw new IOException("Windows system folders are off limits.");
    }
    private static void CheckFile(string path)
    {
        if (File.Exists(path) && GameScanner.IsReparse(path)) throw new IOException("Linked files are not supported.");
    }
    public (string Folder, InstallRecord Record)? Active(Game game)
    {
        if (!Directory.Exists(Installs)) return null;
        foreach (var dir in Directory.GetDirectories(Installs))
        {
            try
            {
                var file = Path.Combine(dir, "record.json");
                if (!File.Exists(file)) continue;
                var rec = JsonSerializer.Deserialize<InstallRecord>(File.ReadAllText(file));
                if (rec != null && !rec.Restored && string.Equals(Path.GetDirectoryName(rec.ExePath), game.Folder, StringComparison.OrdinalIgnoreCase))
                    return (dir, rec);
            } catch (Exception) { }
        }
        return null;
    }
    public void Install(Game game, Package package)
    {
        if (game.RiskFlag) throw new IOException("This game has anti-cheat indicators. Installation is blocked.");
        if (Active(game) != null) throw new IOException("Restore the previous installation before installing again.");
        CheckFolder(game.Folder);
        var names = Required(game.Api);
        var source = Path.Combine(package.Folder, game.Architecture);
        foreach (var name in names)
        {
            if (!File.Exists(Path.Combine(source, name))) throw new IOException($"Package is missing {name}.");
            CheckFile(Path.Combine(game.Folder, name));
        }
        var backup = Path.Combine(Installs, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(backup);
        var files = new List<FileEntry>();
        foreach (var name in names)
        {
            var target = Path.Combine(game.Folder, name);
            string? backupName = null, originalHash = null;
            if (File.Exists(target))
            {
                backupName = name + ".bak";
                originalHash = Hash(target);
                File.Copy(target, Path.Combine(backup, backupName), false);
            }
            files.Add(new FileEntry(name, backupName, originalHash, Hash(Path.Combine(source, name))));
        }
        var record = new InstallRecord(game.ExePath, package.Version, DateTime.UtcNow, files, false);
        WriteJson(Path.Combine(backup, "record.json"), record);
        try
        {
            foreach (var file in files)
                CopyAtomically(Path.Combine(source, file.Name), Path.Combine(game.Folder, file.Name));
            Log($"Installed {package.Version} · {game.Name}");
        }
        catch
        {
            Restore(backup, record);
            throw;
        }
    }
    public void Undo(Game game)
    {
        var active = Active(game) ?? throw new IOException("No saved installation was found.");
        Restore(active.Folder, active.Record);
        Log($"Restored previous files · {game.Name}");
    }
    private static void Restore(string backup, InstallRecord record)
    {
        var folder = Path.GetDirectoryName(record.ExePath)!;
        CheckFolder(folder);
        // Refuse to overwrite changes made after installation.
        foreach (var file in record.Files)
        {
            if (!DllNames.Contains(file.Name)) throw new IOException("Invalid backup record.");
            var target = Path.Combine(folder, file.Name);
            CheckFile(target);
            if (File.Exists(target))
            {
                var hash = Hash(target);
                if (hash != file.InstalledHash && hash != file.OriginalHash)
                    throw new IOException($"{file.Name} changed since installation. Restore it manually from {backup}.");
            }
            if (file.BackupName != null &&
                (file.BackupName != file.Name + ".bak" || !File.Exists(Path.Combine(backup, file.BackupName)) ||
                 Hash(Path.Combine(backup, file.BackupName)) != file.OriginalHash))
                throw new IOException("A backup file is missing or has changed.");
        }
        foreach (var file in record.Files)
        {
            var target = Path.Combine(folder, file.Name);
            if (file.BackupName != null) CopyAtomically(Path.Combine(backup, file.BackupName), target);
            else if (File.Exists(target)) File.Delete(target);
        }
        WriteJson(Path.Combine(backup, "record.json"), record with { Restored = true });
    }
    public void Log(string message)
    {
        Directory.CreateDirectory(Root);
        File.AppendAllText(LogFile, $"{DateTime.Now:yyyy-MM-dd HH:mm}  ·  {message}{Environment.NewLine}");
    }
    public string[] Activity()
    {
        try { return File.Exists(LogFile) ? File.ReadAllLines(LogFile).Reverse().Take(200).ToArray() : []; }
        catch { return []; }
    }
    public string[] CustomFolders()
    {
        try { return JsonSerializer.Deserialize<string[]>(File.ReadAllText(Path.Combine(Root, "folders.json"))) ?? []; }
        catch { return []; }
    }
    public void SaveFolder(string folder)
    {
        Directory.CreateDirectory(Root);
        WriteJson(Path.Combine(Root, "folders.json"), CustomFolders().Append(folder).Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
    }
}
