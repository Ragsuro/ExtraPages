using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ExtraPages;

// Player-facing text, read from plugins/ExtraPages/assets/lang/<language>.txt for the game's language setting
// (ja, en, fr, it, de, es, ko, zh_TW). en.txt has every line; another language's file needs only the lines it translates,
// the rest stay English. Format: "key = text", "#" starts a comment, "\n" is a line break, {0} {1} are filled in by the code.
static class Lang
{
    static readonly string Dir = Path.Combine(BepInEx.Paths.PluginPath, "ExtraPages", "assets", "lang");
    static Dictionary<string, string> en, current;
    static string code;
    internal static string Code => code ?? "en"; // the game's language: ja, en, fr, it, de, es, ko or zh_TW

    internal static string T(string key, params object[] args)
    {
        en ??= Read("en");
        var text = current != null && current.TryGetValue(key, out var t) ? t : en.TryGetValue(key, out var e) ? e : key;
        if (args.Length == 0) return text;
        try { return string.Format(text, args); }
        catch (System.FormatException) { Plugin.Logger.LogWarning($"Lang: bad {{}} placeholders in '{key}'"); return text; }
    }

    // English only, for the settings file: it's written before the game has loaded its language.
    internal static string En(string key, params object[] args) { var keep = current; current = null; try { return T(key, args); } finally { current = keep; } }

    // Numbered lines ("tip.1", "tip.2"...), in the current language where it has them.
    internal static string[] List(string prefix)
    {
        en ??= Read("en");
        return en.Keys.Where(k => k.StartsWith(prefix + ".")).Select(k => T(k)).ToArray();
    }

    // Once a second (ShinigamiBehaviour): follows a language change in the game's options.
    internal static void Refresh()
    {
        var now = ResourceManager.IsInstanced ? ResourceManager.Instance.CurrentLanguage.ToString() : "en";
        if (now == code) return;
        code = now;
        current = now == "en" ? null : Read(now);
        Plugin.Logger.LogInfo($"Lang: {now} ({current?.Count ?? 0} translated lines)");
    }

    static Dictionary<string, string> Read(string lang)
    {
        var map = new Dictionary<string, string>();
        var path = Path.Combine(Dir, lang + ".txt");
        if (!File.Exists(path)) { if (lang == "en") Plugin.Logger.LogWarning($"Lang: {path} is missing"); return map; }
        foreach (var raw in File.ReadAllLines(path))
        {
            var line = raw.Trim();
            var eq = line.IndexOf(" = ");
            if (line.Length == 0 || line[0] == '#' || eq < 0) continue;
            map[line[..eq].Trim()] = line[(eq + 3)..].Trim().Replace("\\n", "\n");
        }
        return map;
    }
}
