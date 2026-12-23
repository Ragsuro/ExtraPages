using System.Linq;
using Game;
using HarmonyLib;
using UI;
using UnityEngine;
using UnityEngine.UI;

namespace ExtraPages;

// Kiyomi Takada's Death Note scrap. The game still has most of an abandoned scrap feature: a NoteScrap item, a HUD
// button that opens the Death Note for whoever holds one, and a Death Note screen that removes the scrap after a
// player's name is written. The mod hands her the item and fills the gaps: the button's label and icon, the command
// buttons, Kira's names, and a random death. Per match she can write up to MaxPlayers players and MaxCriminals criminals
// (room settings), in any order; the scrap goes once both are used. An ID she took only becomes writable the next day.
static class TakadaScrap
{
    static bool given, seenShowing, loggedImages;
    internal static bool Open;     // the Death Note is open on the scrap
    internal static bool Reported; // this opening's write has been reported to the NPC witnesses
    static float nextButtonFix, openedAt;
    static ButtonBase hiddenButton;
    internal static BepInEx.Configuration.ConfigEntry<int> MaxCriminals, MaxPlayers; // bound in Plugin.Load, synced by RoomRoleSettings
    internal static int PlayersWritten, CriminalsWritten;
    static int lastCriminalFrame = -1; // the game may report one write twice in a frame
    static readonly System.Collections.Generic.Dictionary<int, int> idSince = new(); // actor → day she first held their ID
    internal static int CriminalsLeft => MaxCriminals.Value - CriminalsWritten;
    internal static int PlayersLeft => MaxPlayers.Value - PlayersWritten;
    internal static void CriminalWritten()
    {
        if (Time.frameCount == lastCriminalFrame) return;
        lastCriminalFrame = Time.frameCount;
        CriminalsWritten++;
        Plugin.Logger.LogInfo($"Takada: criminal written, {CriminalsLeft} left");
    }
    internal static bool IdTakenToday(int actorId) => idSince.TryGetValue(actorId, out var day) && day >= GameStateManager.Instance.CurrentDay;

    // Every frame, from ShinigamiBehaviour.Update.
    internal static void Tick(PlayerMovement me)
    {
        if (me == null) return;
        if (!given && Roles.Takada.Has(me)) GiveScrap(me);
        if (given && Time.time >= nextButtonFix) { nextButtonFix = Time.time + 1f; TrackIds(me); UseUp(me); FixButton(me); }
        if (!Open) return;
        var showing = ShinigamiBehaviour.Hud?.IsDeathNoteShowing == true;
        if (showing) seenShowing = true;
        // Give the screen a moment to report itself open before treating "not showing" as closed.
        if (!me.IsDead && (showing || (!seenShowing && Time.time < openedAt + 2f))) return;
        Open = false;
    }

    // Called when the Death Note opens with the scrap. No pose: like Kira's Death Note, nobody sees it open (the
    // notebook's reading pose showed a magnifying glass and froze her walk cycle, so she glided).
    internal static void Opened()
    {
        TrackIds(ShinigamiBehaviour.Me); // an ID taken in the last second still counts as today's
        Open = true; Reported = seenShowing = false; openedAt = Time.time;
    }

    // Holding a real Death Note too (Kira can hand his over), the button opens that one, so nothing is scrap-only then.
    internal static bool HasScrap(PlayerMovement me) => me != null && !me.IsDead && me.GetItemByType(EItemType.NoteScrap) != null && !HasRealNote(me);
    static bool HasRealNote(PlayerMovement me) => me.GetItemByType(EItemType.DeathNote) != null;

