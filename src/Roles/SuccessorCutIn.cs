using System.IO;
using UnityEngine;
using UnityEngine.UI;

namespace ExtraPages;

// The pictures played when L dies (assets/cutin/l_dead.png, l_dead_left.png): a slanted black strip with thin white lines
// along its edges, across the middle of the screen, that slides in, holds, and slides out, like the game's command card cut-ins.
// shortcut: the game's own cut-ins are timelines (SOTaskData.GetStartCutInTimelineKey), which can't take an outside picture,
// so this is a lookalike built from plain UI.
static class SuccessorCutIn
{
    const float SlideIn = 0.25f, Hold = 2.5f, SlideOut = 0.25f, Tilt = -6f, Height = 380f, Edge = 4f;
    static GameObject root;
    static RectTransform strip;
    static float startedAt = -1f;

    internal static void Play()
    {
        try
        {
            if (root == null && !Build()) return;
            startedAt = Time.time;
            root.SetActive(true);
            Tick();
        }
        catch (System.Exception e) { Plugin.Logger.LogError($"Successor: cut-in failed: {e}"); }
    }

    // Every frame, from Successor.Animate (Update).
    internal static void Tick()
    {
        if (root == null || startedAt < 0f) return;
        var t = Time.time - startedAt;
        var w = 1920f * 1.4f;
        float x;
        if (t < SlideIn) x = Mathf.Lerp(w, 0f, Ease(t / SlideIn));
        else if (t < SlideIn + Hold) x = Mathf.Lerp(30f, -30f, (t - SlideIn) / Hold); // a slow drift while it holds
        else if (t < SlideIn + Hold + SlideOut) x = Mathf.Lerp(-30f, -w, Ease((t - SlideIn - Hold) / SlideOut));
        else { root.SetActive(false); startedAt = -1f; return; }
        strip.anchoredPosition = new Vector2(x, 0f);
    }

    static float Ease(float k) => 1f - (1f - k) * (1f - k);

    static readonly string Dir = Path.Combine(BepInEx.Paths.PluginPath, "ExtraPages", "assets", "cutin");

    static Texture2D Load(string file)
    {
        var path = Path.Combine(Dir, file);
        if (!File.Exists(path)) return null;
        var tex = new Texture2D(2, 2);
        ImageConversion.LoadImage(tex, File.ReadAllBytes(path));
        tex.hideFlags = HideFlags.DontUnloadUnusedAsset;
        return tex;
    }

    static bool Build()
    {
        var right = Load("l_dead.png");
        if (right == null) { Plugin.Logger.LogWarning($"Successor: no cut-in picture l_dead.png in {Dir}"); return false; }
        var left = Load("l_dead_left.png"); // optional; without it the right picture is mirrored

        root = new GameObject("ExtraPages_SuccessorCutIn");
        Object.DontDestroyOnLoad(root);
        var canvas = root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 400; // above the HUD
        var scaler = root.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = 1f;

        // A tilted holder so the strip slides along its own slant.
        var tilt = Rect("Tilt", root.transform, new Vector2(0, -60), new Vector2(1920 * 1.4f, Height + 24));
        tilt.localRotation = Quaternion.Euler(0, 0, Tilt);
        strip = Rect("Strip", tilt, Vector2.zero, new Vector2(1920 * 1.4f, Height + 24));

        Fill(Rect("Edge", strip, Vector2.zero, new Vector2(1920 * 1.4f, Height + 2 * Edge)), new Color(0.9f, 0.9f, 0.9f)); // thin white lines, like the day banner's
        var band = Rect("Band", strip, Vector2.zero, new Vector2(1920 * 1.4f, Height));
        Fill(band, Color.black);

        // Two pictures side by side fill the visible part of the strip, tilted with it (a RectMask2D can't clip a rotated rect,
        // which is what flattened it once). Each is cropped from its full frame to its half's shape, around L's eye.
        const float half = 1000f, gap = 8f;
        Picture(band, left ?? right, -half / 2f - gap / 2f, half, mirror: left == null, eyeV: left == null ? 0.62f : 0.6f); // left: Light, eye to smirk
        Picture(band, right, half / 2f + gap / 2f, half, mirror: false);

        root.SetActive(false);
        Plugin.Logger.LogInfo($"Successor: cut-in built ({(left == null ? "right picture mirrored on the left" : "two pictures")})");
        return true;
    }

    // eyeV: the eye's height in the picture, from the bottom, so the crop keeps it in view.
    static void Picture(RectTransform band, Texture2D tex, float x, float width, bool mirror, float eyeV = 0.62f)
    {
        var raw = Rect("Picture", band, new Vector2(x, 0f), new Vector2(width, Height)).gameObject.AddComponent<RawImage>();
        raw.raycastTarget = false;
        var share = Mathf.Min(1f, (float)tex.width / tex.height * Height / width); // share of the picture's height shown
        var v = Mathf.Clamp(eyeV - share / 2f, 0f, 1f - share);
        // The crop is baked into its own texture with a transparent 1-texel border, so the tilted edges come out smooth
        // (filtering blends them into the border) instead of stair-stepped.
        int y0 = Mathf.RoundToInt(v * tex.height), h = Mathf.Max(1, Mathf.RoundToInt(share * tex.height));
        h = Mathf.Min(h, tex.height - y0);
        var crop = Bordered(tex.width, h);
        crop.SetPixels(1, 1, tex.width, h, tex.GetPixels(0, y0, tex.width, h));
        crop.Apply();
        raw.texture = crop;
        raw.uvRect = mirror ? new Rect(1f, 0f, -1f, 1f) : new Rect(0f, 0f, 1f, 1f);
    }

    // A clear texture one texel bigger on every side than its content, smoothly filtered.
    static Texture2D Bordered(int w, int h)
    {
        var t = new Texture2D(w + 2, h + 2, TextureFormat.RGBA32, false);
        var clear = new Color[(w + 2) * (h + 2)];
        t.SetPixels(clear);
        t.filterMode = FilterMode.Bilinear;
        t.wrapMode = TextureWrapMode.Clamp;
        t.hideFlags = HideFlags.DontUnloadUnusedAsset;
        return t;
    }

    static RectTransform Rect(string name, Transform parent, Vector2 pos, Vector2 size)
    {
        var go = new GameObject(name);
        var r = go.AddComponent<RectTransform>();
        r.SetParent(parent, false);
        r.anchorMin = r.anchorMax = r.pivot = new Vector2(0.5f, 0.5f);
        r.anchoredPosition = pos;
        r.sizeDelta = size;
        return r;
    }

    // A solid colour with smooth tilted edges: a texture roughly one texel per pixel of height, with a clear border row.
    static void Fill(RectTransform r, Color c)
    {
        int h = Mathf.Max(2, Mathf.RoundToInt(r.sizeDelta.y));
        var t = Bordered(2, h);
        var solid = new Color[2 * h];
        for (var i = 0; i < solid.Length; i++) solid[i] = Color.white;
        t.SetPixels(1, 1, 2, h, solid);
        t.Apply();
        var img = r.gameObject.AddComponent<RawImage>();
        img.texture = t;
        img.uvRect = new Rect(0.25f, 0f, 0.5f, 1f); // the middle columns only: no clear border at the far ends
        img.color = c;
        img.raycastTarget = false;
    }
}
