using System.Collections.Generic;
using System.Linq;
using BepInEx;
using HarmonyLib;
using BepInEx.Configuration;
using BepInEx.Unity.IL2CPP;
using Game;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Photon.Pun;
using UnityEngine;
using UnityEngine.InputSystem;
using PhotonHashtable = ExitGames.Client.Photon.Hashtable;

namespace ExtraPages;

// Extra Pages: custom roles and rules. Shinigami Eyes: one Investigator per match (picked by the modded host, private rooms only)
// can look at a player and press a key to see that player's true role, with a cooldown.
[BepInPlugin("extra.pages", "Extra Pages", "0.2.0")]
public class Plugin : BasePlugin
{
    internal static ConfigEntry<Key> RevealKey;
    internal static ConfigEntry<float> Cooldown;
    internal static BepInEx.Logging.ManualLogSource Logger;

    public override void Load()
    {
        Logger = Log;
        RevealKey = Config.Bind("General", "RevealKey", Key.Digit1, "Key to use Shinigami Eyes on the player you are looking at.");
        Cooldown = Config.Bind("General", "CooldownSeconds", 180f, "Seconds between uses.");
        AddComponent<ShinigamiBehaviour>();
        var harmony = new Harmony("extra.pages");
        // One patch class at a time, so a patch broken by a game update only loses that feature, not the whole mod.
        foreach (var type in typeof(Plugin).Assembly.GetTypes().Where(t => t.GetCustomAttributes(typeof(HarmonyPatch), false).Length > 0))
        {
            try { harmony.CreateClassProcessor(type).Patch(); }
            catch (System.Exception e) { Log.LogError($"Patch {type.Name} failed: {e.InnerException?.InnerException?.Message ?? e.Message}"); }
        }
        foreach (var m in harmony.GetPatchedMethods()) Log.LogInfo($"Patched {m.DeclaringType?.Name}.{m.Name}");
        Log.LogInfo("Extra Pages loaded");
    }
}

// Players revealed by the eyes this match get their true role written into the game's own head label.
// Re-applied after every refresh, since the game rewrites or hides that label on its own.
[HarmonyPatch(typeof(PlayerNameUI))]
static class NameLabelPatch
{
    internal static readonly HashSet<int> Revealed = new();

    [HarmonyPostfix, HarmonyPatch(nameof(PlayerNameUI.RefreshName))]
    static void AfterRefreshName(PlayerNameUI __instance) => Apply(__instance);

    [HarmonyPostfix, HarmonyPatch(nameof(PlayerNameUI.RefreshState))]
    static void AfterRefreshState(PlayerNameUI __instance) => Apply(__instance);

    internal static void Apply(PlayerNameUI ui)
    {
        var chara = ui.AssignedCharacter;
        if (chara == null || ui.RoleText == null) return;
        var isShinigami = chara.ActorID == RoleNamePatch.ShinigamiActorId;
        // The Shinigami's own label: only on screens that already show its role (its own, or its teammates').
        if (isShinigami && !Revealed.Contains(chara.ActorID))
        {
            if (ui.RoleText.gameObject.activeSelf && !string.IsNullOrEmpty(ui.RoleText.text))
                ui.RoleText.text = RoleNamePatch.Rename(chara, RoleNameUtils.GetRoleNameByRoleDetail(chara.RoleDetail, false));
            return;
        }
        if (!Revealed.Contains(chara.ActorID)) return;
        // withoutColor: false = the game's own team color (Kira red, L blue, Mello purple); the tag marks it as an eyes reveal.
        var name = RoleNameUtils.GetRoleNameByRoleDetail(chara.RoleDetail, false);
        ui.RoleText.text = (isShinigami ? RoleNamePatch.Rename(chara, name) : name) + " <size=70%>(Revealed)</size>";
        ui.RoleText.gameObject.SetActive(true);
        ui.RoleText.enabled = true;
    }
}

// The game names the Shinigami player's role "Shinigami Eyes" everywhere it asks that player for its role name,
// keeping the base role's team color. Underneath it is still an Investigator, so the network and win rules are unchanged.
[HarmonyPatch(typeof(PlayerMovement), nameof(PlayerMovement.GetRoleName))]
static class RoleNamePatch
{
    internal const string RoleName = "Shinigami Eyes";
    internal static int ShinigamiActorId = -1; // kept current by ShinigamiBehaviour.Refresh

