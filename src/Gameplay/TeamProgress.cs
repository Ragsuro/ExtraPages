using System.Collections.Generic;
using System.Linq;
using Game;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace ExtraPages;

// Separate multipliers for team progress, so a room can tune each source. The game has one per team, and it only counts
// what players earn themselves: Team L's is now the Task Multiplier, and Team Kira's the Criminal Kill Multiplier.

// Command Cards and joint investigations: whole levels for the team, which the game's multipliers never touch.
// One PC runs this for each reward and sends the result to everyone, so it's changed here, before it's sent.
[HarmonyPatch(typeof(PlayerGroup), nameof(PlayerGroup.AddGroupBaseLevel))]
static class TeamProgressPatch
{
    internal sealed class Source
    {
        internal BepInEx.Configuration.ConfigEntry<int> Setting; // tenths; bound in Plugin.Load, synced by RoomRoleSettings
        internal int Rest; // tenths left over: levels are whole numbers, so 1 level at x1.5 gives 1, then 2
    }
    internal static readonly Source KiraCards = new(), LCards = new(), Joint = new();

    static bool Prefix(PlayerGroup __instance, ref int level, ETaskType taskType)
    {
        if (!ShinigamiBehaviour.InPrivateRoom) return true;
        var source = __instance.GroupType == EPlayerGroupTypes.Killer ? KiraCards : taskType == ETaskType.DetectiveOrder ? Joint : LCards;
        if (source.Setting.Value == 10) return true;
        var tenths = level * source.Setting.Value + source.Rest;
        var before = level;
        level = Mathf.Min(tenths / 10, 100); // sent as one byte; a team wins at 100
        source.Rest = tenths % 10;
        Plugin.Logger.LogInfo($"Progress: {taskType} gives {level} instead of {before}");
        return level > 0;
    }

    internal static void ResetMatch() => KiraCards.Rest = LCards.Rest = Joint.Rest = 0;
}

// The game's texts for those rewards ("New World Progress Level increases by 10") show the number from its own data, so
// it's multiplied here too: on the card, while it runs, and when it ends. {0} is the levels in each of these texts.
[HarmonyPatch(typeof(ResourceManager), nameof(ResourceManager.GetText), typeof(GRLocalization.ELocalizeTable), typeof(string), typeof(Il2CppReferenceArray<Il2CppSystem.Object>))]
static class TeamProgressTextPatch
{
    static readonly Dictionary<string, TeamProgressPatch.Source> Texts = new()
    {
        ["Sabotage002_Detail"] = TeamProgressPatch.KiraCards, ["Sabotage003_Detail"] = TeamProgressPatch.KiraCards,
        ["Task_Hostage2"] = TeamProgressPatch.KiraCards, ["Task_Hostage3"] = TeamProgressPatch.KiraCards, ["Task_Hostage2_Fail"] = TeamProgressPatch.KiraCards,
        ["ForceToChasePC_Detail"] = TeamProgressPatch.KiraCards, ["ForceToChasePC_Fail"] = TeamProgressPatch.KiraCards,
        ["DetectiveCommand009_Detail"] = TeamProgressPatch.LCards, ["Task_InstallCamera_Content"] = TeamProgressPatch.LCards,
        ["Task_FakeKillDetective_Content_Killer"] = TeamProgressPatch.LCards, ["Task_FakeKillDetective_Success"] = TeamProgressPatch.LCards,
        ["Detective_Order_EXP"] = TeamProgressPatch.Joint,
    };

    static void Prefix(string keyName, ref Il2CppReferenceArray<Il2CppSystem.Object> args)
    {
        if (keyName == null || !Texts.TryGetValue(keyName, out var source) || source.Setting.Value == 10 || !ShinigamiBehaviour.InPrivateRoom) return;
        if (args == null || args.Length == 0 || Number(args[0]) is not { } level) return;
        var shown = args.ToArray(); // a copy: the caller may use its own again
        shown[0] = (level * source.Setting.Value / 10f).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
        args = shown;
    }

    // ToString() on a number the game passes as an object reads the wrong memory ("increases by 4809664"), so unbox it.
    static float? Number(Il2CppSystem.Object value)
    {
        if (value == null) return null;
        var type = IL2CPP.il2cpp_object_get_class(value.Pointer);
        if (type == Il2CppClassPointerStore<int>.NativeClassPtr) return value.Unbox<int>();
        if (type == Il2CppClassPointerStore<float>.NativeClassPtr) return value.Unbox<float>();
        return null; // the text keeps the game's own number
    }
}

// L's Enhance Investigation Power card gives no levels itself: it adds 25% to what Team L's players earn. L's Command Card
// multiplier scales that bonus.
[HarmonyPatch(typeof(TaskManager), nameof(TaskManager.GetEXPBuff))]
static class ProgressBoostCardPatch
{
    static void Postfix(ref float __result)
    {
        if (ShinigamiBehaviour.InPrivateRoom) __result = 1f + (__result - 1f) * TeamProgressPatch.LCards.Setting.Value / 10f;
    }
}

// Killing an investigator gives Team Kira a bit more than a criminal (4 against 3.4), so it has its own multiplier, used
// instead of the game's. KillPlayerDirect is Mello's shot, which counts for Team Kira too.
[HarmonyPatch(typeof(GameStateManager), nameof(GameStateManager.GetAdjustedExp))]
static class InvestigatorKillPatch
{
    internal static BepInEx.Configuration.ConfigEntry<int> Setting; // tenths, like the others

    static void Postfix(float baseExp, InGameExpType type, ref float __result)
    {
        if ((type is InGameExpType.KillPlayer or InGameExpType.KillPlayerDirect) && ShinigamiBehaviour.InPrivateRoom) __result = baseExp * Setting.Value / 10f;
    }
}
