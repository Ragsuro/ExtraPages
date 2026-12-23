using System;
using System.Collections.Generic;
using System.Linq;
using Game;
using HarmonyLib;
using UI;
using UnityEngine;

namespace ExtraPages;

// An extra button on the meeting card the player is hovering, next to Vote (Matsuda's Shoot, L's Profile).
class MeetingButton
{
    readonly string name, textKey;
    readonly Func<PlayerMovement, bool> canUse;       // may I use it now? (me)
    readonly Func<PlayerMovement, bool> allowed;      // on this player? If not, it shows greyed out
    readonly Action<PlayerMovement> click;
    static readonly List<MeetingButton> all = new();
    readonly Dictionary<IntPtr, Slot> buttons = new(); // meeting card -> our button

    readonly InputActions.EActions key; // the game action that also presses it, on keyboard; None = mouse only

    internal MeetingButton(string name, string textKey, InputActions.EActions key, Func<PlayerMovement, bool> canUse, Action<PlayerMovement> click, Func<PlayerMovement, bool> allowed = null)
    { this.name = name; this.textKey = textKey; this.key = key; this.canUse = canUse; this.click = click; this.allowed = allowed ?? (_ => true); all.Add(this); }

    // Only on another living player.
    bool UsableOn(PlayerMovement p)
    {
        var me = ShinigamiBehaviour.Me;
        return ShinigamiBehaviour.InPrivateRoom && canUse(me) && p != null && !p.IsDead && p.ActorID != me.ActorID;
    }

    // A card was hovered or picked: the buttons show on that card only.
    internal static void Hover(MeetingPlayer card)
    {
        foreach (var b in all)
        {
            b.Hide();
            var p = card.AssignedPlayer;
            if (b.UsableOn(p)) b.Show(card, b.allowed(p));
        }
    }

    void Click(PlayerMovement p) { if (UsableOn(p) && allowed(p)) click(p); }

    // Our button and the card's Vote button. Something in the card (its animator, most likely) puts Vote back
    // in place every frame, so the layout is redone each frame in LateUpdate, from wherever the game put Vote.
    class Slot
    {
        public GameObject Button;
        public ButtonBase Control;
        public bool Enabled;      // false = shown greyed out
        public RectTransform Vote;
        public Vector3 VoteScale; // Vote's own scale
        public Vector3 Base;      // where the game put Vote, before our layout
        public Vector3 Written;   // where we put it last
        public bool Active;
        public bool Logged;
    }
    const float Gap = 12f;   // between Vote and our button, in the Vote button's units
    const float Scale = 0.7f; // each button's size: the largest that fits both between the card's left edge and the portrait

    internal void Forget() => buttons.Clear(); // between matches: the cards are gone

    // Shows the button on this card. It stays until Hide, not until the card is deselected, since clicking the button
    // itself takes the selection off the card.
    void Show(MeetingPlayer card, bool enabled)
    {
        if (!buttons.TryGetValue(card.Pointer, out var slot) || slot.Button == null || slot.Vote == null)
        {
            // Only a destroyed button is rebuilt: the game builds new cards each meeting, or swaps a card's Vote button.
            // A button whose Vote went away goes too, or it would sit there with nothing to lay it out.
            var why = slot == null ? "new card" : slot.Button == null ? "card rebuilt" : "Vote button replaced";
            if (slot?.Button != null) UnityEngine.Object.Destroy(slot.Button);
            foreach (var k in buttons.Where(e => e.Value.Button == null).Select(e => e.Key).ToList()) buttons.Remove(k); // last meeting's
            slot = Make(card, why);
            if (slot == null) return;
            buttons[card.Pointer] = slot;
        }
        slot.Active = true;
        slot.Enabled = enabled;
        SetKey(slot.Control);
        Lock(slot);
        Layout(slot);
    }

    // The key works on keyboard only: a controller's button for the same action opens the meeting guidance.
    void SetKey(ButtonBase btn)
    {
        var input = InputManager.IsInstanced ? InputManager.Instance : null;
        var use = key != InputActions.EActions.None && input != null && input.CurrentControlType == InputManager.EControlType.KeyboardMouse;
        btn.ButtonIcon?.gameObject.SetActive(use); // the key badge
        var action = use ? key : InputActions.EActions.None;
        if (btn.Action == action) return;
        btn.Action = action;
        if (use) btn.UpdateButtonIcon(input.CurrentControlType, input.CurrentDeviceType); // the game draws the key, rebound ones too
    }

    // Greyed out when not allowed, and while a window covers the meeting (its key would still work underneath).
    static void Lock(Slot slot)
    {
        var free = slot.Enabled && ShinigamiBehaviour.MeetingInput?.IsShowingOtherWindows != true &&
            !(UIManager.IsInstanced && UIManager.Instance.IsAnyPopupShowing);
        if (slot.Control.IsInteractByGameRule != free) slot.Control.SetInteractByGameRule(free);
    }

