using System.IO;
using System.Linq;
using Game;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace ExtraPages;

// L's successor (Roles.Successor): a hidden role the host gives one Investigator per match, like Raye and Naomi. When Kira
// kills L while the successor is alive and not on Kira's team, L dies as an Investigator instead (see SuccessorKillPatch),
// so the game runs its normal death and no ending, and the host makes the successor N (or L, if the dead one was N)
// through the game's own ChangeRole, the same call X Kira's recruiting uses. One takeover per match: killing them ends it.
static class Successor
{
    const string PromotedKey = "mod_successor_up"; // room property: ActorID of the successor the host promoted

    static int changedRole = -1; // the promotion this PC has already carried out
    static EPlayerRoleDetail deadL = EPlayerRoleDetail.Detective; // what the L who died was (L or N)
    static PlayerMovement masked; static EPlayerRoles maskedRole; static float maskedAt; // the L who died as an Investigator

    // Host, from GameStateManager.SetWinner: true = let Kira win. Promotes the successor instead when there is one.
    internal static bool AllowKiraWin(GameStateManager.EWinner winner, GameStateManager.EWinReason reason)
    {
        if (winner != GameStateManager.EWinner.Killer || reason != GameStateManager.EWinReason.OpponentKilled) return true;
        // No "successor still alive" check here: the dying N isn't marked dead yet when this runs, so it blocked N's real death.
        // Fallback for kills that don't go through SuccessorKillPatch. Kira only wins "opponent killed" by killing L.
        var heir = ReadyHeir(Object.FindObjectsOfType<PlayerMovement>());
        if (heir == null) return true;
        Promote(heir);
        return false;
    }

    // Dead, or on the way: the game only sets IsDead once the death scene is over, but IsControlled from its start.
    static bool DeadOrDying(PlayerMovement p) => p.IsDead || p.IsControlled;

    // The successor, if they can take over now: alive and not dying, not turned to Kira's side, and not already L (once
    // promoted, the role stays with them, so their own death ends the match).
    static PlayerMovement ReadyHeir(PlayerArray players)
    {
        if (!ShinigamiBehaviour.InPrivateRoom || Roles.Successor.ActorId < 0) return null;
        var heir = players.ById(Roles.Successor.ActorId);
        if (heir != null && !DeadOrDying(heir) && !heir.IsKiraTeam() && !heir.IsL()) return heir;
        Plugin.Logger.LogInfo($"Successor: no takeover (successor {(heir == null ? "none" : $"{heir.PlainName()}, dead={heir.IsDead}, dying={heir.IsControlled}, role={heir.RoleDetail}")})");
        return null;
    }

    static void Promote(PlayerMovement heir)
    {
        if (!Net.Host || Promoted == heir.ActorID) return;
        Net.SetId(PromotedKey, heir.ActorID);
        Plugin.Logger.LogInfo($"Successor: L died, {heir.PlainName()} takes over");
    }

    // Every PC, right before it carries out Kira's kill of L: if the successor can take over, L loses the role here, so the
    // kill runs as an Investigator's (no win, no L death cutscene, no game-time pause).
    internal static void BeforeLKilled(PlayerMovement l)
    {
        var heir = ReadyHeir(Object.FindObjectsOfType<PlayerMovement>());
        if (heir == null) return;
        deadL = l.RoleDetail;
        nextL = heir.ActorID;
        masked = l; maskedRole = l.Role; maskedAt = Time.time; forcedKill = false; restoreWaitLogged = false;
        MaskRole(l, EPlayerRoles.Normal, EPlayerRoleDetail.Investigator);
        Plugin.Logger.LogInfo($"Successor: {l.PlainName()} dies as an Investigator (was {deadL}, now {l.RoleDetail})");
        Promote(heir);
    }

    // Every PC, right before Kira's kill of anyone else: a successor killed in the second before the new role arrives dies as
    // the L they were about to be. As an Investigator, the match would go on with no L.
    static int nextL = -1; // who takes over, known on this PC from L's kill (Promoted arrives a moment later)
    internal static void BeforeHeirKilled(PlayerMovement p)
    {
        if (p.ActorID < 0 || (p.ActorID != nextL && p.ActorID != Promoted) || !ShinigamiBehaviour.InPrivateRoom) return;
        MaskRole(p, EPlayerRoles.Detective, NextL);
        Plugin.Logger.LogInfo($"Successor: {p.PlainName()} is killed while taking over, dies as {p.RoleDetail}");
    }

