using System.IO;
using HarmonyLib;
using LunaOutGame;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Video;

namespace ExtraPages;

// Title screen and main menu background: loops plugins/ExtraPages/assets/menu/menu.mp4 (a GIF converted with ffmpeg; Unity can't play GIFs)
// over the 3D room behind the menu, if that file exists. It's a canvas on the menu's UI camera, ordered under the menu (TopUI, 101),
// parented to the title scene's UI so it goes away with that scene.
[HarmonyPatch(typeof(TitleScene))]
static class MenuBackgroundPatch
{
    static readonly string File_ = Path.Combine(BepInEx.Paths.PluginPath, "ExtraPages", "assets", "menu", "menu.mp4");
    static GameObject root;

    [HarmonyPostfix, HarmonyPatch(nameof(TitleScene.Title_Enter))]
    static void AfterTitleEnter(TitleScene __instance) => Create(__instance);

    [HarmonyPostfix, HarmonyPatch(nameof(TitleScene.Top_Enter))]
    static void AfterTopEnter(TitleScene __instance) => Create(__instance);

    static void Create(TitleScene __instance)
    {
        if (root != null || !File.Exists(File_) || __instance.uiMain == null) return;
        var top = __instance.uiMain.TopUI != null ? __instance.uiMain.TopUI.GetComponentInParent<Canvas>(true) : null;
        // The menu's canvas gets its camera only once the menu shows, so on the title screen look the UI camera up.
        // Without a camera the canvas would draw over everything (it hid the title screen's login prompt), so then skip.
        var cam = top != null && top.worldCamera != null ? top.worldCamera : null;
        if (cam == null) foreach (var c in Camera.allCameras) if (c.name == "UI Camera") cam = c;
        if (cam == null) { Plugin.Logger.LogWarning("Menu background: no UI camera, skipped"); return; }

        root = new GameObject("ExtraPagesMenuBG");
        root.layer = 5; // UI, which the UI camera draws
        root.transform.SetParent(__instance.uiMain.transform, false);
        var canvas = root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceCamera;
        canvas.worldCamera = cam;
        canvas.planeDistance = top != null ? top.planeDistance : 100f; // same depth as the menu; sortingOrder puts us under it
        canvas.sortingOrder = (top != null ? top.sortingOrder : 101) - 1;

        var img = new GameObject("Video");
        img.layer = 5;
        img.transform.SetParent(root.transform, false);
        var raw = img.AddComponent<RawImage>();
        raw.color = Color.black; // until the first frame is ready
        raw.raycastTarget = false;
        var fitter = img.AddComponent<AspectRatioFitter>();
        fitter.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent; // fill the screen, cropping the edges if needed

        var vp = root.AddComponent<VideoPlayer>();
        vp.playOnAwake = false;
        vp.source = VideoSource.Url;
        vp.url = File_;
        vp.isLooping = true;
        vp.audioOutputMode = VideoAudioOutputMode.None;
        vp.renderMode = VideoRenderMode.RenderTexture;
        vp.add_prepareCompleted((VideoPlayer.EventHandler)new System.Action<VideoPlayer>(v =>
        {
            v.targetTexture = new RenderTexture((int)v.width, (int)v.height, 0); // shortcut: one small texture leaks per menu visit, fine unless menus are re-entered hundreds of times
            raw.texture = v.targetTexture;
            raw.color = Color.white;
            fitter.aspectRatio = (float)v.width / v.height;
            v.Play();
        }));
        vp.Prepare();
        Plugin.Logger.LogInfo($"Menu background: {File_} on {cam.name}");
    }
}
