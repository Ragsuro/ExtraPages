using System;
using System.Collections.Generic;
using Game;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace ExtraPages;

// Christmas: from 24 to 27 December (this PC's date) Kira's role reads "Santa Claus" and every follower's "Santa's elf".
// Only the words change, and only where the game already shows someone's role, so nobody learns a role early.
static class Christmas
{
    internal static bool Paused; // while set, roles keep the game's names

    internal static bool On => !Paused && DateTime.Now is { Month: 12, Day: >= 24 and <= 27 } && ShinigamiBehaviour.InPrivateRoom;

    // The role's Christmas name, or null when it keeps its own.
    internal static string Name(EPlayerRoleDetail role)
    {
        var key = role is EPlayerRoleDetail.Killer or EPlayerRoleDetail.Killer_2 ? "christmas.kira"
                : role is EPlayerRoleDetail.KillerHelp or EPlayerRoleDetail.KillerHelp_2 ? "christmas.follower" : null;
        if (key == null || !On) return null;
        var name = Lang.T(key);
        return name == key ? null : name; // no such line: a new DLL next to older text files
    }

    internal static string GameName(EPlayerRoleDetail role)
    {
        Paused = true;
        try { return RoleNameUtils.GetRoleNameByRoleDetail(role, true); }
        finally { Paused = false; }
    }

    // Swaps what's inside the text's color tag, or the whole text if it has none.
    internal static string Put(string text, string name)
    {
        var tag = text.IndexOf("<color", StringComparison.Ordinal);
        if (tag < 0) return name;
        int start = text.IndexOf('>', tag) + 1, end = text.IndexOf("</color>", start, StringComparison.Ordinal);
        return end < 0 ? text : text[..start] + name + text[end..];
    }
}

// Name tags, meeting plates, reveals and the results all ask here for the name of the role they show. For a faked reveal
// that is the faked role, so the swap can't give the real one away.
[HarmonyPatch(typeof(RoleNameUtils), nameof(RoleNameUtils.GetRoleNameByRoleDetail))]
static class ChristmasNamePatch
{
    static void Postfix(EPlayerRoleDetail roleDetail, ref string __result)
    {
        if (!string.IsNullOrEmpty(__result) && Christmas.Name(roleDetail) is { } name) __result = Christmas.Put(__result, name);
    }
}

// The role guide (meetings, lobby) explains the roles to everyone, so it keeps the game's names.
[HarmonyPatch(typeof(MeetingRoleManualText), nameof(MeetingRoleManualText.SetupTitle))]
static class ChristmasGuidePatch
{
    static void Prefix() => Christmas.Paused = true;
    static void Finalizer() => Christmas.Paused = false;
}

// Cutscenes have the role written into the sentence instead: "You are Kira" and the partner's line in the intro, and
// "... was Kira." when Kira is arrested.
[HarmonyPatch(typeof(TimelineText), nameof(TimelineText.Refresh))]
static class ChristmasCutscenePatch
{
    class Line { public TMP_Text Label; public Func<string, string> Swap; public string Written; public float Until; }
    static readonly List<Line> lines = new();

    static void Postfix(TimelineText __instance, string timelineKey, int conditionalType1)
    {
        TMP_Text label = __instance.textMesh;
        if (label == null) return;
        lines.RemoveAll(l => l.Label == null || l.Label.Pointer == label.Pointer);
        if (!Christmas.On) return;
        var mine = (EPlayerRoleDetail)conditionalType1; // for the intro's lines the game passes this player's role
        Func<string, string> swap = __instance.ConditionalTextType switch
        {
            TimelineText.EConditionalTextTypes.RoleDecision_Role when Christmas.Name(mine) is { } name => text => Christmas.Put(text, name),
            // Kira's partner is a follower, and a follower's is Kira.
            TimelineText.EConditionalTextTypes.RoleDecision_Partner when mine is EPlayerRoleDetail.Killer or EPlayerRoleDetail.Killer_2
                => text => Swap(text, true, EPlayerRoleDetail.KillerHelp, EPlayerRoleDetail.KillerHelp_2),
            TimelineText.EConditionalTextTypes.RoleDecision_Partner when mine is EPlayerRoleDetail.KillerHelp or EPlayerRoleDetail.KillerHelp_2
                => text => Swap(text, true, EPlayerRoleDetail.Killer, EPlayerRoleDetail.Killer_2),
            TimelineText.EConditionalTextTypes.Imprison when timelineKey == TimelineKeys.ArrestKiller
                => text => Swap(text, false, EPlayerRoleDetail.Killer),
            _ => null
        };
        // The game fills the text in after this, and again when the line appears, so the line is watched for a while.
        if (swap != null) lines.Add(new Line { Label = label, Swap = swap, Until = Time.time + 60f });
    }

    // Only where the role is, since a player's name can say Kira too: at the start of the partner's line ("Kira Follower
    // <name>"), or the last one in the arrest's ("<name> was Kira.").
    static string Swap(string text, bool atStart, params EPlayerRoleDetail[] roles)
    {
        foreach (var role in roles)
        {
            string name = Christmas.GameName(role), shown = Christmas.Name(role);
            if (string.IsNullOrEmpty(name) || shown == null) continue;
            var at = !atStart ? text.LastIndexOf(name, StringComparison.Ordinal) : text.StartsWith(name, StringComparison.Ordinal) ? 0 : -1;
            if (at >= 0) return text[..at] + shown + text[(at + name.Length)..];
        }
        return text;
    }

    // Every frame, from ShinigamiBehaviour.LateUpdate: after the game writes the text, before it's drawn.
    internal static void Tick()
    {
        if (lines.Count == 0) return;
        try
        {
            lines.RemoveAll(l => l.Label == null || Time.time > l.Until);
            foreach (var l in lines)
            {
                var text = l.Label.text;
                if (!string.IsNullOrEmpty(text) && text != l.Written) l.Label.text = l.Written = l.Swap(text);
            }
        }
        catch (Exception e) { Plugin.Logger.LogError($"Christmas text failed: {e}"); lines.Clear(); }
    }
}
