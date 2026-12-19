using System;
using System.Collections.Generic;
using System.Linq;
using Game;
using HarmonyLib;
using Il2CppInterop.Runtime;
using LunaOutGame;
using UI;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ExtraPages;

// Adds a card for every CustomRole to the Training menu. Picking one starts training as its base role
// with that mod role switched on.
[HarmonyPatch(typeof(TrainingSelectUI))]
static class TrainingCard
{
    internal static CustomRole TrainingRole; // the mod role picked for the current training match, or null
    static readonly List<(CustomRole role, SelectRoleButton card)> cards = new();
    static TrainingSelectUI menu;
    static bool started;

    // Hooked on Show (runs on every open); Setup turned out not to be called after plugins load.
    [HarmonyPostfix, HarmonyPatch(nameof(TrainingSelectUI.Show))]
    static void AfterShow(TrainingSelectUI __instance)
    {
        try
        {
            Plugin.Logger.LogInfo($"Training menu opened ({__instance.rolePairList?.Count ?? -1} cards)");
            menu = __instance;
            started = false;
            if (cards.Count > 0) return; // menu already has our cards
            foreach (var role in CustomRole.TrainingCards)
            {
                var pair = role.FindBasePair(__instance.rolePairList);
                if (pair == null) { Plugin.Logger.LogWarning($"Training menu: no {role.BaseRole} card to copy for {role.Name}"); continue; }
                var (card, desc) = role.CloneCard(pair, (Action<ButtonBase>)(b => __instance.OnSelectedPlayerChange(b)));
                __instance.rolePairList.Add(new SelectRolePairObject(desc, card));
                __instance.buttons.Add(card);
                cards.Add((role, card));
                Plugin.Logger.LogInfo($"Training menu: {role.Name} card added");
            }
            __instance.RefreshButtonList();
            __instance.RefreshButtonNavigation();
        }
        catch (Exception e) { Plugin.Logger.LogError($"Training menu card failed: {e}"); }
    }

    // The game's localization components rewrite copied texts back to the base role; remove them from our copies.
    internal static void StripLocalizers(GameObject root)
    {
        foreach (var c in root.GetComponentsInChildren<Component>(true).ToArray())
            if (c != null && c.GetIl2CppType().FullName.Contains("Locali")) UnityEngine.Object.DestroyImmediate(c);
    }

    static (CustomRole role, SelectRoleButton card) Selected =>
        menu?.currentSelectedButton == null ? default : cards.FirstOrDefault(c => c.card != null && menu.currentSelectedButton.Pointer == c.card.Pointer);

    // The menu's own confirm input never reaches our copied cards, so we read E / left click / controller A ourselves.
    // Called every frame from ShinigamiBehaviour.Update.
    internal static void PollConfirm()
    {
        try
        {
            var (role, card) = Selected;
            if (started || role == null || !card.gameObject.activeInHierarchy) return;
            var keyboard = Keyboard.current; var mouse = Mouse.current;
            var pad = Gamepad.current;
            var pressedE = keyboard != null && keyboard.eKey.wasPressedThisFrame || pad != null && pad.buttonSouth.wasPressedThisFrame;
            // GetComponent, not a C# cast: under IL2CPP casting Transform to RectTransform throws.
            var clicked = mouse != null && mouse.leftButton.wasPressedThisFrame &&
                RectTransformUtility.RectangleContainsScreenPoint(card.GetComponent<RectTransform>(), mouse.position.ReadValue(), card.GetComponentInParent<Canvas>()?.worldCamera);
            if (!pressedE && !clicked) return;
            Plugin.Logger.LogInfo($"Training card confirmed by {(pressedE ? "E/A" : "click")}");
            started = true; // don't fire twice
            menu.StartTraining(card.AssignRoleData);
        }
        catch (Exception e) { Plugin.Logger.LogError($"Training card confirm failed: {e}"); menu = null; }
    }

    [HarmonyPrefix, HarmonyPatch(nameof(TrainingSelectUI.StartTraining))]
    static void BeforeStartTraining()
    {
        TrainingRole = Selected.role;
        Plugin.Logger.LogInfo($"Training started as {TrainingRole?.Name ?? "a normal role"}");
    }

    [HarmonyPostfix, HarmonyPatch(nameof(TrainingSelectUI.OnDestroy))]
    static void AfterDestroy() { cards.Clear(); menu = null; }
}
