using System;
using System.Linq;
using Game;
using HarmonyLib;
using Il2CppInterop.Runtime;
using LunaOutGame;
using TMPro;
using UI;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;

namespace ExtraPages;

// Adds a "Shinigami Eyes" card to the training role menu by cloning the Investigator card.
// Picking it starts training as an Investigator with the Shinigami flag set.
[HarmonyPatch(typeof(TrainingSelectUI))]
static class TrainingCard
{
    const string Description = "An Investigator with the eyes of a Shinigami. Look at a player and press the Eyes key to reveal their true role. Recharges after use.";
    internal static bool TrainingAsShinigami; // read by ShinigamiBehaviour in offline matches
    static SelectRoleButton card;
    static SelectRoleDescription desc;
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
            if (card != null) return; // menu already has our card
            var pair = __instance.rolePairList.ToArray().FirstOrDefault(p => p.RoleType == EPlayerRoleDetail.Investigator && !p.IsRandom);
            if (pair == null) { Plugin.Logger.LogWarning("Training menu: no Investigator card to copy"); return; }

            var src = pair.Button;
            card = UnityEngine.Object.Instantiate(src.gameObject, src.transform.parent).GetComponent<SelectRoleButton>();
            card.name = "ShinigamiEyesCard";
            card.transform.SetSiblingIndex(src.transform.GetSiblingIndex() + 1);
            card.Initialize(false);
            card.Setup(new SelectRoleButtonData(src.AssignRoleData, false, 1));
            // Instantiate copies only serialized fields; the runtime "can be clicked" flags must be set again.
            card.SetInteractAll();
            card.SetInteractable(true);
            card.SetInteractByMenu(true);
            card.SetNavigatable(true);
            card.ChangeState(SelectRoleButtonState.Decidable);
            card.interactable = true;
            StripLocalizers(card.gameObject);
            card.SetEventOnSelectedCallback((Action<ButtonBase>)(b => __instance.OnSelectedPlayerChange(b)));

            // Description panel: a copy of the Investigator one with our texts.
            if (pair.Description != null)
            {
                desc = UnityEngine.Object.Instantiate(pair.Description.gameObject, pair.Description.transform.parent).GetComponent<SelectRoleDescription>();
                desc.name = "ShinigamiEyesDescription";
                StripLocalizers(desc.gameObject);
                desc.gameObject.SetActive(false);
            }
            ApplyTexts();

            __instance.rolePairList.Add(new SelectRolePairObject(desc, card));
            __instance.buttons.Add(card);
            __instance.RefreshButtonList();
            __instance.RefreshButtonNavigation();
            Plugin.Logger.LogInfo("Training menu: Shinigami Eyes card added");
        }
        catch (Exception e) { Plugin.Logger.LogError($"Training menu card failed: {e}"); }
    }

    // The game's localization components rewrite copied texts back to "Investigator"; remove them from our copies.
    internal static void StripLocalizers(GameObject root)
    {
        foreach (var c in root.GetComponentsInChildren<Component>(true).ToArray())
            if (c != null && c.GetIl2CppType().FullName.Contains("Locali")) UnityEngine.Object.DestroyImmediate(c);
    }

    static void ApplyTexts()
    {
        if (card != null && card.roleNameText != null) card.roleNameText.text = RoleNamePatch.RoleName;
        if (desc == null) return;
        var plain = RoleNameUtils.GetRoleNameByRoleDetail(EPlayerRoleDetail.Investigator, true);
        var texts = desc.GetComponentsInChildren<TextMeshProUGUI>(true).ToArray();
        foreach (var t in texts.Where(t => !string.IsNullOrEmpty(plain) && t.text.Contains(plain))) t.text = t.text.Replace(plain, RoleNamePatch.RoleName);
        var body = texts.OrderByDescending(t => t.text.Length).FirstOrDefault(); // longest text = the explanation
        if (body != null && body.text.Length > 40) body.text = Description;
    }

    static bool CardSelected => menu != null && card != null && menu.currentSelectedButton != null && menu.currentSelectedButton.Pointer == card.Pointer;

    // The menu's own confirm input never reaches our copied card, so we read E / left click ourselves.
    // Called every frame from ShinigamiBehaviour.Update.
    internal static void PollConfirm()
    {
        try
        {
            if (started || !CardSelected || !card.gameObject.activeInHierarchy) return;
            var keyboard = Keyboard.current; var mouse = Mouse.current;
            var pressedE = keyboard != null && keyboard.eKey.wasPressedThisFrame;
            // GetComponent, not a C# cast: under IL2CPP casting Transform to RectTransform throws.
            var clicked = mouse != null && mouse.leftButton.wasPressedThisFrame &&
                RectTransformUtility.RectangleContainsScreenPoint(card.GetComponent<RectTransform>(), mouse.position.ReadValue(), card.GetComponentInParent<Canvas>()?.worldCamera);
            if (!pressedE && !clicked) return;
            Plugin.Logger.LogInfo($"Training card confirmed by {(pressedE ? "E" : "click")}");
            started = true; // don't fire twice
            menu.StartTraining(card.AssignRoleData);
        }
        catch (Exception e) { Plugin.Logger.LogError($"Training card confirm failed: {e}"); menu = null; }
    }

    [HarmonyPrefix, HarmonyPatch(nameof(TrainingSelectUI.StartTraining))]
    static void BeforeStartTraining()
    {
        TrainingAsShinigami = CardSelected;
        Plugin.Logger.LogInfo($"Training started as Shinigami Eyes: {TrainingAsShinigami}");
    }

    [HarmonyPostfix, HarmonyPatch(nameof(TrainingSelectUI.OnDestroy))]
    static void AfterDestroy() { card = null; desc = null; menu = null; }
}
