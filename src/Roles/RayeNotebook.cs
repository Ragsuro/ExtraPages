using System.Linq;
using Game;
using HarmonyLib;
using Photon.Pun;

namespace ExtraPages;

// Raye Penber: when Naomi really dies (her fake death never sets IsDead), Raye gets a copy of her notebook, whether or not
// anyone picks hers up. Kira's team is told her notes were passed on, not to whom. Only if Raye is in the match and alive.
// They know each other: each sees the other's role above their head (only on their own PC).
static class RayeNotebook
{
    static bool done; // once per match

    // Once a second, from ShinigamiBehaviour.Refresh.
    internal static void Tick(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppArrayBase<PlayerMovement> players, PlayerMovement me)
    {
        ForgetWhenRayeDies(players);
        KnowEachOther(players, me);
        if (done || Roles.Naomi.ActorId < 0 || Roles.Raye.ActorId < 0) return;
        var naomi = players.FirstOrDefault(p => p.ActorID == Roles.Naomi.ActorId);
        if (naomi == null || !naomi.IsDead) return;
        done = true;
        var raye = players.FirstOrDefault(p => p.ActorID == Roles.Raye.ActorId);
        if (raye == null || raye.IsDead) return;

        if (me != null && Ability.KiraTeam(me)) DocNotice(naomi, "Naomi Misora's notes have been passed on.");

        // Her notes only exist on her own PC (for an NPC or dummy Naomi in Training, the host). That PC sends the copy;
        // AddNoteBookData sends it to every player, and Raye's game shows its own "notebook received" notice.
        var host = ShinigamiBehaviour.Offline || PhotonNetwork.IsMasterClient;
        if (!(naomi.IsMyPlayer || (host && (naomi.isNPC || naomi.IsDummy)))) return;
        try
        {
            var notes = naomi.GetMyNoteBookData();
            raye.AddNoteBookData(notes, GRNetwork.EMsgNoticeType.Notice_Received, naomi); // GetMyNoteBookData already returns a copy
            Plugin.Logger.LogInfo($"Raye: {raye.GetPlayerName(false, false)} received Naomi's notebook ({notes.PlayerDataList?.Length ?? 0} entries)");
        }
        catch (System.Exception e) { Plugin.Logger.LogError($"Raye: notebook copy failed: {e.Message}"); }
    }

    // On Naomi's or Raye's PC: the other one's head label shows their role, like a teammate's (NameLabelPatch.Known).
    static void KnowEachOther(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppArrayBase<PlayerMovement> players, PlayerMovement me)
    {
        int naomiId = Roles.Naomi.ActorId, rayeId = Roles.Raye.ActorId;
        if (me == null || naomiId < 0 || rayeId < 0) return;
        var other = me.ActorID == naomiId ? rayeId : me.ActorID == rayeId ? naomiId : -1;
        if (other < 0 || !NameLabelPatch.Known.Add(other)) return;
        var p = players.FirstOrDefault(x => x.ActorID == other);
        if (p?.nameUI != null) NameLabelPatch.Apply(p.nameUI);
        Plugin.Logger.LogInfo($"Raye: showing {p?.GetPlayerName(false, false)} to {me.GetPlayerName(false, false)}");
    }

    // The game's document popup with Naomi's picture and name, through ShowNotice so it plays (ShowDocNotice only fills
    // it in) and waits its turn behind other popups. Notices have no free-text type: DocNoticeTextPatch puts our line in
    // when it actually shows.
    internal static void DocNotice(PlayerMovement naomi, string text)
    {
        var notice = UnityEngine.Object.FindObjectOfType<NoticeInfo>();
        if (notice == null) return;
        DocNoticeTextPatch.Pending.Enqueue(text);
        notice.ShowNotice(new SNoticeInfo { Type = ENoticeType.Document, DocPlayer = naomi });
    }

