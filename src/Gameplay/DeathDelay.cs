using System.Collections.Generic;
using Game;
using GRNetwork;
using HarmonyLib;
using UnityEngine;
using EGameState = Game.GameStateManager.EGameState;

namespace ExtraPages;

// Delayed Death Note kills: whoever writes a name picks Instant / 5s / 10s / 15s on the Death Note screen.
// A written name already waits in GameStateManager.DeathList until the host's TickWrittenDeathList finds it due
// (TargetDay <= today). A delayed write is sent with TargetDay = Marker + seconds/Step, so the game itself skips it;
// once the time is up the host sets TargetDay back to today and the game's normal kill runs (same death, same place).
// Every pending delayed death is cut short and fires right before a meeting (leaving Day/Night, or an emergency meeting).
static class DeathDelay
{
    const byte Marker = 200; // no match reaches day 200
    const int Step = 5; // every option must be a multiple of it: TargetDay is a byte, so it counts steps, not seconds
    static readonly int[] Options = { 0, Step, 2 * Step, 3 * Step };
    static int selected; // seconds; this PC's choice, kept for the rest of the match
    static readonly Dictionary<(byte, byte, byte), float> due = new(); // (writer, victim, location) -> Time.time it fires

    internal static bool IsDelayed(WrittenDeathMsg d) => d.TargetDay >= Marker;
    static (byte, byte, byte) Key(WrittenDeathMsg d) => (d.WriterId, d.ActorID, d.DeathID);

    // Writer's PC: mark the write as delayed before it is sent.
    internal static void Mark(WrittenDeathMsg d)
    {
        if (selected <= 0 || IsDelayed(d)) return;
        d.TargetDay = (byte)(Marker + selected / Step);
        Plugin.Logger.LogInfo($"Death delay: actor {d.ActorID} dies in {selected}s");
    }

    // Every PC starts the clock when the name arrives, so a new host after a host change knows when it is due.
    internal static void Track(WrittenDeathMsg d)
    {
        if (IsDelayed(d)) due[Key(d)] = Time.time + (d.TargetDay - Marker) * Step;
    }

    // Host: hand delayed entries whose time is up (or all of them, when forced) back to the game as due today.
    internal static int Release(GameStateManager gsm, bool all)
    {
        var list = gsm.DeathList;
        if (list == null) return 0;
        var n = 0;
        for (var i = 0; i < list.Count; i++)
        {
            var d = list[i];
            if (d == null || !IsDelayed(d)) continue;
            if (!all && !due.ContainsKey(Key(d))) Track(d); // never seen arriving (shouldn't happen): its clock starts now
            if (!all && Time.time < due[Key(d)]) continue;
            due.Remove(Key(d));
            d.TargetDay = (byte)gsm.CurrentDay;
            d.State = (byte)EGameState.Day; // what an undelayed write carries; the game fires it in Day and Night alike
            n++;
        }
        return n;
    }

    // Host, right before a meeting: every pending delayed death fires now, by the method Kira picked.
    internal static void Flush(string why)
    {
        if (!NetworkManager.IsMasterClient || !GameStateManager.IsInstanced) return;
        var gsm = GameStateManager.Instance;
        var n = Release(gsm, all: true);
        if (n == 0) return;
        Plugin.Logger.LogInfo($"Death delay: {why}, {n} pending death(s) fire now");
        // The game fires one written death per tick, so tick once for each.
        // shortcut: while game time is paused (another death playing) the tick does nothing; those fire as soon as it resumes.
        for (var i = 0; i < n; i++) gsm.TickWrittenDeathList();
    }

    internal static void ResetMatch() { due.Clear(); selected = 0; }

    // The picker: a row of cards along the bottom of the Death Note, built from the game's own player card
    // (DeathNoteWhoPageUI.WhoSelectPrefab: grainy panel, dark name band, red corner-bracket frame when selected).
    static DeathNoteUI builtFor;
    static GameObject row;
    static TMPro.TMP_Text labelText;
    static readonly GameObject[] frames = new GameObject[Options.Length];
    static readonly RectTransform[] cards = new RectTransform[Options.Length];

    // Every frame, from ShinigamiBehaviour.Update.
    internal static void Tick()
    {
        if (ShinigamiBehaviour.Hud?.IsDeathNoteShowing != true) return;
        if (row == null || builtFor == null)
        {
            builtFor = Object.FindObjectOfType<DeathNoteUI>(); // only while the note is open and the row is missing
            if (builtFor == null) return;
            try { Build(builtFor); }
            catch (System.Exception e) { Plugin.Logger.LogError($"Death delay: picker failed: {e}"); }
            if (row == null) { builtFor = null; return; }
        }
        row.SetActive(ShinigamiBehaviour.InPrivateRoom && !TakadaScrap.Open); // Takada's scrap kills can't be delayed
        PollClick();
        PollPad();
        for (var i = 0; i < frames.Length; i++) if (frames[i] != null) frames[i].SetActive(Options[i] == selected);
    }

