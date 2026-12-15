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
    public int UsesPerMatch;      // 0 = unlimited
    public bool SharedUses;       // the uses are shared by everyone with the role (a new holder can't start fresh)
    internal string Id;           // "<role>/<ability>", set by CustomRole.Add
    int used;                     // local count (and the only count offline)
    bool Shared => SharedUses && !ShinigamiBehaviour.Offline;
    string UsesKey => "mod_uses:" + Id; // room property: shared use count this match

    int Used
    {
        get
        {
            if (!Shared) return used;
            Il2CppSystem.Object key = UsesKey;
            var props = Photon.Pun.PhotonNetwork.CurrentRoom.CustomProperties;
            return props.ContainsKey(key) && int.TryParse(props[key]?.ToString(), out var n) ? n : 0;
        }
    }
    bool UsedUp => UsesPerMatch > 0 && Used >= UsesPerMatch;

    void CountUse()
    {
        var n = Used + 1;
        used++;
        if (Shared) SetRoomUses(n.ToString());
    }

    // shortcut: two holders using it in the same instant can both get through; fine for a once-a-match ability.
    void SetRoomUses(string value)
    {
        var props = new ExitGames.Client.Photon.Hashtable();
        Il2CppSystem.Object key = UsesKey;
        props[key] = value == null ? null : (Il2CppSystem.Object)value; // null removes the property
        Photon.Pun.PhotonNetwork.CurrentRoom.SetCustomProperties(props, null, null);
    }

    // Between matches (no players in the scene). The host clears the shared counts for the room.
    internal static void ResetMatch()
    {
        foreach (var a in All)
        {
            a.used = 0; a.readyAt = 0;
            if (a.Shared && Photon.Pun.PhotonNetwork.IsMasterClient && a.Used > 0) a.SetRoomUses(null);
        }
    }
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
            hud ??= ShinigamiBehaviour.Hud;
            if (hud != null) a.Create(hud, me, All.Count(b => b.root != null)); // next free slot left of Action
        }
    }

    // Every frame: key, click and the cooldown countdown.
    internal static void TickAll(PlayerMovement me)
    {
        foreach (var a in All.Where(a => a.root != null)) a.Tick(me);
    }

    // Our copy of the game's locks (loading, popups, cutscenes), kept in step with the Command Card by CardLockPatch.
    bool Unlocked => button == null || (button.isInteractBySystem && button.isInteractByEngine && button.isInteractByPauseTime && button.isInteractByTutorial);
    internal static void ForEachButton(Action<ButtonBase> act) { foreach (var a in All) if (a.button != null) act(a.button); }

    internal static bool IsOurs(ButtonBase b) => b != null && All.Any(a => a.button != null && a.button.Pointer == b.Pointer);

    static bool KiraTeam(PlayerMovement me) => me.RoleDetail is EPlayerRoleDetail.Killer or EPlayerRoleDetail.Killer_2 or EPlayerRoleDetail.KillerHelp or EPlayerRoleDetail.KillerHelp_2;

    void Create(PlaySceneUI hud, PlayerMovement me, int index)
    {
        try
        {
            // Copy a button in the player's team color: Kira's red Sabotage button, otherwise L's blue Command Card.
            var src = (KiraTeam(me) ? hud.SabotageBtnRoot : null) ?? hud.DetectiveCommandBtnRoot;
            Plugin.Logger.LogInfo($"Ability button '{Name}' copies '{src?.name}'");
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

        // The circle: the biggest square-ish image that isn't an icon layer (the button's own rect also covers its label).
        static float Size(Image i) { var s = i.rectTransform.TransformVector(i.rectTransform.rect.size); return Mathf.Abs(s.x * s.y); }
        var circleImg = root.GetComponentsInChildren<Image>(true)
            .Where(i => !images.Any(x => x.Pointer == i.Pointer) && i.rectTransform.rect.height > 0 &&
                        Mathf.Abs(i.rectTransform.rect.width / i.rectTransform.rect.height - 1f) < 0.2f)
            .OrderByDescending(Size).FirstOrDefault();
        var circle = circleImg != null ? circleImg.rectTransform : null;
        Plugin.Logger.LogInfo($"Ability button '{Name}' centers its icon on '{circleImg?.name ?? "nothing"}' ({circleImg?.sprite?.name})");
        // shortcut: layout dump to pick the right circle; remove once the icon sits right.
        if (circle != null)
            foreach (var i in root.GetComponentsInChildren<Image>(true))
            {
                var r = i.rectTransform;
                var off = circle.InverseTransformPoint(r.TransformPoint(r.rect.center)) - (Vector3)circle.rect.center;
                Plugin.Logger.LogInfo($"  image '{i.name}' sprite {i.sprite?.name} parent '{r.parent?.name}' active {i.gameObject.activeInHierarchy} size {r.rect.width:0}x{r.rect.height:0} offset {off.x:0},{off.y:0}");
            }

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
            // The game's art sits off-center in its slot on purpose; ours goes in the middle of the button's circle.
            var rt = i.rectTransform;
            if (circle != null) rt.position += circle.TransformPoint(circle.rect.center) - rt.TransformPoint(rt.rect.center);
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
        if (label != null) label.text = UsedUp ? $"{Name} (used)" : cooling ? $"{Name} {readyAt - Time.time:0}s" : Name;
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
        if (UsedUp) { Show(SharedUses ? $"{Name} was already used this match." : $"{Name} is used up for this match."); return; }
        if (Time.time < readyAt) { Show($"{Name} recharging: {readyAt - Time.time:0}s"); return; }
        var msg = Use(me);
        if (msg == null) return;
        CountUse();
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
