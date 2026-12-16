using System.IO;
using HarmonyLib;
using UnityEngine.Video;

namespace ExtraPages;

// Opening movie: plays plugins/ExtraPages/assets/opening/opening.mp4 in place of the game's OP movie, if that file exists.
// The game loads its clip, then Prepare/Play; we point the player at our file after its Prepare.
[HarmonyPatch(typeof(OpeningMoviePlayerUI))]
static class OpeningMoviePatch
{
    static readonly string File_ = Path.Combine(BepInEx.Paths.PluginPath, "ExtraPages", "assets", "opening", "opening.mp4");
    static bool started;

    [HarmonyPostfix, HarmonyPatch(nameof(OpeningMoviePlayerUI.Prepare))]
    static void AfterPrepare(OpeningMoviePlayerUI __instance)
    {
        var vp = __instance.videoPlayer;
        if (vp == null || !File.Exists(File_)) return;
        vp.Stop();
        vp.source = VideoSource.Url;
        vp.url = File_;
        vp.isLooping = false;
        vp.Prepare();
        started = false;
        Plugin.Logger.LogInfo($"Opening movie: {File_}");
    }

    [HarmonyPostfix, HarmonyPatch(nameof(OpeningMoviePlayerUI.Play))]
    static void AfterPlay() => started = true;

    // The game may time the end from its own clip's length; ours ends when the player stops.
    [HarmonyPostfix, HarmonyPatch(nameof(OpeningMoviePlayerUI.IsPlayEnd))]
    static void AfterIsPlayEnd(OpeningMoviePlayerUI __instance, ref bool __result)
    {
        var vp = __instance.videoPlayer;
        if (started && vp != null && vp.source == VideoSource.Url && vp.isPrepared && !vp.isPlaying && vp.frame > 0) __result = true;
    }
}
