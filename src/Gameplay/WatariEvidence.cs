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
// it shouldn't tell Kira who L's helper is. Watari, L's team and anyone who saw him with the Shinigami Eyes still see "Watari".
static class WatariReveal
{
    internal static bool Hide(PlayerMovement p)
    {
        if (p == null || !p.IsRoleRevealed || p.IsMyPlayer || p.RoleDetail != EPlayerRoleDetail.Detective_Help
            || p.RevealedRoleDetail != p.RoleDetail || !ShinigamiBehaviour.InPrivateRoom) return false;
        var me = ShinigamiBehaviour.Me;
        if (me != null && me.Role == EPlayerRoles.Detective) return false;
        return !NameLabelPatch.Known.Contains(p.ActorID) && !NameLabelPatch.Revealed.Contains(p.ActorID);
    }

    internal static string Investigator(bool withoutColor) => RoleNameUtils.GetRoleNameByRoleDetail(EPlayerRoleDetail.Investigator, withoutColor);
}
