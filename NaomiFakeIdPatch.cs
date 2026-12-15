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

    internal static bool FakeUsed => Used();

    // Test: give Naomi the game's own fake ID (HasFakeID) instead of our fake-write patches. Set false to go back to ours.
    internal const bool NativeTest = false; // tested: the game blocks the retake with its own fake ID too
    static bool nativeGiven;

    // Called every frame: once per match, as soon as Naomi is known, hand her the game's fake ID.
    internal static void TickNativeTest()
    {
        if (!NativeTest || nativeGiven || !ShinigamiBehaviour.InPrivateRoom || Roles.Naomi.ActorId < 0) return;
        var naomi = UnityEngine.Object.FindObjectsOfType<PlayerMovement>().FirstOrDefault(p => p.ActorID == Roles.Naomi.ActorId);
        if (naomi == null) return;
        nativeGiven = true;
        // HasFakeID is read from her items: hand her a copy of the game's fake ID item (the one Investigators can be given).
        var template = UnityEngine.Resources.FindObjectsOfTypeAll<SOItemData>().Select(so => so.GetItemDataByType(EItemType.FakePlayerID)).FirstOrDefault(i => i != null);
        if (template == null) { Plugin.Logger.LogWarning("Naomi (native test): no fake ID item found"); return; }
        // shortcut: local AddItem only; fine for Training, a real match will likely need the game's networked handover.
        naomi.AddItem(ItemData.CreateFromMsg(template.GetNetworkMsg()), null, GRNetwork.EMsgNoticeType.None);
        Plugin.Logger.LogInfo($"Naomi (native test): gave {naomi.CharacterName} the game's fake ID, HasFakeID now {naomi.HasFakeID}");
    }

    static bool Used()
    {
        if (usedHere) return true;
        if (ShinigamiBehaviour.Offline) return false;
        Il2CppSystem.Object key = UsedKey;
        return PhotonNetwork.CurrentRoom.CustomProperties.ContainsKey(key);
    }

    static bool Prefix(GRNetwork.WrittenDeathMsg death)
    {
        if (NativeTest || death == null || !ShinigamiBehaviour.InPrivateRoom || Roles.Naomi.ActorId < 0 || death.ActorID != Roles.Naomi.ActorId || Used()) return true;
        var naomi = UnityEngine.Object.FindObjectsOfType<PlayerMovement>().FirstOrDefault(p => p.ActorID == death.ActorID);
        if (naomi == null) return true;
        // Any first write is the fake, however Kira got the name (ID card or the name-steal gauge).

        usedHere = true;
        if (!ShinigamiBehaviour.Offline && PhotonNetwork.IsMasterClient) SetRoomUsed(true);
        // Always: Kira can hold her ID while her own IsIDStolen already reads false, and skipping this left her card "gone".
        naomi.ReturnStolenID();
        naomi.SetShowStolenID(false);
        naomi.SetInfoProgressRate(0f, false); // the take-ID bar stayed full from the fake theft, so the game never offered it again: found by the ID probe diff
        naomi.ShowedReturnIDNotice(); // clears ShowReturnedID, which (while on) stops anyone taking her ID: found by the ID probe diff
        naomi.ResetDayStartStolenIDToday(); // the game allows one ID theft per player per day; the fake one shouldn't count
        Plugin.Logger.LogInfo($"Naomi: her ID flags now: stolen {naomi.IsIDStolen}, shown stolen {naomi.ShowStolenID}, shown returned {naomi.ShowReturnedID}, take progress {naomi.InfoProgressRate}, stolen today {naomi.IsIDStolenToday}, knows it was stolen {naomi.IsKnownStolenID}");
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
        // shortcut: diagnostic while the removal is unproven; drop once Kira loses the ID in a real match.
        foreach (var p in UnityEngine.Object.FindObjectsOfType<PlayerMovement>())
            if (p.HasInfoItem(naomiActor) || p.IsMyPlayer)
                Plugin.Logger.LogInfo($"Naomi: {p.CharacterName} ({p.RoleDetail}{(p.IsMyPlayer ? ", this PC" : "")}) holds her ID: {p.HasInfoItem(naomiActor)}, items {p.GetItemList()?.Count}");
        // A human holder's own PC removes it; NPCs and dummies (like Training's Kira) run on the host, so the host does theirs.
        var host = ShinigamiBehaviour.Offline || PhotonNetwork.IsMasterClient;
        // Two things to take back: the ID item, and her name in the holder's notebook (which feeds the Death Note's target list).
        foreach (var p in UnityEngine.Object.FindObjectsOfType<PlayerMovement>())
        {
            if (!(p.IsMyPlayer || (host && (p.isNPC || p.IsDummy)))) continue;
            try
            {
                if (p.HasInfoItem(naomiActor)) p.RemoveItem(p.GetInfoItem(naomiActor));
                if (p.HasOthersNoteBookData(naomiActor)) p.RemoveNoteBookDataOthers(p.GetOtherNoteBookData(naomiActor));
                p.GainInfoByContactTodayList?.Remove(naomiActor); // "already took her info today" would block taking the real ID
                // The take bar skips anyone already in the holder's info list (PlayerMovement.HasInfo, found by decompiling).
                var known = p.GetPlayerInfoList();
                for (int i = known.Count - 1; i >= 0; i--)
                    if (known[i] != null && known[i].ActorID == naomiActor) p.RemoveAtPlayerInfoList(i);
                Plugin.Logger.LogInfo($"Naomi: after taking back her fake ID, {p.CharacterName} holds it: {p.HasInfoItem(naomiActor)}, knows her name: {p.HasOthersNoteBookData(naomiActor)}, took her info today: {p.GainInfoByContactTodayList?.Contains(naomiActor)}, has her info: {p.HasInfo(naomiActor)}");
            }
            catch (System.Exception e) { Plugin.Logger.LogError($"Naomi: taking back her ID from {p.CharacterName} failed: {e.Message}"); }
        }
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
        nativeGiven = false;
        if (!ShinigamiBehaviour.Offline && PhotonNetwork.IsMasterClient && Used()) SetRoomUsed(false);
    }
}

// After the fake, Kira's Death Note still listed Naomi even with her ID item and notebook entry removed: the target page
// decides what to show from state we can't read. So after each refresh we hide her entry ourselves, until her real ID
// is stolen; from then on the game's own rule shows her again.
[HarmonyPatch(typeof(DeathNoteWhoPageUI), nameof(DeathNoteWhoPageUI.UpdateWhoContents))]
static class NaomiDeathNoteListPatch
{
    static void Postfix(DeathNoteWhoPageUI __instance)
    {
        var me = ShinigamiBehaviour.Me;
        if (!NaomiFakeIdPatch.FakeUsed || __instance.whoList == null || me == null) return;
        foreach (var entry in __instance.whoList)
        {
            var p = entry?.AssignedPlayer;
            if (p != null && Roles.Naomi.Has(p) && !me.HasInfo(p.ActorID) && !me.HasInfoItem(p.ActorID) && entry.IsVisible) entry.SetVisible(false); // not IsIDStolen: it stays false even when held
        }
    }
}