    internal static PlayerMovement Masked => masked;
    internal static int Promoted => Net.GetId(PromotedKey);

    // During the kill: only the role fields, without the game's role-change refresh (OnPlayerRoleChange redoes tasks, groups
    // and the HUD), which stopped non-heart-attack deaths: L was walked to the death spot and never died until the round ended.
    internal static void MaskRole(PlayerMovement p, EPlayerRoles role, EPlayerRoleDetail detail)
    {
        if (p.IsDummy || p.isNPC) { p.roleForDummy = role; p.roleDetailForDummy = detail; return; }
        p._role = role; p._roleDetail = detail; p.hasSetRoleAndRoleDetail = true; // get_Role/RoleDetail read these once set
    }

    // Local only (every PC runs the kill itself). Dummies keep their role elsewhere than players.
    static void SetLocalRole(PlayerMovement p, EPlayerRoles role, EPlayerRoleDetail detail)
    {
        if (p.IsDummy || p.isNPC) { p.SetRoleForDummy(role); p.SetRoleDetailForDummy(detail); }
        else p.OnSetRoleAndRoleDetail(role, detail);
    }

    // The last L to die decides: after L comes N, after N comes L again.
    static EPlayerRoleDetail NextL => deadL == EPlayerRoleDetail.Detective_2 ? EPlayerRoleDetail.Detective : EPlayerRoleDetail.Detective_2;

    // If the successor's new role gets undone (seen once: after L's role came back), give it again.
    static int retries;
    static void KeepRole(PlayerMovement heir)
    {
        if (!Net.Host || heir.IsDead || heir.IsL() || retries >= 3) return;
        retries++;
        Plugin.Logger.LogWarning($"Successor: {heir.PlainName()} lost the role ({heir.RoleDetail}), giving {NextL} again");
        heir.ChangeRole(EPlayerRoles.Detective, NextL);
    }

    // Backup in case the accident death (truck, chandelier...) still doesn't happen: once L has stopped walking to the spot for
    // 15s (time for the truck to arrive and hit), the host kills him itself, with the chosen death's animation.
    static bool forcedKill;
    static float lastWalk;
    static void FinishStuckKill()
    {
        if (masked == null || forcedKill || !Net.Host || masked.IsDead) return;
        if (masked.MoveState == CharacterMovement.EMoveState.NavTo) lastWalk = Time.time;
        if (Time.time < Mathf.Max(maskedAt, lastWalk) + 15f) return;
        forcedKill = true;
        var type = masked.DeathType;
        var anim = type switch
        {
            EDeathType.Truck => CharacterModelBase.EDeathAnim.Truck,
            EDeathType.Chandelier => CharacterModelBase.EDeathAnim.Chandelier,
            EDeathType.Fire => CharacterModelBase.EDeathAnim.Fire,
            EDeathType.FallCar => CharacterModelBase.EDeathAnim.FallCar,
            EDeathType.FallDice => CharacterModelBase.EDeathAnim.FallDice,
            EDeathType.Shelf => CharacterModelBase.EDeathAnim.Shelf,
            EDeathType.Gun => CharacterModelBase.EDeathAnim.Gun,
            _ => CharacterModelBase.EDeathAnim.Normal,
        };
        Plugin.Logger.LogInfo($"Successor: {masked.PlainName()} still alive 15s after Kira's {type} (stopped walking), killing him directly");
        masked.KillPlayer(true, masked.KillerId, type, masked.DeathLocId, anim);
    }

    // Once L's death has played out as an Investigator's, L gets the role back, so the body and the meeting show L.
    // Only in Day or Night: when L died as the day ran out, the role came back during the death replays before the meeting,
    // and the meeting never started (playtest). Then the body shows L from the next day on.
    // shortcut: also waits 15s after the kill; raise it if anything still reads L's role during the death.
    static bool restoreWaitLogged;
    static void RestoreDeadL()
    {
        FinishStuckKill();
        if (masked == null || Time.time < maskedAt + 15f || !masked.IsDead || !masked.IsDeadComplete) return;
        if (GameStateManager.CurrentState is not (GameStateManager.EGameState.Day or GameStateManager.EGameState.Night))
        {
            if (!restoreWaitLogged) Plugin.Logger.LogInfo($"Successor: {masked.PlainName()} keeps the Investigator role until the next day ({GameStateManager.CurrentState})");
            restoreWaitLogged = true;
            return;
        }
        SetLocalRole(masked, maskedRole, deadL);
        masked.OnRevealRole(); // what the game does for L's own death: everyone sees the role (labels, notebook)
        Plugin.Logger.LogInfo($"Successor: {masked.PlainName()}'s body shows {masked.RoleDetail} again");
        masked = null;
        // The role change may point the game's L slot back at the dead L; the living successor keeps it.
        var heir = Promoted >= 0 ? GameStateManager.Instance?.GetPlayerFromID(Promoted) : null;
        if (heir != null && !heir.IsDead && GameStateManager.Instance.DetectivePlayer?.Pointer != heir.Pointer)
            GameStateManager.Instance.DetectivePlayer = heir;
    }

