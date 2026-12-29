using System;
using System.Collections.Generic;
using Game;
using HarmonyLib;
using LunaOutGame;
using Photon.Pun;
using UnityEngine;
using UnityEngine.Rendering;

namespace ExtraPages;

// First Person: a third choice, "First Person", in Training's 3D view picker. It starts Training in the game's own 3D
// (TPS) mode, so mouse look and camera-relative movement work as usual, and then moves the camera to the character's
// eyes and hides the character's own body from that camera (its shadow stays).
// Multiplayer: a third choice, "First Person", in the room settings' Viewpoint Selection. The room is played in the
// game's 3D view; in a private room everyone with this mod plays it in first person (room property mod_firstperson).
// Never in public rooms (there it plays as 3D).
static class FirstPerson
{
    internal const int Choice = 2; // after EVisionMode.Normal (0) and TPS (1)
    internal static string Label => Lang.T("view.first_person");

    internal static BepInEx.Configuration.ConfigEntry<float> MouseDegrees, StickDegrees, FovExtra;
    internal static BepInEx.Configuration.ConfigEntry<bool> InvertY, RoomSetting;

    internal static void Bind(BepInEx.Configuration.ConfigFile config)
    {
        const string section = "First Person";
        MouseDegrees = config.Bind(section, "MouseDegreesPerPixel", 0.12f, "How far the view tilts up or down per pixel of mouse movement.");
        StickDegrees = config.Bind(section, "StickDegreesPerSecond", 120f, "How fast a gamepad's right stick tilts the view.");
        InvertY = config.Bind(section, "InvertY", false, "Moving the mouse up looks down instead.");
        FovExtra = config.Bind(section, "ExtraFieldOfView", 8f, "Degrees added to the game's field of view in first person.");
        RoomSetting = config.Bind(section, "FirstPersonRooms", false, "Set by choosing First Person in the room's Viewpoint Selection: rooms you host play in first person (private rooms only).");
    }
}

// Training's view picker.
[HarmonyPatch]
static class FirstPersonTrainingPatch
{
    internal static bool Chosen; // set each time Training starts

    static void Ensure(TrainingVisionModeSelect s)
    {
        var ids = s.selectionIdList;
        if (ids != null && !ids.Contains(FirstPerson.Choice)) ids.Add(FirstPerson.Choice);
    }

    [HarmonyPostfix, HarmonyPatch(typeof(TrainingVisionModeSelect), nameof(TrainingVisionModeSelect.Setup))]
    static void Setup(TrainingVisionModeSelect __instance) => Ensure(__instance);

    [HarmonyPrefix, HarmonyPatch(typeof(TrainingVisionModeSelect), nameof(TrainingVisionModeSelect.ChangeSelection))]
    static void ChangeSelection(TrainingVisionModeSelect __instance) => Ensure(__instance);

    // The game names a choice from its enum ("VisionMode_" + name); ours has no name, so write it.
    [HarmonyPostfix, HarmonyPatch(typeof(TrainingVisionModeSelect), nameof(TrainingVisionModeSelect.SetCurrentSelection))]
    static void SetCurrentSelection(TrainingVisionModeSelect __instance, int index)
    {
        var ids = __instance.selectionIdList;
        if (ids != null && index >= 0 && index < ids.Count && ids[index] == FirstPerson.Choice && __instance.nameText != null)
            __instance.nameText.text = FirstPerson.Label;
    }

    // Read when Training starts: play first person as the game's 3D mode.
    [HarmonyPostfix, HarmonyPatch(typeof(TrainingVisionModeSelect), nameof(TrainingVisionModeSelect.GetCurrentSelectionId))]
    static void GetCurrentSelectionId(ref int __result)
    {
        Chosen = __result == FirstPerson.Choice;
        if (!Chosen) return;
        __result = (int)EVisionMode.TPS;
        Plugin.Logger.LogInfo("First person chosen: Training starts in 3D mode with the camera at the eyes");
    }
}

// The multiplayer setting: a third choice in the room's Viewpoint Selection, and the room property the host keeps
// in step with it.
[HarmonyPatch]
static class FirstPersonRoomPatch
{
    const string Key = "mod_firstperson";
    static bool changed; // the host picked something since the last sync

