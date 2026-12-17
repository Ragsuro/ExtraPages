using System.Collections.Generic;
using BepInEx.Configuration;
using Game;
using HarmonyLib;
using LunaOutGame;
using Photon.Pun;
using UnityEngine;
using PhotonHashtable = ExitGames.Client.Photon.Hashtable;

namespace ExtraPages;

// Group Training: training dummies in a private room with friends, so a match can start with 2 people.
// The game spawns networked dummies online only when the host is alone (PlayScene.Setup_Enter: master client, 1 player).
// This does the same with friends there, filling the empty slots, and tells the other PCs which characters are dummies
// (the game marks a dummy on the host's PC only) through the room property mod_gt_dummies.
static class GroupTraining
{
    internal const string Key = "mod_gt_dummies";
    internal static ConfigEntry<bool> Enabled;
    internal static ConfigEntry<int> Dummies;
    internal static int GameMin = 4; // the game's own minimum, seen before we lower it: rooms with that many players get no dummies

    // An online private room (Training has its own dummies).
    internal static bool On => Enabled.Value && PhotonNetwork.InRoom && !ShinigamiBehaviour.Offline && ShinigamiBehaviour.InPrivateRoom;

    static readonly HashSet<int> done = new();
    static string seen;

    // Host: forget last match's dummies, so their object ids don't mark other characters next match.
    internal static void ResetMatch()
    {
        done.Clear(); seen = null;
        if (!PhotonNetwork.InRoom || !PhotonNetwork.IsMasterClient) return;
        Il2CppSystem.Object key = Key;
        if (!PhotonNetwork.CurrentRoom.CustomProperties.ContainsKey(key)) return;
        var props = new PhotonHashtable();
        props[key] = null; // null removes the property
        PhotonNetwork.CurrentRoom.SetCustomProperties(props, null, null);
    }

    // Once a second, on the other players' PCs: turn the host's dummies into dummies here too, with the same look.
    internal static void Tick(IEnumerable<PlayerMovement> players)
    {
        if (!PhotonNetwork.InRoom || PhotonNetwork.IsMasterClient) return;
        Il2CppSystem.Object key = Key;
        var props = PhotonNetwork.CurrentRoom.CustomProperties;
        if (!props.ContainsKey(key)) return;
        var value = props[key]?.ToString();
        if (value != seen) { seen = value; done.Clear(); }
        if (string.IsNullOrEmpty(value)) return;

        var wanted = new Dictionary<int, (int actor, int model)>();
        foreach (var part in value.Split(';'))
        {
            var f = part.Split(':');
            if (f.Length == 3 && int.TryParse(f[0], out int obj) && int.TryParse(f[1], out int actor) && int.TryParse(f[2], out int model))
                wanted[obj] = (actor, model);
        }
        if (done.Count >= wanted.Count) return;

        var gsm = EngineStrictSingleton<GameStateManager>.Instance;
        foreach (var pm in players)
        {
            var no = pm.GetComponent<GRNetwork.NetworkObject>();
            if (no == null || done.Contains(no.ObjectID) || !wanted.TryGetValue(no.ObjectID, out var w)) continue;
            if (!pm.IsDummy) { pm.SetToDummy(w.actor); pm.SetupCharacterModel(w.model); }
            if (gsm != null && gsm.PlayerList != null && !gsm.PlayerList.Contains(pm)) gsm.PlayerList.Add(pm);
            done.Add(no.ObjectID);
            Plugin.Logger.LogInfo($"Group Training: object {no.ObjectID} is dummy actor {w.actor} (model {w.model})");
        }
    }
}