    static void Postfix(PlayerMovement __instance, bool withoutColor, ref string __result)
    {
        if (ShinigamiActorId < 0 || __instance.ActorID != ShinigamiActorId || string.IsNullOrEmpty(__result)) return;
        __result = withoutColor ? RoleName : Rename(__instance, __result);
    }

    // Swap only the plain role name inside the game's colored text, so the color tag survives.
    internal static string Rename(PlayerMovement p, string colored)
    {
        var plain = RoleNameUtils.GetRoleNameByRoleDetail(p.RoleDetail, true);
        return string.IsNullOrEmpty(plain) || !colored.Contains(plain) ? RoleName : colored.Replace(plain, RoleName);
    }
}

// Cutscene texts (e.g. the start-of-match "You're an Investigator") come from TimelineText.Refresh.
// When the text is about the local Shinigami, swap the base role's name for ours.
[HarmonyPatch(typeof(TimelineText), nameof(TimelineText.Refresh))]
static class TimelineTextPatch
{
    static TimelineText intro;
    static float introUntil;
    static bool logged;
    static TMPro.TMP_Text[] texts = System.Array.Empty<TMPro.TMP_Text>();

    static void Postfix(TimelineText __instance, string timelineKey)
    {
        // RoleDecision_* is the start-of-match "You are ..." intro, which is always about the local player.
        // (Matching actor numbers fails offline: training has no Photon local player.)
        if (timelineKey == null || !timelineKey.StartsWith("RoleDecision") || !ShinigamiBehaviour.LocalIsShinigami()) return;
        // The text may be filled in after Refresh returns, so keep re-applying for a few seconds (see Tick).
        intro = __instance; introUntil = Time.time + 10f; logged = false;
    }

    // Called every frame from ShinigamiBehaviour.Update.
    internal static void Tick()
    {
        if (intro == null || Time.time > introUntil) { intro = null; return; }
        try
        {
            var plain = RoleNameUtils.GetRoleNameByRoleDetail(EPlayerRoleDetail.Investigator, true);
            // Search the whole cutscene, not just under TimelineText: the label may live elsewhere in it.
            // Searched once per intro (searching every frame would cost frame rate, as it did before).
            if (!logged)
            {
                logged = true;
                texts = intro.transform.root.GetComponentsInChildren<TMPro.TMP_Text>(true).ToArray();
                foreach (var t in texts) Plugin.Logger.LogInfo($"Intro text '{t.name}': {t.text}");
            }
            if (string.IsNullOrEmpty(plain)) return;
            foreach (var t in texts.Where(t => t != null))
                // English intro: "You are an Investigator" -> "You possess Shinigami Eyes" (the role part may sit in a color tag).
                if (t.text.Contains(plain)) t.text = t.text.Replace("You are", "You possess").Replace("an " + plain, RoleNamePatch.RoleName).Replace(plain, RoleNamePatch.RoleName);
        }
        catch (System.Exception e) { Plugin.Logger.LogError($"Intro text patch failed: {e}"); intro = null; }
    }
}

public class ShinigamiBehaviour : MonoBehaviour
{
    const string PropKey = "mod_shinigami"; // room property: actor number of the Shinigami
    float nextRefresh;
    internal static PlayerMovement Me;   // cached: scene searches are far too slow to run every frame under IL2CPP
    static bool isShinigami, isShinigamiLabelled;

    public ShinigamiBehaviour(System.IntPtr ptr) : base(ptr) { }

    void Awake() => Ability.All.Add(new Ability
    {
        Name = RoleNamePatch.RoleName,
        IconFile = "shinigami_eyes.png",
        Key = () => Plugin.RevealKey.Value,
        Cooldown = () => Plugin.Cooldown.Value,
        CanUse = me => isShinigami && !me.IsDead,
        Use = Reveal,
    });

