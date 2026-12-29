using Game;
using HarmonyLib;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace ExtraPages;

// Hold Left Shift to run, for as long as the stamina bar lasts. Each PC runs its own player and stamina, and tells the others
// while its player is running (the player value below).
static class Sprint
{
    const float Boost = 1.4f;            // times the normal speed
    const float FullSeconds = 5f;        // of running, from a full bar
    const float RefillDelay = 1f;        // seconds after running before it refills, or tapping Shift would run almost for free
    const float RefillSeconds = 8f;      // from empty to full, while the bar was never emptied...
    const float SlowRefillSeconds = 12f; // ...and after it was, until it's full again

    internal static BepInEx.Configuration.ConfigEntry<int> Setting; // bound in Plugin.Load, synced by RoomRoleSettings

    static float stamina = 1f; // 0 to 1
    static float refillAt;     // when it starts refilling
    static bool emptied;       // refills slowly until full
    static bool letGo = true;  // after emptying the bar, Shift must be released before running again
    const string RunningKey = "mod_run";
    static bool told;          // what the others last heard: running or not
    static int movedFrame = -1, ranFrame = -1;
    static GameObject layer;
    static RectTransform fill;

    static bool On => Setting.Value == 1 && ShinigamiBehaviour.InPrivateRoom;
    static bool Held => Keyboard.current is { } keyboard && keyboard.leftShiftKey.isPressed;

    // Walking around, day or night: not the loading screen and intro before the first day, the day's results or a meeting.
    static bool Playing => ShinigamiBehaviour.Hud is { } hud && hud != null && !hud.IsMeetingOpen && !hud.IsDayResultWindowOpen && !hud.IsDayResultWindowClosing
                           && GameStateManager.IsInstanced && GameStateManager.CurrentState is GameStateManager.EGameState.Day or GameStateManager.EGameState.Night;

    // Between matches.
    internal static void ResetMatch()
    {
        stamina = 1f; emptied = false; letGo = true;
        if (layer != null) layer.SetActive(false);
    }

    // The game works out this frame's speed here, then moves the character by it.
    [HarmonyPatch(typeof(PlayerMovement), nameof(PlayerMovement.UpdateMoving))]
    static class SpeedPatch
    {
        static void Postfix(PlayerMovement __instance)
        {
            if (!__instance.IsMyPlayer || !On || __instance.IsDead) return;
            var speed = __instance.currentMovement;
            if (speed.sqrMagnitude <= 0f) return;
            movedFrame = Time.frameCount;
            if (!Held || !letGo) return;
            ranFrame = Time.frameCount;
            __instance.currentMovement = speed * Boost;
            stamina -= Time.deltaTime / FullSeconds;
            if (stamina > 0f) return;
            stamina = 0f; emptied = true; letGo = false;
        }
    }

    // Other players' characters: between position updates (5 a second) the game moves them at normal speed, and only closes a
    // tenth of the gap each time. Without this a runner would fall behind until the game teleports them.
    [HarmonyPatch(typeof(CharacterMovement), nameof(CharacterMovement.OnNetworkInput))]
    static class OthersSpeedPatch
    {
        static void Postfix(CharacterMovement __instance)
        {
            // Pushed or walking by itself: the game left the speed alone, so it must not be raised again.
            if (ShinigamiBehaviour.Offline || __instance.MoveState is CharacterMovement.EMoveState.Pushed or CharacterMovement.EMoveState.NavTo) return;
            if (!On || __instance.TryCast<PlayerMovement>() is not { } player || player.isNPC || player.IsMyPlayer || player.IsDummy) return;
            if (Players.Photon(player.ActorID) is { IsLocal: false } owner && Net.Get(owner, RunningKey) != null)
                __instance.currentMovement = __instance.currentMovement * Boost;
        }
    }

    // In the 3D and first-person views the game's own Left Shift frees the mouse cursor and stops the camera turning. Keep
    // that for standing still only.
    [HarmonyPatch(typeof(InputManager), nameof(InputManager.ActionHeld))]
    static class CursorKeyPatch
    {
        static void Postfix(InputActions.EActions action, ref bool __result)
        {
            if (__result && action == InputActions.EActions.Ingame_TPS_Cursor && movedFrame >= Time.frameCount - 1 && Held) __result = false;
        }
    }

    // Every frame: refills the bar and draws it.
    internal static void Tick(PlayerMovement me)
    {
        if (!Held) letGo = true;
        var running = ranFrame >= Time.frameCount - 1; // the character may move before or after this in a frame
        if (running != told && !ShinigamiBehaviour.Offline)
        {
            told = running;
            Net.SetMine(RunningKey, running ? "1" : null);
        }
        if (running) refillAt = Time.time + RefillDelay;
        else if (Time.time >= refillAt)
        {
            stamina = Mathf.Min(1f, stamina + Time.deltaTime / (emptied ? SlowRefillSeconds : RefillSeconds));
            if (stamina >= 1f) emptied = false;
        }
        var show = me != null && !me.IsDead && On && Playing;
        if (!show) { if (layer != null) layer.SetActive(false); return; }
        if (layer == null) Build();
        layer.SetActive(true);
        fill.anchorMax = new Vector2(stamina, 1f);
    }

    static void Build()
    {
        layer = Overlay.Create("ExtraPages Stamina");
        var back = Bar(layer.transform, new Color(0f, 0f, 0f, 0.6f));
        back.anchorMin = back.anchorMax = new Vector2(0.5f, 0f); // bottom centre
        back.anchoredPosition = new Vector2(0f, 40f);
        back.sizeDelta = new Vector2(300f, 12f);
        fill = Bar(back, Color.white);
        fill.anchorMin = Vector2.zero;
        fill.offsetMin = fill.offsetMax = Vector2.zero;
    }

    static RectTransform Bar(Transform parent, Color color)
    {
        var go = new GameObject("Bar");
        go.transform.SetParent(parent, false);
        var image = go.AddComponent<RawImage>(); // no texture: a plain rectangle
        image.color = color;
        image.raycastTarget = false;
        return image.rectTransform;
    }
}