// Host: fill the empty slots with networked dummies when the match starts (Setup_Enter has its own native code).
[HarmonyPatch(typeof(PlayScene), nameof(PlayScene.Setup_Enter))]
static class GroupTrainingSpawnPatch
{
    static void Postfix(PlayScene __instance)
    {
        try
        {
            if (!GroupTraining.On || !PhotonNetwork.IsMasterClient) return;
            var gsm = EngineStrictSingleton<GameStateManager>.Instance;
            var settings = EngineSingleton<InGameSettings>.Instance;
            if (gsm == null || settings == null) return;
            int players = gsm.PlayerCount;
            if (players <= 1 || players >= GroupTraining.GameMin || (__instance.dummyList != null && __instance.dummyList.Count > 0)) return; // alone: the game does it
            int target = GroupTraining.Dummies.Value > 0 ? Mathf.Min(players + GroupTraining.Dummies.Value, settings.playerMaxNum) : settings.playerMaxNum;
            for (int i = players; i < target; i++) __instance.SpawnDummy(i);

            var parts = new List<string>();
            foreach (var d in __instance.dummyList)
            {
                var no = d.GetComponent<GRNetwork.NetworkObject>();
                if (no == null) continue;
                if (!gsm.PlayerList.Contains(d)) gsm.PlayerList.Add(d);
                parts.Add($"{no.ObjectID}:{d.ActorID}:{PlayScene.GetDummyModelID(d.ActorID)}");
            }
            var props = new PhotonHashtable();
            var list = string.Join(";", parts);
            Il2CppSystem.Object key = GroupTraining.Key, value = list;
            props[key] = value;
            PhotonNetwork.CurrentRoom.SetCustomProperties(props, null, null);
            Plugin.Logger.LogInfo($"Group Training: {players} players, added {parts.Count} dummies ({list})");
        }
        catch (System.Exception e) { Plugin.Logger.LogError($"Group Training: spawning dummies failed: {e}"); }
    }
}

// The "near danger" tracker lists the players once, before our dummies join, then throws every frame on a player it doesn't
// know (NearConditionService.GetProximityPlayerData). Give it the missing ones first.
[HarmonyPatch(typeof(NearConditionService), nameof(NearConditionService.GetProximityPlayerData))]
static class GroupTrainingNearPatch
{
    static void Prefix(NearConditionService __instance, Il2CppSystem.Collections.Generic.List<PlayerMovement> playerList)
    {
        var data = __instance.proximityPlayerTimeData;
        if (playerList == null || data == null || !__instance.isInitialized || !ShinigamiBehaviour.InPrivateRoom) return;
        foreach (var p in playerList)
            if (p != null && !data.ContainsKey(p)) data[p] = new NearConditionService.TimeData(0f);
    }
}

// Host: dummies vote in meetings only when the host is alone (MeetingWindow.Tick_SelectVote checks PlayerCount == 1).
// With friends there, make every living dummy vote Skip, the same message the game sends for its own dummies.
[HarmonyPatch(typeof(MeetingWindow))]
static class GroupTrainingVotePatch
{
    static readonly HashSet<int> sent = new(); // once per meeting: wasVoted is set only when the vote comes back

    [HarmonyPostfix, HarmonyPatch(nameof(MeetingWindow.Enter_SelectVote))]
    static void NewMeeting() => sent.Clear();

    [HarmonyPostfix, HarmonyPatch(nameof(MeetingWindow.Tick_SelectVote))]
    static void SkipForDummies(MeetingWindow __instance)
    {
        try
        {
            if (!GroupTraining.On || !PhotonNetwork.IsMasterClient) return;
            var gsm = EngineStrictSingleton<GameStateManager>.Instance;
            var list = __instance.InputContent?.MeetingPlayerList;
            if (gsm == null || gsm.PlayerCount <= 1 || list == null) return; // alone: the game votes for them
            foreach (var mp in list)
            {
                var p = mp?.AssignedPlayer;
                if (p == null || !p.IsDummy || p.IsDead || mp.wasVoted || !sent.Add(p.ActorID)) continue;
                var msg = __instance.GetNewMsg();
                msg.MsgType = 2; msg.InputSet = true; msg.InputValue = MeetingInputContent.SkipSelectIndex; msg.SenderID = p.ActorID;
                __instance.SendMyMessage(msg);
            }
        }
        catch (System.Exception e) { Plugin.Logger.LogError($"Group Training: dummy skip votes failed: {e}"); }
    }
}

