using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using GRLocalization;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;

namespace ExtraPages;

// Hints: replaces the game's hint text (in-match advice pop-ups and the meeting screen's two lists) with the lines in
// plugins/ExtraPages/assets/hints/hints.txt, or hints.<language>.txt (e.g. hints.fr.txt) when the game is set to another
// language; with no file for it, the game's own translated hints stay. Format (see the file's header): "Key: text", *words* = red, " / " = line break;
// the "#### ... ####" section says which table. Blank lines, REMOVE and NEW: keep the game's text for now.
// Mod role hints are "hint.<role>.N" lines in assets/lang (translated like the rest): for a player with that role, about
// half of the in-match pop-ups show one of them instead (the game has no pop-ups of its own for our roles).
[HarmonyPatch(typeof(global::ResourceManager))]
static class HintsPatch
{
    static readonly string Dir = Path.Combine(BepInEx.Paths.PluginPath, "ExtraPages", "assets", "hints");
    static string File_ => Path.Combine(Dir, Lang.Code == "en" ? "hints.txt" : $"hints.{Lang.Code}.txt");
    static Dictionary<(ELocalizeTable, string), string> texts;
    static string textsFor; // the language texts was read for
    static readonly HashSet<string> logged = new(); // pop-up keys already logged, so each shows in the log once

    static Dictionary<(ELocalizeTable, string), string> Texts
    {
        get
        {
            if (texts == null || textsFor != Lang.Code) { textsFor = Lang.Code; picked.Clear(); texts = Load(); }
            return texts;
        }
    }

    static Dictionary<(ELocalizeTable, string), string> Load()
    {
        var d = new Dictionary<(ELocalizeTable, string), string>();
        if (!File.Exists(File_)) return d;
        ELocalizeTable? table = null;
        foreach (var raw in File.ReadAllLines(File_))
        {
            var line = raw.Trim();
            if (line.StartsWith("####"))
                table = line.Contains("IN-MATCH") ? ELocalizeTable.AdviceText
                      : line.Contains("SUMMARY") ? ELocalizeTable.MeetingSummaryAdviceText
                      : line.Contains("PERSONAL") ? ELocalizeTable.MeetingPersonalAdviceText : null;
            var m = Regex.Match(line, @"^(Advice_\w+):\s*(.*)$");
            if (table == null || !m.Success) continue;
            var text = m.Groups[2].Value;
            if (text.Length == 0 || text == "REMOVE") continue;
            d[(table.Value, m.Groups[1].Value)] = Format(text);
        }
        Plugin.Logger.LogInfo($"Hints: {d.Count} lines from {File_}");
        return d;
    }

    static string Format(string text) => Regex.Replace(text, @"\*(.+?)\*", "<color=red>$1</color>").Replace(" / ", "<br>");

    // Formatted lines ({0} placeholders) keep the game's version: we don't fill placeholders in.
    static void Swap(ELocalizeTable table, string key, ref string result, bool formatted = false)
    {
        if (key == null) return;
        if (Texts.TryGetValue((table, key), out var t) && !(formatted && t.Contains('{'))) result = t;
        if (table == ELocalizeTable.AdviceText && RoleHint(key) is { } hint) result = hint;
        if (table == ELocalizeTable.AdviceText && logged.Add(key)) Plugin.Logger.LogInfo($"Hints: pop-up {key} shows \"{result}\"");
    }

    // Every other pop-up key (by hash) shows a role hint. Each such key gets the role's next hint in turn the first time
    // it's fetched and keeps it, so a pop-up whose text is fetched again doesn't change, but new pop-ups go through all hints.
    static readonly Dictionary<(string, string), string> picked = new(); // (role, key) -> its hint
    static int next;
    static string RoleHint(string key)
    {
        var name = CustomRole.Of(ShinigamiBehaviour.Me)?.TextKey;
        if (name == null) return null;
        var hints = Lang.List("hint." + name);
        if (hints.Length == 0) return null;
        if ((key.Aggregate(17, (a, c) => a * 31 + c) & 1) != 0) return null; // string.GetHashCode differs between runs
        if (!picked.TryGetValue((name, key), out var hint)) picked[(name, key)] = hint = Format(hints[next++ % hints.Length]);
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
