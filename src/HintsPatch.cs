using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using GRLocalization;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;

namespace ExtraPages;

// Hints: replaces the game's hint text (in-match advice pop-ups and the meeting screen's two lists) with the lines in
// plugins/ExtraPages/assets/hints/hints.txt. Format (see the file's header): "Key: text", *words* = red, " / " = line break;
// the "#### ... ####" section says which table. Blank lines, REMOVE and NEW: keep the game's text for now.
[HarmonyPatch(typeof(global::ResourceManager))]
static class HintsPatch
{
    static readonly string File_ = Path.Combine(BepInEx.Paths.PluginPath, "ExtraPages", "assets", "hints", "hints.txt");
    static Dictionary<(ELocalizeTable, string), string> texts;

    static Dictionary<(ELocalizeTable, string), string> Texts => texts ??= Load();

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
            text = Regex.Replace(text, @"\*(.+?)\*", "<color=red>$1</color>").Replace(" / ", "<br>");
            d[(table.Value, m.Groups[1].Value)] = text;
        }
        Plugin.Logger.LogInfo($"Hints: {d.Count} lines from {File_}");
        return d;
    }

    // Formatted lines ({0} placeholders) keep the game's version: we don't fill placeholders in.
    static void Swap(ELocalizeTable table, string key, ref string result, bool formatted = false)
    {
        if (key != null && Texts.TryGetValue((table, key), out var t) && !(formatted && t.Contains('{'))) result = t;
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
