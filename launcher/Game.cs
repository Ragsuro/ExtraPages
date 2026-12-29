using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace ExtraPagesLauncher;

// Everything the launcher does to the game folder: find it, read the installed mod version, install or update from the
// latest GitHub release, uninstall, and start the game through Steam. No UI here (that's Launcher.cs).
static class Game
{
    const string AppId = "2213190";
    const string Folder = "DEATH NOTE Killer Within";
    const string Exe = "DEATH NOTE Killer Within.exe";
    const string Repo = "Ragsuro/ExtraPages";
    const string Asset = "ExtraPages.zip"; // the release file the launcher downloads
    // What the mod zip puts in the game folder (README's uninstall list).
    static readonly string[] ModDirs = { "BepInEx", "dotnet" };
    static readonly string[] ModFiles = { "winhttp.dll", "doorstop_config.ini", ".doorstop_version", "changelog.txt" };
    // Steam on Linux runs the game through Proton, which only loads BepInEx's winhttp.dll with this launch option.
    internal const string LinuxLaunchOptions = "WINEDLLOVERRIDES=\"winhttp=n,b\" %command%";

    static readonly HttpClient http = new() { DefaultRequestHeaders = { { "User-Agent", "ExtraPagesLauncher" } } };

    internal static string Dir; // the game folder, or null when not found

    internal static bool IsGameDir(string dir) => dir != null && File.Exists(Path.Combine(dir, Exe));
    static string ModDll => Path.Combine(Dir, "BepInEx", "plugins", "ExtraPages.dll");
    internal static bool Installed => Dir != null && File.Exists(ModDll);
    internal static string LogFile => Path.Combine(Dir, "BepInEx", "LogOutput.log");

    internal static string MusicDir => Path.Combine(Dir, "BepInEx", "plugins", "ExtraPages", "assets", "music"); // the player's own files

    // Written by Install: releases built before the DLL carried its version (v0.2.0 and older) are known only by this.
    static string InstalledReleaseFile => Path.Combine(Dir, "BepInEx", "plugins", "ExtraPages", "installed-release.txt");

    // The mod's Plugin.Version, stamped into the DLL's product version by ExtraPages.csproj; for older DLLs, the release
    // the launcher last installed. Null when neither is known.
    internal static string InstalledVersion()
    {
        if (!Installed) return null;
        var v = FileVersionInfo.GetVersionInfo(ModDll).ProductVersion;
        if (!string.IsNullOrWhiteSpace(v) && !v.StartsWith("1.0.0")) return v; // 1.0.0 = the SDK default: not stamped
        return File.Exists(InstalledReleaseFile) ? File.ReadAllText(InstalledReleaseFile).Trim() : null;
    }

    internal static string Find()
    {
        if (IsGameDir(Settings.GamePath)) return Settings.GamePath;
        foreach (var steam in SteamRoots())
            foreach (var lib in Libraries(steam))
            {
                var dir = Path.Combine(lib, "steamapps", "common", Folder);
                if (IsGameDir(dir)) return dir;
            }
        return null;
    }

