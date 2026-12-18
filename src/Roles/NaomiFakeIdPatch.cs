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
    static PlayerMovement tellNaomi;              // on Naomi's PC: her fake is gone, tell her at the next meeting (not that it was written)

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
        if (naomi.IsMyPlayer) tellNaomi = naomi; // not at once: she'd know exactly when Kira wrote it
        Plugin.Logger.LogInfo($"Naomi: fake ID written for {naomi.GetPlayerName(false, false)}; Death Note entry dropped, ID taken back");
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
            catch (System.Exception e) { Plugin.Logger.LogError($"Naomi: taking back her ID from {p.GetPlayerName(false, false)} failed: {e.Message}"); }
        }
    }

    // Kira's team still gets the game's "player died" popup and sound, so they believe the kill worked. Everyone else sees nothing.
    static void ShowFakeDeathToKira(PlayerMovement naomi)
    {
        var me = ShinigamiBehaviour.Me;
        if (me == null || !Ability.KiraTeam(me)) return;
        try
        {
            // The game's own DeadPlayer notice (ParamA = actor): same popup, queueing and sound as a real kill.
            UnityEngine.Object.FindObjectOfType<NoticeInfo>()?.ShowNotice(new SNoticeInfo { Type = ENoticeType.DeadPlayer, ParamA = naomi.ActorID });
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

    // Once a second: when a meeting opens, Naomi learns her fake ID is gone. Only that: not that Kira wrote it.
    internal static void Tick()
    {
        if (tellNaomi == null || ShinigamiBehaviour.Hud?.IsMeetingOpen != true) return;
        // The game's own "your ID was stolen" window (what a real theft shows), so it reads like a theft, not a write.
        try { ShinigamiBehaviour.Hud.ShowIDStolen(tellNaomi); FakeIdWindowText.Apply(); }
        catch (System.Exception e) { Plugin.Logger.LogError($"Naomi: ID stolen window failed: {e.Message}"); }
        Plugin.Logger.LogInfo("Naomi: showed her the ID stolen window at the meeting");
        tellNaomi = null;
    }

    // Between matches. The host clears the room flag for the next match.
    internal static void ResetMatch()
    {
        usedHere = false;
        tellNaomi = null;
        if (!ShinigamiBehaviour.Offline && PhotonNetwork.IsMasterClient && Used()) SetRoomUsed(false);
    }
}

// The stolen-ID window's message is fixed text in the game's UI. For Naomi's fake we swap "ID" for "fake ID" while it's
// open, and put the game's text back when it closes so a later real theft reads normally.
[HarmonyPatch(typeof(IDCardStolenWindow), nameof(IDCardStolenWindow.Hide))]
static class FakeIdWindowText
{
    const string Text = "Hmm, appears your fake ID has been stolen.\nWhoever you came in contact with must've taken it.";
    static TMPro.TextMeshProUGUI label;
    static string original;

    internal static void Apply()
    {
        var window = UnityEngine.Object.FindObjectOfType<IDCardStolenWindow>();
        if (window == null) return;
        // The message is the window's longest text outside the ID card itself.
        label = window.GetComponentsInChildren<TMPro.TextMeshProUGUI>(true)
            .Where(t => window.IDCard == null || !t.transform.IsChildOf(window.IDCard.transform))
            .OrderByDescending(t => t.text?.Length ?? 0).FirstOrDefault();
        if (label == null) return;
        original = label.text;
        label.text = Text;
    }

    static void Postfix()
    {
        if (label != null && original != null) label.text = original;
        label = null; original = null;
    }
}
