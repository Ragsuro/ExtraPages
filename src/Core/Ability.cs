using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Game;
using HarmonyLib;
using TMPro;
using UI;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace ExtraPages;

// One custom ability: a HUD button copied from the game's Command Card button, plus a key, a cooldown and an effect.
// Add one to Ability.All and the HUD takes care of the button, key, click and cooldown.
class Ability
{
    internal static readonly List<Ability> All = new();

    public string Name, IconFile;
    public Key Key = Key.Digit1;  // default: players can change it in the settings file
    // The game action for the same key: it draws the key badge, and presses the button on a controller.
    public InputActions.EActions Action = InputActions.EActions.Ingame_Open_DeathNote;
    public float Cooldown = 60f;  // seconds; set in Roles.cs only, so it's the same for every player on a version
    public int UsesPerMatch;      // 0 = unlimited
    string Title => Lang.T("ability." + Name.Replace(" ", "")); // Name is English (settings file); players see this
    int used;                     // times used this match
    bool UsedUp => UsesPerMatch > 0 && used >= UsesPerMatch;

    // Between matches (no players in the scene).
    internal static void ResetMatch() { foreach (var a in All) { a.used = 0; a.readyAt = 0; } }
    internal BepInEx.Configuration.ConfigEntry<Key> KeySetting;          // bound in Plugin.Load
    internal Key CurrentKey => KeySetting?.Value ?? Key;
    public Func<PlayerMovement, bool> CanUse;   // who gets the button (checked once a second)
    public Func<PlayerMovement, string> Use;    // the effect; returns a message, or null if nothing happened (no cooldown)

    float readyAt;
    GameObject root;
    ButtonBase button;
    TMP_Text label;
    int lastUseFrame = -1;

    internal static string Message = "";
    internal static float MessageUntil;
    internal static void Show(string text, float seconds = 3f) { Message = text; MessageUntil = Time.time + seconds; }

    // Once a second from ShinigamiBehaviour: create or remove the button to match who can use it.
    internal static void RefreshAll(PlayerMovement me)
    {
        PlaySceneUI hud = null;
        foreach (var a in All)
        {
            if (me == null || !a.CanUse(me)) { a.Remove(); continue; }
            if (a.root != null) continue;
            hud ??= ShinigamiBehaviour.Hud;
            if (hud != null) a.Create(hud, me, All.Count(b => b.root != null)); // next free slot left of Action
        }
    }

    // Every frame: key, click and the cooldown countdown.
    internal static void TickAll(PlayerMovement me)
    {
        foreach (var a in All) if (a.root != null) a.Tick(me);
    }

    // Our copy of the game's locks (loading, popups, cutscenes), kept in step with the Command Card by CardLockPatch.
    bool Unlocked => button == null || (button.isInteractBySystem && button.isInteractByEngine && button.isInteractByPauseTime && button.isInteractByTutorial);
    internal static void ForEachButton(Action<ButtonBase> act) { foreach (var a in All) if (a.button != null) act(a.button); }

    internal static bool IsOurs(ButtonBase b) => b != null && All.Any(a => a.button != null && a.button.Pointer == b.Pointer);

