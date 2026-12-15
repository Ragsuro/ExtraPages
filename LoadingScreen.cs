using System.IO;
using HarmonyLib;
using UnityEngine;

namespace ExtraPages;

// Loading screen: icons/loading.png and a fixed tip in place of the game's rotating tips.
// The game fills the tip in steps (image arrives async), so reapply after each and on every progress tick.
[HarmonyPatch]
static class LoadingScreenPatch
{
    const string TipText = "Zyrezu is gay";
    static Sprite sprite;

    [HarmonyPostfix, HarmonyPatch(typeof(TipsController), nameof(TipsController.SetTips))]
    static void AfterSetTips(TipsController __instance) => Apply(__instance);

    [HarmonyPostfix, HarmonyPatch(typeof(TipsController), nameof(TipsController._SetTips_b__13_0))]
    static void AfterImageLoaded(TipsController __instance) => Apply(__instance);

    [HarmonyPostfix, HarmonyPatch(typeof(UI.LoadingWindow), nameof(UI.LoadingWindow.SetLoadingRate))]
    static void AfterRate(UI.LoadingWindow __instance) => Apply(__instance.tipsController);

    static void Apply(TipsController t)
    {
        if (t == null || !Load()) return;
        if (t.imageRoot != null) t.imageRoot.SetActive(true);
        if (t.image != null && t.image.sprite != sprite) { t.image.sprite = sprite; t.image.preserveAspect = true; }
        if (t.content != null && t.content.text != TipText) t.content.text = TipText;
        if (t.contentForTextOnly != null) t.contentForTextOnly.text = TipText;
    }

    static bool Load()
    {
        if (sprite != null) return true;
        var path = Path.Combine(BepInEx.Paths.PluginPath, "ExtraPages", "icons", "loading.png");
        if (!File.Exists(path)) return false;
        var tex = new Texture2D(2, 2);
        ImageConversion.LoadImage(tex, File.ReadAllBytes(path));
        sprite = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
        // Keep them across scene changes, which unload unused assets.
        tex.hideFlags = sprite.hideFlags = HideFlags.DontUnloadUnusedAsset;
        return true;
    }
}