    // The game's Death Note button (KillerBtn) shows the Death Note's art; give it the scrap's, and hide it once used.
    static void FixButton(PlayerMovement me)
    {
        var btn = ShinigamiBehaviour.Hud?.KillerBtn;
        if (btn == null) return;
        // shortcut: the button keeps the scrap's icon if she had it swapped before getting the real note.
        if (HasRealNote(me)) { if (!btn.gameObject.activeSelf && btn.Pointer == hiddenButton?.Pointer) btn.gameObject.SetActive(true); return; }
        var scrap = me.GetItemByType(EItemType.NoteScrap);
        if (scrap == null)
        {
            if (btn.gameObject.activeSelf) { btn.gameObject.SetActive(false); hiddenButton = btn; }
            return;
        }
        PutBeforeStash(ShinigamiBehaviour.Hud);
        if (scrap.Icon == null) return;
        // The whole button group, not just the button: the Death Note art can sit outside it and show under ours.
        var root = ShinigamiBehaviour.Hud?.KillerBtnRoot ?? btn.gameObject;
        var images = root.GetComponentsInChildren<Image>(true).Where(i => i.sprite != null).ToList();
        if (!loggedImages) Plugin.Logger.LogInfo("Takada: Death Note button images: " + string.Join(", ", images.Select(i => $"{i.name}={i.sprite.name}{(i.gameObject.activeInHierarchy ? "" : " (hidden)")}")));
        var icons = images.Where(i => !i.name.Contains("Frame") && (i.sprite.name.Contains("btnicon") || i.sprite.name.ToLower().Contains("note"))).ToList();
        if (icons.Count == 0)
        {
            if (!loggedImages) Plugin.Logger.LogWarning("Takada: no icon found on the Death Note button; its images: " + string.Join(", ", images.Select(i => $"{i.name}={i.sprite.name}")));
            loggedImages = true;
            return;
        }
        if (!loggedImages) Plugin.Logger.LogInfo("Takada: scrap icon on " + string.Join(", ", icons.Select(i => $"{i.name}={i.sprite.name}")));
        loggedImages = true;
        foreach (var i in icons) { i.sprite = scrap.Icon; i.preserveAspect = true; }
        // Icon_Frame is the Death Note's outline drawn over the icon; it would show around our art, so hide it (as Ability does).
        foreach (var i in images.Where(i => i.name.Contains("Frame") && i.sprite.name.Contains("btnicon"))) i.enabled = false;
    }

    // Takada's row reads Command Card, Stash, Scrap, Action; she wants the scrap next to the Command Card, so it goes before
    // the Stash button (spawned into the same row at runtime). Checked every second; it only acts while the order is wrong.
    static void PutBeforeStash(PlaySceneUI hud)
    {
        var killer = hud?.KillerBtnRoot?.transform;
        var stash = hud?.StashFakeIDButton?.transform;
        if (killer == null || stash == null || killer.parent == null) return;
        var row = killer.parent;
        while (stash != null && stash.parent != row) stash = stash.parent; // the Stash button's slot in the row
        if (stash == null) return;
        if (row.GetComponent<UnityEngine.UI.LayoutGroup>() != null)
        {
            if (killer.GetSiblingIndex() < stash.GetSiblingIndex()) return;
            killer.SetSiblingIndex(stash.GetSiblingIndex());
        }
        else
        {
            if (killer.position.x < stash.position.x) return;
            (killer.position, stash.position) = (stash.position, killer.position);
        }
        Plugin.Logger.LogInfo("Takada: scrap button moved before the Stash button");
    }

    // Remembers the day each ID she holds first showed up; one she loses and takes again starts over.
    static void TrackIds(PlayerMovement me)
    {
        var gsm = GameStateManager.Instance;
        if (me == null || gsm?.PlayerList == null) return;
        foreach (var p in gsm.PlayerList)
        {
            if (p == null) continue;
            if (me.HasInfoItem(p.ActorID)) idSince.TryAdd(p.ActorID, gsm.CurrentDay);
            else idSince.Remove(p.ActorID);
        }
    }

    // The scrap stays after her player write (ScrapKeepPatch) while criminals are left, and goes once both are used.
    static void UseUp(PlayerMovement me)
    {
        if (PlayersLeft > 0 || CriminalsLeft > 0 || Open) return;
        var scrap = me.GetItemByType(EItemType.NoteScrap);
        if (scrap == null) return;
        me.RemoveItem(scrap);
        Plugin.Logger.LogInfo("Takada: scrap used up (all players and criminals written)");
    }

