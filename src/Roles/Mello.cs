using System.Linq;
using Game;
using HarmonyLib;
using UnityEngine;
using EGameState = Game.GameStateManager.EGameState;

namespace ExtraPages;

// Mello's conceal carry. Once both teams' group level reaches the unlock level he gets a one-use button. Using it covers the
// next meeting: if he's arrested there, the arrest is resolved as for an Investigator (handcuffed, not banished), so he
// stays in the match. A meeting that passes without arresting him uses it up too.
static class MelloConcealCarry
{
    internal const int DefaultLevel = 20;
    internal static BepInEx.Configuration.ConfigEntry<int> LevelSetting; // bound in Plugin.Load, synced by RoomRoleSettings
    const string Key = "mod_mello_cc"; // room property: actor number of the Mello who armed it
    static int armed = -1;             // Armed(), cached once a second: the gun checks run often and read this
    static bool sawMeeting;            // the covered meeting has started
    static int noGunActor = -1;        // Mello arrested under conceal carry: no gun until the next meeting starts
    static bool noGunLeftMeeting;      // the arrest's meeting has ended (the next meeting then lifts the ban)
    static EPlayerRoles maskedRole; static EPlayerRoleDetail maskedDetail; // his real role, put back right after

    static GameStateManager Gsm => GameStateManager.Instance;
    // The meeting window can be open outside the Arrest phase (it was during a vote), so check both.
    static bool Meeting => ShinigamiBehaviour.InMeeting || GameStateManager.CurrentState == EGameState.Arrest;

    internal static bool Unlocked()
    {
        var gsm = Gsm;
        if (gsm == null || gsm.DetectiveGroup == null || gsm.KillerGroup == null) return false;
        return gsm.DetectiveGroup.GroupLevel >= LevelSetting.Value && gsm.KillerGroup.GroupLevel >= LevelSetting.Value;
    }

    static int Armed() => Net.GetId(Key);
    static void SetArmed(int actor) { armed = actor; Net.SetId(Key, actor); }

    // The button: shown once unlocked, outside meetings (it covers the *next* one).
    internal static bool CanUse(PlayerMovement me) => armed < 0 && !me.IsDead && !me.IsArrested && !Meeting && Unlocked();

    internal static string Use(PlayerMovement me)
    {
        SetArmed(me.ActorID);
        sawMeeting = false;
        var gsm = Gsm;
        Plugin.Logger.LogInfo($"Conceal carry: armed by {me.PlainName()} (group levels L {gsm.DetectiveGroup.GroupLevel}, Kira {gsm.KillerGroup.GroupLevel}, target {gsm.DetectiveGroup.TargetGroupLevel})");
        return Lang.T("mello.ready");
    }

    // Every PC builds its own ArrestInfo when the arrest arrives (OnSetToArrest -> ArrestInfo.Set). Set decides HandCuff or
    // Banish and the arrest scene from the arrested player's role, so an armed Mello is shown as an Investigator for that
    // one call only. Masking him for longer (the whole arrest phase) left the meeting stuck.
    internal static bool MaskForArrest(PlayerMovement arrested)
    {
        if (arrested == null || !ShinigamiBehaviour.InPrivateRoom || arrested.RoleDetail != EPlayerRoleDetail.Terrorist) return false;
        if ((armed = Armed()) != arrested.ActorID) return false; // fresh: the arrest may come right after arming
        maskedRole = arrested.Role; maskedDetail = arrested.RoleDetail;
        noGunActor = arrested.ActorID; noGunLeftMeeting = false;
        Successor.MaskRole(arrested, EPlayerRoles.Normal, EPlayerRoleDetail.Investigator);
        return true;
    }

    internal static void Unmask(PlayerMovement arrested, ArrestInfo info)
    {
        Successor.MaskRole(arrested, maskedRole, maskedDetail);
        Plugin.Logger.LogInfo($"Conceal carry: {arrested.PlainName()} arrested, treated as an Investigator (result {info?.ArrestResultType})");
    }

    internal static void RefreshArmed() => armed = Armed(); // a shot is rare: read the room fresh then

    // Conceal carry costs the gun: from arming it until the covered meeting ends, and if he's arrested there, the whole
    // round after too (until the next meeting). Every PC works this out the same way (room property + the arrest itself).
    internal static bool GunBanned(PlayerMovement p) => p != null && ShinigamiBehaviour.InPrivateRoom &&
        p.RoleDetail == EPlayerRoleDetail.Terrorist && (p.ActorID == armed || p.ActorID == noGunActor || MelloNoShotWhileCuffedPatch.Cuffed(p));

    // Once a second, from ShinigamiBehaviour.
    internal static void Tick()
    {
        armed = Armed();
        var meeting = Meeting;
        if (!meeting) noGunLeftMeeting = true;
        else if (noGunLeftMeeting && noGunActor >= 0) { Plugin.Logger.LogInfo("Conceal carry: gun ban over (next meeting)"); noGunActor = -1; }
        if (GunBanned(ShinigamiBehaviour.Me)) ShinigamiBehaviour.Hud?.TerroristBtn?.SetVisible(false);
        if (meeting) { sawMeeting |= armed >= 0; return; }
        if (!sawMeeting) return;
        sawMeeting = false; // the covered meeting is over: the conceal carry is spent, arrested or not
        if (Net.Host) SetArmed(-1);
    }

