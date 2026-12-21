using Game;
using HarmonyLib;
using TMPro;
using UI;
using UnityEngine;
using UnityEngine.UI;

namespace ExtraPages;

// A window over the meeting for a result worth stopping to read (L's Profile), closed with OK. It's a copy of the game's
// "Today's Tasks" window: its frame, title bar and OK button. The game's own dialog won't do: closing it turns every
// button back on, including Vote buttons the meeting had turned off.
static class FactPanel
{
    static GameObject root;
    internal static bool Open => root != null;

    internal static void Show(string title, string text, string footer)
    {
        Hide();
        try { Build(title, text, footer); }
        catch (System.Exception e)
        {
            Plugin.Logger.LogError($"Fact window failed, showing plain text: {e}");
            Hide();
            Ability.Show(text, 10f);
        }
    }

    internal static void Hide()
    {
        if (root != null) Object.Destroy(root);
        root = null;
    }

    static void Build(string title, string text, string footer)
    {
        root = Overlay.Create("ExtraPages_FactPanel");
        root.SetActive(false); // until it's done, so nothing on the copy starts running
        root.AddComponent<GraphicRaycaster>();

        // Darkens the meeting and keeps clicks from reaching it.
        var dim = new GameObject("Dim").AddComponent<Image>();
        dim.transform.SetParent(root.transform, false);
        dim.color = new Color(0, 0, 0, 0.5f);
        dim.rectTransform.anchorMin = Vector2.zero; dim.rectTransform.anchorMax = Vector2.one;
        dim.rectTransform.sizeDelta = Vector2.zero;

        var tasks = ShinigamiBehaviour.Hud.TaskInfoUI;
        var window = Object.Instantiate(tasks.CloseBtn.transform.parent.gameObject, root.transform, false).transform;
        foreach (var part in new[] { "ContentRoot", "TutorialContentRoot" })
            if (window.Find(part) is { } t) Object.DestroyImmediate(t.gameObject); // the tasks themselves
        // Its own canvas would put it below ours. The raycaster needs the canvas, so it goes first.
        if (window.GetComponent<GraphicRaycaster>() is { } caster) Object.DestroyImmediate(caster);
        if (window.GetComponent<Canvas>() is { } own) Object.DestroyImmediate(own);
        // The original is closed, so undo whatever its closing animation left behind.
        if (window.GetComponent<CanvasGroup>() is { } group) { group.alpha = 1f; group.interactable = group.blocksRaycasts = true; }
        window.localScale = Vector3.one;
        window.gameObject.SetActive(true);
        Place(window, new Vector2(0, 0), new Vector2(1100, 440));

        var bar = window.Find("TitleBase");
        Place(bar, new Vector2(0, -48), new Vector2(1067, 48)); // as in the original, for our width
        var heading = bar.Find("Title").GetComponent<TextMeshProUGUI>();
        Text(Object.Instantiate(heading, window, false), text, new Vector2(0, 25), new Vector2(980, 150), 48);
        if (footer != null) Text(Object.Instantiate(heading, window, false), footer, new Vector2(0, -75), new Vector2(980, 36), 26);
        heading.text = title;
        heading.enableWordWrapping = false;

        var ok = window.Find("CloseBtn").GetComponent<ButtonBase>();
        Place(ok.transform, new Vector2(0, 68), new Vector2(364, 72));
        ok.gameObject.SetActive(true);
        MeetingButton.Detach(ok);
        ok.Action = InputActions.EActions.Common_Confirm; // E, or the controller's confirm button
        ok.onSubmit.AddListener((UnityEngine.Events.UnityAction)Hide);
        root.SetActive(true);
    }

    static void Place(Transform t, Vector2 pos, Vector2 size)
    {
        var r = t.Cast<RectTransform>();
        r.localScale = Vector3.one;
        r.anchoredPosition = pos;
        r.sizeDelta = size;
    }

    // A centred line in the window, in the title's font.
    static void Text(TextMeshProUGUI t, string text, Vector2 pos, Vector2 size, float fontSize)
    {
        t.rectTransform.anchorMin = t.rectTransform.anchorMax = t.rectTransform.pivot = new Vector2(0.5f, 0.5f);
        Place(t.transform, pos, size);
        t.fontSizeMax = fontSize; t.fontSizeMin = fontSize * 0.6f; t.enableAutoSizing = true; // long names shrink to fit
        t.enableWordWrapping = true;
        t.alignment = TextAlignmentOptions.Center;
        t.color = new Color(0.12f, 0.12f, 0.12f); // dark on the light window, like the tasks window's own line
        t.text = text;
    }
}

// While our window is open the meeting is told the "ID stolen" window is: the game then locks voting (E is both OK and
// Vote) and picks up again when it closes.
[HarmonyPatch(typeof(PlaySceneUI), nameof(PlaySceneUI.IsIDStolenShowing), MethodType.Getter)]
static class FactPanelLockPatch
{
    static void Postfix(ref bool __result) => __result |= FactPanel.Open;
}
