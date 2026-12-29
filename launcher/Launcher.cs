using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;

namespace ExtraPagesLauncher;

// The launcher's window. Everything it does to the game folder is in Game.cs.

static class Program
{
    [STAThread]
    static void Main(string[] args) =>
        AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().StartWithClassicDesktopLifetime(args);
}

class App : Application
{
    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
        RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop) desktop.MainWindow = new MainWindow();
        base.OnFrameworkInitializationCompleted();
    }
}

// One screen, laid out like a game launcher: art behind, logo top left, menu bottom left, small links and the version
// bottom right.
class MainWindow : Window
{
    static readonly IBrush Red = new SolidColorBrush(Color.Parse("#C8102E"));
    static readonly IBrush Text = new SolidColorBrush(Color.Parse("#EEEEEE"));
    static readonly IBrush Muted = new SolidColorBrush(Color.Parse("#9A9A9A"));

    readonly StackPanel menu = new() { Spacing = 2, Margin = new Thickness(36, 0, 0, 30), VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Left };
    readonly StackPanel links = new() { Orientation = Orientation.Horizontal, Spacing = 14, HorizontalAlignment = HorizontalAlignment.Right };
    readonly StackPanel linuxNote = new() { Spacing = 4, IsVisible = false };
    readonly TextBlock status = new() { Foreground = Muted, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Right };
    Game.Release latest, newLauncher;
    System.Collections.Generic.List<Game.Release> releases; // every release
    bool busy, confirmUninstall, showVersions;
    DispatcherTimer autoPlay;

    public MainWindow()
    {
        Title = "Extra Pages";
        Width = 1200; Height = 560; CanResize = false; // close to the key art's wide shape, so L and Light both fit
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = new SolidColorBrush(Color.Parse("#0B0B0B"));
        if (Art("icon.png") is { } icon) Icon = new WindowIcon(icon); // title bar, and the taskbar on Linux
        Content = Build();
        PointerPressed += (_, _) => StopAutoPlay(); // any click keeps the launcher open
        Opened += async (_, _) => await Load();
    }

    // ---- Layout ----