    internal static void ResetMatch()
    {
        armed = -1; sawMeeting = false; noGunActor = -1; noGunLeftMeeting = false;
        Net.Clear(Key);
    }
}

[HarmonyPatch(typeof(ArrestInfo), nameof(ArrestInfo.Set))]
static class MelloConcealCarryArrestPatch
{
    static void Prefix(PlayerMovement arrested, out bool __state) => __state = MelloConcealCarry.MaskForArrest(arrested);
    static void Finalizer(PlayerMovement arrested, ArrestInfo __instance, bool __state) { if (__state) MelloConcealCarry.Unmask(arrested, __instance); }
}

// A handcuffed Mello can't shoot. Vanilla never needed this: an arrested Mello was always thrown out of the match.
// His shoot button is hidden, and the shot is blocked on his PC (the button), on the host (which starts the kill) and
// on a host Mello's own direct start. "Handcuffed" is the game's arrest flag or the handcuff rope still holding him: in
// testing the flag was already clear while he was still chained, and he could shoot.
[HarmonyPatch(typeof(PlayerMovement))]
static class MelloNoShotWhileCuffedPatch
{
    internal static bool Cuffed(PlayerMovement p)
    {
        if (!ShinigamiBehaviour.InPrivateRoom || p == null) return false;
        if (p.IsArrested) return true;
        var rope = GameStateManager.Instance?.HandCuff;
        return rope != null && rope.ArrestedPlayer != null && rope.ArrestedPlayer.Pointer == p.Pointer;
    }

    static bool Block(PlayerMovement p, string where)
    {
        if (!ShinigamiBehaviour.InPrivateRoom) return true;
        MelloConcealCarry.RefreshArmed();
        if (!MelloConcealCarry.GunBanned(p)) return true;
        var cuffed = Cuffed(p);
        if (p.IsMyPlayer) Ability.Show(Lang.T(cuffed ? "mello.cuffed" : "mello.no_gun"));
        Plugin.Logger.LogInfo($"Conceal carry: blocked {p.PlainName()}'s shot ({where}, {(cuffed ? "handcuffed" : "conceal carry")})");
        return false;
    }

    [HarmonyPrefix, HarmonyPatch(nameof(PlayerMovement.RequestStartTerroristKill))]
    static bool BeforeRequest(PlayerMovement __instance) => Block(__instance, "request");

    [HarmonyPrefix, HarmonyPatch(nameof(PlayerMovement.OnRequestStartTerroristKill))]
    static bool BeforeHostStart(PlayerMovement __instance) => Block(__instance, "host");

    [HarmonyPrefix, HarmonyPatch(nameof(PlayerMovement.StartTerroristKill))]
    static bool BeforeStart(PlayerMovement __instance) => Block(__instance, "start");
}

// Keeps Mello's shoot button hidden while his gun is banned (the game shows it again whenever it refreshes the HUD).
[HarmonyPatch(typeof(TerroristKillBtn), nameof(TerroristKillBtn.SetVisible))]
static class MelloHideShotWhileCuffedPatch
{
    // Only the HUD's own shoot button: other prompts (tasks, testimony) may use this class too, and hiding them all
    // left task key prompts and the testimony window empty.
    static void Prefix(TerroristKillBtn __instance, ref bool set)
    {
        if (set && ShinigamiBehaviour.Hud?.TerroristBtn is { } gun && gun.Pointer == __instance.Pointer && MelloConcealCarry.GunBanned(ShinigamiBehaviour.Me)) set = false;
    }
}

// NPCs close to Mello's shot remember hearing it (NpcTestimony). Each names the room it was in, never who fired, so the
// shot's place has to be worked out from several of them. The game starts the kill on every PC, so nothing to share.
[HarmonyPatch(typeof(PlayerMovement), nameof(PlayerMovement.OnStartTerroristKill))]
static class MelloGunshotPatch
{
    internal static BepInEx.Configuration.ConfigEntry<int> Setting; // bound in Plugin.Load, synced by RoomRoleSettings
    internal static bool On => Setting.Value != 0;
    // Metres. On both maps that's the shot's room and those around it: three to five NPCs on average.
    const float Hearing = 20f;

    // The game runs this on the victim.
    static void Postfix(PlayerMovement __instance)
    {
        var mello = GameStateManager.Instance?.TerroristPlayer;
        if (!On || mello == null || !ShinigamiBehaviour.InPrivateRoom) return;
        var shot = __instance.transform.position;
        var npcs = Object.FindObjectsOfType<NPCController>().Where(n => !n.IsDead && n.infoList != null && Vector3.Distance(n.transform.position, shot) <= Hearing).ToList();
        foreach (var npc in npcs) NpcTestimony.Remember(npc, NpcTestimony.Gunshot, __instance, mello, npc.AreaID, npc.TestimonyID);
        Plugin.Logger.LogInfo($"Mello: {npcs.Count} NPC(s) heard the shot in area {__instance.AreaId}: {string.Join(", ", npcs.Select(n => $"{NpcTestimony.RoomName(n)}{(n.IsTaskActive ? " (can be talked to now)" : "")}"))}");
    }
}
