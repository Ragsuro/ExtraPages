using System.Linq;
using Game;
using HarmonyLib;
using Photon.Pun;
using PhotonHashtable = ExitGames.Client.Photon.Hashtable;

namespace ExtraPages;

// Naomi Misora's fake ID. The first time her name is written in the Death Note, the entry is dropped before her death is
// scheduled (cancelling the final kill instead left her stuck in the Death Note's control phase). Kira's team still sees
// the death popup, and whoever held her ID loses it, so her real ID can be taken and written. Once per match.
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
        naomi.ReturnStolenID();             // her ID card back (otherwise it stays shown as taken)
        naomi.ShowedReturnIDNotice();       // ReturnStolenID sets ShowReturnedID, which blocks taking her ID until cleared
        naomi.SetInfoProgressRate(0f, false); // the take bar's progress is stored on the target: empty it, or it stays full over her
        naomi.ResetDayStartStolenIDToday(); // the game allows one ID theft per player per day; the fake one shouldn't count
        TakeIdBackFromHolder(naomi.ActorID);
        ShowFakeDeathToKira(naomi);
        Plugin.Logger.LogInfo($"Naomi: fake ID written for {naomi.CharacterName}; Death Note entry dropped, ID taken back");
        return false;
    }

    // Whoever took her fake loses everything it gave them, so they have to take her real ID. Each PC does its own player
    // (items belong to their owner); NPCs and dummies (like Training's Kira) run on the host, so the host does theirs.
    static void TakeIdBackFromHolder(int naomiActor)
    {
        var host = ShinigamiBehaviour.Offline || PhotonNetwork.IsMasterClient;
        foreach (var p in UnityEngine.Object.FindObjectsOfType<PlayerMovement>())
        {
            if (!(p.IsMyPlayer || (host && (p.isNPC || p.IsDummy)))) continue;
            try
            {
                if (p.HasInfoItem(naomiActor)) p.RemoveItem(p.GetInfoItem(naomiActor));                                     // the ID card
                if (p.HasOthersNoteBookData(naomiActor)) p.RemoveNoteBookDataOthers(p.GetOtherNoteBookData(naomiActor)); // her name in their notebook
                p.GainInfoByContactTodayList?.Remove(naomiActor); // "already took her info today"
                // The info list: the take bar skips anyone on it (PlayerMovement.HasInfo), and the Death Note lists them.
                var known = p.GetPlayerInfoList();
                for (int i = known.Count - 1; i >= 0; i--)
                    if (known[i] != null && known[i].ActorID == naomiActor) p.RemoveAtPlayerInfoList(i);
            }
            catch (System.Exception e) { Plugin.Logger.LogError($"Naomi: taking back her ID from {p.CharacterName} failed: {e.Message}"); }
        }
    }

    // Kira's team still gets the game's "player died" popup and sound, so they believe the kill worked. Everyone else sees nothing.
    static void ShowFakeDeathToKira(PlayerMovement naomi)
    {
        var me = ShinigamiBehaviour.Me;
        if (me == null || me.RoleDetail is not (EPlayerRoleDetail.Killer or EPlayerRoleDetail.Killer_2 or EPlayerRoleDetail.KillerHelp or EPlayerRoleDetail.KillerHelp_2)) return;
        try
        {
            UnityEngine.Object.FindObjectOfType<NoticeInfo>()?.ShowDeadPlayer(naomi);
            AudioManager.Instance?.PlaySound(EAudioClips.se_220_DeathAnnounceShow, false, 1f, 1f); // the sound a real kill plays for Kira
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
