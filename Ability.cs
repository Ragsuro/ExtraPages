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
    static readonly string IconDir = Path.Combine(BepInEx.Paths.PluginPath, "ExtraPages", "icons");

    public string Name, IconFile;
    public Key Key = Key.Digit1;  // default: players can change it in the settings file
    public float Cooldown = 60f;  // seconds; set in Roles.cs only, so it's the same for every player on a version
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

    internal void ResetCooldown() => readyAt = 0;

    // Once a second from ShinigamiBehaviour: create or remove the button to match who can use it.
    internal static void RefreshAll(PlayerMovement me)
    {
        PlaySceneUI hud = null;
        foreach (var a in All)
        {
            if (me == null || !a.CanUse(me)) { a.Remove(); continue; }
            if (a.root != null) continue;
            hud ??= UnityEngine.Object.FindObjectOfType<PlaySceneUI>();
            if (hud != null) a.Create(hud, All.Count(b => b.root != null)); // next free slot left of Action
        }
    }

    // Every frame: key, click and the cooldown countdown.
    internal static void TickAll(PlayerMovement me)
    {
        foreach (var a in All.Where(a => a.root != null)) a.Tick(me);
    }

    internal static bool IsOurs(ButtonBase b) => b != null && All.Any(a => a.button != null && a.button.Pointer == b.Pointer);

    void Create(PlaySceneUI hud, int index)
    {
        try
        {
            var src = hud.DetectiveCommandBtnRoot;
            if (src == null) return;
            root = UnityEngine.Object.Instantiate(src, src.transform.parent);
            root.name = "ExtraPages_" + Name;
            root.SetActive(true);
            TrainingCard.StripLocalizers(root); // or the label turns back into "Command Card"

            // Sit to the left of the Action button, one button width per ability (world space: the two live under different parents).
            var rt = root.GetComponent<RectTransform>();
            var actionRt = hud.InteractBtn != null ? hud.InteractBtn.GetComponent<RectTransform>() : null;
            var layout = root.transform.parent.GetComponent<LayoutGroup>();
            Plugin.Logger.LogInfo($"Ability button '{Name}' parent '{root.transform.parent.name}', layout group: {layout?.GetIl2CppType().Name ?? "none"}");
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
                // The Death Note key ("1") is free for non-Kira roles; borrow its action so the game draws its "1" badge.
                // The copy's clicks still come to us through AbilityClickPatch, never to the Death Note.
                button.Action = InputActions.EActions.Ingame_Open_DeathNote;
                var noteBtn = hud.GetComponentsInChildren<ButtonBase>(true).FirstOrDefault(b => b.Action == InputActions.EActions.Ingame_Open_DeathNote && b.Pointer != button.Pointer);
                Plugin.Logger.LogInfo($"Ability button '{Name}' key badge from: {noteBtn?.name ?? "none found"}");
                if (noteBtn?.ButtonIcon != null && button.ButtonIcon != null) button.ButtonIcon.sprite = noteBtn.ButtonIcon.sprite;
                button.SetInteractAll();
                button.interactable = true;
            }
            foreach (var c in root.GetComponentsInChildren<CoolTimeIcon>(true)) c.gameObject.SetActive(false);

            var texts = root.GetComponentsInChildren<TMP_Text>(true).ToArray();
            foreach (var t in texts) Plugin.Logger.LogInfo($"Ability button '{Name}' text '{t.name}': {t.text}");
            label = texts.Where(t => button == null || t.Pointer != button.KeyText?.Pointer).OrderByDescending(t => t.text.Length).FirstOrDefault();
            if (label != null) label.text = Name;

            SetIcon();
            Plugin.Logger.LogInfo($"Ability button '{Name}' created");
        }
        catch (Exception e) { Plugin.Logger.LogError($"Ability button '{Name}' failed: {e}"); Remove(); }
    }

    // Swap the Command Card artwork for icons/<IconFile> (a white PNG; the game tints it like its own icons).
    void SetIcon()
    {
        var path = Path.Combine(IconDir, IconFile ?? "");
        var images = root.GetComponentsInChildren<Image>(true).Where(i => i.sprite != null && i.sprite.name.Contains("btnicon")).ToArray();
        foreach (var i in images) Plugin.Logger.LogInfo($"Ability button '{Name}' icon layer '{i.name}': {i.sprite.name}");
        if (images.Length == 0 || !File.Exists(path)) { Plugin.Logger.LogWarning($"Ability icon not found: {path}"); return; }

        var tex = new Texture2D(2, 2);
        ImageConversion.LoadImage(tex, File.ReadAllBytes(path));
        var sprite = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
        // The game stacks several layers (Icon, Icon_GR, Icon_Frame...) and its animator picks which show; ours goes on all
        // fill layers, and the outline layer is hidden since our PNG is a single image.
        foreach (var i in images)
        {
            if (i.name.Contains("Frame")) { i.enabled = false; continue; }
            i.sprite = sprite;
            i.preserveAspect = true;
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
        if (label != null) label.text = cooling ? $"{Name} {readyAt - Time.time:0}s" : Name;
        if (button != null) button.interactable = !cooling && me != null && !me.IsDead;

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
        if (lastUseFrame == Time.frameCount || me == null || me.IsDead || root == null || !root.activeInHierarchy) return;
        lastUseFrame = Time.frameCount; // key, click and the game's own click can all arrive in one frame
        if (Time.time < readyAt) { Show($"{Name} recharging: {readyAt - Time.time:0}s"); return; }
        var msg = Use(me);
        if (msg == null) return;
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

[HarmonyPatch(typeof(PlaySceneUI), nameof(PlaySceneUI.ButtonPressed))]
static class AbilityPressPatch
{
    static bool Prefix(ButtonBase buttonPressed) => !Ability.IsOurs(buttonPressed);
}
