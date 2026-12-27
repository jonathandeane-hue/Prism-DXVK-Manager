using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace DxvkManager;

public partial class MainWindow : Window
{
    private readonly DxvkStore store = new();
    private readonly ObservableCollection<Game> games = [];
    private bool busy;
    private string page = "Library";
    private Game? Selected => GameList.SelectedItem as Game;

    public MainWindow()
    {
        InitializeComponent();
        if (Environment.GetCommandLineArgs().Contains("--preview-image"))
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = -10000;
            Top = -10000;
            ShowInTaskbar = false;
        }
        GameList.ItemsSource = games;
        ShowPage("Library");
    }
    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        var args = Environment.GetCommandLineArgs();
        if (args.Length == 3 && args[1] == "--preview-image")
        {
            await RenderPreview(args[2]);
            return;
        }
        UpdatePackage();
        RefreshActivity();
        _ = CheckVulkan();
        await Scan();
    }
    private async Task RenderPreview(string path)
    {
        try
        {
            games.Add(new Game("Aether Circuit · Aether", @"C:\Games\Aether Circuit\Aether.exe", "D3D11", "x64", false));
            games.Add(new Game("Neon Rally 2004 · Rally", @"C:\Games\Neon Rally 2004\Rally.exe", "D3D9", "x32", false));
            games.Add(new Game("Skyline Tactics · Skyline", @"C:\Games\Skyline Tactics\Skyline.exe", "D3D10", "x64", false));
            games.Add(new Game("Retro Frontier · Frontier", @"C:\Games\Retro Frontier\Frontier.exe", "D3D8", "x32", true));
            CountLabel.Text = games.Count.ToString();
            EmptyState.Visibility = Visibility.Collapsed;
            GameList.SelectedIndex = 0;
            StatusText.Text = "Preview · Illustrative game library";
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            var content = (FrameworkElement)Content;
            content.UpdateLayout();
            var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(
                (int)Math.Ceiling(content.ActualWidth), (int)Math.Ceiling(content.ActualHeight),
                96, 96, PixelFormats.Pbgra32);
            bitmap.Render(content);
            var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
            using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
            encoder.Save(file);
            Application.Current.Shutdown();
        }
        catch { Application.Current.Shutdown(1); }
    }
    private async Task CheckVulkan()
    {
        VulkanText.Text = await Task.Run(VulkanProbe.Check);
    }
    private void Navigate(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string target }) ShowPage(target);
    }
    private void ShowPage(string target)
    {
        page = target;
        LibraryPage.Visibility = target == "Library" ? Visibility.Visible : Visibility.Collapsed;
        ReleasesPage.Visibility = target == "Releases" ? Visibility.Visible : Visibility.Collapsed;
        ActivityPage.Visibility = target == "Activity" ? Visibility.Visible : Visibility.Collapsed;
        PageTitle.Text = target switch { "Library" => "Game library", "Releases" => "DXVK releases", _ => "Activity" };
        foreach (var b in new[] { LibraryNav, ReleasesNav, ActivityNav })
        {
            bool selected = (string)b.Tag == target;
            b.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(selected ? "#20394B" : "#11172A"));
            b.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(selected ? "#5CE6F2" : "#A9B6D0"));
        }
        if (target == "Releases") UpdatePackage();
        if (target == "Activity") RefreshActivity();
    }
    private void SetBusy(bool value, string status)
    {
        busy = value;
        ScanButton.IsEnabled = AddButton.IsEnabled = DownloadButton.IsEnabled = !value;
        StatusText.Text = status;
        UpdateDetails();
    }
    private async void ScanGames(object sender, RoutedEventArgs e) => await Scan();
    private async Task Scan()
    {
        if (busy) return;
        SetBusy(true, "Scanning Steam, GOG and saved folders…");
        var previous = Selected?.ExePath;
        try
        {
            var results = await Task.Run(() =>
            {
                var roots = GameScanner.DiscoverRoots().Concat(store.CustomFolders()).ToArray();
                return GameScanner.Scan(roots);
            });
            games.Clear();
            foreach (var game in results) games.Add(game);
            CountLabel.Text = games.Count.ToString();
            EmptyState.Visibility = games.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            GameList.SelectedItem = games.FirstOrDefault(g => g.ExePath.Equals(previous, StringComparison.OrdinalIgnoreCase)) ?? games.FirstOrDefault();
            store.Log($"Scan complete · {games.Count} Direct3D executables found");
            RefreshActivity();
            SetBusy(false, $"Scan complete · {games.Count} candidates found · Static detection may miss some games");
        }
        catch (Exception ex) { SetBusy(false, "Scan could not finish"); ShowError(ex); }
    }
    private async void AddFolder(object sender, RoutedEventArgs e)
    {
        if (busy) return;
        var dialog = new OpenFolderDialog { Title = "Choose a game folder or library folder", Multiselect = false };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            var root = dialog.FolderName;
            // Library folders are scanned recursively, up to the configured depth.
            store.SaveFolder(root);
            await Scan();
        }
        catch (Exception ex) { ShowError(ex); }
    }
    private void GameSelected(object sender, SelectionChangedEventArgs e)
    {
        if (IsInitialized) UpdateDetails();
    }
    private void UpdateDetails()
    {
        if (InstallButton == null) return;
        var game = Selected;
        if (game == null)
        {
            DetailName.Text = "Select a game";
            DetailInfo.Text = "Choose a game to inspect its graphics API and manage its DXVK files.";
            SafetyText.Text = "Existing files are backed up before installation.";
            InstallButton.IsEnabled = UndoButton.IsEnabled = FolderButton.IsEnabled = false;
            return;
        }
        var active = store.Active(game);
        DetailName.Text = game.Name;
        DetailInfo.Text = $"{game.Api}  ·  {game.Architecture}\n{game.ExePath}" +
            (active != null ? $"\nInstalled by Prism · {active.Value.Record.Version}" : "");
        SafetyText.Text = game.RiskFlag
            ? "Anti-cheat indicators found. Installation is blocked for this candidate."
            : "Existing files are backed up. Compatibility is not guaranteed.";
        InstallButton.IsEnabled = !busy && !game.RiskFlag && active == null;
        UndoButton.IsEnabled = !busy && active != null;
        FolderButton.IsEnabled = !busy;
    }
    private void UpdatePackage()
    {
        var package = store.Cached();
        VersionText.Text = package?.Version ?? "No package downloaded";
        ReleaseInfo.Text = package == null ? "Get the latest stable release to enable installation." : $"Cached locally · {package.Folder}";
    }
    private async void DownloadRelease(object sender, RoutedEventArgs e)
    {
        if (busy) return;
        SetBusy(true, "Downloading the official DXVK release…");
        try
        {
            var package = await store.DownloadLatest();
            UpdatePackage(); RefreshActivity();
            SetBusy(false, $"DXVK {package.Version} downloaded and ready");
        }
        catch (Exception ex) { SetBusy(false, "Download failed"); ShowError(ex); }
    }
    private async void Install(object sender, RoutedEventArgs e)
    {
        if (busy || Selected is not Game game || game.RiskFlag) return;
        var package = store.Cached();
        if (package == null)
        {
            ShowPage("Releases");
            StatusText.Text = "Download the official DXVK release first.";
            return;
        }
        var files = string.Join(", ", store.FilesFor(game));
        var result = MessageBox.Show(this,
            $"Install DXVK {package.Version} for {game.Name}?\n\nFolder:\n{game.Folder}\n\nFiles: {files}\n\nExisting files will be backed up. Close the game first. Some games may not work with DXVK.",
            "Confirm game installation", MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (result != MessageBoxResult.OK) return;
        SetBusy(true, "Backing up and installing DXVK…");
        try
        {
            await Task.Run(() => store.Install(game, package));
            RefreshActivity(); SetBusy(false, $"Installed DXVK {package.Version} · {game.Name}");
        }
        catch (Exception ex) { SetBusy(false, "Installation failed"); ShowError(ex); }
    }
    private async void Undo(object sender, RoutedEventArgs e)
    {
        if (busy || Selected is not Game game) return;
        if (MessageBox.Show(this, $"Restore the previous files for {game.Name}?\n\n{game.Folder}",
            "Restore game files", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        SetBusy(true, "Restoring previous files…");
        try
        {
            await Task.Run(() => store.Undo(game));
            RefreshActivity(); SetBusy(false, $"Restored previous files · {game.Name}");
        }
        catch (Exception ex) { SetBusy(false, "Restore failed"); ShowError(ex); }
    }
    private void OpenFolder(object sender, RoutedEventArgs e)
    {
        if (Selected is not Game game) return;
        try { Process.Start(new ProcessStartInfo(game.Folder) { UseShellExecute = true }); }
        catch (Exception ex) { ShowError(ex); }
    }
    private void RefreshActivity() => ActivityList.ItemsSource = store.Activity();
    private void ShowError(Exception ex) => MessageBox.Show(this, ex.Message, "Prism · Action could not finish", MessageBoxButton.OK, MessageBoxImage.Warning);
}
