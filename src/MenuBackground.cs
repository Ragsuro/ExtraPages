using System.IO;
using HarmonyLib;
using LunaOutGame;
using UnityEngine;
using UnityEngine.UI;
using System.Linq;
using Il2CppInterop.Runtime.Injection;

namespace ExtraPages;

// Title screen and main menu background: loops the PNG frames in plugins/ExtraPages/assets/menu/frames (a GIF split with ffmpeg; Unity can't play GIFs)
// over the 3D room behind the menu, if there are frames. It's a canvas on the menu's UI camera, ordered under the menu (TopUI, 101),
// parented to the title scene's UI so it goes away with that scene.
[HarmonyPatch(typeof(TitleScene))]
static class MenuBackgroundPatch
{
    static readonly string Dir = Path.Combine(BepInEx.Paths.PluginPath, "ExtraPages", "assets", "menu", "frames");
    static GameObject root;
    static bool registered;

    [HarmonyPostfix, HarmonyPatch(nameof(TitleScene.Title_Enter))]
    static void AfterTitleEnter(TitleScene __instance) => Create(__instance);

    [HarmonyPostfix, HarmonyPatch(nameof(TitleScene.Top_Enter))]
    static void AfterTopEnter(TitleScene __instance) => Create(__instance);

    static void Create(TitleScene __instance)
    {
        if (root != null || !Directory.Exists(Dir) || Directory.GetFiles(Dir, "*.png").Length == 0 || __instance.uiMain == null) return;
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

        var frames = Directory.GetFiles(Dir, "*.png").OrderBy(f => f).Select(f =>
        {
            var tex = new Texture2D(2, 2);
            ImageConversion.LoadImage(tex, File.ReadAllBytes(f));
            tex.hideFlags = HideFlags.DontUnloadUnusedAsset;
            return tex;
        }).ToArray();
        raw.texture = frames[0];
        raw.color = Color.white;
        fitter.aspectRatio = (float)frames[0].width / frames[0].height;
        if (!registered) { ClassInjector.RegisterTypeInIl2Cpp<MenuFrames>(); registered = true; }
        var anim = img.AddComponent<MenuFrames>();
        anim.Frames = frames;
        anim.Image = raw;
        Plugin.Logger.LogInfo($"Menu background: {frames.Length} frames from {Dir} on {cam.name}");
    }
}

// Steps through the frames at the GIF's rate. Unity's VideoPlayer stalled under Proton (froze on one frame), so frames are plain PNGs.
public class MenuFrames : MonoBehaviour
{
    const float Fps = 10f; // shortcut: the L GIF's rate; read it from a file if GIFs with other rates are added
    internal Texture2D[] Frames;
    internal RawImage Image;
    public MenuFrames(System.IntPtr ptr) : base(ptr) { }
    void Update()
    {
        if (Frames != null && Image != null) Image.texture = Frames[(int)(Time.unscaledTime * Fps) % Frames.Length];
    }
}