    // Once a second on every PC. The host changes the successor's role (ChangeRole does nothing anywhere else, found by
    // decompiling) and every PC points the game's L slot at them.
    internal static void Tick(PlayerArray players)
    {
        RestoreDeadL();
        var id = Promoted;
        if (id < 0) return;
        var heir = players.ById(id);
        if (heir == null) return;
        if (id == changedRole) { KeepRole(heir); return; }
        changedRole = id;
        if (DeadOrDying(heir)) return; // killed while taking over (BeforeHeirKilled): no role, no announcement
        try
        {
            if (Net.Host)
            {
                if (!heir.IsL()) heir.ChangeRole(EPlayerRoles.Detective, NextL);
                Plugin.Logger.LogInfo($"Successor: {heir.PlainName()} made {NextL} (role now {heir.RoleDetail})");
            }
            var gsm = Object.FindObjectOfType<GameStateManager>();
            if (gsm != null) gsm.DetectivePlayer = heir; // SetDetectivePlayerForTutorial only works in the tutorial scene
            var isMe = ShinigamiBehaviour.Me?.ActorID == id;
            if (isMe) ShowWatari(players);
            banner = Lang.T("successor.banner");
            bannerSub = Lang.T(isMe ? "successor.you" : "successor.someone");
            bannerUntil = Time.time + 6f; bannerPlayed = false;
            SuccessorCutIn.Play();
        }
        catch (System.Exception e) { Plugin.Logger.LogError($"Successor: promotion failed: {e}"); }
    }

    // The takeover announcement, in the game's own day banner (PhaseChangeUI.DayRoot: the full-width "Day 01 - day -" bar with
    // a line under the divider), played from a copy so the real day banner keeps its text. Plain text if it's missing.
    static string banner, bannerSub; static float bannerUntil; static bool bannerPlayed;
    static OneShotEffect dayCopy;
    static TMPro.TMP_Text titleText, subText;

    static bool PlayDayBanner()
    {
        if (dayCopy == null && !CopyDayBanner()) return false;
        titleText.text = banner;
        subText.text = bannerSub;
        dayCopy.PlayEffect();
        holdFrom = -1f; holding = true;
        return true;
    }

    // The banner's parts (Window/BG/Title): Num (the "Day" image and number), Line_L (the divider), Phase (the "day" text
    // between two dashes) and Mission/Text (the line under the divider). "L is dead" goes in Phase; Num and the dashes go.
    static bool CopyDayBanner()
    {
        var day = Object.FindObjectOfType<PhaseChangeUI>()?.DayRoot;
        if (day == null) { Plugin.Logger.LogWarning("Successor: day banner not found, using plain text"); return false; }
        var go = Object.Instantiate(day.gameObject, day.transform.parent, false);
        go.name = "ExtraPages_SuccessorBanner";
        TrainingCard.StripLocalizers(go);
        var texts = go.GetComponentsInChildren<TMPro.TMP_Text>(true);
        var title = texts.FirstOrDefault(t => t.name == "Phase");
        var sub = texts.FirstOrDefault(t => t.name == "Text");
        if (title == null || sub == null) { Object.Destroy(go); Plugin.Logger.LogWarning("Successor: day banner texts not found"); return false; }

        var row = title.transform.parent; // Phase: the "day" text and its two dashes
        for (var i = 0; i < row.childCount; i++)
            if (row.GetChild(i) != title.transform) row.GetChild(i).gameObject.SetActive(false);
        var top = row.parent;
        top.Find("Num")?.gameObject.SetActive(false);
        foreach (var g in top.GetComponents<HorizontalOrVerticalLayoutGroup>()) g.childAlignment = TextAnchor.MiddleCenter;
        // Both lines sat right of the "Day" image: centre them on the bar.
        foreach (var t in new[] { row, sub.transform.parent, title.transform, sub.transform })
            if (t is RectTransform r) r.anchoredPosition = new Vector2(0, r.anchoredPosition.y);
        sub.alignment = TMPro.TextAlignmentOptions.Center;
        sub.color = Color.white;
        // The title's own font only has the letters of "day" and "night", so it takes the game's text font from the line below.
        title.font = sub.font; title.fontSharedMaterial = sub.fontSharedMaterial;
        title.enableWordWrapping = false;
        title.alignment = TMPro.TextAlignmentOptions.Center;
        title.enableAutoSizing = false;
        title.fontSize = sub.fontSize * 1.8f;
        title.fontStyle = TMPro.FontStyles.Normal;
        title.characterSpacing = 0;
        title.color = Color.white;

        dayCopy = go.GetComponent<OneShotEffect>();
        titleText = title; subText = sub;
        return true;
    }

