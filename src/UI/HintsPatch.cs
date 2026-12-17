using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using GRLocalization;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;

namespace ExtraPages;

// Hints: replaces the game's hint text (in-match advice pop-ups and the meeting screen's two lists) with the lines in
// plugins/ExtraPages/assets/hints/hints.txt. Format (see the file's header): "Key: text", *words* = red, " / " = line break;
// the "#### ... ####" section says which table. Blank lines, REMOVE and NEW: keep the game's text for now.
// The MOD ROLE section holds "Hint: text" lines per mod role ("=== Role name ==="): for a player with that role, about
// half of the in-match pop-ups show one of them instead (the game has no pop-ups of its own for our roles).
[HarmonyPatch(typeof(global::ResourceManager))]
static class HintsPatch
{
    static readonly string File_ = Path.Combine(BepInEx.Paths.PluginPath, "ExtraPages", "assets", "hints", "hints.txt");
    static Dictionary<(ELocalizeTable, string), string> texts;
    static readonly Dictionary<string, List<string>> roleHints = new(); // role name -> its hints

    static Dictionary<(ELocalizeTable, string), string> Texts => texts ??= Load();

    static Dictionary<(ELocalizeTable, string), string> Load()
    {
        var d = new Dictionary<(ELocalizeTable, string), string>();
        if (!File.Exists(File_)) return d;
        ELocalizeTable? table = null;
        List<string> role = null; // set inside the MOD ROLE section
        var inRoles = false;
        foreach (var raw in File.ReadAllLines(File_))
        {
            var line = raw.Trim();
            if (line.StartsWith("####"))
            {
                inRoles = line.Contains("MOD ROLE");
                table = line.Contains("IN-MATCH") ? ELocalizeTable.AdviceText
                      : line.Contains("SUMMARY") ? ELocalizeTable.MeetingSummaryAdviceText
                      : line.Contains("PERSONAL") ? ELocalizeTable.MeetingPersonalAdviceText : null;
            }
            if (inRoles)
            {
                if (line.StartsWith("===")) roleHints[line.Trim('=', ' ')] = role = new List<string>();
                else if (role != null && line.StartsWith("Hint:") && line.Length > 5) role.Add(Format(line.Substring(5).Trim()));
                continue;
            }
            var m = Regex.Match(line, @"^(Advice_\w+):\s*(.*)$");
            if (table == null || !m.Success) continue;
            var text = m.Groups[2].Value;
            if (text.Length == 0 || text == "REMOVE") continue;
            d[(table.Value, m.Groups[1].Value)] = Format(text);
        }
        Plugin.Logger.LogInfo($"Hints: {d.Count} lines and {roleHints.Values.Sum(l => l.Count)} role hints from {File_}");
        return d;
    }

    static string Format(string text) => Regex.Replace(text, @"\*(.+?)\*", "<color=red>$1</color>").Replace(" / ", "<br>");

    // Formatted lines ({0} placeholders) keep the game's version: we don't fill placeholders in.
    static void Swap(ELocalizeTable table, string key, ref string result, bool formatted = false)
    {
        if (key == null) return;
        if (Texts.TryGetValue((table, key), out var t) && !(formatted && t.Contains('{'))) result = t;
        if (table == ELocalizeTable.AdviceText && RoleHint(key) is { } hint) result = hint;
    }

    // Every other pop-up key (by hash) shows a role hint. Each such key gets the role's next hint in turn the first time
    // it's fetched and keeps it, so a pop-up whose text is fetched again doesn't change, but new pop-ups go through all hints.
    static readonly Dictionary<(string, string), string> picked = new(); // (role, key) -> its hint
    static int next;
    static string RoleHint(string key)
    {
        var name = CustomRole.Of(ShinigamiBehaviour.Me)?.Name;
        if (name == null || !roleHints.TryGetValue(name, out var hints) || hints.Count == 0) return null;
        if ((key.Aggregate(17, (a, c) => a * 31 + c) & 1) != 0) return null; // string.GetHashCode differs between runs
        if (!picked.TryGetValue((name, key), out var hint)) picked[(name, key)] = hint = hints[next++ % hints.Count];
        return hint;
    }

    [HarmonyPostfix, HarmonyPatch(nameof(global::ResourceManager.GetText), typeof(ELocalizeTable), typeof(string), typeof(Il2CppReferenceArray<Il2CppSystem.Object>))]
    static void GetText(ELocalizeTable __0, string __1, ref string __result) => Swap(__0, __1, ref __result);

    [HarmonyPostfix, HarmonyPatch(nameof(global::ResourceManager.GetText), typeof(STextSetter))]
    static void GetTextSetter(STextSetter __0, ref string __result) => Swap(__0.Table, __0.Key, ref __result);

    [HarmonyPostfix, HarmonyPatch(nameof(global::ResourceManager.GetTextFormat), typeof(ELocalizeTable), typeof(string), typeof(Il2CppReferenceArray<Il2CppSystem.Object>))]
    static void GetTextFormat(ELocalizeTable __0, string __1, ref string __result) => Swap(__0, __1, ref __result, true);

    [HarmonyPostfix, HarmonyPatch(nameof(global::ResourceManager.GetTextFormat), typeof(STextSetter), typeof(Il2CppReferenceArray<Il2CppSystem.Object>))]
    static void GetTextFormatSetter(STextSetter __0, ref string __result) => Swap(__0.Table, __0.Key, ref __result, true);
}
