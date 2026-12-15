using System;
using System.Collections.Generic;
using System.Linq;
using Game;
using HarmonyLib;
using UI;

namespace ExtraPages;

// Adds a card for every CustomRole to multiplayer role selection (private rooms only).
// The card carries its base role's data, so choosing it makes you that base role in the game's eyes;
// the mod also records the pick, and the host's mod gives the mod role to a player who picked it.
[HarmonyPatch(typeof(SelectRoleContent))]
static class RoleSelectCard
{
    static readonly List<(CustomRole role, SelectRoleButton card)> cards = new();
    static SelectRoleContent content;

    [HarmonyPostfix, HarmonyPatch(nameof(SelectRoleContent.Setup))]
    static void AfterSetup(SelectRoleContent __instance)
    {
        try
        {
            cards.Clear();
            content = __instance;
            if (!ShinigamiBehaviour.InPrivateRoom) return; // public matches stay untouched
            Plugin.Logger.LogInfo($"Role selection opened ({__instance.selectPairList?.Count ?? -1} cards)");
            foreach (var role in CustomRole.Active)
            {
                var pair = role.FindBasePair(__instance.selectPairList);
                if (pair == null) { Plugin.Logger.LogWarning($"Role selection: no {role.BaseRole} card to copy for {role.Name}"); continue; }
                var (card, desc) = role.CloneCard(pair, (Action<ButtonBase>)(b => __instance.OnSelectedPlayerChange(b)));
                __instance.selectPairList.Add(new SelectRolePairObject(desc, card));
                __instance.buttons.Add(card);
                cards.Add((role, card));
                Plugin.Logger.LogInfo($"Role selection: {role.Name} card added");
            }
            if (cards.Count > 0) __instance.SetupLayout();
        }
        catch (Exception e) { Plugin.Logger.LogError($"Role selection card failed: {e}"); }
    }

    static CustomRole RoleOf(ButtonBase b) =>
        b == null ? null : cards.FirstOrDefault(c => c.card != null && c.card.Pointer == b.Pointer).role;

    // Logged to learn how this screen confirms a pick (the Training menu never passed our card's confirm on).
    [HarmonyPrefix, HarmonyPatch(nameof(SelectRoleContent.ButtonPressed))]
    static void BeforeButtonPressed(ButtonBase buttonPressed)
    {
        if (RoleOf(buttonPressed) is { } role) Plugin.Logger.LogInfo($"Role selection: {role.Name} card pressed");
    }

    // The pick is final here: record whether it was one of our cards.
    [HarmonyPrefix, HarmonyPatch(nameof(SelectRoleContent.DecideSelectRole))]
    static void BeforeDecide(SelectRoleContent __instance)
    {
        try
        {
            if (content == null || __instance.Pointer != content.Pointer || !ShinigamiBehaviour.InPrivateRoom) return;
            CustomRole.SetMyWish(RoleOf(__instance.CurrentSelectButton));
        }
        catch (Exception e) { Plugin.Logger.LogError($"Role selection decide failed: {e}"); }
    }

    [HarmonyPostfix, HarmonyPatch(nameof(SelectRoleContent.OnDestroy))]
    static void AfterDestroy() { cards.Clear(); content = null; }
}
