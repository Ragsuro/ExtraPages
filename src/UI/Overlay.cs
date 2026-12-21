using UnityEngine;
using UnityEngine.UI;

namespace ExtraPages;

// An empty full-screen layer above the game's HUD and meeting, laid out as if the screen were 1080 high.
static class Overlay
{
    internal static GameObject Create(string name)
    {
        var root = new GameObject(name);
        var canvas = root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 400;
        var scaler = root.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = 1f;
        return root;
    }
}