    // Naomi's notes die with Raye: every PC removes them from his notebook, so nobody can get them from his body.
    static void ForgetWhenRayeDies(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppArrayBase<PlayerMovement> players)
    {
        var naomiId = Roles.Naomi.ActorId;
        if (naomiId < 0 || Roles.Raye.ActorId < 0) return;
        var raye = players.FirstOrDefault(p => p.ActorID == Roles.Raye.ActorId);
        if (raye == null || !raye.IsDead || !raye.HasOthersNoteBookData(naomiId)) return;
        raye.RemoveNoteBookDataOthers(raye.GetOtherNoteBookData(naomiId));
        Plugin.Logger.LogInfo("Raye: died, Naomi's notes removed from his notebook");
    }

    internal static void ResetMatch() { done = false; DocNoticeTextPatch.ResetMatch(); }
}

// Raye can't pass Naomi's notes on. The game hands a notebook over in three ways (found by decompiling): giving it
// (PlaySceneUI.GiveItemToPlayer, names the giver), arresting someone (their notebooks go to the arrester) and searching
// a body. The last two name no giver, so while either runs with Raye as the source, Naomi's notes are refused.
[HarmonyPatch]
static class RayeNoPassPatch
{
    static bool fromRaye; // a confiscation or body search of Raye is running

    static bool IsRaye(PlayerMovement p) => p != null && Roles.Raye.ActorId >= 0 && p.ActorID == Roles.Raye.ActorId;

    [HarmonyPrefix, HarmonyPatch(typeof(PlayerMovement), nameof(PlayerMovement.AddNoteBookData))]
    static bool BeforeAdd(PlayerMovement __instance, NoteBookData noteBookData, PlayerMovement fromPlayer) =>
        noteBookData == null || Roles.Naomi.ActorId < 0 || noteBookData.ActorID != Roles.Naomi.ActorId || IsRaye(__instance) ||
        !(fromRaye || IsRaye(fromPlayer));

    [HarmonyPrefix, HarmonyPatch(typeof(GameStateManager), nameof(GameStateManager.ConfiscateArrestedPlayerItems))]
    static void BeforeConfiscate(ArrestInfo arrestInfo) => fromRaye = IsRaye(arrestInfo?.ArrestedPlayer);

    [HarmonyPrefix, HarmonyPatch(typeof(PlayerMovement), nameof(PlayerMovement.OnCorpseInvestigatedInternal))]
    static void BeforeBodySearch(byte actorID) => fromRaye = Roles.Raye.ActorId >= 0 && actorID == Roles.Raye.ActorId;

    [HarmonyFinalizer, HarmonyPatch(typeof(GameStateManager), nameof(GameStateManager.ConfiscateArrestedPlayerItems))]
    static void AfterConfiscate() => fromRaye = false;

    [HarmonyFinalizer, HarmonyPatch(typeof(PlayerMovement), nameof(PlayerMovement.OnCorpseInvestigatedInternal))]
    static void AfterBodySearch() => fromRaye = false;
}
// Puts our line into the next document popups the game shows (see RayeNotebook.DocNotice).
// shortcut: assumes the game shows no document popup of its own while ours waits in the queue; fine for one-offs.
[HarmonyPatch(typeof(NoticeInfo), nameof(NoticeInfo.ShowNotice))]
static class DocNoticeTextPatch
{
    internal static readonly System.Collections.Generic.Queue<string> Pending = new();

    static void Prefix(NoticeInfo __instance, out int __state) => __state = __instance.noticeStack?.Count ?? 0;

    // ShowNotice either plays the popup (hiding the other kinds and showing its own) or adds it to noticeStack for later.
    // The struct parameter arrives garbled in patches, so tell what happened from the UI instead.
    static void Postfix(NoticeInfo __instance, int __state)
    {
        if (Pending.Count == 0 || (__instance.noticeStack?.Count ?? 0) > __state) return; // queued, not shown yet
        if (__instance.DocNoticeRoot == null || !__instance.DocNoticeRoot.activeSelf) return;
        var text = Pending.Dequeue();
        if (__instance.DocNoticeText != null) __instance.DocNoticeText.text = text;
        Plugin.Logger.LogInfo($"Notice shown: {text}");
    }

    internal static void ResetMatch() => Pending.Clear();
}
