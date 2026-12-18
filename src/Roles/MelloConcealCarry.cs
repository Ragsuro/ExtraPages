using Game;
using HarmonyLib;
using Photon.Pun;
using EGameState = Game.GameStateManager.EGameState;

namespace ExtraPages;

// Mello's conceal carry. Once both teams' group level reaches UnlockLevel he gets a one-use button. Using it covers the
// next meeting: if he's arrested there, every PC sees him as an Investigator while the arrest is resolved
// (ArrestInfo.Set picks HandCuff/Banish from the role), so he's handcuffed and stays in the match. His real role comes
// back once that meeting is over. A meeting that passes without arresting him uses it up too.
static class MelloConcealCarry
{
    internal const int UnlockLevel = 20;
    const string Key = "mod_mello_cc"; // room property: actor number of the Mello who armed it
    static int offlineArmed = -1;      // Training has no room
    static bool sawMeeting;            // the covered meeting has started
    static PlayerMovement masked;      // the arrested Mello, shown as an Investigator until the meeting ends
    static EPlayerRoles maskedRole; static EPlayerRoleDetail maskedDetail; // his real role, put back afterwards
    static float restoreAt = -1f;

    static GameStateManager Gsm => GameStateManager.Instance;
    static bool Meeting => GameStateManager.CurrentState == EGameState.Arrest;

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
        return "Conceal carry ready. If you're arrested at the next meeting, you'll be treated as an Investigator.";
    }

    // Every PC, just before the arrest is applied (OnSetToArrest runs on all of them, sender included).
    internal static void BeforeArrest(byte targetId, bool arrest)
    {
        if (!arrest || !ShinigamiBehaviour.InPrivateRoom) return;
        var armed = Armed();
        if (armed < 0 || armed != targetId || Gsm == null) return;
        var target = Gsm.GetPlayerFromID(targetId);
        if (target == null || target.RoleDetail != EPlayerRoleDetail.Terrorist) return;
        masked = target; maskedRole = target.Role; maskedDetail = target.RoleDetail;
        Successor.MaskRole(target, EPlayerRoles.Normal, EPlayerRoleDetail.Investigator);
        Plugin.Logger.LogInfo($"Conceal carry: {target.GetPlayerName(false, false)} arrested, treated as an Investigator");
    }

    // Once a second, from ShinigamiBehaviour.
    internal static void Tick()
    {
        if (Meeting) { if (Armed() >= 0) sawMeeting = true; restoreAt = -1f; return; }
        if (sawMeeting)
        {
            sawMeeting = false;
            if (ShinigamiBehaviour.Offline || PhotonNetwork.IsMasterClient) SetArmed(-1); // used up, arrested or not
        }
        if (masked == null) return;
        if (restoreAt < 0f) restoreAt = UnityEngine.Time.time + 5f; // let the day start before he's Mello again
        if (UnityEngine.Time.time >= restoreAt)
        {
            Successor.MaskRole(masked, maskedRole, maskedDetail);
            Plugin.Logger.LogInfo($"Conceal carry: {masked.GetPlayerName(false, false)} is Mello again (role now {masked.RoleDetail})");
            masked = null; restoreAt = -1f;
        }
    }

    internal static void ResetMatch()
    {
        offlineArmed = -1; sawMeeting = false; masked = null; restoreAt = -1f;
        if (!ShinigamiBehaviour.Offline && PhotonNetwork.IsMasterClient && Armed() >= 0) SetArmed(-1);
    }
}

[HarmonyPatch(typeof(GameStateManager), nameof(GameStateManager.OnSetToArrest))]
static class MelloConcealCarryArrestPatch
{
    static void Prefix(byte targetID, bool arrest) => MelloConcealCarry.BeforeArrest(targetID, arrest);
}

// A handcuffed Mello can't shoot. Vanilla never needed this: an arrested Mello was always thrown out of the match.
// Blocked on his own PC (the button) and on the host (which starts the kill), in case either side is missed.
[HarmonyPatch(typeof(PlayerMovement))]
static class MelloNoShotWhileCuffedPatch
{
    static bool Cuffed(PlayerMovement p) => ShinigamiBehaviour.InPrivateRoom && p != null && p.IsArrested;

    [HarmonyPrefix, HarmonyPatch(nameof(PlayerMovement.RequestStartTerroristKill))]
    static bool BeforeRequest(PlayerMovement __instance)
    {
        if (!Cuffed(__instance)) return true;
        if (__instance.IsMyPlayer) Ability.Show("You can't shoot while handcuffed.");
        Plugin.Logger.LogInfo($"Conceal carry: blocked {__instance.GetPlayerName(false, false)}'s shot (handcuffed)");
        return false;
    }

    [HarmonyPrefix, HarmonyPatch(nameof(PlayerMovement.OnRequestStartTerroristKill))]
    static bool BeforeHostStart(PlayerMovement __instance) => !Cuffed(__instance);
}