    void Create(PlaySceneUI hud, PlayerMovement me, int index)
    {
        try
        {
            // Copy a button in the player's team color: Kira's red Sabotage button, otherwise L's blue Command Card.
            var src = (me.IsKiraTeam() ? hud.SabotageBtnRoot : null) ?? hud.DetectiveCommandBtnRoot;
            if (src == null) return;
            root = UnityEngine.Object.Instantiate(src, src.transform.parent);
            root.name = "ExtraPages_" + Name;
            root.SetActive(true);
            TrainingCard.StripLocalizers(root); // or the label turns back into "Command Card"

            // Sit to the left of the Action button, one button width per ability (world space: the two live under different parents).
            var rt = root.GetComponent<RectTransform>();
            var actionRt = hud.InteractBtn != null ? hud.InteractBtn.GetComponent<RectTransform>() : null;
            var layout = root.transform.parent.GetComponent<LayoutGroup>();
            if (layout != null)
            {
                // The parent lays its children out in sibling order, so go just before the child holding the Action button.
                var parent = root.transform.parent;
                for (var i = 0; i < parent.childCount; i++)
                    if (actionRt != null && actionRt.IsChildOf(parent.GetChild(i))) { root.transform.SetSiblingIndex(i); break; }
            }
            else if (rt != null && actionRt != null)
            {
                var width = actionRt.TransformVector(new Vector3(actionRt.rect.width, 0, 0)).x;
                var target = actionRt.TransformPoint(actionRt.rect.center) - new Vector3(width * 1.15f * (index + 1), 0, 0);
                rt.position += target - rt.TransformPoint(rt.rect.center);
            }

            button = root.GetComponentInChildren<ButtonBase>(true);
            if (button != null)
            {
                // The Death Note key ("1") is free for the Kira Follower; borrow its action so the game draws its "1" badge.
                // The copy's clicks still come to us through AbilityClickPatch, never to the Death Note.
                button.Action = Action;
                if (Action == InputActions.EActions.Ingame_Open_DeathNote)
                {
                    var noteBtn = hud.GetComponentsInChildren<ButtonBase>(true).FirstOrDefault(b => b.Action == Action && b.Pointer != button.Pointer);
                    if (noteBtn?.ButtonIcon != null && button.ButtonIcon != null) button.ButtonIcon.sprite = noteBtn.ButtonIcon.sprite;
                }
                else if (InputManager.IsInstanced)
                {
                    MeetingButton.ClearBadge(button);
                    button.UpdateButtonIcon(InputManager.Instance.CurrentControlType, InputManager.Instance.CurrentDeviceType);
                }
                // Start with the card's current locks (not SetInteractAll, which unlocked us during the start-of-match popup).
                // From then on CardLockPatch passes each lock change on the card to us.
                var card = HudLock.Card(hud);
                if (card != null)
                {
                    button.SetInteractBySystem(card.isInteractBySystem);
                    button.SetInteractByEngine(card.isInteractByEngine);
                    button.SetInteractByPauseTime(card.isInteractByPauseTime);
                    button.SetInteractByTutorial(card.isInteractByTutorial);
                }
                button.SetInteractByGameRule(true);
            }
            foreach (var c in root.GetComponentsInChildren<CoolTimeIcon>(true)) c.gameObject.SetActive(false);

            var texts = root.GetComponentsInChildren<TMP_Text>(true).ToArray();
            label = texts.Where(t => button == null || t.Pointer != button.KeyText?.Pointer).OrderByDescending(t => t.text.Length).FirstOrDefault();
            if (label != null) label.text = Name;

            SetIcon();
            Plugin.Logger.LogInfo($"Ability button '{Name}' created");
        }
        catch (Exception e) { Plugin.Logger.LogError($"Ability button '{Name}' failed: {e}"); Remove(); }
    }

    // Swap the Command Card artwork for assets/icons/<IconFile> (a white PNG; the game tints it like its own icons).
    void SetIcon()
    {
        var path = Assets.PathTo("icons", IconFile ?? "");
        var images = root.GetComponentsInChildren<Image>(true).Where(i => i.sprite != null && i.sprite.name.Contains("btnicon")).ToArray();
        if (images.Length == 0 || !File.Exists(path)) { Plugin.Logger.LogWarning($"Ability icon not found: {path}"); return; }

        var sprite = Assets.Sprite(path, keep: false);
        // The game stacks several layers (Icon, Icon_GR, Icon_Frame...) and its animator picks which show; ours goes on all
        // fill layers, and the outline layer is hidden since our PNG is a single image.
        foreach (var i in images)
        {
            if (i.name.Contains("Frame")) { i.enabled = false; continue; }
            i.sprite = sprite;
            i.preserveAspect = true;
            if (!i.name.StartsWith("Icon")) continue;
            // The game's slot is tall and pivots at its bottom edge, and preserveAspect shrinks toward the pivot, so our wide
            // icon sank to the bottom of the circle. The circle is 150 wide and centered on the same parent.
            var rt = i.rectTransform;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = new Vector2(106, 106);
        }
    }

    void Remove()
    {
        if (root != null) UnityEngine.Object.Destroy(root);
        root = null; button = null; label = null;
    }