    static void GiveScrap(PlayerMovement me)
    {
        given = true;
        var so = Resources.FindObjectsOfTypeAll<SOItemData>();
        var template = so.Select(s => s.GetItemDataByType(EItemType.NoteScrap)).FirstOrDefault(i => i != null);
        var fromScrap = template != null;
        // shortcut: if the abandoned scrap item has no data, a Death Note copy retyped as a scrap stands in (its name and icon).
        template ??= so.Select(s => s.GetItemDataByType(EItemType.DeathNote)).FirstOrDefault(i => i != null);
        if (template == null) { Plugin.Logger.LogWarning("Takada: no scrap or Death Note item data found"); return; }
        var scrap = new ItemData(template) { Type = EItemType.NoteScrap, CanGive = false };
        me.AddItem(scrap, null, GRNetwork.EMsgNoticeType.None);
        Plugin.Logger.LogInfo($"Takada: gave {me.PlainName()} a scrap (from {(fromScrap ? "the scrap item" : "a Death Note copy")})");
    }

    internal static void ResetMatch()
    {
        given = Open = false;
        PlayersWritten = CriminalsWritten = 0; lastCriminalFrame = -1; idSince.Clear();
        if (hiddenButton != null) hiddenButton.gameObject.SetActive(true); // in case the HUD outlives the match
        hiddenButton = null;
    }
}

// The scrap button's label key has no translation in the game ("No translation found for 'NoteScrap_Btn'").
[HarmonyPatch(typeof(ResourceManager), nameof(ResourceManager.GetText), typeof(GRLocalization.ELocalizeTable), typeof(string), typeof(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Il2CppSystem.Object>))]
static class ScrapButtonLabelPatch
{
    static void Postfix(string keyName, ref string __result)
    {
        if (keyName == "NoteScrap_Btn") __result = Lang.T("takada.scrap");
    }
}

// The abandoned scrap mode asks for hasScrapNoteCommandCount command buttons on the last page; left at 0, none appear.
[HarmonyPatch(typeof(DeathNoteUI), nameof(DeathNoteUI.Show))]
static class ScrapOpenPatch
{
    const int Count = 5; // shortcut: a guess at Kira's normal count; read the real one from the game's settings if it feels off

    static void Prefix(DeathNoteUI __instance)
    {
        var me = __instance.MyPlayer;
        if (!TakadaScrap.HasScrap(me)) return;
        if (__instance.hasScrapNoteCommandCount <= 0) __instance.hasScrapNoteCommandCount = Count;
        TakadaScrap.Opened();
        ScrapKnowsKiraNamesPatch.LogKnown();
    }
}

// The Death Note only lists players whose info the writer has (DeathNoteWhoPageUI.UpdateWhoContents → HasInfo).
// While Takada has her scrap open, she also "has" anyone Kira has: Kira feeds her the names. Kira himself stays off.
[HarmonyPatch(typeof(PlayerMovement), nameof(PlayerMovement.HasInfo))]
static class ScrapKnowsKiraNamesPatch
{
    static PlayerMovement[] kiras = System.Array.Empty<PlayerMovement>();
    static float nextFind;

    static void Postfix(PlayerMovement __instance, int actorID, ref bool __result)
    {
        // The list is built as the screen opens, before IsDeathNoteShowing turns on, so go by the scrap's own flag.
        if (__result || !__instance.IsMyPlayer || !TakadaScrap.Open || !TakadaScrap.HasScrap(__instance)) return;
        FindKiras();
        if (kiras.Any(k => k != null && k.ActorID == actorID)) return;
        __result = KiraKnows(actorID);
    }

    static void FindKiras()
    {
        if (Time.time < nextFind) return; // the list is asked once per player per frame, so look Kira up once a second
        nextFind = Time.time + 1f;
        kiras = Object.FindObjectsOfType<PlayerMovement>().Where(p => p.IsKira()).ToArray();
    }

