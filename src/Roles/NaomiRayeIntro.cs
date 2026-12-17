using System.Linq;
using Game;
using HarmonyLib;
using Photon.Pun;
using UnityEngine;

namespace ExtraPages;

// Naomi and Raye meet in the start-of-match intro: each gets the intro L and Watari share (TimelineKeys.RoleDecisionDetective,
// which shows the player and a partner side by side) with the other as the partner, instead of the Investigator's solo
// intro. The game asks PlayScene for the partner (GetPartnerActorId: Kira <-> Follower, L/N <-> Watari) and for the intro
// key; both are answered here. The texts are renamed by TimelineTextPatch. Needs both roles known before the intro, which
// the host's hand-out at game start provides (CustomRole.AssignAtStart); in Training they're picked on the spot.
static class NaomiRayeIntro
{
    static float checkedAt = -10f;
    static int partner = -1;
    internal static CustomRole PartnerRole; // the partner's mod role, for the intro's partner line

    // The other one's actor id when this PC's player is Naomi or Raye and the other is in the match; -1 otherwise.
    // Asked every frame while the scene sets up. A found pair is kept for a second; "not found" is asked again next frame,
    // since the intro is picked on one frame and the players may only just have appeared.
    static string lastWhy;
    const int TrainingPartner = 2; // dummy B in Training
    internal static int Partner()
    {
        if (partner >= 0 && Time.unscaledTime - checkedAt < 1f) return partner;
        checkedAt = Time.unscaledTime;
        partner = -1; PartnerRole = null;
        if (!ShinigamiBehaviour.InPrivateRoom || !Roles.Naomi.IsOn || !Roles.Raye.IsOn) return Why(-1, "off, or not a private room");
        var players = Object.FindObjectsOfType<PlayerMovement>();
        var me = players.FirstOrDefault(p => p.IsMyPlayer);
        var myId = ShinigamiBehaviour.Offline ? me?.ActorID ?? -1 : PhotonNetwork.LocalPlayer?.ActorNumber ?? -1;
        int naomi = Roles.Naomi.HolderNow(players, me), raye = Roles.Raye.HolderNow(players, me);
        // Training: the dummies get their roles only after the intro, but the layout is fixed, so the other one simply goes
        // to dummy B (actor 2), whatever role it ends up with.
        if (ShinigamiBehaviour.Offline && me != null && me.ActorID != TrainingPartner && players.Any(p => p.ActorID == TrainingPartner))
        {
            if (naomi == me.ActorID && raye < 0) Roles.Raye.ForceOffline(raye = TrainingPartner);
            else if (raye == me.ActorID && naomi < 0) Roles.Naomi.ForceOffline(naomi = TrainingPartner);
        }
        var state = $"me {myId}, Naomi {naomi}, Raye {raye}, roles: {string.Join(" ", players.Select(p => $"{p.ActorID}={p.RoleDetail}"))}";
        if (myId < 0 || naomi < 0 || raye < 0) return Why(-1, state);
        if (myId == naomi) { partner = raye; PartnerRole = Roles.Raye; }
        else if (myId == raye) { partner = naomi; PartnerRole = Roles.Naomi; }
        return Why(partner, state);
    }

    // Logs the answer when it changes, so the log shows what the intro saw.
    static int Why(int result, string why)
    {
        var line = $"Naomi/Raye intro: partner {result} ({why})";
        if (line != lastWhy) Plugin.Logger.LogInfo(line);
        lastWhy = line;
        return result;
    }

    internal static void ResetMatch() { checkedAt = -10f; partner = -1; PartnerRole = null; lastWhy = null; }
}

// During the match Naomi and Raye see each other like L and Watari do: a guiding arrow on screen and an icon on the map.
static class NaomiRayeFind
{
    // The other one's actor id when this PC's player is Naomi or Raye (and alive, unless evenIfDead); -1 otherwise.
    internal static int Partner(bool evenIfDead = false)
    {
        var me = ShinigamiBehaviour.Me;
        int naomi = Roles.Naomi.ActorId, raye = Roles.Raye.ActorId;
        if (me == null || (me.IsDead && !evenIfDead) || naomi < 0 || raye < 0 || !ShinigamiBehaviour.InPrivateRoom) return -1;
        return me.ActorID == naomi ? raye : me.ActorID == raye ? naomi : -1;
    }
}