    // Card parts kept from the player card; the rest (face, death marks, role plate, ID icons...) is removed.
    static readonly string[] Keep = { "BG", "SelectFrame", "NameRoot" };

    static void Build(DeathNoteUI ui)
    {
        var card = ui.DeathNoteWhoPageUI?.WhoSelectPrefab?.transform.Find("PlayerInfoUI/Root");
        var title = ui.DeathNoteWhoPageUI?.transform.Find("Root/BG/LeftPage/PageContents/TitleBG/TitleText");
        var parent = ui.transform.Find("Root"); // fades in and out with the notebook
        if (card == null || title == null || parent == null) { Plugin.Logger.LogWarning("Death delay: Death Note card art not found"); return; }

        row = new GameObject("ExtraPages_DeathDelay");
        var rt = row.AddComponent<RectTransform>();
        rt.SetParent(parent, false);
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0f);
        rt.anchoredPosition = new Vector2(-150, 24); // left of center, clear of the notebook's Confirm button
        rt.sizeDelta = new Vector2(900, 80);

        const float scale = 0.5f, step = 170f; // the card is 318x144 at full size
        var label = Object.Instantiate(title.gameObject, rt, false);
        TrainingCard.StripLocalizers(label);
        Place(label.GetComponent<RectTransform>(), new Vector2(-2 * step - 80, 36), new Vector2(240, 60));
        labelText = label.GetComponent<TMPro.TMP_Text>();
        labelText.text = Lang.T("delay.label");
        labelText.alignment = TMPro.TextAlignmentOptions.Right;
        labelText.fontSize = 32;

        for (var i = 0; i < Options.Length; i++)
        {
            var s = Options[i];
            var c = Object.Instantiate(card.gameObject, rt, false);
            c.name = "Option_" + s;
            for (var k = c.transform.childCount - 1; k >= 0; k--)
            {
                var child = c.transform.GetChild(k).gameObject;
                if (System.Array.IndexOf(Keep, child.name) < 0) Object.DestroyImmediate(child);
            }
            TrainingCard.StripLocalizers(c);
            foreach (var t in c.GetComponentsInChildren<Transform>(true)) t.gameObject.SetActive(true);
            var crt = c.GetComponent<RectTransform>();
            crt.anchorMin = crt.anchorMax = new Vector2(0.5f, 0f);
            crt.pivot = new Vector2(0.5f, 0f);
            crt.anchoredPosition = new Vector2((i - 1.5f) * step + 40, 0);
            crt.localScale = Vector3.one * scale;
            // The option sits on the panel itself in the game's red; the dark name band goes.
            var name = c.transform.Find("NameRoot/Name")?.GetComponent<TMPro.TMP_Text>();
            if (name != null)
            {
                var nrt = name.rectTransform;
                nrt.SetParent(c.transform, false);
                nrt.anchorMin = Vector2.zero; nrt.anchorMax = Vector2.one;
                nrt.offsetMin = new Vector2(16, 12); nrt.offsetMax = new Vector2(-16, -12);
                name.alignment = TMPro.TextAlignmentOptions.Center;
                name.enableAutoSizing = false;
                name.fontSize = 64;
                name.fontStyle = TMPro.FontStyles.Bold;
                name.color = new Color(0.922f, 0.243f, 0.196f); // the select frame's red
                name.text = s == 0 ? Lang.T("delay.instant") : Lang.T("delay.seconds", s);
            }
            var band = c.transform.Find("NameRoot");
            if (band != null) Object.DestroyImmediate(band.gameObject);
            frames[i] = c.transform.Find("SelectFrame")?.gameObject;
            cards[i] = crt;
        }
        Plugin.Logger.LogInfo("Death delay: picker added to the Death Note");
    }

    // Clicks are read straight from the mouse: UI events never reached the copied cards (the label over the panel
    // took them, and the game's own input module may not route them either). Same approach as TrainingCard.PollConfirm.
    static void PollClick()
    {
        var mouse = UnityEngine.InputSystem.Mouse.current;
        if (!row.activeInHierarchy || mouse == null || !mouse.leftButton.wasPressedThisFrame) return;
        var pos = mouse.position.ReadValue();
        var cam = row.GetComponentInParent<Canvas>()?.worldCamera;
        for (var i = 0; i < cards.Length; i++)
            if (cards[i] != null && RectTransformUtility.RectangleContainsScreenPoint(cards[i], pos, cam)) { selected = Options[i]; return; }
    }

    // A controller has no pointer here, and the stick, D-pad, bumpers and triggers already move around the notebook:
    // L3 (Open Map, unused while the notebook is open) steps to the next delay.
    static void PollPad()
    {
        var pad = UnityEngine.InputSystem.Gamepad.current;
        if (labelText != null) labelText.text = Lang.T(pad != null ? "delay.label_pad" : "delay.label");
        if (pad == null || !row.activeInHierarchy || !pad.leftStickButton.wasPressedThisFrame) return;
        selected = Options[(System.Array.IndexOf(Options, selected) + 1) % Options.Length];
    }

    static void Place(RectTransform r, Vector2 pos, Vector2 size)
    {
        r.anchorMin = r.anchorMax = new Vector2(0.5f, 0f);
        r.pivot = new Vector2(0.5f, 0.5f);
        r.anchoredPosition = pos;
        r.sizeDelta = size;
    }
}