    // InPrivateRoom also counts being offline, where there may be no room to read.
    static bool PrivateRoom => PhotonNetwork.CurrentRoom != null && ShinigamiBehaviour.InPrivateRoom;

    static string Shared()
    {
        var props = PhotonNetwork.CurrentRoom.CustomProperties;
        Il2CppSystem.Object key = Key;
        return props != null && props.ContainsKey(key) ? props[key]?.ToString() : null;
    }

    // Is this room a first-person room? (read by everyone with the mod)
    internal static bool On => PrivateRoom && Shared() == "1";

    // Once a second (ShinigamiBehaviour): the host shares the setting. Only for a new room or after a change: if the host
    // leaves, the next host's own setting must not switch everyone's view in the middle of a match.
    internal static void Sync()
    {
        if (ShinigamiBehaviour.Offline || !PrivateRoom) return;
        if (!PhotonNetwork.IsMasterClient) { changed = false; return; }
        var have = Shared();
        if (have != null && !changed) return;
        changed = false;
        var want = FirstPerson.RoomSetting.Value ? "1" : "0";
        if (have == want) return;
        Il2CppSystem.Object key = Key, value = want;
        var set = new ExitGames.Client.Photon.Hashtable();
        set[key] = value;
        PhotonNetwork.CurrentRoom.SetCustomProperties(set, null, null);
        Plugin.Logger.LogInfo($"First person rooms: room set to {(want == "1" ? "first person" : "normal")}");
    }

    // Viewpoint Selection lists Default and 3D; add First Person (played as 3D).
    [HarmonyPostfix, HarmonyPatch(typeof(RoomCreateItem_VisionMode), nameof(RoomCreateItem_VisionMode.Setup))]
    static void AddChoice(RoomCreateItem_VisionMode __instance)
    {
        var items = __instance.items;
        if (items == null || !ShinigamiBehaviour.InPrivateRoom) return;
        if (items.Count == FirstPerson.Choice) items.Add(FirstPerson.Label);
        var bs = __instance.basicSettings;
        // In someone else's room, show what that room plays, not our own setting.
        var first = PhotonNetwork.CurrentRoom != null && !PhotonNetwork.IsMasterClient ? On : FirstPerson.RoomSetting.Value;
        if (first && bs != null && bs.VisionMode == EVisionMode.TPS) __instance.selectionIndex = FirstPerson.Choice;
    }

    [HarmonyPrefix, HarmonyPatch(typeof(RoomCreateItem_VisionMode), nameof(RoomCreateItem_VisionMode.OnCounterChange))]
    static bool Chose(RoomCreateItem_VisionMode __instance, int newValue)
    {
        FirstPerson.RoomSetting.Value = newValue == FirstPerson.Choice;
        changed = true;
        if (newValue != FirstPerson.Choice) return true;
        __instance.selectionIndex = FirstPerson.Choice;
        if (__instance.basicSettings != null) __instance.basicSettings.VisionMode = EVisionMode.TPS;
        return false;
    }

    [HarmonyPostfix, HarmonyPatch(typeof(RoomCreateItem_VisionMode), nameof(RoomCreateItem_VisionMode.GetText))]
    static void Name(EVisionMode mode, ref string __result) { if ((int)mode == FirstPerson.Choice) __result = FirstPerson.Label; }
}

// The camera itself.
[HarmonyPatch]
static class FirstPersonViewPatch
{
    static Transform head;
    static PlayerMovement headOf;
    static IntPtr player;               // whose match state this is
    static readonly List<(Renderer renderer, ShadowCastingMode shadows)> body = new(); // with the game's own shadow setting
    static float refreshAt;
    static float pitch;                 // degrees, + looks down
    static bool binoculars;
    static float baseFov, setFov = -1f;
    static Vector3 heldPos; static Quaternion heldRot; static bool hasHeld;
    static bool failed;                 // an error this match: back to the game's 3D view instead of failing every frame

    // Between matches (Plugin.Refresh), and when our character is replaced without a gap (Training restarted).
    internal static void ResetMatch()
    {
        ShowBody(true);
        head = null; headOf = null; player = IntPtr.Zero; refreshAt = 0f;
        pitch = 0f; hasHeld = false; binoculars = false; failed = false; activeFrame = -1;
    }