    // shortcut: on another PC Kira's info list may be empty (it looks local to its owner); his ID items are shared,
    // so those always count. If Takada misses names Kira has in multiplayer, this is why.
    static bool KiraKnows(int actorID) => kiras.Any(k => k != null && (k.HasInfoItem(actorID) || k.HasInfo(actorID)));

    internal static void LogKnown()
    {
        nextFind = 0; FindKiras();
        var known = Object.FindObjectsOfType<PlayerMovement>().Where(p => !kiras.Any(k => k.ActorID == p.ActorID) && KiraKnows(p.ActorID)).Select(p => p.PlainName());
        Plugin.Logger.LogInfo($"Takada: scrap opened; Kira ({kiras.Length} found) knows: {string.Join(", ", known)}");
    }
}

// A name written on the scrap dies at a random active death location (truck, chandelier, fire...) instead of the one
// picked on the "where" page. With no active location it stays as written (a heart attack).
[HarmonyPatch(typeof(GameStateManager), nameof(GameStateManager.SendAddWrittenDeath))]
static class RandomDeathPatch
{
    static void Prefix(GRNetwork.WrittenDeathMsg death)
    {
        var me = ShinigamiBehaviour.Me;
        // Sent before the game removes the scrap, so holding one means this write is on the scrap.
        if (death == null || me == null || death.WriterId != me.ActorID || !TakadaScrap.HasScrap(me)) return;
        var locs = Object.FindObjectOfType<GameMap>()?.DeathLocations?.Where(l => l != null && l.IsActive).ToList();
        if (locs == null || locs.Count == 0) return;
        var loc = locs[Random.Range(0, locs.Count)];
        death.DeathID = (byte)loc.LocationID;
        Plugin.Logger.LogInfo($"Takada: scrap death for actor {death.ActorID} at location {loc.LocationID} ({loc.DeathType})");
    }
}

// The Death Note's player buttons check the writer's notebook charge (DeathNotePlayerSelectUI.UpdateKillButton →
// GetMurderWeapon). The game only knows Kira's Death Note and Mello's gun, so for Takada it found nothing and every
// player read "Cannot judge until the next day", every day; criminals (NPCs) skip that check. While her scrap is open,
// the scrap is her weapon with one charge (the write takes it, and the game removes the scrap after).
// Only while it's open and on her PC: the auto-kill and arrest checks also ask for the weapon.
[HarmonyPatch(typeof(PlayerMovement), nameof(PlayerMovement.GetMurderWeapon))]
static class ScrapWeaponPatch
{
    static void Postfix(PlayerMovement __instance, ref ItemData __result)
    {
        if (__result != null || !TakadaScrap.Open || !__instance.IsMyPlayer || !TakadaScrap.HasScrap(__instance)) return;
        __result = __instance.GetItemByType(EItemType.NoteScrap);
        if (__result != null && __result.SyncParamA <= 0) __result.SyncParamA = 1;
    }
}

// The game removes a held scrap after a player write (DeathNoteUI.KillPlayer). While criminals are left it stays, and
// only her player write is used up.
[HarmonyPatch(typeof(DeathNoteUI), nameof(DeathNoteUI.KillPlayer))]
static class ScrapKeepPatch
{
    internal static bool Writing;
    static void Prefix(DeathNoteUI __instance)
    {
        Writing = TakadaScrap.HasScrap(__instance.MyPlayer);
        if (Writing) TakadaScrap.PlayersWritten++;
    }
    static void Finalizer() => Writing = false;

    [HarmonyPrefix, HarmonyPatch(typeof(PlayerStatus), nameof(PlayerStatus.RemoveItem))]
    static bool KeepScrap(ItemData item) => !(Writing && item?.Type == EItemType.NoteScrap && (TakadaScrap.CriminalsLeft > 0 || TakadaScrap.PlayersLeft > 0));
}

