using System.Collections.Generic;
using System.Linq;
using BepInEx;
using HarmonyLib;
using BepInEx.Unity.IL2CPP;
using Game;
using Photon.Pun;
using UnityEngine;

namespace ExtraPages;

// Extra Pages: custom roles (Roles.cs) for training and private rooms.
[BepInPlugin("extra.pages", "Extra Pages", Version)]
public class Plugin : BasePlugin
{
    internal const string Version = "0.3.3-dev-9"; // bump for every release: players compare it in rooms (VersionCheck)
    internal static BepInEx.Logging.ManualLogSource Logger;

    public override void Load()
    {
        Logger = Log;
        Roles.Register();
        // Settings: [Roles] has a Disabled / Enabled / Random line per role; each role with abilities gets its own section for their keys.
        // Cooldowns are not settings: they'd let each player pick their own.
        foreach (var role in CustomRole.All)
        {
            if (!role.IsUpgrade) // changes to the game's own roles (Mello...) have no line: the game's own settings already turn them on or off
                role.Setting = Config.Bind("Roles", role.Id, nameof(RoleMode.Enabled),
                    $"{(role.Key != null ? role.Name + ": " : "")}{Lang.En(role.TextKey + ".desc")} (Disabled, Enabled or Random: a 50% chance each match. In a room, everyone's setting follows the host's.)");
            role.Mode = role.Mode; // rewrites an old value (true/false, Off/Guaranteed) as Enabled/Disabled
            foreach (var a in role.Abilities)
            {
                var prefix = a.Name == role.Name ? "" : a.Name + " "; // "Key" when the ability shares the role's name
                a.KeySetting = Config.Bind(role.Name, prefix + "Key", a.Key, $"Key for {a.Name}.");
                if (a.KeySetting.Value == UnityEngine.InputSystem.Key.Digit1) a.KeySetting.Value = a.Key; // older files have Conceal Carry on 1, the gun's key
            }
        }
        foreach (var c in RoomRoleSettings.Counters) c.Bind(Config);
        FirstPerson.Bind(Config);
        ExtraCharacter.Bind(Config);
        AddComponent<ShinigamiBehaviour>();
        var harmony = new Harmony("extra.pages");
        // One patch class at a time, so a patch broken by a game update only loses that feature, not the whole mod.
        foreach (var type in typeof(Plugin).Assembly.GetTypes().Where(t => t.GetCustomAttributes(typeof(HarmonyPatch), false).Length > 0))
        {
            try { harmony.CreateClassProcessor(type).Patch(); }
            catch (System.Exception e) { Log.LogError($"Patch {type.Name} failed: {e.InnerException?.InnerException?.Message ?? e.Message}"); }
        }
        foreach (var m in harmony.GetPatchedMethods()) Log.LogInfo($"Patched {m.DeclaringType?.Name}.{m.Name}");
        Log.LogInfo($"Extra Pages loaded ({CustomRole.All.Count} roles)");
    }
}

// Head labels: a mod role's name in place of its base role, and roles revealed by Shinigami Eyes this match.
// Re-applied after every refresh, since the game rewrites or hides that label on its own.
[HarmonyPatch(typeof(PlayerNameUI))]
static class NameLabelPatch
{
    internal static readonly HashSet<int> Revealed = new();
    internal static readonly HashSet<int> Known = new(); // shown like a teammate's label, without the eyes tag (Watari to a new N)

    [HarmonyPostfix, HarmonyPatch(nameof(PlayerNameUI.RefreshName))]
    static void AfterRefreshName(PlayerNameUI __instance) => Apply(__instance);

    [HarmonyPostfix, HarmonyPatch(nameof(PlayerNameUI.RefreshState))]
    static void AfterRefreshState(PlayerNameUI __instance) => Apply(__instance);