    // In 3D view the game cuts a round hole through walls between the camera and your character. In first person
    // that hole is right in front of your eyes, so close walls look see-through: shrink it to nothing.
    static CameraToFocusPointCutoutChecker cutter; static float cutterMax = -1f, nextCutterSearch;
    static void Cutout(bool off)
    {
        if (cutter == null)
        {
            cutterMax = -1f;
            if (!off || Time.unscaledTime < nextCutterSearch) return; // scene searches are slow: once a second at most
            nextCutterSearch = Time.unscaledTime + 1f;
            cutter = UnityEngine.Object.FindObjectOfType<CameraToFocusPointCutoutChecker>();
            if (cutter == null) return;
        }
        if (off) { if (cutterMax < 0f) cutterMax = cutter.cutoutRadiusMax; cutter.cutoutRadiusMax = 0f; cutter.cutoutRadius = 0f; }
        else if (cutterMax >= 0f) { cutter.cutoutRadiusMax = cutterMax; cutterMax = -1f; }
    }

    // Looking through binoculars moves the camera to them; leave it there.
    [HarmonyPostfix, HarmonyPatch(typeof(PlaySceneUI), nameof(PlaySceneUI.SetToBinocularsScene))]
    static void SetToBinocularsScene(bool set) { binoculars = set; activeFrame = -1; }

    // Worked out once per frame: the scenery patches below ask for every object.
    static bool active; static int activeFrame = -1;
    internal static bool Active
    {
        get
        {
            if (activeFrame == Time.frameCount) return active;
            activeFrame = Time.frameCount;
            active = false; // stays off if the check fails
            return active = IsActive();
        }
    }

    static bool IsActive()
    {
        if (failed || !InGameSettings.IsInstanced || !GameContext.IsInstanced) return false;
        var gs = InGameSettings.Instance;
        var ctx = GameContext.Instance;
        if (gs.VisionMode != EVisionMode.TPS || ctx.MyPlayer == null) return false;
        if (!(gs.IsTraining ? FirstPersonTrainingPatch.Chosen : FirstPersonRoomPatch.On)) return false;
        // Watching another player (after dying): the game's own 3D view, or we'd be stuck at our body.
        if (ctx.FocusingPlayer != null && ctx.FocusingPlayer.Pointer != ctx.MyPlayer.Pointer) return false;
        return !(ctx.SceneUI != null && ctx.SceneUI.IsMeetingOpen) && !binoculars; // meetings and binoculars use the game's own camera
    }

    // MainCamera.UpdateMatrix writes the camera's place each frame from the 3D camera's own state; afterwards,
    // move it to the eyes. The rotation (mouse look) is kept.
    [HarmonyPostfix, HarmonyPatch(typeof(MainCamera), nameof(MainCamera.UpdateMatrix))]
    static void UpdateMatrix(MainCamera __instance)
    {
        try { Place(__instance); }
        catch (Exception e)
        {
            if (!failed) Plugin.Logger.LogError($"First person failed, back to the 3D view for this match: {e}");
            failed = true; activeFrame = -1;
        }
    }