// Counts her criminal writes. Criminals are "extra" targets with no NPC object, so count where the Death Note writes them.
[HarmonyPatch(typeof(DeathNoteUI), nameof(DeathNoteUI.KillNPC))]
static class ScrapCriminalCountPatch
{
    static void Prefix(DeathNoteUI __instance)
    {
        if (TakadaScrap.Open && TakadaScrap.HasScrap(__instance.MyPlayer)) TakadaScrap.CriminalWritten();
    }
}

// Locks the Death Note's buttons the game knows nothing about: players once her player write is used or when she took
// their ID today, criminals once all are written. The game sets the lock first; ours replaces it, with its own text.
[HarmonyPatch(typeof(DeathNotePlayerSelectUI), nameof(DeathNotePlayerSelectUI.UpdateKillButton))]
static class ScrapLimitsPatch
{
    static void Postfix(DeathNotePlayerSelectUI __instance)
    {
        var me = ShinigamiBehaviour.Me;
        if (!TakadaScrap.Open || !TakadaScrap.HasScrap(me) || __instance.cantKillType != DeathNotePlayerSelectUI.CantKillType.Can) return;
        var target = __instance.AssignedPlayer;
        string why = null;
        if (__instance.IsPlayer && target != null)
        {
            if (TakadaScrap.PlayersLeft <= 0) why = Lang.T("takada.no_players");
            else if (TakadaScrap.IdTakenToday(target.ActorID)) why = __instance.cantKillNextDay; // the game's "Cannot judge until the next day."
        }
        else if (!__instance.IsFakeDetective && !__instance.IsRevealIdentity && TakadaScrap.CriminalsLeft <= 0) why = Lang.T("takada.no_criminals"); // task targets aren't criminals
        if (why == null) return;
        __instance.cantKillType = DeathNotePlayerSelectUI.CantKillType.KillChargeMax;
        if (__instance.CantKillRoot != null) __instance.CantKillRoot.SetActive(true);
        if (__instance.CantKillText != null) __instance.CantKillText.text = why;
    }
}

// When Takada writes on her scrap, NPCs who see it can later testify "I saw someone writing on a piece of paper"
// (NpcTestimony). Only her PC knows the scrap was used, so it posts the room in a room property and every PC (hers
// included) gives its NPCs the memory when it changes. No NPC there, no witness.
static class TakadaWitness
{
    const string Key = "mod_takada_seen"; // room property: "<token>:<actorId>:<areaId>:<testimonyRegionId>", a new token per write
    static string lastSeen;

    // On Takada's PC, as she writes with the scrap.
    internal static void Report(PlayerMovement takada)
    {
        if (ShinigamiBehaviour.Offline) { Add(takada.ActorID, takada.AreaId, takada.TestimonyId); return; }
        Net.Set(Key, $"{Random.Range(0, int.MaxValue)}:{takada.ActorID}:{takada.AreaId}:{takada.TestimonyId}");
    }

    // Once a second during a match: add the testimony when the room property changes.
    internal static void Tick()
    {
        if (ShinigamiBehaviour.Offline) return;
        var value = Net.Get(Key);
        if (value == null || value == lastSeen) return;
        lastSeen = value;
        var parts = value.Split(':');
        if (parts.Length == 4 && int.TryParse(parts[1], out var actor) && int.TryParse(parts[2], out var area) && int.TryParse(parts[3], out var region)) Add(actor, area, region);
    }

    static void Add(int actorId, int areaId, int regionId)
    {
        var takada = GameStateManager.Instance?.GetPlayerFromID(actorId);
        // The game's own test when Kira writes: NPCs in the same spot saw it, and a few special ones elsewhere heard of it.
        var npcs = Object.FindObjectsOfType<NPCController>().Where(n => NpcTestimony.CanTell(n) && n.IsMatchingArea(areaId, regionId)).ToList();
        foreach (var npc in npcs) NpcTestimony.Remember(npc, NpcTestimony.Paper, takada, takada, areaId, regionId);
        Plugin.Logger.LogInfo($"Takada: {npcs.Count} NPC(s) around area {areaId} know of the scrap being written: {string.Join(", ", npcs.Select(n => NpcTestimony.RoomName(n) + (n.AreaID == areaId && n.TestimonyID == regionId ? " (saw it)" : " (heard of it)")))}");
    }