    internal static void Apply(PlayerNameUI ui)
    {
        var chara = ui.AssignedCharacter;
        if (chara == null || ui.RoleText == null) return;
        if (WatariReveal.Hide(chara))
        {
            if (ui.RoleText.gameObject.activeSelf && !string.IsNullOrEmpty(ui.RoleText.text)) ui.RoleText.text = WatariReveal.Investigator(false);
            return;
        }
        var role = CustomRole.Of(chara);
        if (role != null && (CustomRole.ShowsFakeRole(chara) || CustomRole.HideModName(chara))) role = null; // the game's own name stays (fake or evidence reveal)
        var eyes = Revealed.Contains(chara.ActorID);
        var revealed = eyes || Known.Contains(chara.ActorID);
        // A mod role's own label: only on screens that already show its role (its own, or its teammates').
        if (role != null && !revealed)
        {
            if (ui.RoleText.gameObject.activeSelf && !string.IsNullOrEmpty(ui.RoleText.text))
                ui.RoleText.text = role.Rename(RoleNameUtils.GetRoleNameByRoleDetail(role.BaseRole, false));
            return;
        }
        if (!revealed) return;
        // withoutColor: false = the game's own team color (Kira red, L blue, Mello purple); the tag marks it as an eyes reveal.
        var name = RoleNameUtils.GetRoleNameByRoleDetail(role?.BaseRole ?? chara.RoleDetail, false);
        ui.RoleText.text = (role != null ? role.Rename(name) : name) + (eyes ? $" <size=70%>{Lang.T("misa.revealed")}</size>" : "");
        ui.RoleText.gameObject.SetActive(true);
        ui.RoleText.enabled = true;
    }
}

// Training's options have a button that shows everyone's role (the game calls it AllJobs). It reveals them the way evidence
// does, which hides mod roles, so remember it was pressed. A prefix: the labels are redrawn while it runs.
[HarmonyPatch(typeof(UI.OptionWindow), nameof(UI.OptionWindow.OnContentChanged))]
static class TrainingShowRolesPatch
{
    internal static bool Used; // until the match ends
    static void Prefix(UI.OptionSelectable option)
    {
        if (ShinigamiBehaviour.Offline && option != null && option.OptionType == UI.OptionSelectable.EOption.Training_AllJobs) Used = true;
    }
}

// A spectator's "Show Roles" button: log what it had to go on, since a wrong name here only shows up in a full room.
[HarmonyPatch(typeof(NoteBookUI), nameof(NoteBookUI.RevealRole))]
static class SpectatorShowRolePatch
{
    static void Postfix(NoteBookPlayer player)
    {
        if (player?.AssignedPlayer is { } p)
            Plugin.Logger.LogInfo($"Show Roles: actor {p.ActorID} is {p.RoleDetail}, mod role {CustomRole.Of(p)?.Name ?? "none"} (spectating: {Players.ISpectate})");
    }
}

// Wherever the game asks a player for its role name, a mod role answers with its own name (in the base role's color).
[HarmonyPatch(typeof(PlayerMovement), nameof(PlayerMovement.GetRoleName))]
static class RoleNamePatch
{
    static void Postfix(PlayerMovement __instance, bool withoutColor, bool isRealName, ref string __result)
    {
        if (string.IsNullOrEmpty(__result)) return;
        var announcing = RevealAnnouncementPatch.Active && __instance.IsRoleRevealed; // the public reveal line: what the evidence showed
        if (WatariReveal.Hide(__instance, announcing)) { __result = WatariReveal.Investigator(withoutColor); return; }
        if (CustomRole.Of(__instance) is not { } role) return;
        if (isRealName && __instance.RoleDetail != role.BaseRole) return; // the results screen: the truth, also about a recruited partner
        if (CustomRole.ShowsFakeRole(__instance)) return; // the game shows a faked role here: renaming it would give the real one away
        if (announcing || CustomRole.HideModName(__instance)) return;  // evidence reveal: others see the base role
        __result = withoutColor ? role.ShownName : role.Rename(__result);
    }
}

// Cutscene texts (e.g. the start-of-match "You're an Investigator") come from TimelineText.Refresh.
// When the local player has a mod role, swap the base role's name for it.
[HarmonyPatch(typeof(TimelineText), nameof(TimelineText.Refresh))]
static class TimelineTextPatch
{
    static TimelineText intro;
    static CustomRole introRole;
    static float introUntil;
    static bool searched;
    static TMPro.TMP_Text[] texts = System.Array.Empty<TMPro.TMP_Text>();
    static TMPro.TMP_Text[] partnerTexts = System.Array.Empty<TMPro.TMP_Text>(); // the "partner" line (Naomi and Raye's intro)

