using System.Linq;
using Game;
using HarmonyLib;
using Photon.Pun;
using PhotonHashtable = ExitGames.Client.Photon.Hashtable;

namespace ExtraPages;

// Naomi Misora's fake ID. The first ID taken from her is the fake: the first time her name is written in the Death Note
// while her ID is out, the entry is dropped before her death is scheduled (cancelling the final kill instead left her
// stuck in the Death Note's control phase). The game gives her ID back, so her real ID can now be taken and written.
// While the fake is out her ID counts as stolen, so the game itself stops anyone taking it again.
// Every client receives the written name (OnAddWrittenDeath) and runs the same check, so they all drop the same entry.
[HarmonyPatch(typeof(GameStateManager), nameof(GameStateManager.OnAddWrittenDeath))]
static class NaomiFakeIdPatch
{
    const string UsedKey = "mod_naomi_fake_used"; // room property, set by the host once the fake has been written
    static bool usedHere;                         // this client already cancelled the fake kill this match

    static bool Used()
    {
        if (usedHere) return true;
        if (ShinigamiBehaviour.Offline) return false;
        Il2CppSystem.Object key = UsedKey;
        return PhotonNetwork.CurrentRoom.CustomProperties.ContainsKey(key);
    }

    static bool Prefix(GRNetwork.WrittenDeathMsg death)
    {
        if (death == null || !ShinigamiBehaviour.InPrivateRoom || Roles.Naomi.ActorId < 0 || death.ActorID != Roles.Naomi.ActorId || Used()) return true;
        var naomi = UnityEngine.Object.FindObjectsOfType<PlayerMovement>().FirstOrDefault(p => p.ActorID == death.ActorID);
        if (naomi == null) return true;
        // Any first write is the fake, however Kira got the name (ID card or the name-steal gauge).

        usedHere = true;
        if (!ShinigamiBehaviour.Offline && PhotonNetwork.IsMasterClient) SetRoomUsed(true);
        if (naomi.IsIDStolen) naomi.ReturnStolenID();
        TakeIdBackFromHolder(naomi.ActorID);
        ShowFakeDeathToKira(naomi);
        Plugin.Logger.LogInfo($"Naomi: fake ID written for {naomi.CharacterName}; Death Note entry dropped, ID returned");
        return false;
    }

    // The ID card a player holds is an "info item" for that actor. Only the holder's own PC removes it (items belong to
    // their owner), so each PC checks just its own player.
    static void TakeIdBackFromHolder(int naomiActor)
    {
        var me = ShinigamiBehaviour.Me;
        if (me == null || !me.HasInfoItem(naomiActor)) return;
        try
        {
            me.RemoveItem(me.GetInfoItem(naomiActor));
            Plugin.Logger.LogInfo("Naomi: her fake ID was removed from this player's items");
        }
        catch (System.Exception e) { Plugin.Logger.LogError($"Naomi: removing her ID failed: {e.Message}"); }
    }

    // Kira's team still gets the game's "player died" popup, so they believe the kill worked. Everyone else sees nothing.
    static void ShowFakeDeathToKira(PlayerMovement naomi)
    {
        var me = ShinigamiBehaviour.Me;
        if (me == null || me.RoleDetail is not (EPlayerRoleDetail.Killer or EPlayerRoleDetail.Killer_2 or EPlayerRoleDetail.KillerHelp or EPlayerRoleDetail.KillerHelp_2)) return;
        try
        {
            var notice = UnityEngine.Object.FindObjectOfType<NoticeInfo>();
            if (notice != null) notice.ShowDeadPlayer(naomi);
            AudioManager.Instance?.PlaySound(EAudioClips.se_220_DeathAnnounceShow, false, 1f, 1f); // the sound a real kill plays for Kira
            Plugin.Logger.LogInfo($"Naomi: fake death popup shown to Kira's team ({(notice != null ? "ok" : "no NoticeInfo found")})");
        }
        catch (System.Exception e) { Plugin.Logger.LogError($"Naomi: fake death popup failed: {e.Message}"); }
    }

    static void SetRoomUsed(bool used)
    {
        var props = new PhotonHashtable();
        Il2CppSystem.Object key = UsedKey;
        props[key] = used ? (Il2CppSystem.Object)"1" : null; // null removes the property
        PhotonNetwork.CurrentRoom.SetCustomProperties(props, null, null);
    }

    // Between matches. The host clears the room flag for the next match.
    internal static void ResetMatch()
    {
        usedHere = false;
        if (!ShinigamiBehaviour.Offline && PhotonNetwork.IsMasterClient && Used()) SetRoomUsed(false);
    }
}
