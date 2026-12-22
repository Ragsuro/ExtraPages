using Game;
using HarmonyLib;
using TMPro;
using UI;
using UnityEngine;
using UnityEngine.UI;

namespace ExtraPages;

// A Skip button on the death scene that plays before each meeting: straight to the list of who died. Only this PC skips;
// the game then waits for the others itself, as it does for anyone whose scene ends first.
// The last words shown before the scene can't be skipped: they can be a clue.
[HarmonyPatch]
static class SkipDeathScene
{
    static GameObject root;
    static bool skipped;

    [HarmonyPostfix, HarmonyPatch(typeof(DeathReplayController), nameof(DeathReplayController.PlayTimeline))]
    static void Started(DeathReplayController __instance)
    {
        skipped = false;
        Hide();
        if (!ShinigamiBehaviour.InPrivateRoom || __instance.playingTimelineState != DeathReplayController.EDeathReplayState.DeathTimeline) return;
        try { Show(__instance.PossessedByDeath_DeathTimelineKey); }
        catch (System.Exception e) { Plugin.Logger.LogError($"Skip button failed: {e}"); Hide(); }
    }

    // Every way the scene can end, also when the match ends in the middle of it.
    [HarmonyPrefix, HarmonyPatch(typeof(DeathReplayController), nameof(DeathReplayController.OnPlayEndEvent))]
    static void Ended() => Hide();

    // The scene's own end: the game takes a picture of the screen, for behind the list, then stops the scene and goes on.
    // It must not run twice, which it would if the scene reaches its end while the skip's picture is being taken.
    [HarmonyPrefix, HarmonyPatch(typeof(TimelinePlayer), nameof(TimelinePlayer.OnReplayEndSignalReceived))]
    static bool Ending()
    {
        Hide(); // or the button is in the picture
        return !skipped;
    }

    static void Skip(string key)
    {
        var scene = GameContext.Instance?.TimelineManager?.GetTimelinePlayer(key);
        if (skipped || scene == null || !scene.IsPlaying) return;
        scene.OnReplayEndSignalReceived();
        skipped = true;
        Plugin.Logger.LogInfo($"Death scene skipped ({key})");
    }

    static void Show(string key)
    {
        var original = ShinigamiBehaviour.Hud?.TaskInfoUI?.CloseBtn;
        if (original == null) return;
        root = Overlay.Create("ExtraPages_SkipDeathScene");
        root.SetActive(false); // until it's done, so nothing on the copy starts running
        root.AddComponent<GraphicRaycaster>();
        var go = Object.Instantiate(original.gameObject, root.transform, false);
        TrainingCard.StripLocalizers(go);
        var button = go.GetComponent<ButtonBase>();
        MeetingButton.Detach(button);
        button.Action = InputActions.EActions.Common_Confirm; // E, or the controller's confirm button
        button.onSubmit.AddListener((UnityEngine.Events.UnityAction)(() => Skip(key)));
        foreach (var t in go.GetComponentsInChildren<TMP_Text>(true)) t.text = Lang.T("deathscene.skip");
        var r = go.GetComponent<RectTransform>();
        r.anchorMin = r.anchorMax = r.pivot = new Vector2(1, 0);
        r.anchoredPosition = new Vector2(-80, 130); // bottom right, above the chat, map and settings keys
        r.sizeDelta = new Vector2(364, 72);
        r.localScale = Vector3.one * 0.75f;
        go.SetActive(true);
        root.SetActive(true);
    }

    static void Hide()
    {
        if (root != null) { root.SetActive(false); Object.Destroy(root); } // Destroy alone waits until the end of the frame
        root = null;
    }
}