    static string Reveal(PlayerMovement me)
    {
        var target = me.GetGazingPlayer();
        if (target == null) { Ability.Show("Look at a player first."); return null; }
        // shortcut: reads the role this client already holds for the target; if the game hides
        // other players' roles from clients this shows the wrong role and the host must answer instead.
        NameLabelPatch.Revealed.Add(target.ActorID);
        if (target.nameUI != null) NameLabelPatch.Apply(target.nameUI);
        return $"Eyes used on {target.CharacterName}.";
    }

    // Offline (training) has no other humans, so the mod is always on there; you are the Shinigami if you picked its training card.
    internal static bool Offline => PhotonNetwork.OfflineMode || !PhotonNetwork.InRoom;
    // The game's own "Private" room setting (InGameSettings.AccessAuthority); a hidden Photon room also counts.
    internal static bool InPrivateRoom => Offline || !PhotonNetwork.CurrentRoom.IsVisible ||
        (InGameSettings.IsInstanced && InGameSettings.Instance.AccessAuthority == ERoomAccessAuthority.Private);

    // Direct check, usable before the once-a-second Refresh has run (cutscenes play right at match start).
    internal static bool LocalIsShinigami() =>
        Offline ? TrainingCard.TrainingAsShinigami : RoomShinigamiActor() == (PhotonNetwork.LocalPlayer?.ActorNumber ?? -2);

    static int RoomShinigamiActor()
    {
        var props = PhotonNetwork.CurrentRoom.CustomProperties;
        Il2CppSystem.Object key = PropKey;
        return props.ContainsKey(key) && int.TryParse(props[key]?.ToString(), out var id) ? id : -1;
    }

    // Once a second: find players, let the host assign, and decide whether we are the Shinigami.
    void Refresh()
    {
        Me = null; isShinigami = false; RoleNamePatch.ShinigamiActorId = -1;
        if (!InPrivateRoom) return;
        var players = Object.FindObjectsOfType<PlayerMovement>();
        if (players.Length == 0) { NameLabelPatch.Revealed.Clear(); isShinigamiLabelled = false; return; } // not in a match: forget last match's reveals

        if (!Offline && PhotonNetwork.IsMasterClient) AssignIfNeeded(players);
        var me = Me = players.FirstOrDefault(p => p.IsMyPlayer);
        RoleNamePatch.ShinigamiActorId = Offline ? (TrainingCard.TrainingAsShinigami && me != null ? me.ActorID : -1) : RoomShinigamiActor();
        var was = isShinigamiLabelled;
        isShinigami = me != null && me.ActorID == RoleNamePatch.ShinigamiActorId;
        // Relabel once when we become the Shinigami, since the game may not refresh the label by itself.
        isShinigamiLabelled = isShinigami;
        if (isShinigami && !was && me.nameUI != null) NameLabelPatch.Apply(me.nameUI);
    }

    void Update()
    {
        TrainingCard.PollConfirm();
        TimelineTextPatch.Tick();
        if (Time.time >= nextRefresh)
        {
            nextRefresh = Time.time + 1f;
            try { Refresh(); Ability.RefreshAll(Me); }
            catch (System.Exception e) { Plugin.Logger.LogError($"Refresh failed: {e}"); }
        }
        Ability.TickAll(Me);
    }

    // Host keeps exactly one Investigator flagged as Shinigami; repicks when roles change between matches.
    static void AssignIfNeeded(Il2CppArrayBase<PlayerMovement> players)
    {
        var investigators = players.Where(p => p.RoleDetail == EPlayerRoleDetail.Investigator && !p.IsDead).ToList();
        var current = RoomShinigamiActor();
        if (investigators.Count == 0 || players.Any(p => p.ActorID == current && p.RoleDetail == EPlayerRoleDetail.Investigator)) return;

        var pick = investigators[Random.Range(0, investigators.Count)].ActorID;
        var props = new PhotonHashtable();
        Il2CppSystem.Object key = PropKey;
        Il2CppSystem.Object value = pick.ToString(); // stored as a string: simplest to box across the IL2CPP boundary
        props[key] = value;
        PhotonNetwork.CurrentRoom.SetCustomProperties(props, null, null);
    }

    // shortcut: plain IMGUI text for ability messages; move into the game's own banner if it looks out of place.
    void OnGUI()
    {
        if (Time.time < Ability.MessageUntil) GUI.Label(new Rect(20, 20, 600, 30), Ability.Message);
    }
}