    // The banner's animation slides in, holds for half a second and slides out. Freeze it halfway (fully shown) for a few
    // seconds instead. shortcut: halfway is a guess at "fully shown"; tune HoldAt if it freezes mid-slide.
    const float HoldAt = 0.5f, HoldFor = 5f;
    static float holdFrom; static bool holding;
    // Line the title's centre up with the subtitle's (it sits off to the right); every frame, as the slide-in moves them.
    static void CentreTitle()
    {
        if (titleText == null || subText == null || !titleText.gameObject.activeInHierarchy) return;
        Vector3 Mid(TMPro.TMP_Text t) => t.rectTransform.TransformPoint(t.rectTransform.rect.center);
        var dx = Mid(subText).x - Mid(titleText).x;
        if (Mathf.Abs(dx) > 0.001f) titleText.rectTransform.position += new Vector3(dx, 0, 0);
    }

    static void HoldDayBanner()
    {
        CentreTitle();
        if (!holding) return;
        var anim = dayCopy == null ? null : dayCopy.Anim;
        if (anim == null) { holding = false; return; }
        if (holdFrom < 0f)
        {
            if (anim.GetCurrentAnimatorStateInfo(0).normalizedTime < HoldAt) return;
            anim.speed = 0f; holdFrom = Time.time;
        }
        else if (Time.time > holdFrom + HoldFor) { anim.speed = 1f; holding = false; }
    }

    // Every frame, from Update (OnGUI runs several times a frame, so only drawing goes there).
    internal static void Animate()
    {
        try { HoldDayBanner(); } catch { holding = false; }
        SuccessorCutIn.Tick();
        if (banner == null || bannerPlayed || Time.time > bannerUntil) return;
        bannerPlayed = true;
        try { if (PlayDayBanner()) banner = null; }
        catch (System.Exception e) { Plugin.Logger.LogError($"Successor: day banner failed: {e}"); }
    }

    // From OnGUI: the plain fallback, only if the game's day banner couldn't play.
    internal static void Draw()
    {
        if (banner != null && bannerPlayed && Time.time <= bannerUntil) DrawPlain();
    }

    // shortcut: plain IMGUI fallback, only if the day banner is missing.
    static GUIStyle bannerStyle;
    static void DrawPlain()
    {
        if (bannerStyle == null)
        {
            bannerStyle = new GUIStyle(); // IL2CPP has no copy constructor
            bannerStyle.fontSize = Screen.height / 22;
            bannerStyle.fontStyle = FontStyle.Bold;
            bannerStyle.alignment = TextAnchor.MiddleCenter;
        }
        var rect = new Rect(0, Screen.height * 0.1f, Screen.width, Screen.height * 0.08f);
        var shadow = rect; shadow.x += 2; shadow.y += 2; // dark outline so it reads on any background
        bannerStyle.normal.textColor = Color.black;
        var text = $"{banner}. {bannerSub}";
        GUI.Label(shadow, text, bannerStyle);
        bannerStyle.normal.textColor = Color.white;
        GUI.Label(rect, text, bannerStyle);
    }

    // L knows Watari from the start; the new N learns it on taking over (on their own screen only).
    static void ShowWatari(PlayerArray players)
    {
        foreach (var p in players)
            if (p.RoleDetail == EPlayerRoleDetail.Detective_Help)
            {
                NameLabelPatch.Known.Add(p.ActorID);
                p.OnRevealRole(); // the game's local reveal (notebook, meeting, labels); called here only, so only N sees it
                Plugin.Logger.LogInfo($"Successor: showing Watari ({p.PlainName()}) to the new N");
            }
        foreach (var ui in Object.FindObjectsOfType<PlayerNameUI>()) NameLabelPatch.Apply(ui);
    }

