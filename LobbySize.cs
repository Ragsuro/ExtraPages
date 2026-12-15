using System;
using GRNetwork;
using HarmonyLib;
using LunaOutGame;
using Photon.Pun;

namespace ExtraPages;

// Private rooms can be made for, and started with, as few as 2 players (the game's minimum is 4).
// The game's own checks live in native code, so we only see their results: these patches log what they
// decide and overrule only a "can't start" in a private room with at least MinPlayers people in it.
static class LobbySize
{
    internal const int MinPlayers = 2;

    static int PlayerCount => PhotonNetwork.CurrentRoom?.PlayerCount ?? 0;
    static bool Allowed => PhotonNetwork.InRoom && ShinigamiBehaviour.InPrivateRoom && PlayerCount >= MinPlayers;

    // Room creation: the "max players" setting can go down to 2.
    [HarmonyPatch(typeof(RoomCreateItem_MaxPlayerCount), nameof(RoomCreateItem_MaxPlayerCount.MinValue), MethodType.Getter)]
    static class MaxPlayerSetting
    {
        static void Postfix(ref int __result) => __result = Math.Min(__result, MinPlayers);
    }

    // Starting the match.
    [HarmonyPatch(typeof(NetworkManager), nameof(NetworkManager.CanStartGame))]
    static class CanStart
    {
        static void Postfix(ref bool __result) => Decide(ref __result, "NetworkManager");
    }

    [HarmonyPatch(typeof(PhotonInterface), nameof(PhotonInterface.CanStartGame))]
    static class CanStartPhoton
    {
        static void Postfix(ref bool __result) => Decide(ref __result, "PhotonInterface");
    }

    static void Decide(ref bool result, string who)
    {
        var allowed = !result && Allowed;
        Plugin.Logger.LogInfo($"{who}.CanStartGame: game says {result}, players {PlayerCount}, private {ShinigamiBehaviour.InPrivateRoom}{(allowed ? " -> allowed by Extra Pages" : "")}");
        if (allowed) result = true;
    }

    // The start button greys itself out below 4 players; re-enable it in private rooms.
    [HarmonyPatch(typeof(RoomSceneMainUI), nameof(RoomSceneMainUI.RefreshGameStartButton))]
    static class StartButton
    {
        static void Postfix(RoomSceneMainUI __instance)
        {
            var button = __instance.StartGameButton;
            if (button == null) return;
            Plugin.Logger.LogInfo($"Start button: interactable {button.interactable}, players {PlayerCount}, private {ShinigamiBehaviour.InPrivateRoom}");
            if (!button.interactable && Allowed && PhotonNetwork.IsMasterClient) button.interactable = true;
        }
    }
}