    static void Postfix(TimelineText __instance, string timelineKey)
    {
        // RoleDecision_* is the start-of-match "You are ..." intro, which is always about the local player.
        // (Matching actor numbers fails offline: training has no Photon local player.)
        if (timelineKey == null || !timelineKey.StartsWith("RoleDecision")) return;
        // The text may be filled in after Refresh returns, so keep re-applying for a few seconds (see Tick). The role may not
        // be known yet either: no-card roles (Naomi, Raye, Successor) are handed out a moment after the intro starts.
        intro = __instance; introRole = CustomRole.Local(); introUntil = Time.time + 10f; searched = false;
    }

    // Called every frame from ShinigamiBehaviour.Update.
    internal static void Tick()
    {
        if (intro == null || Time.time > introUntil) { intro = null; return; }
        introRole ??= CustomRole.Local();
        if (introRole == null) return;
        try
        {
            var plain = RoleNameUtils.GetRoleNameByRoleDetail(introRole.BaseRole, true);
            // Search the whole cutscene, not just under TimelineText: the label may live elsewhere in it.
            // Searched once per intro (searching every frame would cost frame rate, as it did before).
            if (!searched)
            {
                searched = true;
                texts = intro.transform.root.GetComponentsInChildren<TMPro.TMP_Text>(true).ToArray();
                partnerTexts = intro.transform.root.GetComponentsInChildren<TimelineText>(true)
                    .Where(t => t.ConditionalTextType == TimelineText.EConditionalTextTypes.RoleDecision_Partner && t.textMesh != null)
                    .Select(t => (TMPro.TMP_Text)t.textMesh).ToArray();
            }
            if (string.IsNullOrEmpty(plain)) return;
            // The partner line is L's ("Watari <icon><name>", see NaomiRayePartnerTextPatch): Watari becomes the partner's role.
            var partner = NaomiRayeIntro.PartnerRole;
            var watari = RoleNameUtils.GetRoleNameByRoleDetail(EPlayerRoleDetail.Detective_Help, true);
            if (partner != null && !string.IsNullOrEmpty(watari))
                foreach (var t in partnerTexts.Where(t => t != null && t.text.Contains(watari))) t.text = t.text.Replace(watari, partner.Title);
            foreach (var t in texts.Where(t => t != null && t.text.Contains(plain) && !partnerTexts.Any(pt => pt != null && pt.Pointer == t.Pointer)))
                // "You are an Investigator" -> "You are Naomi Misora" (the role part may sit in a color tag). The article
                // fix only matches English; other languages just get the name swapped.
                t.text = t.text.Replace("an " + plain, introRole.ShownName).Replace("a " + plain, introRole.ShownName).Replace(plain, introRole.ShownName);
        }
        catch (System.Exception e) { Plugin.Logger.LogError($"Intro text patch failed: {e}"); intro = null; }
    }
}

// Runs the mod each frame: role refresh, abilities, menus, version check.
public class ShinigamiBehaviour : MonoBehaviour
{
    float nextRefresh;
    internal static PlayerMovement Me;   // cached: scene searches are far too slow to run every frame under IL2CPP
    internal static PlaySceneUI Hud;     // the match HUD, found once a second alongside Me
    static CustomRole labelledRole;

    // The meeting on screen, and this player's part in it.
    internal static bool InMeeting => Hud?.IsMeetingOpen == true;
    internal static MeetingInputContent MeetingInput => Hud?.MeetingWindow?.InputContent;
    internal static bool Voted => MeetingInput?.IsVoted == true; // voted or skipped

    public ShinigamiBehaviour(System.IntPtr ptr) : base(ptr) { }

    // Offline (training) has no other humans, so the mod is always on there.
    internal static bool Offline => PhotonNetwork.OfflineMode || !PhotonNetwork.InRoom;
    // Whether the mod is on at all: Training and the menus, or a private room whose host has the mod.
    // Worked out once per frame: patches on texts and names ask very often.
    internal static bool InPrivateRoom
    {
        get
        {
            if (checkedFrame == Time.frameCount) return allowed;
            checkedFrame = Time.frameCount;
            allowed = false; // stays off if the check fails
            return allowed = Offline || (RoomIsPrivate && HostHasMod);
        }
    }
    static int checkedFrame = -1;
    static bool allowed;