    // Between matches. The host clears the property so the next match starts clean.
    internal static void ResetMatch()
    {
        lastSeen = null;
        Net.Clear(Key);
        ScrapNotKiraPatch.ResetMatch();
    }
}

// Any write on the scrap (player or NPC) is reported. ProcessCurrentDeath runs once per write, before the game removes it.
[HarmonyPatch(typeof(DeathNoteUI), nameof(DeathNoteUI.ProcessCurrentDeath))]
static class ScrapWitnessPatch
{
    static void Prefix(DeathNoteUI __instance)
    {
        var me = __instance.MyPlayer;
        // The game runs this twice per write, the second time a moment later with nothing left to write (isCompleting off).
        // If she has the scrap open again by then, that one is no write. One testimony per opening is enough.
        if (!__instance.isCompleting || !TakadaScrap.HasScrap(me) || TakadaScrap.Reported) return;
        TakadaScrap.Reported = true;
        TakadaWitness.Report(me);
    }
}

// Whoever writes a name, the game tells the NPCs around Kira that he wrote in his black notebook. For Takada's scrap that's
// false evidence against him, so they don't hear of those. Every PC keeps its own NPC memories, so this runs on all of them.
[HarmonyPatch(typeof(GameStateManager))]
static class ScrapNotKiraPatch
{
    // Room property: how many criminals she has written. A player write says who wrote it, a criminal's doesn't, so her PC
    // sets this right before it sends one. Photon delivers both in that order.
    const string Key = "mod_takada_criminals";
    static int handled;       // of those, how many this PC has already dealt with
    static bool sending, hers; // her PC is sending a criminal; the write being handled now is hers

    static bool ByTakada(PlayerMovement writer) => // not once she's Kira herself: then the game has the right player
        ShinigamiBehaviour.InPrivateRoom && Roles.Takada.Has(writer) && GameStateManager.Instance?.KillerPlayer?.Pointer != writer.Pointer;

    [HarmonyPrefix, HarmonyPatch(nameof(GameStateManager.KillNPC))]
    static void Send()
    {
        sending = ByTakada(ShinigamiBehaviour.Me);
        if (sending) Net.Set(Key, (++handled).ToString());
    }
    [HarmonyFinalizer, HarmonyPatch(nameof(GameStateManager.KillNPC))]
    static void Sent() => sending = false;

    [HarmonyPrefix, HarmonyPatch(nameof(GameStateManager.OnKillNPC))]
    static void Criminal()
    {
        hers = sending;
        if (hers || !ShinigamiBehaviour.InPrivateRoom) return;
        var written = Net.GetId(Key);
        if (written <= handled) return;
        handled = written;
        hers = true;
    }

    [HarmonyPrefix, HarmonyPatch(nameof(GameStateManager.OnAddWrittenDeath))]
    static void Player(GameStateManager __instance, GRNetwork.WrittenDeathMsg death) =>
        hers = death != null && ByTakada(__instance.GetPlayerFromID(death.WriterId));

    [HarmonyFinalizer, HarmonyPatch(nameof(GameStateManager.OnKillNPC))]
    static void CriminalDone() => Done();
    [HarmonyFinalizer, HarmonyPatch(nameof(GameStateManager.OnAddWrittenDeath))]
    static void PlayerDone() => Done();
    static void Done()
    {
        if (hers) Plugin.Logger.LogInfo("Takada: her write is not blamed on Kira");
        hers = false;
    }

    [HarmonyPrefix, HarmonyPatch(typeof(NPCController), nameof(NPCController.OnKillWritten))]
    static bool Witness() => !hers;

    internal static void ResetMatch() { handled = 0; Net.Clear(Key); }
}