// The game rebuilds its partner arrows here (Kira <-> Follower, L <-> Watari): an arrow per partner, added if missing, and
// dropped by the game itself while the partner is dead or out of sight. Its colour comes from the partner's team: blue.
[HarmonyPatch(typeof(TaskRadarContent), nameof(TaskRadarContent.UpdateKillerArrow))]
static class NaomiRayeArrowPatch
{
    static void Postfix(TaskRadarContent __instance)
    {
        var partner = NaomiRayeFind.Partner();
        var list = __instance.playerRadarList;
        if (partner < 0 || list == null) return;
        foreach (var r in list) if (r != null && r.ToPlayerId == partner) return;
        list.Add(new TaskUI.PlayerRadar(partner));
    }
}

// Each other player's map icon decides here whether it shows; partners show (Watari sees L, L sees Watari, Kira's team).
[HarmonyPatch(typeof(GameMapPosIconOthersPlayerService), nameof(GameMapPosIconOthersPlayerService.CalculateToShow))]
static class NaomiRayeMapPatch
{
    static void Postfix(GameMapPosIconOthersPlayerService __instance)
    {
        if (__instance.ToShow || __instance.Sender == null) return;
        var partner = NaomiRayeFind.Partner();
        if (partner < 0 || __instance.Sender.Args1 != partner) return;
        var gsm = GameStateManager.Instance;
        var p = gsm != null ? gsm.GetPlayerFromID(partner) : null;
        if (p == null || p.IsDead) return;
        if (TaskManager.IsInstanced && TaskManager.Instance.HidesIdentity()) return; // same rule as the game's partners
        __instance.ToShow = true;
    }
}

[HarmonyPatch(typeof(PlayScene))]
static class NaomiRayeIntroPatch
{
    static string lastLog;
    static void Log(string line) { if (line != lastLog) Plugin.Logger.LogInfo(lastLog = line); }

    [HarmonyPostfix, HarmonyPatch(nameof(PlayScene.GetPartnerActorId))]
    static void Partner(ref int __result)
    {
        var game = __result;
        if (NaomiRayeIntro.Partner() is var p and >= 0) __result = p;
        Log($"Intro partner: game says {game}, using {__result}");
    }

    [HarmonyPostfix, HarmonyPatch(nameof(PlayScene.GetRoleDecisionTimelineKey))]
    static void Key(ref string __result)
    {
        var game = __result;
        if (NaomiRayeIntro.Partner() >= 0) __result = TimelineKeys.RoleDecisionDetective;
        Log($"Intro key: game says {game}, using {__result}");
    }
}


// The intro's partner line picks its text from the local player's role (passed in as conditionalType1), and an
// Investigator has none, so it came out as a stray untranslated line. Naomi and Raye get L's: "Watari <name>", where the
// name is the partner's (the game fills it from the partner actor); TimelineTextPatch then renames Watari.
[HarmonyPatch(typeof(TimelineText), nameof(TimelineText.Refresh))]
static class NaomiRayePartnerTextPatch
{
    static void Prefix(TimelineText __instance, string timelineKey, ref int conditionalType1)
    {
        if (timelineKey == null || !timelineKey.StartsWith("RoleDecision")) return;
        if (__instance.ConditionalTextType != TimelineText.EConditionalTextTypes.RoleDecision_Partner) return;
        if (NaomiRayeIntro.Partner() >= 0) conditionalType1 = (int)EPlayerRoleDetail.Detective;
    }
}

// The game asks each player "can the local player see your role?" for the Investigation Log's role plates (and other
// role labels): L and Watari, Kira and the Follower see each other's. Naomi and Raye do too; the name comes from RoleNamePatch.
[HarmonyPatch(typeof(PlayerMovement), nameof(PlayerMovement.CanSeePlayerRole))]
static class NaomiRayeLogPatch
{
    static void Postfix(PlayerMovement __instance, ref bool __result)
    {
        if (!__result && __instance != null && __instance.ActorID == NaomiRayeFind.Partner(evenIfDead: true)) __result = true;
    }
}