// Writer's PC, before the write is sent to everyone (RandomDeathPatch shares this hook and changes only DeathID).
[HarmonyPatch(typeof(GameStateManager), nameof(GameStateManager.SendAddWrittenDeath))]
static class DeathDelayMarkPatch
{
    static void Prefix(WrittenDeathMsg death)
    {
        var me = ShinigamiBehaviour.Me;
        if (death != null && me != null && death.WriterId == me.ActorID && ShinigamiBehaviour.InPrivateRoom && !TakadaScrap.HasScrap(me)) DeathDelay.Mark(death);
    }
}

// Every PC: start the clock. A postfix, so a write NaomiFakeIdPatch dropped is just a harmless extra clock.
[HarmonyPatch(typeof(GameStateManager), nameof(GameStateManager.OnAddWrittenDeath))]
static class DeathDelayTrackPatch
{
    static void Postfix(WrittenDeathMsg death) { if (death != null) DeathDelay.Track(death); }
}

// Host: release entries whose time is up just before the game looks for due deaths (it returns early on clients).
[HarmonyPatch(typeof(GameStateManager), nameof(GameStateManager.TickWrittenDeathList))]
static class DeathDelayReleasePatch
{
    static void Prefix(GameStateManager __instance)
    {
        if (NetworkManager.IsMasterClient) DeathDelay.Release(__instance, all: false);
    }
}

// Every PC: the host removes a released entry by its new TargetDay; the other PCs still hold it with the marker, and the
// game only removes an exact match. Give the local copy the host's values first, or it would linger (and fire again after a host change).
[HarmonyPatch(typeof(GameStateManager), nameof(GameStateManager.OnRemoveWrittenDeath))]
static class DeathDelayRemovePatch
{
    static void Prefix(GameStateManager __instance, WrittenDeathMsg death)
    {
        var list = __instance.DeathList;
        if (death == null || list == null || DeathDelay.IsDelayed(death)) return;
        for (var i = 0; i < list.Count; i++)
        {
            var d = list[i];
            if (d == null || !DeathDelay.IsDelayed(d) || d.WriterId != death.WriterId || d.ActorID != death.ActorID || d.DeathID != death.DeathID) continue;
            d.TargetDay = death.TargetDay;
            d.State = death.State;
            return;
        }
    }
}

// Host: a phase change out of Day/Night starts the death replay and the meeting, so pending deaths fire first.
// ChangeState sends the new phase before applying it locally, so the prefix puts the kills ahead of it for everyone.
// OnChangeState is the backstop for a change the host only receives.
[HarmonyPatch(typeof(GameStateManager))]
static class DeathDelayMeetingPatch
{
    static bool LeavesPlay(EGameState to)
    {
        var now = GameStateManager.CurrentState;
        return now is EGameState.Day or EGameState.Night && to is not (EGameState.Day or EGameState.Night);
    }

    [HarmonyPrefix, HarmonyPatch(nameof(GameStateManager.ChangeState))]
    static void BeforeChangeState(EGameState state) { if (LeavesPlay(state)) DeathDelay.Flush($"phase change to {state}"); }

    [HarmonyPrefix, HarmonyPatch(nameof(GameStateManager.OnChangeState))]
    static void BeforeOnChangeState(byte state) { if (LeavesPlay((EGameState)state)) DeathDelay.Flush($"phase change to {(EGameState)state}"); }

    [HarmonyPrefix, HarmonyPatch(nameof(GameStateManager.OnStartEmergencyMeeting))]
    static void BeforeEmergencyMeeting() => DeathDelay.Flush("emergency meeting");
}
