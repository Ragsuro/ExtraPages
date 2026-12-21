using System.IO;
using System.Linq;
using UnityEngine;

namespace ExtraPages;

// The mod's own files, installed in plugins/ExtraPages/assets.
static class Assets
{
    internal static string PathTo(params string[] parts) => Path.Combine(new[] { BepInEx.Paths.PluginPath, "ExtraPages", "assets" }.Concat(parts).ToArray());

    // keep: stays loaded across scene changes, which unload unused assets.
    internal static Texture2D Texture(string path, bool keep)
    {
        var tex = new Texture2D(2, 2);
        ImageConversion.LoadImage(tex, File.ReadAllBytes(path));
        if (keep) tex.hideFlags = HideFlags.DontUnloadUnusedAsset;
        return tex;
    }

    internal static Sprite Sprite(string path, bool keep)
    {
        var tex = Texture(path, keep);
        var s = UnityEngine.Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
        if (keep) s.hideFlags = HideFlags.DontUnloadUnusedAsset;
        return s;
    }
}