    static IEnumerable<string> SteamRoots()
    {
        if (OperatingSystem.IsWindows())
        {
            if (Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) is string p) yield return p;
            yield return @"C:\Program Files (x86)\Steam";
        }
        else
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            yield return Path.Combine(home, ".steam", "steam");
            yield return Path.Combine(home, ".local", "share", "Steam");
            yield return Path.Combine(home, ".var", "app", "com.valvesoftware.Steam", ".local", "share", "Steam"); // Flatpak Steam
        }
    }

    // Steam's own list of the folders it installs games to.
    static IEnumerable<string> Libraries(string steam)
    {
        yield return steam;
        var vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
        if (!File.Exists(vdf)) yield break;
        foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
            yield return m.Groups[1].Value.Replace(@"\\", @"\");
    }

    static bool Running() =>
        Process.GetProcesses().Any(p => { try { return p.ProcessName.StartsWith("DEATH NOTE", StringComparison.OrdinalIgnoreCase); } catch { return false; } });

    internal record Release(string Version, string ZipUrl, bool Prerelease = false, DateTime Date = default,
        string LauncherUrl = null, string LauncherDigest = null); // this system's launcher, when the release has one

    // The latest release on GitHub (prereleases are skipped), or null when offline or there's none.
    internal static async Task<Release> Latest()
    {
        try
        {
            using var doc = JsonDocument.Parse(await http.GetStringAsync($"https://api.github.com/repos/{Repo}/releases/latest"));
            return Parse(doc.RootElement);
        }
        catch { return null; }
    }

    // Every release that has the mod zip, newest first (prereleases included), or null when offline.
    // shortcut: first 100 releases only, add paging if there are ever more.
    internal static async Task<List<Release>> All()
    {
        try
        {
            using var doc = JsonDocument.Parse(await http.GetStringAsync($"https://api.github.com/repos/{Repo}/releases?per_page=100"));
            return doc.RootElement.EnumerateArray().Select(Parse).Where(r => r != null).ToList();
        }
        catch { return null; }
    }

    static Release Parse(JsonElement r)
    {
        var zip = r.GetProperty("assets").EnumerateArray().FirstOrDefault(a => a.GetProperty("name").GetString() == Asset);
        if (zip.ValueKind == JsonValueKind.Undefined) return null;
        var launcher = r.GetProperty("assets").EnumerateArray().FirstOrDefault(a => a.GetProperty("name").GetString() == LauncherAsset);
        var has = launcher.ValueKind != JsonValueKind.Undefined;
        return new Release(r.GetProperty("tag_name").GetString().TrimStart('v'), zip.GetProperty("browser_download_url").GetString(),
            r.GetProperty("prerelease").GetBoolean(), r.TryGetProperty("published_at", out var d) && d.TryGetDateTime(out var t) ? t : default,
            has ? launcher.GetProperty("browser_download_url").GetString() : null,
            has && launcher.TryGetProperty("digest", out var digest) ? digest.GetString() : null);
    }

    // True when the release's number is higher than the installed one ("-dev" suffixes are ignored).
    internal static bool IsNewer(string release, string installed)
    {
        if (installed == null) return true;
        static Version Parse(string s) => Version.TryParse(s.Split('-')[0], out var v) ? v : new Version(0, 0);
        return Parse(release) > Parse(installed);
    }

    // Downloads the release zip and unpacks it over the game folder (the zip is laid out like the game folder).
    internal static async Task Install(Release release, IProgress<string> status)
    {
        if (Running()) throw new InvalidOperationException("Close the game first.");
        var tmp = Path.Combine(Path.GetTempPath(), $"ExtraPages-{Guid.NewGuid():N}.zip");
        try
        {
            status.Report($"Downloading v{release.Version}…");
            await using (var src = await http.GetStreamAsync(release.ZipUrl))
            await using (var dst = File.Create(tmp)) await src.CopyToAsync(dst);
            status.Report("Installing…");
            // The mod's own files go first, so switching to an older version leaves none of the newer one's. The player's music stays.
            var own = Path.Combine(Dir, "BepInEx", "plugins", "ExtraPages");
            var music = MusicDir + Path.DirectorySeparatorChar;
            if (Directory.Exists(own))
                foreach (var f in Directory.GetFiles(own, "*", SearchOption.AllDirectories))
                    if (!f.StartsWith(music, StringComparison.OrdinalIgnoreCase)) File.Delete(f);
            await Task.Run(() => ZipFile.ExtractToDirectory(tmp, Dir, overwriteFiles: true));
            File.WriteAllText(InstalledReleaseFile, release.Version);
        }
        finally { File.Delete(tmp); }
    }

    // ---- The launcher's own updates ----

    static string LauncherAsset => OperatingSystem.IsWindows() ? "ExtraPagesLauncher.exe" : "ExtraPagesLauncher-linux";
    static readonly string Me = Environment.ProcessPath;
    static readonly string MyVersion = typeof(Game).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0";

    // The newest release with a newer launcher, or null. Pre-releases are offered only to someone already on a pre-release launcher.
    internal static Release NewLauncher(List<Release> releases) => releases?
        .Where(r => r.LauncherUrl != null && (!r.Prerelease || MyVersion.Contains('-')) && Order(r.Version).CompareTo(Order(MyVersion)) > 0)
        .MaxBy(r => Order(r.Version));

    // 0.3.3-dev-9 < 0.3.3-dev-10 < 0.3.3
    static (Version, int) Order(string v)
    {
        var parts = v.Split('-');
        return (Version.TryParse(parts[0], out var number) ? number : new Version(0, 0),
            parts.Length == 1 ? int.MaxValue : int.TryParse(parts[^1], out var build) ? build : 0);
    }

    // Swaps this program's file for the new one and starts it; the caller then closes this one. A running program can't be
    // overwritten on Windows, but it can be renamed.
    internal static async Task UpdateLauncher(Release release, IProgress<string> status)
    {
        string fresh = Me + ".new", old = Me + ".old";
        try
        {
            status.Report($"Downloading launcher v{release.Version}…");
            await using (var src = await http.GetStreamAsync(release.LauncherUrl))
            await using (var dst = File.Create(fresh)) await src.CopyToAsync(dst);
            await using (var file = File.OpenRead(fresh))
                if (release.LauncherDigest != null && release.LauncherDigest != "sha256:" + Convert.ToHexStringLower(await SHA256.HashDataAsync(file)))
                    throw new InvalidDataException("The download was damaged. Try again.");
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(fresh, File.GetUnixFileMode(Me));
            File.Move(Me, old, true);
            try { File.Move(fresh, Me); }
            catch { File.Move(old, Me); throw; }
        }
        finally { File.Delete(fresh); }
        Process.Start(new ProcessStartInfo(Me) { UseShellExecute = false });
    }

    // The file the last update left behind. On Windows it can still be closing: then it goes at the next start.
    internal static void DeleteOldLauncher() { try { File.Delete(Me + ".old"); } catch { } }

    internal static void Uninstall()
    {
        if (Running()) throw new InvalidOperationException("Close the game first.");
        foreach (var d in ModDirs) { var p = Path.Combine(Dir, d); if (Directory.Exists(p)) Directory.Delete(p, true); }
        foreach (var f in ModFiles) { var p = Path.Combine(Dir, f); if (File.Exists(p)) File.Delete(p); }
    }

    internal static void Play() => Open($"steam://rungameid/{AppId}");

    // Opens a URL, file or folder with the system's default program.
    internal static void Open(string target)
    {
        if (OperatingSystem.IsWindows()) Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        else Process.Start("xdg-open", target);
    }
}

// The launcher's own preferences, in the user's config folder (AppData on Windows, ~/.config on Linux).
static class Settings
{
    static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ExtraPages");
    static string FilePath(string name) => Path.Combine(Dir, name);

    internal static bool ShowLauncher
    {
        get => !File.Exists(FilePath("hide-launcher"));
        set { Directory.CreateDirectory(Dir); if (value) File.Delete(FilePath("hide-launcher")); else File.WriteAllText(FilePath("hide-launcher"), ""); }
    }

    internal static string GamePath
    {
        get { var p = FilePath("game-path.txt"); return File.Exists(p) ? File.ReadAllText(p).Trim() : null; }
        set { Directory.CreateDirectory(Dir); File.WriteAllText(FilePath("game-path.txt"), value); }
    }
}
