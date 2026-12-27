using DxvkManager;

var root = Path.Combine(Path.GetTempPath(), "PrismTest-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
void Assert(bool condition, string message)
{
    if (!condition) throw new Exception(message);
    Console.WriteLine("PASS " + message);
}
try
{
    var folder = Path.Combine(root, "game");
    var packageFolder = Path.Combine(root, "package");
    Directory.CreateDirectory(folder);
    Directory.CreateDirectory(Path.Combine(packageFolder, "x64"));
    File.WriteAllText(Path.Combine(folder, "d3d11.dll"), "original");
    File.WriteAllText(Path.Combine(packageFolder, "x64", "d3d11.dll"), "replacement");
    File.WriteAllText(Path.Combine(packageFolder, "x64", "dxgi.dll"), "dxgi replacement");
    var game = new Game("Test", Path.Combine(folder, "game.exe"), "D3D11", "x64", false);
    var package = new Package("test", packageFolder, "");
    var store = new DxvkStore(Path.Combine(root, "store"));
    store.Install(game, package);
    Assert(File.ReadAllText(Path.Combine(folder, "d3d11.dll")) == "replacement", "DXVK copied to selected folder");
    Assert(store.Active(game) != null, "Installation record saved");
    bool blocked = false;
    try { store.Install(game, package); } catch (IOException) { blocked = true; }
    Assert(blocked, "Duplicate installation blocked");
    File.WriteAllText(Path.Combine(folder, "dxgi.dll"), "changed externally");
    blocked = false;
    try { store.Undo(game); } catch (IOException) { blocked = true; }
    Assert(blocked, "Restore refuses to overwrite externally modified files");
    File.WriteAllText(Path.Combine(folder, "dxgi.dll"), "dxgi replacement");
    store.Undo(game);
    Assert(File.ReadAllText(Path.Combine(folder, "d3d11.dll")) == "original", "Original file restored");
    Assert(!File.Exists(Path.Combine(folder, "dxgi.dll")), "Added file removed on restore");
    blocked = false;
    try { store.Install(game with { RiskFlag = true }, package); } catch (IOException) { blocked = true; }
    Assert(blocked, "Anti-cheat indicators block installation");
    Assert(GameScanner.Inspect(Path.Combine(root, "missing.exe")) == null, "Missing executable handled");
    if (args.Contains("--network"))
    {
        var latest = await store.DownloadLatest();
        Assert(File.Exists(Path.Combine(latest.Folder, "x64", "d3d11.dll")), "Official release downloaded and extracted");
        Console.WriteLine("Release: " + latest.Version);
    }
}
finally
{
    var full = Path.GetFullPath(root);
    var temp = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
    if (full.StartsWith(temp, StringComparison.OrdinalIgnoreCase) &&
        Path.GetFileName(full).StartsWith("PrismTest-", StringComparison.Ordinal))
        Directory.Delete(full, true);
}