    Control Build()
    {
        var root = new Grid();
        if (Art("background.png") is { } bg) root.Children.Add(new Image { Source = bg, Stretch = Stretch.UniformToFill });
        root.Children.Add(Shade(new RelativePoint(0, 0, RelativeUnit.Relative), new RelativePoint(1, 0, RelativeUnit.Relative), ("#F00B0B0B", 0), ("#A00B0B0B", 0.25), ("#000B0B0B", 0.5))); // left, behind the menu
        root.Children.Add(Shade(new RelativePoint(0, 0, RelativeUnit.Relative), new RelativePoint(0, 1, RelativeUnit.Relative), ("#000B0B0B", 0.55), ("#E00B0B0B", 1))); // bottom, behind the small text

        var title = new StackPanel { Margin = new Thickness(36, 28, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        if (Art("logo.png") is { } logo) title.Children.Add(new Image { Source = logo, Width = 340, HorizontalAlignment = HorizontalAlignment.Left });
        else title.Children.Add(new TextBlock { Text = "DEATH NOTE Killer Within", Foreground = Text, FontSize = 18 });
        title.Children.Add(new TextBlock { Text = "Extra Pages", Foreground = Red, FontSize = 30, FontWeight = FontWeight.SemiBold, Margin = new Thickness(4, 6, 0, 0) });
        root.Children.Add(title);
        root.Children.Add(menu);

        var show = new CheckBox { Content = "Show launcher", IsChecked = Settings.ShowLauncher, Foreground = Text, HorizontalAlignment = HorizontalAlignment.Right };
        show.IsCheckedChanged += (_, _) => Settings.ShowLauncher = show.IsChecked == true;
        var corner = new StackPanel { Spacing = 4, Margin = new Thickness(0, 0, 20, 14), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom };
        corner.Children.Add(linuxNote);
        corner.Children.Add(show);
        corner.Children.Add(links);
        corner.Children.Add(status);
        corner.Children.Add(new TextBlock { Text = "Unofficial fan mod, not affiliated with the game's makers.", Foreground = Muted, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Right });
        root.Children.Add(corner);
        return root;
    }

    static Border Shade(RelativePoint from, RelativePoint to, params (string color, double at)[] stops)
    {
        var brush = new LinearGradientBrush { StartPoint = from, EndPoint = to };
        foreach (var (color, at) in stops) brush.GradientStops.Add(new GradientStop(Color.Parse(color), at));
        return new Border { Background = brush };
    }

    static Bitmap Art(string name)
    {
        var uri = new Uri($"avares://ExtraPagesLauncher/art/{name}");
        return AssetLoader.Exists(uri) ? new Bitmap(AssetLoader.Open(uri)) : null;
    }

    static TextBlock Item(string text, Action click)
    {
        var t = new TextBlock { Text = text, Foreground = Text, FontSize = 26, FontWeight = FontWeight.SemiBold, Cursor = new Cursor(StandardCursorType.Hand) };
        t.PointerEntered += (_, _) => t.Foreground = Red;
        t.PointerExited += (_, _) => t.Foreground = Text;
        t.PointerPressed += (_, e) => { e.Handled = true; click(); };
        return t;
    }

    static TextBlock Link(string text, Action click)
    {
        var t = Item(text, click);
        t.FontSize = 12; t.FontWeight = FontWeight.Normal; t.Foreground = Muted;
        t.PointerExited += (_, _) => t.Foreground = Muted;
        return t;
    }

    void Say(string text) { status.Text = text; status.Foreground = Muted; }
    void Fail(string text) { status.Text = text; status.Foreground = Red; }

    // ---- State ----

    async Task Load()
    {
        Game.DeleteOldLauncher();
        Game.Dir = Game.Find();
        Refresh();
        if (Game.Dir == null) return;
        Say("Checking for updates…");
        latest = await Game.Latest();
        releases = await Game.All();
        newLauncher = Game.NewLauncher(releases);
        Refresh();
        // "Show launcher" off: start the game after a moment, unless there's something to install first.
        if (!Settings.ShowLauncher && Game.Installed && !UpdateReady && newLauncher == null)
        {
            Say("Starting the game… click anywhere to stay here.");
            autoPlay = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            autoPlay.Tick += (_, _) => { StopAutoPlay(); Play(); };
            autoPlay.Start();
        }
    }

    void StopAutoPlay() { if (autoPlay == null) return; autoPlay.Stop(); autoPlay = null; Refresh(); }

    bool UpdateReady => latest != null && Game.Installed && Game.IsNewer(latest.Version, Game.InstalledVersion());

    // Rebuilds the menu and links for the current state.
    void Refresh()
    {
        menu.Children.Clear(); links.Children.Clear();
        if (Game.Dir == null)
        {
            menu.Children.Add(Item("Find the game", async () => await PickFolder()));
            menu.Children.Add(Item("Quit", Close));
            Say("Game not found. Is it installed through Steam?");
            return;
        }
        if (showVersions) { Versions(); return; }
        menu.Children.Add(Item("Play", Play));
        if (!Game.Installed) menu.Children.Add(Item(latest == null ? "Install the mod" : $"Install the mod (v{latest.Version})", async () => await Install()));
        else if (UpdateReady) menu.Children.Add(Item($"Update to v{latest.Version}", async () => await Install()));
        if (newLauncher != null) menu.Children.Add(Item($"Update the launcher to v{newLauncher.Version}", async () => await UpdateLauncher()));
        menu.Children.Add(Item("Versions", async () => await OpenVersions()));
        menu.Children.Add(Item("Quit", Close));

        if (Game.Installed)
        {
            // Reinstalls the same version when Versions has loaded it, so a tester on a pre-release stays on it.
            links.Children.Add(Link("Repair", async () => await Install(releases?.Find(r => r.Version == Game.InstalledVersion()))));
            links.Children.Add(Link(confirmUninstall ? "Click again to uninstall (deletes your music too)" : "Uninstall", Uninstall));
            links.Children.Add(Link("Open log", () => Game.Open(Game.LogFile)));
            if (Directory.Exists(Game.MusicDir)) links.Children.Add(Link("Your music", () => Game.Open(Game.MusicDir))); // older versions of the mod have none
        }
        links.Children.Add(Link("Game folder", () => Game.Open(Game.Dir)));

        linuxNote.IsVisible = OperatingSystem.IsLinux() && Game.Installed;
        if (linuxNote.IsVisible && linuxNote.Children.Count == 0)
        {
            linuxNote.Children.Add(new TextBlock { Text = "Linux: in Steam, set the game's Launch Options to", Foreground = Muted, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Right });
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
            row.Children.Add(new TextBlock { Text = Game.LinuxLaunchOptions, Foreground = Text, FontFamily = new FontFamily("monospace"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(Link("Copy", async () => { await Clipboard.SetTextAsync(Game.LinuxLaunchOptions); Say("Copied."); }));
            linuxNote.Children.Add(row);
        }

        Say(!Game.Installed ? "Game found. The mod isn't installed." : $"Mod v{Game.InstalledVersion() ?? "(older build)"} · game found");
        if (newLauncher != null) Say(status.Text + " · a new launcher version is out");
    }

    // The Versions page: every release, newest first; clicking one installs it.
    void Versions()
    {
        var installed = Game.InstalledVersion();
        var list = new StackPanel { Spacing = 4 };
        foreach (var r in releases)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
            var name = Item($"v{r.Version}", async () => await Install(r));
            name.FontSize = 20;
            row.Children.Add(name);
            var info = r.Prerelease ? "Pre-release" : "Stable";
            if (r.Date != default) info += $" · {r.Date.ToLocalTime():yyyy-MM-dd}";
            if (r.Version == installed) info += " · installed";
            row.Children.Add(new TextBlock { Text = info, Foreground = r.Version == installed ? Red : Muted, FontSize = 13, VerticalAlignment = VerticalAlignment.Center });
            list.Children.Add(row);
        }
        menu.Children.Add(new ScrollViewer { Content = list, MaxHeight = 230, Margin = new Thickness(0, 0, 0, 10) });
        menu.Children.Add(Item("Back", () => { showVersions = false; Refresh(); }));
        Say(releases.Count == 0 ? "No releases yet." : "Pick a version to install it. Pre-releases are test builds and may have bugs.");
    }

    async Task OpenVersions()
    {
        if (busy) return;
        if (releases == null) { Say("Loading versions…"); releases = await Game.All(); }
        if (releases == null) { Fail("Couldn't reach GitHub. Check your connection and try again."); return; }
        showVersions = true;
        Refresh();
    }

    // ---- Actions ----

    void Play()
    {
        if (busy) return;
        try { Game.Play(); Close(); }
        catch (Exception e) { Fail("Couldn't start Steam: " + e.Message); }
    }

    // Installs the given release, or the latest stable one.
    async Task Install(Game.Release release = null)
    {
        if (busy) return;
        if (release == null) { latest ??= await Game.Latest(); release = latest; }
        if (release == null) { Fail("Couldn't reach GitHub. Check your connection and try again."); return; }
        busy = true;
        try
        {
            await Game.Install(release, new Progress<string>(Say));
            busy = false; confirmUninstall = false;
            Refresh();
            Say($"Installed v{release.Version}.");
        }
        catch (Exception e) { busy = false; Fail(e.Message); }
    }

    async Task UpdateLauncher()
    {
        if (busy) return;
        busy = true;
        try { await Game.UpdateLauncher(newLauncher, new Progress<string>(Say)); Close(); }
        catch (Exception e) { busy = false; Fail("Couldn't update the launcher: " + e.Message); }
    }

    void Uninstall()
    {
        if (busy) return;
        if (!confirmUninstall) { confirmUninstall = true; Refresh(); return; } // two clicks: it deletes BepInEx and every BepInEx mod
        try { Game.Uninstall(); confirmUninstall = false; Refresh(); Say("Uninstalled. The game is back to normal."); }
        catch (Exception e) { Fail(e.Message); }
    }

    async Task PickFolder()
    {
        var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Choose the DEATH NOTE Killer Within folder" });
        if (picked.Count == 0) return;
        var path = picked[0].TryGetLocalPath();
        if (!Game.IsGameDir(path)) { Fail("That folder doesn't have the game in it."); return; }
        Settings.GamePath = path;
        await Load();
    }
}
