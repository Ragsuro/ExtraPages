using System;
using GRNetwork;
using HarmonyLib;
using LunaOutGame;
using Photon.Pun;

namespace ExtraPages;

// Private rooms can be made for, and started with, as few as 2 players (the game's minimum is 4).
// The game's own "at least 4" check is compiled native code we can't edit, so while the host clicks Start
// in a private room with 2-3 players, room player counts read as 4 to it.
static class LobbySize
{
    internal const int MinPlayers = 2;
    const int GameMinimum = 4;
    static string lastButtonLog;

    static int PlayerCount => PhotonNetwork.CurrentRoom?.PlayerCount ?? 0;
    static bool Allowed => PhotonNetwork.InRoom && ShinigamiBehaviour.InPrivateRoom && PlayerCount >= MinPlayers;

    // Room creation: the "max players" setting can go down to 2.
    [HarmonyPatch(typeof(RoomCreateItem_MaxPlayerCount), nameof(RoomCreateItem_MaxPlayerCount.MinValue), MethodType.Getter)]
    static class MaxPlayerSetting
    {
        static void Postfix(ref int __result) => __result = Math.Min(__result, MinPlayers);
    }

    // The start button greys itself out below 4 players; re-enable it for the host in private rooms.
    [HarmonyPatch(typeof(RoomSceneMainUI), nameof(RoomSceneMainUI.RefreshGameStartButton))]
    static class StartButton
    {
        static void Postfix(RoomSceneMainUI __instance)
        {
            var button = __instance.StartGameButton;
            if (button == null) return;
            var log = $"Start button: interactable {button.interactable}, players {PlayerCount}, private {ShinigamiBehaviour.InPrivateRoom}";
            if (log != lastButtonLog) { Plugin.Logger.LogInfo(log); lastButtonLog = log; } // called often: log changes only
            startButton = button.Pointer;
            if (Allowed && PhotonNetwork.IsMasterClient) button.SetInteractable(true);
        }
    }

    static IntPtr startButton;

    // The game greys the start button out again through SetInteractable(false) (it flashed back to grey); keep it on.
    [HarmonyPatch(typeof(OutGameButtonBase), nameof(OutGameButtonBase.SetInteractable))]
    static class KeepStartButtonOn
    {
        static void Prefix(OutGameButtonBase __instance, ref bool isInteractable)
        {
            if (!isInteractable && __instance.Pointer == startButton && Allowed && PhotonNetwork.IsMasterClient) isInteractable = true;
        }
    }

    [HarmonyPatch(typeof(RoomScene), nameof(RoomScene.OnClickedStartGameButton))]
    static class StartClick
    {
        static void Prefix()
        {
            var players = PlayerCount;
            var fake = Allowed && players < GameMinimum;
            Plugin.Logger.LogInfo($"Start clicked: players {players}, private {ShinigamiBehaviour.InPrivateRoom}, count shown as 4: {fake}");
            clickFrame = UnityEngine.Time.frameCount;
            // shortcut: keeps the count faked for 2 s in case the check runs after the click returns; narrow once we know where it is.
            if (fake) fakeUntil = UnityEngine.Time.realtimeSinceStartup + 2f;
        }
    }

    static int clickFrame;
    static float fakeUntil;
    static bool faking => UnityEngine.Time.realtimeSinceStartup < fakeUntil;

    [HarmonyPatch(typeof(RoomScene), nameof(RoomScene.ShowStartGameErrorPopup))]
    static class StartError
    {
        // Same frame as the click = the check is inside the click; later = it runs afterwards (or came back from a server).
        static void Prefix(EWarningType warningType) =>
            Plugin.Logger.LogInfo($"Game refused to start: {warningType} ({(int)warningType}), {UnityEngine.Time.frameCount - clickFrame} frames after the click, count faked then: {faking}");
    }

    [HarmonyPatch(typeof(PhotonRoom), nameof(PhotonRoom.GetPlayerCount))]
    static class RoomCount
    {
        static void Postfix(ref int __result) { if (faking) __result = Math.Max(__result, GameMinimum); }
    }

    [HarmonyPatch(typeof(PhotonRoom), nameof(PhotonRoom.PlayerCount), MethodType.Getter)]
    static class RoomCountProp
    {
        static void Postfix(ref int __result) { if (faking) __result = Math.Max(__result, GameMinimum); }
    }

    [HarmonyPatch(typeof(Photon.Realtime.Room), nameof(Photon.Realtime.Room.PlayerCount), MethodType.Getter)]
    static class PhotonCount
    {
        static void Postfix(ref byte __result) { if (faking) __result = Math.Max(__result, (byte)GameMinimum); } // Photon stores it as a byte
    }
}
