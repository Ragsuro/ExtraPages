global using PlayerArray = Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppArrayBase<Game.PlayerMovement>;
using System.Collections.Generic;
using System.Linq;
using Game;

namespace ExtraPages;

// Questions the mod keeps asking about players.
static class Players
{
    internal static PlayerMovement ById(this IEnumerable<PlayerMovement> players, int actorId) => players.FirstOrDefault(p => p.ActorID == actorId);

    // The name without the game's color tags.
    internal static string PlainName(this PlayerMovement p) => p.GetPlayerName(false, false);

    internal static bool IsL(this PlayerMovement p) => p != null && p.RoleDetail is EPlayerRoleDetail.Detective or EPlayerRoleDetail.Detective_2; // L or N
    internal static bool IsKira(this PlayerMovement p) => p != null && p.RoleDetail is EPlayerRoleDetail.Killer or EPlayerRoleDetail.Killer_2;
    internal static bool IsKiraTeam(this PlayerMovement p) => p != null && (p.IsKira() || p.RoleDetail is EPlayerRoleDetail.KillerHelp or EPlayerRoleDetail.KillerHelp_2);

    // Dead or a room spectator: they may see everyone's actual role.
    internal static bool Spectating(this PlayerMovement p) => p != null && (p.IsDead || p.RoleDetail == EPlayerRoleDetail.Spectator);

    // This PC looks after them: my own player, and on the host the NPCs and dummies too. Items and notes only exist there.
    internal static bool RunsHere(this PlayerMovement p) => p.IsMyPlayer || (Net.Host && (p.isNPC || p.IsDummy));
}
