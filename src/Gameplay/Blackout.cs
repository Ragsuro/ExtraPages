using System.Linq;
using System.Reflection;
using Game;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace ExtraPages;

// Team Kira's Blackout Command Card: while it runs, everyone but Team Kira only sees a circle around their character, and
// L (or N) and Watari can't use the transceiver or the cameras. The game itself hands the card out, runs its timer and tells
// every PC which card is running, so nothing else is shared. It also allows only one running card at a time, for both teams.
static class Blackout
{
    const int Seconds = 30;
    const float Radius = 0.3f; // of the screen's height
    const byte Id = 250;       // sent as one byte; the game's own cards have low numbers
    const ETaskType NoEffect = (ETaskType)210; // the first number the game has no effect for

    internal static BepInEx.Configuration.ConfigEntry<int> Setting; // bound in Plugin.Load, synced by RoomRoleSettings

    static CommandCardData card;
    static GameObject layer;
    static RawImage image;

    // Is the card running? The same answer on every PC.
    static bool On => TaskManager.IsInstanced && TaskManager.Instance.CommandCardTask is { } task && task != null
                      && IsOurs(task) && !task.IsCompleted && !task.IsKilled;
    static bool IsOurs(TaskProcessor task) => task.CommandCardData?.ID == Id;

    internal static bool Locks(EPlayerRoleDetail role) =>
        role is EPlayerRoleDetail.Detective or EPlayerRoleDetail.Detective_2 or EPlayerRoleDetail.Detective_Help && On;

    // The game's cards are data without a way to add one, so ours is a copy of two: how it runs comes from an L card that only
    // has an effect (no places or objects of its own), who can use it and its icons from a Team Kira card.
    static CommandCardData Card(SOTaskData data)
    {
        if (card != null) return card;
        var all = data.CommandCardDataList.ToArray().Where(c => c != null).ToArray();
        var runs = all.FirstOrDefault(c => c.Type is ETaskType.BuffEXP or ETaskType.BlockNPCKill or ETaskType.BlockInfo);
        var kira = all.FirstOrDefault(c => c.UsableRoles?.Length > 0 && c.PlayerGroupType == EPlayerGroupTypes.Killer);
        if (runs == null || kira == null || all.Any(c => c.ID == Id))
        {
            Plugin.Logger.LogError($"Blackout card: can't be made (effect card {runs?.ID}, Kira card {kira?.ID}, IDs {string.Join(",", all.Select(c => c.ID))})");
            return null;
        }
        var made = new CommandCardData();
        foreach (var p in typeof(CommandCardData).GetProperties(BindingFlags.Public | BindingFlags.Instance))
            if (p.CanWrite && (p.DeclaringType == typeof(CommandCardData) || p.DeclaringType == typeof(TaskData))) p.SetValue(made, p.GetValue(runs));
        made.ID = Id;
        made.Type = NoEffect;
        made.TimeLimit = Seconds;
        made.UsableRoles = kira.UsableRoles;
        made.TaskIcon = kira.TaskIcon;
        made.CommandIcon = kira.CommandIcon;
        made.CommandIconFrame = kira.CommandIconFrame;
        made.AdviceType = EAdviceCommandCard.None;
        made.AddLevelOnTimeLimit = 0;
        made.PopSpawnSetID = made.PopSpawnSetID2 = made.DestinationSpawnSetID = made.DoorSetID = -1;
        made.SelectPlayer = false;
        // Empty, not null: the game looks these up in a dictionary. Without its own cut-in, the card gets its team's.
        made.TimelineKeyOnStartCutIn = made.TimelineKeyOnStart = made.TimelineKeyOnLoop = made.TimelineKeyOnEnd = made.TimelineKeyOnSuccess = made.TimelineKeyOnFail = "";
        made.TitleText = Line("title");
        made.DescText = made.DetailText = Line("desc");
        made.CompleteSuccessText = made.CompleteFailText = Line("end");
        Plugin.Logger.LogInfo($"Blackout card: made from cards {runs.ID} ({runs.Type}) and {kira.ID} ({kira.Type})");
        return card = made;
    }
    static STextSetter Line(string name) => new(GRLocalization.ELocalizeTable.InGameText, RoomRoleSettings.LangKey("blackout." + name));

    // Every PC looks cards up by number. Not tied to the setting: a card already handed out must keep working.
    [HarmonyPatch(typeof(SOTaskData), nameof(SOTaskData.GetCommandData))]
    static class LookupPatch
    {
        static bool Prefix(SOTaskData __instance, int commandId, ref CommandCardData __result)
        {
            if (commandId != Id) return true;
            __result = Card(__instance);
            return false;
        }
    }

    // The host picks each match's cards here (the second one is Training's). Ours comes on top, with Team Kira's first card.
    [HarmonyPatch]
    static class DealPatch
    {
        [HarmonyPostfix, HarmonyPatch(typeof(SOGameMap), nameof(SOGameMap.GetKillerCardFromLevel))]
        static void Match(Il2CppSystem.Collections.Generic.List<CardGetInfo> __result) => Add(__result);

        [HarmonyPostfix, HarmonyPatch(typeof(SOGameMap), nameof(SOGameMap.GetAllKillerCardFromLevel))]
        static void Training(Il2CppSystem.Collections.Generic.List<CardGetInfo> __result) => Add(__result);

