using System.Collections.Generic;
using System.Linq;
using Game;
using HarmonyLib;
using Photon.Pun;
using UI;
using UnityEngine;

namespace ExtraPages;

// Matsuda's gun: once per match, during a meeting, he shoots any player with a Shoot button on the card he's hovering.
// A Kira-team target dies; anyone else, Matsuda dies, right there in the meeting. Only the host knows every role for sure
// and a kill must run on the host, so his PC posts the shot in a room property and the host fires it. KillPlayer is
// networked; shooting Kira ends the match with the Investigators' win.
// shortcut: the game has no mid-meeting death of its own (only a player leaving), so the meeting screen isn't built for
// it: every PC hides the dead player's buttons, but votes they already cast stay. Go back to firing after the meeting if
// it misbehaves.
static class MatsudaGun
{
    const string Key = "mod_matsuda_shot"; // room property: "<shooterId>:<targetId>"; the host removes it once fired
    static bool used;          // this PC's Matsuda has fired this match
    static string offlineShot; // Training has no room: the shot waits here
    static readonly Dictionary<System.IntPtr, GameObject> buttons = new(); // meeting card -> our Shoot button

    static bool Meeting => ShinigamiBehaviour.Hud?.IsMeetingOpen == true;
    static bool CanShoot(PlayerMovement me) => !used && me != null && !me.IsDead && Roles.Matsuda.Has(me) && Meeting;

    static void Shoot(PlayerMovement target)
    {
        var me = ShinigamiBehaviour.Me;
        if (!CanShoot(me) || target == null || target.IsDead || target.ActorID == me.ActorID) return;
        used = true;
        ShowButtons(false);
        var shot = $"{me.ActorID}:{target.ActorID}";
        if (ShinigamiBehaviour.Offline) offlineShot = shot; else Set(shot);
        Ability.Show($"You shot {target.CharacterName}!", 5f);
        Plugin.Logger.LogInfo($"Matsuda: aiming at {target.CharacterName}");
    }

    // Once a second: dead players' meeting buttons go away, and the host fires a waiting shot.
    internal static void Tick(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppArrayBase<PlayerMovement> players, PlayerMovement me)
    {
        if (!CanShoot(me)) ShowButtons(false);
        if (Meeting && players.Any(p => p.IsDeadToday)) // skips the search in meetings with no death that day
            foreach (var card in Object.FindObjectsOfType<MeetingPlayer>())
                if (card.AssignedPlayer?.IsDead == true || me?.IsDead == true) card.SetActiveMeetingButtons(MeetingPlayerButton.EActiveType.Dead, true);
        if (!ShinigamiBehaviour.Offline && !PhotonNetwork.IsMasterClient) return;
        var shot = ShinigamiBehaviour.Offline ? offlineShot : Get();
        if (shot == null) return;
        if (ShinigamiBehaviour.Offline) offlineShot = null; else Set(null); // first, so a failed shot can't repeat
        var parts = shot.Split(':');
        if (parts.Length != 2 || !int.TryParse(parts[0], out var s) || !int.TryParse(parts[1], out var t)) return;
        var shooter = players.FirstOrDefault(p => p.ActorID == s);
        var target = players.FirstOrDefault(p => p.ActorID == t);
        if (shooter == null || target == null || shooter.IsDead || target.IsDead) return; // e.g. the meeting banished one
        var victim = Ability.KiraTeam(target) ? target : shooter;
        Plugin.Logger.LogInfo($"Matsuda: {shooter.CharacterName} shot {target.CharacterName} ({target.RoleDetail}), {victim.CharacterName} dies");
        // deathLocId -1: not one of the map's death spots (the game passes -1 for its own direct kills too).
        victim.KillPlayer(false, shooter.ActorID, EDeathType.Gun, -1, CharacterModelBase.EDeathAnim.Gun);
        // The game only checks for a winner when L dies (Kira never dies in a normal match), so Kira's death is ours to end.
        // Same winner and reason as the game's own arrest of Kira in a meeting, so the end screen is one it already knows.
        if (victim.RoleDetail is not (EPlayerRoleDetail.Killer or EPlayerRoleDetail.Killer_2)) return;
        var gsm = GameStateManager.Instance;
        gsm.SetWinner(GameStateManager.EWinner.Detective, GameStateManager.EWinReason.BurnedNote, 0, false);
        // The game itself ends the match only from Day/Night (PlayScene.CheckWinner: host, winner set -> ChangeState(EndGame)),
        // so a winner set in a meeting waits for the meeting to close. Take that same step now. ChangeState is networked.
        // shortcut: the meeting screen is left to the EndGame state to close; untested with a second PC.
        gsm.ChangeState(GameStateManager.EGameState.EndGame);
    }