    // Between matches. The host clears the room properties for the next match.
    internal static void ResetMatch()
    {
        changedRole = nextL = -1; deadL = EPlayerRoleDetail.Detective; masked = null; banner = null; dayCopy = null; retries = 0; restoreWaitLogged = false;
        Net.Clear(PromotedKey);
    }
}

// The host decides the winner in SetWinner and tells everyone through OnSetWinner. Both are blocked, in case one path
// (e.g. Training) skips the other.
[HarmonyPatch(typeof(GameStateManager))]
static class SuccessorWinPatch
{
    [HarmonyPrefix, HarmonyPatch(nameof(GameStateManager.SetWinner))]
    static bool BeforeSet(GameStateManager.EWinner winner, GameStateManager.EWinReason reason) => Check("SetWinner", winner, reason);

    [HarmonyPrefix, HarmonyPatch(nameof(GameStateManager.OnSetWinner))]
    // In a room the host already decided in SetWinner; a client blocking it on its own (later) view of who is dead got stuck.
    static bool BeforeOnSet(byte winner, byte reason) =>
        !Net.Host || Check("OnSetWinner", (GameStateManager.EWinner)winner, (GameStateManager.EWinReason)reason);

    static bool Check(string from, GameStateManager.EWinner winner, GameStateManager.EWinReason reason)
    {
        try
        {
            var allow = Successor.AllowKiraWin(winner, reason);
            Plugin.Logger.LogInfo($"Successor: {from}({winner}, {reason}) {(allow ? "allowed" : "blocked")}");
            return allow;
        }
        catch (System.Exception e) { Plugin.Logger.LogError($"Successor: win check failed: {e}"); return true; }
    }
}

// Kira killing L (found by decompiling): every PC runs PlayerMovement.OnStartSpecialKill on L, which reads L's role to
// declare Kira the winner (host), play L's own death cutscene into Kira's ending, and pause game time for it.
[HarmonyPatch(typeof(PlayerMovement), nameof(PlayerMovement.OnStartSpecialKill))]
static class SuccessorKillPatch
{
    static void Prefix(PlayerMovement __instance)
    {
        try { if (__instance.IsL()) Successor.BeforeLKilled(__instance); else Successor.BeforeHeirKilled(__instance); }
        catch (System.Exception e) { Plugin.Logger.LogError($"Successor: kill patch failed: {e}"); }
    }
}

// The game's death spots (DeathLocation.Update, found by decompiling) cancel the walk of a dying non-L every frame while L is
// alive and not being killed. Here L is the one being killed, under an Investigator's role, so his own walk got cancelled
// and he stood still. Let the masked L keep walking to the spot.
[HarmonyPatch(typeof(CharacterMovement), nameof(CharacterMovement.CancelNavTo))]
static class SuccessorKeepWalking
{
    static bool Prefix(CharacterMovement __instance)
    {
        try
        {
            var l = Successor.Masked;
            return l == null || __instance.Pointer != l.Pointer || l.IsDead || __instance.MoveState != CharacterMovement.EMoveState.NavTo;
        }
        catch { return true; }
    }
}

// The meeting guidance window builds its L-only template tab once, at match start, from the role the player had then,
// so a mid-match N only got the player list. Only an L can open that window, so always build it as L's.
[HarmonyPatch(typeof(ChatCreateWindow), nameof(ChatCreateWindow.CreateTabs))]
static class SuccessorGuidanceTabs
{
    static void Prefix(ChatCreateWindow __instance)
    {
        if (!ShinigamiBehaviour.InPrivateRoom) return;
        try
        {
            var data = __instance.TextChatData;
            if (data != null && data.ChatState == EChatState.MeetingGuidance && !(data.MyPlayerRole is EPlayerRoleDetail.Detective or EPlayerRoleDetail.Detective_2))
                data.MyPlayerRole = EPlayerRoleDetail.Detective;
        }
        catch (System.Exception e) { Plugin.Logger.LogError($"Successor: guidance tabs patch failed: {e}"); }
    }
}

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

    static Texture2D Load(string file)
    {
        var path = Assets.PathTo("cutin", file);
        return File.Exists(path) ? Assets.Texture(path, keep: true) : null;
    }

    static bool Build()
    {
        var right = Load("l_dead.png");
        if (right == null) { Plugin.Logger.LogWarning($"Successor: no cut-in picture l_dead.png in {Assets.PathTo("cutin")}"); return false; }
        var left = Load("l_dead_left.png"); // optional; without it the right picture is mirrored

        root = Overlay.Create("ExtraPages_SuccessorCutIn");
        Object.DontDestroyOnLoad(root);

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