// Host: a private room with dummies on can start with 1 or 2 players (alone, the game adds its own dummies).
[HarmonyPatch(typeof(MatchmakerObject))]
static class GroupTrainingStartPatch
{
    [HarmonyPostfix, HarmonyPatch(nameof(MatchmakerObject.GetMinPlayerNum))]
    static void FewPlayers(ref int __result)
    {
        if (__result <= 1 || !GroupTraining.On) return;
        if (GroupTraining.GameMin != __result) Plugin.Logger.LogInfo($"Group Training: minimum players {__result} -> 1");
        GroupTraining.GameMin = __result;
        __result = 1;
    }

    // Only the "too few players" warnings: the dummies fill those slots. Too many players or spectators, unready players
    // and key conflicts still block the start.
    [HarmonyPostfix, HarmonyPatch(nameof(MatchmakerObject.GetCurrentWarningType))]
    static void FilledByDummies(ref MatchmakerObject.EWarningType __result)
    {
        if ((__result is MatchmakerObject.EWarningType.NotEnough or MatchmakerObject.EWarningType.RoleNumOver) && GroupTraining.On)
            __result = MatchmakerObject.EWarningType.None;
    }
}

// The setting, as an on/off button on the room settings windows (both Show methods have their own native code).
[HarmonyPatch]
static class GroupTrainingButtonPatch
{
    static GameObject button;
    static TMPro.TextMeshProUGUI label;

    [HarmonyPostfix, HarmonyPatch(typeof(RoomCreateWindowDetailUI), nameof(RoomCreateWindowDetailUI.Show))]
    static void Detail(RoomCreateWindowDetailUI __instance)
    {
        if (__instance.IsForTraining) { if (button != null) button.SetActive(false); return; }
        Attach(__instance.transform, __instance.CurrentSaveDataName);
    }

    [HarmonyPostfix, HarmonyPatch(typeof(RoomCreateWindow), nameof(RoomCreateWindow.Show))]
    static void Window(RoomCreateWindow __instance)
    {
        if (__instance.IsForFreeGame) { if (button != null) button.SetActive(false); return; }
        Attach(__instance.transform, __instance.DecideButtonText);
    }

    // shortcut: a hand-built button in the window's bottom-left corner; move into RoomRoleSettings' rows if it looks out of place.
    static void Attach(Transform parent, TMPro.TextMeshProUGUI fontFrom)
    {
        try
        {
            if (button == null || button.transform.parent.Pointer != parent.Pointer)
            {
                if (button != null) Object.Destroy(button);
                button = new GameObject("GroupTrainingSetting");
                var rt = button.AddComponent<RectTransform>();
                rt.SetParent(parent, false);
                rt.anchorMin = rt.anchorMax = rt.pivot = Vector2.zero;
                rt.anchoredPosition = new Vector2(40f, 40f); rt.sizeDelta = new Vector2(460f, 64f);
                var img = button.AddComponent<UnityEngine.UI.Image>(); img.color = new Color(0.08f, 0.08f, 0.08f, 0.9f);
                var b = button.AddComponent<UnityEngine.UI.Button>(); b.targetGraphic = img;
                b.onClick.AddListener((UnityEngine.Events.UnityAction)Toggle);
                var t = new GameObject("Label"); var trt = t.AddComponent<RectTransform>(); trt.SetParent(rt, false);
                trt.anchorMin = Vector2.zero; trt.anchorMax = Vector2.one; trt.offsetMin = new Vector2(16f, 0f); trt.offsetMax = new Vector2(-16f, 0f);
                label = t.AddComponent<TMPro.TextMeshProUGUI>();
                if (fontFrom != null) label.font = fontFrom.font;
                label.fontSize = 30; label.alignment = TMPro.TextAlignmentOptions.MidlineLeft; label.raycastTarget = false;
            }
            button.SetActive(true); button.transform.SetAsLastSibling(); Refresh();
        }
        catch (System.Exception e) { Plugin.Logger.LogError($"Group Training: adding the setting failed: {e}"); }
    }

    static void Toggle() { GroupTraining.Enabled.Value = !GroupTraining.Enabled.Value; Refresh(); }
    static void Refresh()
    {
        if (label == null) return;
        label.text = GroupTraining.Enabled.Value
            ? "Training dummies: <color=#7CFC7C>ON</color>  <size=70%>(private rooms with too few players)</size>"
            : "Training dummies: <color=#FF7070>OFF</color>";
    }
}