    // Every frame (LateUpdate), after the game's own animation has placed the card's buttons.
    internal void LateTick()
    {
        if (buttons.Count == 0) return;
        if (ShinigamiBehaviour.Voted) { Hide(); return; } // Vote changes once you have voted, and our button sits next to it
        foreach (var slot in buttons.Values)
            if (slot.Active && slot.Button != null && slot.Vote != null) { Lock(slot); Layout(slot); }
    }

    // Every one of our buttons goes, and each Vote button gets its full size back.
    internal void Hide()
    {
        foreach (var slot in buttons.Values)
            if (slot.Active && slot.Button != null && slot.Vote != null) Restore(slot);
    }

    // Vote and our button side by side, each at Scale, right-aligned to Vote's own right edge so nothing reaches the
    // portrait; the pair grows to the left, into the card's empty part. Same middle line as Vote.
    void Layout(Slot slot)
    {
        var vote = slot.Vote;
        if (vote.localPosition != slot.Written) slot.Base = vote.localPosition; // the game moved it: lay out from there
        var s = slot.VoteScale.x;
        var w = vote.rect.width * s;
        var h = vote.rect.height * slot.VoteScale.y;
        var right = slot.Base.x + (0.5f - vote.pivot.x) * w + w / 2;
        var midY = slot.Base.y + (0.5f - vote.pivot.y) * h;
        var kw = w * Scale;
        var gap = Gap * s;
        var small = slot.VoteScale * Scale;
        var rt = slot.Button.GetComponent<RectTransform>();
        var votePos = new Vector3(right - 2 * kw - gap + vote.pivot.x * kw, midY - (0.5f - vote.pivot.y) * h * Scale, slot.Base.z);
        var ourPos = new Vector3(right - kw + rt.pivot.x * kw, midY - (0.5f - rt.pivot.y) * h * Scale, slot.Base.z);
        vote.localScale = small;
        vote.localPosition = votePos;
        slot.Written = votePos;
        rt.localScale = small;
        rt.localPosition = ourPos;
        slot.Button.SetActive(true);
        if (slot.Logged) return;
        slot.Logged = true;
        Plugin.Logger.LogInfo($"{name} button: layout Vote {vote.rect.width}x{vote.rect.height} pivot {vote.pivot} scale {s} at {slot.Base} -> Vote {votePos}, {name} {ourPos}");
    }

    static void Restore(Slot slot)
    {
        slot.Active = false;
        slot.Vote.localScale = slot.VoteScale;
        if (slot.Vote.localPosition == slot.Written) slot.Vote.localPosition = slot.Base;
        slot.Button.SetActive(false);
    }

    // Cuts a copied button loose from the original: no clicks, no keys, no leftover key badge, and clickable.
    internal static void Detach(ButtonBase btn)
    {
        // The original's clicks can be listeners saved in the prefab (a copied Vote button would vote): give it empty events.
        btn.onSubmit = new UnityEngine.UI.Button.ButtonClickedEvent();
        btn.onPressed = new ButtonBase.ButtonPressedEvent();
        btn.Action = InputActions.EActions.None;
        btn.SubAction = InputActions.EActions.None;
        ClearBadge(btn);
        btn.SetInteractBySystem(true); btn.SetInteractByEngine(true); btn.SetInteractByGameRule(true);
        btn.SetInteractByPauseTime(true); btn.SetInteractByTutorial(true);
    }

    // The badge's letter is made at runtime; drop the copied one so the game makes ours.
    internal static void ClearBadge(ButtonBase btn)
    {
        if (btn.ButtonIcon != null)
            for (var i = btn.ButtonIcon.transform.childCount - 1; i >= 0; i--) UnityEngine.Object.DestroyImmediate(btn.ButtonIcon.transform.GetChild(i).gameObject);
        btn.TextObj = null; btn.KeyText = null;
    }

    Slot Make(MeetingPlayer card, string why)
    {
        var vote = card.VoteButtonDefaultSize;
        if (vote == null) return null;
        var go = UnityEngine.Object.Instantiate(vote.gameObject, vote.transform.parent, false);
        go.name = "ExtraPages_" + name;
        TrainingCard.StripLocalizers(go);
        var btn = go.GetComponent<ButtonBase>();
        Detach(btn);
        var target = card.AssignedPlayer;
        btn.onSubmit.AddListener((UnityEngine.Events.UnityAction)(() => Click(target)));
        foreach (var t in go.GetComponentsInChildren<TMPro.TMP_Text>(true)) t.text = Lang.T(textKey);

        var voteRt = vote.GetComponent<RectTransform>();
        Plugin.Logger.LogInfo($"{name} button added for {target?.PlainName()} ({why})");
        go.SetActive(false);
        return new Slot { Button = go, Control = btn, Vote = voteRt, VoteScale = voteRt.localScale, Base = voteRt.localPosition, Written = new Vector3(float.NaN, 0, 0) };
    }
}

// Hovering a meeting card selects it (OnPointerEnter selects, which runs OnSelect), so this covers mouse and controller.
[HarmonyPatch(typeof(MeetingPlayer), nameof(MeetingPlayer.OnSelect))]
static class MeetingButtonHoverPatch
{
    static void Postfix(MeetingPlayer __instance) => MeetingButton.Hover(__instance);
}