    // The game's own "Private" room setting. Not Photon's IsVisible: the game hides every room, public too, once it's full or
    // its match starts. InGameSettings says Private until the host's settings arrive, so the room's own property (there
    // from the moment you join) can overrule it.
    internal static bool RoomIsPrivate
    {
        get
        {
            if (!InGameSettings.IsInstanced || InGameSettings.Instance.AccessAuthority != ERoomAccessAuthority.Private) return false;
            var access = GRNetwork.NetworkManager.GetCurrentRoom()?.GetCustomProperty(GRNetwork.ENetworkProperties.RoomAccessAuthorityPropertyName);
            return access == null || Il2CppInterop.Runtime.IL2CPP.il2cpp_object_get_class(access.Pointer) != Il2CppInterop.Runtime.Il2CppClassPointerStore<byte>.NativeClassPtr
                || access.Unbox<byte>() == (byte)ERoomAccessAuthority.Private;
        }
    }

    // A host without the mod (a console player, say) can't run its roles or share its settings.
    internal static bool HostHasMod => Offline || (PhotonNetwork.MasterClient is { } host && (host.IsLocal || VersionCheck.VersionOf(host) != null));

    // Once a second: find players, let the host hand out roles, and see which one (if any) we have.
    void Refresh()
    {
        Me = null; Hud = null;
        CustomRole.ClearAll();
        ExtraCharacter.Tick();
        if (!InPrivateRoom) { ResetMatch(); return; } // also mid-match, when the host leaves and the next one doesn't have the mod
        var players = Object.FindObjectsOfType<PlayerMovement>();
        if (players.Length == 0) { ResetMatch(); return; } // not in a match

        Me = players.FirstOrDefault(p => p.IsMyPlayer);
        Hud = Object.FindObjectOfType<PlaySceneUI>();
        CustomRole.RefreshAll(players, Me);
        RayeNotebook.Tick(players, Me);
        TakadaWitness.Tick();
        Successor.Tick(players);
        MatsudaGun.Tick(players, Me);
        NaomiFakeIdPatch.Tick();
        MelloConcealCarry.Tick();
        Profile.Tick(players, Me);
        // Relabel once when we get a role, since the game may not refresh the label by itself.
        var mine = CustomRole.Of(Me);
        if (mine != null && mine != labelledRole && Me.nameUI != null) NameLabelPatch.Apply(Me.nameUI);
        labelledRole = mine;
    }

    // Forgets last match's reveals and uses.
    static void ResetMatch()
    {
        NameLabelPatch.Revealed.Clear();
        NameLabelPatch.Known.Clear();
        TrainingShowRolesPatch.Used = false;
        labelledRole = null;
        Ability.ResetMatch();
        CustomRole.ResetMatch();
        NaomiFakeIdPatch.ResetMatch();
        RayeNotebook.ResetMatch();
        TakadaScrap.ResetMatch();
        TakadaWitness.ResetMatch();
        NpcTestimony.ResetMatch();
        TeamProgressPatch.ResetMatch();
        Successor.ResetMatch();
        DeathDelay.ResetMatch();
        MatsudaGun.ResetMatch();
        NaomiRayeIntro.ResetMatch();
        MelloConcealCarry.ResetMatch();
        Profile.ResetMatch();
        FirstPersonViewPatch.ResetMatch();
        Sprint.ResetMatch();
    }

    // After the game's animators: the meeting card buttons, Matsuda's gunshot, Kira's death scene and the Blackout card. The music follows what the game picked in Update.
    void LateUpdate() { CustomMusic.Tick(); MatsudaGun.LateTick(); Profile.LateTick(); ExtraCharacterSkin.FollowCopies(); ChristmasCutscenePatch.Tick(); Blackout.LateTick(); }

    void Update()
    {
        TrainingCard.PollConfirm();
        TimelineTextPatch.Tick();
        TakadaScrap.Tick(Me);
        DeathDelay.Tick();
        if (Time.time >= nextRefresh)
        {
            nextRefresh = Time.time + 1f;
            try { Lang.Refresh(); RoomRoleSettings.Sync(); FirstPersonRoomPatch.Sync(); Refresh(); Ability.RefreshAll(Me); VersionCheck.Refresh(inMatch: Me != null); }
            catch (System.Exception e) { Plugin.Logger.LogError($"Refresh failed: {e}"); }
        }
        Ability.TickAll(Me);
        Successor.Animate();
        Sprint.Tick(Me);
    }

    // shortcut: plain IMGUI text for ability messages; move into the game's own banner if it looks out of place.
    void OnGUI()
    {
        if (Time.time < Ability.MessageUntil) GUI.Label(new Rect(20, 20, 600, 30), Ability.Message);
        Successor.Draw();
        VersionCheck.Draw();
    }
}