    // A card was hovered or picked (MatsudaHoverPatch): the Shoot button shows on that card only. It stays until another
    // card is picked, not on deselect, since clicking the button itself takes the selection off the card.
    internal static void Hover(MeetingPlayer card)
    {
        ShowButtons(false);
        var me = ShinigamiBehaviour.Me;
        var target = card.AssignedPlayer;
        if (!CanShoot(me) || target == null || target.IsDead || target.ActorID == me.ActorID) return;
        if (!buttons.TryGetValue(card.Pointer, out var go) || go == null)
        {
            go = Make(card);
            if (go == null) return;
            buttons[card.Pointer] = go;
        }
        go.SetActive(true);
    }

    static GameObject Make(MeetingPlayer card)
    {
        var vote = card.VoteButtonDefaultSize;
        if (vote == null) return null;
        var go = Object.Instantiate(vote.gameObject, vote.transform.parent, false);
        go.name = "ExtraPages_Shoot";
        TrainingCard.StripLocalizers(go);
        var btn = go.GetComponent<ButtonBase>();
        // The Vote button's clicks are listeners saved in the prefab, so the copy would vote: give it empty events.
        btn.onSubmit = new UnityEngine.UI.Button.ButtonClickedEvent();
        btn.onPressed = new ButtonBase.ButtonPressedEvent();
        btn.Action = InputActions.EActions.None; // not the Vote key (E)
        btn.SubAction = InputActions.EActions.None;
        if (btn.KeyText != null) btn.KeyText.transform.parent.gameObject.SetActive(false); // the key badge
        var target = card.AssignedPlayer;
        btn.onSubmit.AddListener((UnityEngine.Events.UnityAction)(() => Shoot(target)));
        btn.SetInteractBySystem(true); btn.SetInteractByEngine(true); btn.SetInteractByGameRule(true);
        btn.SetInteractByPauseTime(true); btn.SetInteractByTutorial(true);
        foreach (var t in go.GetComponentsInChildren<TMPro.TMP_Text>(true)) if (t.Pointer != btn.KeyText?.Pointer) t.text = "Shoot";

        // Half size, just left of the Vote button. shortcut: placed by guess from a screenshot; adjust if it covers the card.
        var rt = go.GetComponent<RectTransform>();
        var w = vote.GetComponent<RectTransform>().rect.width;
        rt.localScale = vote.transform.localScale * 0.5f;
        rt.anchoredPosition = vote.GetComponent<RectTransform>().anchoredPosition - new Vector2(w * 0.75f + 10, 0);
        Plugin.Logger.LogInfo($"Matsuda: Shoot button added for {target?.CharacterName}");
        return go;
    }

    static void ShowButtons(bool on)
    {
        foreach (var go in buttons.Values) if (go != null) go.SetActive(on);
    }

    static string Get()
    {
        Il2CppSystem.Object key = Key;
        var props = PhotonNetwork.CurrentRoom.CustomProperties;
        return props.ContainsKey(key) ? props[key]?.ToString() : null;
    }

    static void Set(string value)
    {
        var props = new ExitGames.Client.Photon.Hashtable();
        Il2CppSystem.Object key = Key;
        props[key] = value == null ? null : (Il2CppSystem.Object)value; // null removes the property
        PhotonNetwork.CurrentRoom.SetCustomProperties(props, null, null);
    }

    // Between matches: the host drops a shot that never fired.
    internal static void ResetMatch()
    {
        used = false; offlineShot = null; buttons.Clear();
        if (ShinigamiBehaviour.Offline || !PhotonNetwork.IsMasterClient || Get() == null) return;
        Set(null);
    }
}

// Hovering a meeting card selects it (OnPointerEnter selects, which runs OnSelect), so this covers mouse and controller.
[HarmonyPatch(typeof(MeetingPlayer), nameof(MeetingPlayer.OnSelect))]
static class MatsudaHoverPatch
{
    static void Postfix(MeetingPlayer __instance) => MatsudaGun.Hover(__instance);
}
