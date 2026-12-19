using System.IO;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace ExtraPages;

// Loading screen: a random tip ("tip.N" lines in assets/lang) in place of the game's, with a random PNG from
// plugins/ExtraPages/assets/loading/. No PNGs in that folder: our tip shows over the game's own image. Images in the repo's assets/loading/ ship with the mod; add your own to the folder.
// The game fills the tip in steps (image arrives async), so a new pick is made per SetTips and reapplied after each step.
[HarmonyPatch]
static class LoadingScreenPatch
{
    static Sprite[] sprites;
    static Sprite sprite;
    static string tip;

    [HarmonyPostfix, HarmonyPatch(typeof(TipsController), nameof(TipsController.SetTips))]
    static void AfterSetTips(TipsController __instance)
    {
        Load();
        // One draw over the game's tips and ours together, so neither side is favoured.
        // ChangeTips sizes uniqueRandom to the game's tip list before calling SetTips.
        var r = __instance.uniqueRandom;
        int game = r == null ? 0 : Mathf.Max(0, r.max - r.min);
        // Counted by our tips, not our images: with no images shipped, an image count of 0 meant our tips never showed.
        var tips = Lang.List("tip");
        int pick = Random.Range(0, tips.Length + game);
        if (pick >= tips.Length) { sprite = null; tip = null; return; } // the game's own tip stays
        tip = tips[pick];
        sprite = sprites.Length > 0 ? sprites[Random.Range(0, sprites.Length)] : null;
        Apply(__instance);
    }

    [HarmonyPostfix, HarmonyPatch(typeof(TipsController), nameof(TipsController._SetTips_b__13_0))]
    static void AfterImageLoaded(TipsController __instance) => Apply(__instance);

    [HarmonyPostfix, HarmonyPatch(typeof(UI.LoadingWindow), nameof(UI.LoadingWindow.SetLoadingRate))]
    static void AfterRate(UI.LoadingWindow __instance) => Apply(__instance.tipsController);

    static void Apply(TipsController t)
    {
        if (t == null || tip == null) return;
        if (sprite != null)
        {
            if (t.imageRoot != null) t.imageRoot.SetActive(true);
            if (t.image != null && t.image.sprite != sprite) { t.image.sprite = sprite; t.image.preserveAspect = true; }
        }
        else
        {
            // No image of ours: the game's text-only layout (what SetTips does for a tip without an image), so our tip
            // doesn't sit next to the picture of the game's tip.
            if (t.imageRoot != null) t.imageRoot.SetActive(false);
            if (t.content != null) t.content.gameObject.SetActive(false);
            if (t.contentForTextOnly != null) t.contentForTextOnly.gameObject.SetActive(true);
        }
        if (t.content != null && t.content.text != tip) t.content.text = tip;
        if (t.contentForTextOnly != null) t.contentForTextOnly.text = tip;
    }

    static void Load()
    {
        if (sprites != null) return;
        var dir = Path.Combine(BepInEx.Paths.PluginPath, "ExtraPages", "assets", "loading");
        sprites = (Directory.Exists(dir) ? Directory.GetFiles(dir, "*.png") : new string[0]).Select(path =>
        {
            var tex = new Texture2D(2, 2);
            ImageConversion.LoadImage(tex, File.ReadAllBytes(path));
            var s = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
            // Keep them across scene changes, which unload unused assets.
            tex.hideFlags = s.hideFlags = HideFlags.DontUnloadUnusedAsset;
            return s;
        }).ToArray();
        Plugin.Logger.LogInfo($"Loading screen: {sprites.Length} images from {dir}");
    }
}
