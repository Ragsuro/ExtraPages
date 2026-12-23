global using PlayerArray = Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppArrayBase<Game.PlayerMovement>;
using System.Collections.Generic;
using System.Linq;
using Game;
using GRNetwork;

namespace ExtraPages;

// Questions the mod keeps asking about players.
static class Players
{
    internal static PlayerMovement ById(this IEnumerable<PlayerMovement> players, int actorId) => players.FirstOrDefault(p => p.ActorID == actorId);

    // In a room, the Photon player with this ActorID, or null. ActorID is the game's own number: the host hands out the lowest
    // free one. It is not Photon's ActorNumber, which only ever goes up: they stop matching once someone leaves and comes back.
    internal static Photon.Realtime.Player Photon(int actorId) =>
        actorId < 0 ? null : NetworkManager.GetPlayerFromGameID(actorId)?.TryCast<PhotonPlayer>()?.Player; // -1: not handed out yet
    internal static int MyRoomId => NetworkManager.GetLocalPlayer()?.GameID ?? -1;

    // The name without the game's color tags.
    internal static string PlainName(this PlayerMovement p) => p.GetPlayerName(false, false);

    internal static bool IsL(this PlayerMovement p) => p != null && p.RoleDetail is EPlayerRoleDetail.Detective or EPlayerRoleDetail.Detective_2; // L or N
    internal static bool IsKira(this PlayerMovement p) => p != null && p.RoleDetail is EPlayerRoleDetail.Killer or EPlayerRoleDetail.Killer_2;
    internal static bool IsKiraTeam(this PlayerMovement p) => p != null && (p.IsKira() || p.RoleDetail is EPlayerRoleDetail.KillerHelp or EPlayerRoleDetail.KillerHelp_2);

    // This PC's player is dead or a room spectator, so they may see everyone's actual role. The same check, on the same player,
    // as the notebook's "Show Roles" button: ShinigamiBehaviour.Me is only found while its object is active.
    internal static bool ISpectate => GameContext.IsInstanced && GameContext.Instance.MyPlayer is { } me && me != null
                                      && (me.IsDead || me.Role == EPlayerRoles.Spectator);

    // This PC looks after them: my own player, and on the host the NPCs and dummies too. Items and notes only exist there.
    internal static bool RunsHere(this PlayerMovement p) => p.IsMyPlayer || (Net.Host && (p.isNPC || p.IsDummy));
}
