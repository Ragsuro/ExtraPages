using Game;
using HarmonyLib;

namespace ExtraPages;

// Vindicating evidence: the game lets only plain Investigators take it, so it could spawn on Watari and just sit there.
// Watari can take it too. The game asks this on the PC of the player at the prompt (and when the evidence appears).
[HarmonyPatch(typeof(RevealIdentityTask), nameof(RevealIdentityTask.CanMyPlayerInteract), MethodType.Getter)]
static class WatariEvidencePatch
{
    static void Postfix(ref bool __result)
    {
        var me = ShinigamiBehaviour.Me;
        if (!__result && ShinigamiBehaviour.InPrivateRoom && me != null && me.RoleDetail == EPlayerRoleDetail.Detective_Help) __result = true;
    }
}

// Once Watari is cleared by the evidence, others see "Investigator", like the mod roles: the evidence clears a side,
// it shouldn't tell Kira who L's helper is. Watari, L's team, spectators and anyone who saw him with the Shinigami Eyes still see "Watari".
static class WatariReveal
{
    // forEveryone: the public "role revealed to be" line, which says what the evidence showed, whoever reads it.
    internal static bool Hide(PlayerMovement p, bool forEveryone = false)
    {
        if (p == null || !p.IsRoleRevealed || p.RoleDetail != EPlayerRoleDetail.Detective_Help
            || p.RevealedRoleDetail != p.RoleDetail || !ShinigamiBehaviour.InPrivateRoom) return false;
        if (forEveryone) return true;
        if (p.IsMyPlayer || TrainingShowRolesPatch.Used) return false;
        if (Players.ISpectate || (ShinigamiBehaviour.Me != null && ShinigamiBehaviour.Me.Role == EPlayerRoles.Detective)) return false;
        return !NameLabelPatch.Known.Contains(p.ActorID) && !NameLabelPatch.Revealed.Contains(p.ActorID);
    }

    internal static string Investigator(bool withoutColor) => RoleNameUtils.GetRoleNameByRoleDetail(EPlayerRoleDetail.Investigator, withoutColor);
}

// The evidence's announcement ("X's role revealed to be Y!") comes from TaskProcessor.GetCommandEndedText, which asks
// GetRoleName. It reports what everyone learned, so while it's built a cleared Watari or mod role reads "Investigator"
// even for themselves and their partner (RoleNamePatch reads Active).
[HarmonyPatch(typeof(TaskProcessor), nameof(TaskProcessor.GetCommandEndedText))]
static class RevealAnnouncementPatch
{
    internal static bool Active;
    static void Prefix() => Active = true;
    static void Finalizer() => Active = false;
}
