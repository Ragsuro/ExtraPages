using System.Collections.Generic;
using System.Linq;
using Game;
using HarmonyLib;
using Photon.Pun;
using UnityEngine;
using EWinner = Game.GameStateManager.EWinner;
using EWinReason = Game.GameStateManager.EWinReason;
using EGameState = Game.GameStateManager.EGameState;
using PhotonHashtable = ExitGames.Client.Photon.Hashtable;

namespace ExtraPages;

// Joke win condition: the first human player to stand still for StillSeconds during field play wins for their team.
// Decided by the host (or offline), which then calls the game's own SetWinner, so the result syncs to everyone.
[HarmonyPatch]
static class StandStillWin
{
    const string PropKey = "mod_stillwinner"; // room property: winner's name, for modded non-host players' results screen
    const float SampleEvery = 0.5f, MoveTolerance = 0.05f;
    static readonly Dictionary<int, (Vector3 pos, float stillSince)> track = new();
    static float nextSample;
    internal static string WinnerName;

    // Called every frame from ShinigamiBehaviour.Update.
    internal static void Tick()
    {
        if (!Plugin.StandStillEnabled.Value || Time.time < nextSample) return;
        nextSample = Time.time + SampleEvery;
        if (!ShinigamiBehaviour.InPrivateRoom || !(ShinigamiBehaviour.Offline || PhotonNetwork.IsMasterClient)) return;

        var gsm = GameStateManager.Instance;
        // Only count while players walk around: not in the intro, meetings, arrests or after the game ends.
        if (gsm == null || GameStateManager.IsGameOver || !gsm.IsFieldPhase || (gsm.State != EGameState.Day && gsm.State != EGameState.Night))
        { track.Clear(); WinnerName = null; return; }

        foreach (var p in Object.FindObjectsOfType<PlayerMovement>())
        {
            if (p.IsDummy || p.isNPC || p.IsDead) continue; // humans only
            var pos = p.transform.position;
            if (!track.TryGetValue(p.ActorID, out var t) || Vector3.Distance(t.pos, pos) > MoveTolerance)
            { track[p.ActorID] = (pos, Time.time); continue; }
            if (Time.time - t.stillSince < Plugin.StillSeconds.Value) continue;

            DeclareWinner(gsm, p);
            return;
        }
    }

    static void DeclareWinner(GameStateManager gsm, PlayerMovement p)
    {
        WinnerName = p.CharacterName;
        var winner = p.Role switch
        {
            EPlayerRoles.Killer => EWinner.Killer,
            EPlayerRoles.Terrorist => EWinner.Terrorist,
            _ => EWinner.Detective, // L's team and plain Investigators
        };
        Plugin.Logger.LogInfo($"Stand-still win: {WinnerName} ({p.Role}) -> {winner}");
        if (!ShinigamiBehaviour.Offline)
        {
            var props = new PhotonHashtable();
            Il2CppSystem.Object key = PropKey, value = WinnerName;
            props[key] = value;
            PhotonNetwork.CurrentRoom.SetCustomProperties(props, null, null);
        }
        track.Clear();
        gsm.SetWinner(winner, EWinReason.OpponentKilled, 0, false);
        // SetWinner only records the result; entering EndGame is what plays the win scene and results screen.
        gsm.ChangeState(EGameState.EndGame);
    }

    // Results screen: replace the win reason with who stood still.
    [HarmonyPostfix, HarmonyPatch(typeof(GameResultUI), nameof(GameResultUI.ShowWinner))]
    static void AfterShowWinner(GameResultUI __instance)
    {
        var name = WinnerName;
        if (name == null && !ShinigamiBehaviour.Offline)
        {
            Il2CppSystem.Object key = PropKey;
            var props = PhotonNetwork.CurrentRoom?.CustomProperties;
            if (props != null && props.ContainsKey(key)) name = props[key]?.ToString();
        }
        if (name == null || __instance.WinReasonText == null) return;
        __instance.WinReasonText.text = $"{name} stood still for {Plugin.StillSeconds.Value:0} seconds!";
        WinnerName = null;
    }
}