    void Tick(PlayerMovement me)
    {
        var cooling = Time.time < readyAt;
        if (label != null) label.text = UsedUp ? Lang.T("ability.used", Title) : cooling ? $"{Title} {readyAt - Time.time:0}s" : Title;
        if (button != null) button.interactable = Unlocked && !UsedUp && !cooling && me != null && !me.IsDead;

        var keyboard = Keyboard.current; var mouse = Mouse.current;
        var pressed = keyboard != null && keyboard[CurrentKey].wasPressedThisFrame;
        var clicked = mouse != null && mouse.leftButton.wasPressedThisFrame && root.activeInHierarchy &&
            RectTransformUtility.RectangleContainsScreenPoint(root.GetComponent<RectTransform>(), mouse.position.ReadValue(), root.GetComponentInParent<Canvas>()?.worldCamera);
        if (pressed || clicked) Trigger(me);
    }

    internal static void TriggerButton(ButtonBase b, PlayerMovement me)
    {
        foreach (var a in All.Where(a => a.button != null && a.button.Pointer == b.Pointer)) a.Trigger(me);
    }

    void Trigger(PlayerMovement me)
    {
        if (lastUseFrame == Time.frameCount || me == null || me.IsDead || root == null || !root.activeInHierarchy || !Unlocked) return;
        lastUseFrame = Time.frameCount; // key, click and the game's own click can all arrive in one frame
        if (UsedUp) { Show(Lang.T("ability.used_up", Title)); return; }
        if (Time.time < readyAt) { Show(Lang.T("ability.recharging", Title, (readyAt - Time.time).ToString("0"))); return; }
        var msg = Use(me);
        if (msg == null) return;
        used++;
        Show(msg);
        readyAt = Time.time + Cooldown;
    }
}

// The copied button still reports clicks to the HUD as if it were the Command Card: handle them as ours instead.
[HarmonyPatch(typeof(PlaySceneUI), nameof(PlaySceneUI.ButtonClicked))]
static class AbilityClickPatch
{
    static bool Prefix(ButtonBase buttonPressed)
    {
        if (!Ability.IsOurs(buttonPressed)) return true;
        Ability.TriggerButton(buttonPressed, ShinigamiBehaviour.Me);
        return false;
    }
}

// The game locks its buttons while the match loads, in popups and cutscenes, through four ButtonBase.SetInteractBy* calls.
// Whenever it calls one on the Command Card, we make the same call on our buttons. (Its fifth lock, game rule, also
// covers the card's own cooldown, so it isn't passed on.)
[HarmonyPatch(typeof(ButtonBase))]
static class CardLockPatch
{
    [HarmonyPostfix, HarmonyPatch(nameof(ButtonBase.SetInteractBySystem))]
    static void System(ButtonBase __instance, bool set) { if (HudLock.IsCard(__instance)) Ability.ForEachButton(b => b.SetInteractBySystem(set)); }

    [HarmonyPostfix, HarmonyPatch(nameof(ButtonBase.SetInteractByEngine))]
    static void Engine(ButtonBase __instance, bool set) { if (HudLock.IsCard(__instance)) Ability.ForEachButton(b => b.SetInteractByEngine(set)); }

    [HarmonyPostfix, HarmonyPatch(nameof(ButtonBase.SetInteractByPauseTime))]
    static void PauseTime(ButtonBase __instance, bool set) { if (HudLock.IsCard(__instance)) Ability.ForEachButton(b => b.SetInteractByPauseTime(set)); }

    [HarmonyPostfix, HarmonyPatch(nameof(ButtonBase.SetInteractByTutorial))]
    static void Tutorial(ButtonBase __instance, bool set) { if (HudLock.IsCard(__instance)) Ability.ForEachButton(b => b.SetInteractByTutorial(set)); }
}

static class HudLock
{
    // The game button whose locks ours follow: the Command Card (every role that can get an ability has one).
    internal static ButtonBase Card(PlaySceneUI hud) => hud == null ? null : hud.DetectiveCommandBtn;
    internal static bool IsCard(ButtonBase b) => b != null && Card(ShinigamiBehaviour.Hud) is { } c && c.Pointer == b.Pointer;
}

[HarmonyPatch(typeof(PlaySceneUI), nameof(PlaySceneUI.ButtonPressed))]
static class AbilityPressPatch
{
    static bool Prefix(ButtonBase buttonPressed) => !Ability.IsOurs(buttonPressed);
}