    static void Place(MainCamera main)
    {
        if (GameContext.IsInstanced && GameContext.Instance.MyPlayer is { } mine && mine.Pointer != player)
        {
            ResetMatch();
            player = mine.Pointer;
        }
        if (!Active)
        {
            if (body.Count > 0) ShowBody(true);
            pitch = 0f; hasHeld = false;
            Cutout(false);
            if (setFov >= 0f) // give the game its own field of view back
            {
                var c0 = main.Camera;
                if (c0 != null && Math.Abs(c0.fieldOfView - setFov) < 0.01f) c0.fieldOfView = baseFov;
                setFov = -1f;
            }
            return;
        }
        Cutout(true);
        var me = GameContext.Instance.MyPlayer;
        if (headOf == null || headOf.Pointer != me.Pointer || Time.time > refreshAt)
        {
            ShowBody(true); // undo on the old list before refreshing it
            headOf = me; head = Find(me.transform, "Freddy_C_Head") ?? Find(me.transform, "C_Head"); // the extra character has a head of his own
            refreshAt = Time.time + (head == null ? 0.25f : 1f); // the model may still be loading
            foreach (var r in me.GetComponentsInChildren<Renderer>(true))
                if (r != null && r.TryCast<ParticleSystemRenderer>() == null) body.Add((r, r.shadowCastingMode));
        }
        if (head == null) return;
        var cam = main.Camera;
        if (cam == null) return;
        var t = cam.transform;
        // While the Death Note (or the notebook, or another window) is open the mouse is for the page: hold the
        // view exactly where it was, ignoring the mouse and the writing animation's head movement.
        var ui = GameContext.Instance.SceneUI;
        bool frozen = ui != null && ((ui.DeathNote != null && ui.DeathNote.IsShow) || ui.IsNoteBookOpen || ui.IsUIFocused || ui.IsGameMapOpen);
        if (!frozen || !hasHeld)
        {
            Look(t);
            // Eye in front of the face, but never inside a wall: pull back to just short of anything in the way.
            var centre = head.position + Vector3.up * 0.15f;
            float want = 0.15f, got = want;
            // (SphereCastAll is stripped from this game build; a ray with a 0.12 m margin does the same job)
            foreach (var h in Physics.RaycastAll(centre, t.forward, want + 0.12f, ~0, QueryTriggerInteraction.Ignore))
                if (h.collider.GetComponentInParent<CharacterMovement>() == null) got = Math.Min(got, Math.Max(0f, h.distance - 0.12f));
            heldPos = centre + t.forward * got; heldRot = t.rotation; hasHeld = true;
        }
        // The game rewrites the place, near plane and field of view every frame, so a held view needs all of them too.
        t.position = heldPos; t.rotation = heldRot;
        if (cam.nearClipPlane > 0.05f) cam.nearClipPlane = 0.05f;
        // A slightly wider view: remember the game's own value (whenever it changes it) and add a few degrees.
        if (setFov < 0f || Math.Abs(cam.fieldOfView - setFov) > 0.01f) baseFov = cam.fieldOfView;
        setFov = baseFov + FirstPerson.FovExtra.Value; cam.fieldOfView = setFov;
        ShowBody(false);
    }

    // The 3D camera only turns left and right; up and down is added here. The mouse tilts while the game's
    // mouse-look button is held (as it turns), a gamepad's right stick tilts as it turns.
    static void Look(Transform t)
    {
        var focus = GameContext.Instance.CameraFocus;
        float dy = 0f;
        var mouse = UnityEngine.InputSystem.Mouse.current;
        if (focus != null && focus.IsTPSCameraControlledByMouse() && mouse != null)
        {
            float d = mouse.delta.ReadValue().y;
            if (Math.Abs(d) < 300f) dy = d * FirstPerson.MouseDegrees.Value; // larger jumps are the game re-centring the cursor
        }
        else dy = InputManager.ViewInput.y * FirstPerson.StickDegrees.Value * Time.unscaledDeltaTime;
        pitch = Mathf.Clamp(pitch - (FirstPerson.InvertY.Value ? -dy : dy), -80f, 80f);
        t.rotation = Quaternion.Euler(pitch, t.eulerAngles.y, 0f);
    }

    // In 3D view the game fades walls and hides room scenery so you can see your character from outside; in first
    // person that just makes walls see-through, so keep everything solid and shown.
    [HarmonyPrefix, HarmonyPatch(typeof(HideableVisualObject), nameof(HideableVisualObject.SetHideStrength))]
    static void SetHideStrength(ref float strength) { if (Active) strength = 0f; }

    [HarmonyPrefix, HarmonyPatch(typeof(MapArea), nameof(MapArea.SetVisualObjectVisible))]
    static void SetVisualObjectVisible(ref bool set) { if (Active) set = true; }

    static void ShowBody(bool show)
    {
        foreach (var (r, shadows) in body)
            if (r != null) r.shadowCastingMode = show ? shadows : ShadowCastingMode.ShadowsOnly;
        if (show) body.Clear();
    }

    static Transform Find(Transform t, string name)
    {
        if (t.name == name) return t;
        for (int i = 0; i < t.childCount; i++) { var f = Find(t.GetChild(i), name); if (f != null) return f; }
        return null;
    }
}