        static void Add(Il2CppSystem.Collections.Generic.List<CardGetInfo> cards)
        {
            if (cards == null || Setting.Value == 0 || !ShinigamiBehaviour.InPrivateRoom) return;
            if (Card(ResourceManager.TaskData) is not { } ours) return;
            var level = cards.Count > 0 ? cards.ToArray().Min(c => c.LevelRate) : 0f;
            cards.Add(new CardGetInfo { Card = ours, LevelRate = level });
            Plugin.Logger.LogInfo($"Blackout card: added for Team Kira at level rate {level}");
        }
    }

    // The task object comes from L's card: make it Team Kira's (or it would use up L's turn), and one that just runs out,
    // neither won nor lost.
    [HarmonyPatch(typeof(TaskProcessor), nameof(TaskProcessor.SetupTaskData))]
    static class TeamPatch
    {
        static void Postfix(TaskProcessor __instance)
        {
            if (!IsOurs(__instance)) return;
            __instance.TaskType = TaskProcessor.ETaskSlotType.Sabotage;
            __instance.HasResultStatus = false;
        }
    }

    // Greys out the transceiver button and the text chat's private tab, which the game checks each time.
    [HarmonyPatch(typeof(PlaySceneUI), nameof(PlaySceneUI.CanInteractTransceiver))]
    static class TransceiverButtonPatch
    {
        static void Postfix(EPlayerRoleDetail role, ref bool __result) => __result = __result && !Locks(role);
    }

    // The voice itself, held by key or button.
    [HarmonyPatch(typeof(PlayerVCController), nameof(PlayerVCController.EnableTransceiver))]
    static class TransceiverVoicePatch
    {
        static void Prefix(PlayerVCController __instance, ref bool set)
        {
            if (set && __instance.playerMovement is { } p && p != null && Locks(p.RoleDetail)) set = false;
        }
    }

    // Every frame, after the game moved its camera.
    internal static void LateTick()
    {
        var me = GameContext.IsInstanced ? GameContext.Instance.MyPlayer : null;
        var on = me != null && On;
        if (on && Locks(me.RoleDetail)) CloseLines(me);
        // The dead and spectators see everything anyway.
        var dark = on && !me.IsKiraTeam() && !Players.ISpectate && !ShinigamiBehaviour.InMeeting;
        if (!dark) { if (layer != null) layer.SetActive(false); return; }
        if (layer == null && !Build()) return;
        layer.SetActive(true);
        var cam = me.mainCamera != null ? me.mainCamera.Camera : null;
        var at = new Vector3(0.5f, 0.5f, 1f);
        if (cam != null && !FirstPersonViewPatch.Active) at = cam.WorldToViewportPoint(me.transform.position + Vector3.up);
        // The picture is the circle's square; its solid edge repeats over the rest of the screen.
        float height = 1f / (2f * Radius), width = height * Screen.width / Screen.height;
        image.uvRect = new Rect(0.5f - at.x * width, 0.5f - at.y * height, width, height);
    }

    // Ends what was already open when the card started, and whatever gets opened during it.
    static void CloseLines(PlayerMovement me)
    {
        if (me.VCController != null) me.VCController.EnableTransceiver(false);
        var ui = GameContext.Instance.SceneUI;
        if (ui != null && ui.IsGameMapSurveillanceCameraUIOpen) ui.ShowGameMap(false, GameMapType.SurCam);
        if (GameContext.Instance.SurveillanceCamera != null) GameContext.Instance.CloseSurveillanceCamera();
    }

    // Drawn by the HUD's own camera, between the players' name tags (from 15 up), which would give positions away, and the
    // task icons (28), radar arrows (29) and HUD (100).
    const int Order = 27;
    static bool Build()
    {
        // The HUD's own canvas: the windows inside it that are closed say WorldSpace, whatever they really are.
        var ui = GameContext.Instance.SceneUI;
        var hud = ui != null ? ui.GetComponentInParent<Canvas>()?.rootCanvas : null;
        if (hud == null || (hud.renderMode == RenderMode.ScreenSpaceCamera && hud.worldCamera == null)) return false;
        layer = Overlay.Create("ExtraPages Blackout");
        layer.layer = hud.gameObject.layer; // the HUD's camera only draws its own layer
        var canvas = layer.GetComponent<Canvas>();
        canvas.renderMode = hud.renderMode;
        canvas.worldCamera = hud.worldCamera;
        canvas.planeDistance = hud.planeDistance;
        canvas.sortingLayerID = hud.sortingLayerID;
        canvas.sortingOrder = Order;
        const int size = 256;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontUnloadUnusedAsset };
        var pixels = new Color32[size * size];
        for (var i = 0; i < pixels.Length; i++)
        {
            var d = new Vector2(i % size + 0.5f - size / 2f, i / size + 0.5f - size / 2f).magnitude / (size / 2f);
            pixels[i] = new Color(0f, 0f, 0f, Mathf.InverseLerp(0.8f, 0.97f, d)); // solid before the edge, which repeats
        }
        tex.SetPixels32(pixels);
        tex.Apply();
        var go = new GameObject("Darkness") { layer = layer.layer };
        go.transform.SetParent(layer.transform, false);
        image = go.AddComponent<RawImage>();
        image.texture = tex;
        image.raycastTarget = false;
        var r = image.rectTransform;
        r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one;
        r.offsetMin = r.offsetMax = Vector2.zero;
        return true;
    }
}
