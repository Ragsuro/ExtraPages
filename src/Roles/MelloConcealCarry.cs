using Game;
using HarmonyLib;
using Photon.Pun;
using EGameState = Game.GameStateManager.EGameState;

namespace ExtraPages;

// Mello's conceal carry. Once both teams' group level reaches UnlockLevel he gets a one-use button. Using it covers the
// next meeting: if he's arrested there, the arrest is resolved as for an Investigator (handcuffed, not banished), so he
// stays in the match. A meeting that passes without arresting him uses it up too.
static class MelloConcealCarry
{
    internal const int UnlockLevel = 20;
    const string Key = "mod_mello_cc"; // room property: actor number of the Mello who armed it
    static int offlineArmed = -1;      // Training has no room
    static bool sawMeeting;            // the covered meeting has started
    static int noGunActor = -1;        // Mello arrested under conceal carry: no gun until the next meeting starts
    static bool noGunLeftMeeting;      // the arrest's meeting has ended (the next meeting then lifts the ban)
    static EPlayerRoles maskedRole; static EPlayerRoleDetail maskedDetail; // his real role, put back right after

    static GameStateManager Gsm => GameStateManager.Instance;
    // The meeting window can be open outside the Arrest phase (it was during a vote), so check both.
    static bool Meeting => ShinigamiBehaviour.Hud?.IsMeetingOpen == true || GameStateManager.CurrentState == EGameState.Arrest;

    internal static bool Unlocked()
    {
        var gsm = Gsm;
        if (gsm == null || gsm.DetectiveGroup == null || gsm.KillerGroup == null) return false;
        return gsm.DetectiveGroup.GroupLevel >= UnlockLevel && gsm.KillerGroup.GroupLevel >= UnlockLevel;
    }

    static int Armed()
    {
        if (ShinigamiBehaviour.Offline) return offlineArmed;
        Il2CppSystem.Object key = Key;
        var props = PhotonNetwork.CurrentRoom.CustomProperties;
        return props.ContainsKey(key) && int.TryParse(props[key]?.ToString(), out var id) ? id : -1;
    }

    static void SetArmed(int actor)
    {
        if (ShinigamiBehaviour.Offline) { offlineArmed = actor; return; }
        var props = new ExitGames.Client.Photon.Hashtable();
        Il2CppSystem.Object key = Key;
        props[key] = actor < 0 ? null : (Il2CppSystem.Object)actor.ToString(); // null removes the property
        PhotonNetwork.CurrentRoom.SetCustomProperties(props, null, null);
    }

    // The button: shown once unlocked, outside meetings (it covers the *next* one).
    internal static bool CanUse(PlayerMovement me) => !me.IsDead && !me.IsArrested && !Meeting && Armed() < 0 && Unlocked();

    internal static string Use(PlayerMovement me)
    {
        SetArmed(me.ActorID);
        sawMeeting = false;
        var gsm = Gsm;
        Plugin.Logger.LogInfo($"Conceal carry: armed by {me.GetPlayerName(false, false)} (group levels L {gsm.DetectiveGroup.GroupLevel}, Kira {gsm.KillerGroup.GroupLevel}, target {gsm.DetectiveGroup.TargetGroupLevel})");
        return "Conceal carry ready: no gun this round. If you're arrested at the next meeting, you'll be treated as an Investigator.";
    }

    // Every PC builds its own ArrestInfo when the arrest arrives (OnSetToArrest -> ArrestInfo.Set). Set decides HandCuff or
    // Banish and the arrest scene from the arrested player's role, so an armed Mello is shown as an Investigator for that
    // one call only. Masking him for longer (the whole arrest phase) left the meeting stuck.
    internal static bool MaskForArrest(PlayerMovement arrested)
    {
        if (arrested == null || !ShinigamiBehaviour.InPrivateRoom || arrested.RoleDetail != EPlayerRoleDetail.Terrorist) return false;
        if (Armed() != arrested.ActorID) return false;
        maskedRole = arrested.Role; maskedDetail = arrested.RoleDetail;
        noGunActor = arrested.ActorID; noGunLeftMeeting = false;
        Successor.MaskRole(arrested, EPlayerRoles.Normal, EPlayerRoleDetail.Investigator);
        return true;
    }

    internal static void Unmask(PlayerMovement arrested, ArrestInfo info)
    {
        Successor.MaskRole(arrested, maskedRole, maskedDetail);
        Plugin.Logger.LogInfo($"Conceal carry: {arrested.GetPlayerName(false, false)} arrested, treated as an Investigator (result {info?.ArrestResultType})");
    }

    // Once a second, from ShinigamiBehaviour: the covered meeting is over, so the conceal carry is spent.
    // Conceal carry costs the gun: from arming it until the covered meeting ends, and if he's arrested there, the whole
    // round after too (until the next meeting). Every PC works this out the same way (room property + the arrest itself).
    internal static bool GunBanned(PlayerMovement p) => p != null && ShinigamiBehaviour.InPrivateRoom &&
        (p.ActorID == Armed() || p.ActorID == noGunActor || MelloNoShotWhileCuffedPatch.Cuffed(p));

    internal static void Tick()
    {
        if (!Meeting) noGunLeftMeeting = true;
        else if (noGunLeftMeeting && noGunActor >= 0) { Plugin.Logger.LogInfo("Conceal carry: gun ban over (next meeting)"); noGunActor = -1; }
        if (GunBanned(ShinigamiBehaviour.Me) && ShinigamiBehaviour.Hud?.TerroristBtn is { } btn) btn.SetVisible(false);
        if (Meeting) { if (Armed() >= 0) sawMeeting = true; return; }
        if (!sawMeeting) return;
        sawMeeting = false;
        if (ShinigamiBehaviour.Offline || PhotonNetwork.IsMasterClient) SetArmed(-1); // used up, arrested or not
    }

    internal static void ResetMatch()
    {
        offlineArmed = -1; sawMeeting = false; noGunActor = -1; noGunLeftMeeting = false;
        if (!ShinigamiBehaviour.Offline && PhotonNetwork.IsMasterClient && Armed() >= 0) SetArmed(-1);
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
        if (!MelloConcealCarry.GunBanned(p)) return true;
        if (p.IsMyPlayer) Ability.Show(Cuffed(p) ? "You can't shoot while handcuffed." : "Conceal carry: you can't use your gun this round.");
        Plugin.Logger.LogInfo($"Conceal carry: blocked {p.GetPlayerName(false, false)}'s shot ({where}, {(Cuffed(p) ? "handcuffed" : "conceal carry")})");
        return false;
    }

    [HarmonyPrefix, HarmonyPatch(nameof(PlayerMovement.RequestStartTerroristKill))]
    static bool BeforeRequest(PlayerMovement __instance) => Block(__instance, "request");

    [HarmonyPrefix, HarmonyPatch(nameof(PlayerMovement.OnRequestStartTerroristKill))]
    static bool BeforeHostStart(PlayerMovement __instance) => Block(__instance, "host");

    [HarmonyPrefix, HarmonyPatch(nameof(PlayerMovement.StartTerroristKill))]
    static bool BeforeStart(PlayerMovement __instance) => Block(__instance, "start");
}

// Keeps Mello's shoot button hidden while his gun is banned (conceal carry or handcuffs) (the game shows it again whenever it refreshes the HUD).
[HarmonyPatch(typeof(TerroristKillBtn), nameof(TerroristKillBtn.SetVisible))]
static class MelloHideShotWhileCuffedPatch
{
    static void Prefix(ref bool set) { if (set && MelloConcealCarry.GunBanned(ShinigamiBehaviour.Me)) set = false; }
}
