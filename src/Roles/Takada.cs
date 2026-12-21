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

// When Takada writes on her scrap, NPCs in the same room can later testify "I saw someone writing on a piece of paper".
// NPCs keep what they saw separately on every PC and only hers knows the scrap was used, so her PC posts the room in a
// room property and every PC (hers included) gives its NPCs the memory when it changes. No NPC in the room, no witness.
static class TakadaWitness
{
    const string Key = "mod_takada_seen"; // room property: "<token>:<actorId>:<areaId>:<testimonyRegionId>", a new token per write
    // Like the game's own testimonies, it says when: the phase the NPC saw it in. The texts (assets/lang) use TextMeshPro
    // color tags. shortcut: the red is a guess at the game's own.
    static bool Night(GameStateManager.EGameState phase) => phase == GameStateManager.EGameState.Night;
    internal static string Text(GameStateManager.EGameState phase) => Lang.T(Night(phase) ? "takada.seen.night" : "takada.seen.day");
    const string Marker = "mod_takada_scrap"; // LogText of a testimony log made from our memory
    static string lastSeen;

    // On Takada's PC, as she writes with the scrap.
    internal static void Report(PlayerMovement takada)
    {
        var value = $"{Random.Range(0, int.MaxValue)}:{takada.ActorID}:{takada.AreaId}:{takada.TestimonyId}";
        if (ShinigamiBehaviour.Offline) { Add(takada.ActorID, takada.AreaId, takada.TestimonyId); return; }
        Net.Set(Key, value);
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

    // Every living NPC in the room remembers seeing someone write there, using the game's own "wrote in the Death Note
    // in this room" testimony. A player gets it by talking to the NPC, and the game adds it to their logbook and to
    // the meeting chat's testimonies like any other.
    // Filled the way the game's own NPCController.OnKillWritten does: room and testimony region are the writer's.
    static void Add(int actorId, int areaId, int regionId)
    {
        var gsm = GameStateManager.Instance;
        var takada = gsm?.GetPlayerFromID(actorId);
        var npcs = Object.FindObjectsOfType<NPCController>().Where(n => !n.IsDead && n.IsMatchingArea(areaId, regionId) && n.infoList != null).ToList();
        foreach (var npc in npcs)
        {
            npc.infoList.Add(new NPCController.SNPCInfo
            {
                Type = ENPCInfoType.WroteDeathInRoom,
                Player1 = takada,
                NPC = npc,
                RoomID = areaId,
                TestimonyRegionID = ValidRegion(npc, areaId, regionId),
                InfoDate = gsm.CurrentDay,
                InfoState = GameStateManager.CurrentState,
            });
            Witnesses[npc.Pointer] = GameStateManager.CurrentState;
            Untold.Add(npc.Pointer);
        }
        Plugin.Logger.LogInfo($"Takada: {npcs.Count} NPC(s) in area {areaId} saw the scrap being written");
    }

    // The game looks the region up and crashes on a missing one. Keep the writer's if it exists, else any real region
    // that counts as this NPC's room.
    static int ValidRegion(NPCController npc, int areaId, int regionId)
    {
        var map = Object.FindObjectOfType<GameMap>();
        if (map == null || map.GetTestimonyRegion(regionId) != null) return regionId;
        for (var id = 0; id < 64; id++)
            if (map.GetTestimonyRegion(id) != null && npc.IsMatchingArea(areaId, id)) return id;
        return regionId;
    }

    // shortcut: an NPC that also saw Kira write in the same room gives our line for both, fine while it's rare.
    internal static readonly System.Collections.Generic.Dictionary<System.IntPtr, GameStateManager.EGameState> Witnesses = new(); // NPC → phase it saw the latest write in
    internal static readonly System.Collections.Generic.HashSet<System.IntPtr> Untold = new(); // witnesses that haven't told it yet
    // Sent in the meeting chat message so every player's mod knows to write our sentence. It must be a real type: every
    // receiver validates the message, and a failed check reports the match as invalid to the game's server and leaves
    // the room. The game never posts this unfinished type itself, so it can only be ours.
    internal const ENPCInfoType ChatType = ENPCInfoType.WroteDeathInRoom;
    internal static System.IntPtr JustTold; // the NPC whose next testimony log is ours
    internal static bool TakeJustTold(NPCController npc)
    {
        if (npc == null || JustTold != npc.Pointer) return false;
        JustTold = System.IntPtr.Zero;
        return true;
    }
    internal static bool IsOurs(NPCController npc, ENPCInfoType type) => npc != null && type == ENPCInfoType.WroteDeathInRoom && Witnesses.ContainsKey(npc.Pointer);
    internal static bool IsOurs(ActivityLog.LogData log) => log != null && (log.LogText == Marker || log.NPCInfo.Type == ChatType);
    // A posted testimony (rebuilt from the chat message) has the room; the logbook's own entry reads better without it.
    internal static string Text(ActivityLog.LogData log) => log.LogText == Marker ? Text(log.Phase) : ChatText(log);
    // The meeting's wording (testimony list and posted bubble alike), with time and place.
    internal static string ChatText(ActivityLog.LogData log) => ChatSentence(log.LogText == Marker ? log.Phase : log.NPCInfo.InfoState, Place(log));
    // Our own log holds the room's MapText key; a posted one was rebuilt from the message, which already translated it.
    internal static string Place(ActivityLog.LogData log) =>
        log.LogText == Marker && !string.IsNullOrEmpty(log.RoomNameText) ? ResourceManager.GetText(GRLocalization.ELocalizeTable.MapText, log.RoomNameText) : log.RoomName;

    // The meeting chat's sentence, in the game's own shape: "I saw someone <what> during the <time> at <place>."
    internal static string ChatSentence(GameStateManager.EGameState phase, string place)
    {
        var key = Night(phase) ? "takada.chat.night" : "takada.chat.day";
        return string.IsNullOrEmpty(place) ? Lang.T(key) : Lang.T(key + "_at", place);
    }
    internal static void Mark(ActivityLog.LogData log) { if (log != null) log.LogText = Marker; }
    // Between matches. The host clears the property so the next match starts clean.
    internal static void ResetMatch()
    {
        lastSeen = null;
        Witnesses.Clear(); Untold.Clear(); JustTold = System.IntPtr.Zero;
        Net.Clear(Key);
    }
}

// Any write on the scrap (player or NPC) is reported. ProcessCurrentDeath runs once per write, before the game removes it.
[HarmonyPatch(typeof(DeathNoteUI), nameof(DeathNoteUI.ProcessCurrentDeath))]
static class ScrapWitnessPatch
{
    static void Prefix(DeathNoteUI __instance)
    {
        var me = __instance.MyPlayer;
        // The game runs this twice per write; one testimony per opening of the scrap is enough.
        if (!TakadaScrap.HasScrap(me) || TakadaScrap.Reported) return;
        TakadaScrap.Reported = true;
        TakadaWitness.Report(me);
    }
}

// Our testimony has no text in the game's tables; show our line instead. The activity log and the chat's testimony
// list each build the text through a different service, so all three are patched.
[HarmonyPatch]
static class ScrapWitnessTextPatch
{
    static System.Collections.Generic.IEnumerable<System.Reflection.MethodBase> TargetMethods() => new[]
    {
        AccessTools.Method(typeof(LogWitnessService), nameof(LogWitnessService.GetTextByLogData)),
        AccessTools.Method(typeof(LogBaseService), nameof(LogBaseService.GetTextByLogData)),
        AccessTools.Method(typeof(LogBaseService), nameof(LogBaseService.GetTextByLogDataWitness)),
    };

    // GetTextByLogDataWitness is the meeting's (the list you pick from and the posted bubble), so it gets the full
    // sentence there; the investigation notebook keeps the short line.
    // A prefix that skips the game's builder: it has no text for our type and may throw on it.
    static bool Prefix(System.Reflection.MethodBase __originalMethod, ActivityLog.LogData logData, ref string __result)
    {
        if (!TakadaWitness.IsOurs(logData)) return true;
        __result = __originalMethod.Name == nameof(LogBaseService.GetTextByLogDataWitness) ? TakadaWitness.ChatText(logData) : TakadaWitness.Text(logData);
        return false;
    }
}

// What the NPC says when talked to. The game's own text for this type throws (index out of range), so ours replaces
// it outright instead of running after it.
[HarmonyPatch(typeof(NPCController), nameof(NPCController.GetTextOfType))]
static class ScrapWitnessSpeechPatch
{
    static bool Prefix(NPCController __instance, ENPCInfoType type, ref string __result)
    {
        if (!TakadaWitness.IsOurs(__instance, type)) return true;
        __result = TakadaWitness.Text(TakadaWitness.Witnesses[__instance.Pointer]);
        TakadaWitness.JustTold = __instance.Pointer;
        return false;
    }
}

// NPCs pick a random thing they know, weighted by type, and this type rarely or never comes up. A witness tells it
// the first time it's talked to on this PC; after that it's back in the normal random pick.
[HarmonyPatch(typeof(NPCController), nameof(NPCController.PickRandomInfoType))]
static class ScrapWitnessFirstPatch
{
    static void Postfix(NPCController __instance, ref ENPCInfoType __result)
    {
        if (TakadaWitness.Untold.Remove(__instance.Pointer)) __result = ENPCInfoType.WroteDeathInRoom;
        if (TakadaWitness.IsOurs(__instance, __result)) TakadaWitness.JustTold = __instance.Pointer; // in case the log is built before the text
    }
}

// When a witness tells it, the game turns the memory into a testimony log (for the logbook and the meeting chat).
[HarmonyPatch]
static class ScrapWitnessLogPatch
{
    static System.Collections.Generic.IEnumerable<System.Reflection.MethodBase> TargetMethods() => new[]
    {
        AccessTools.Method(typeof(NPCController), nameof(NPCController.GetKillerWitnessLog)),
        AccessTools.Method(typeof(NPCController), nameof(NPCController.GetNPCWitnessLog)),
    };

    // The memory struct can't be read from a patch (it comes through garbled), so go by "this NPC just told our
    // line": the log the game builds right after that is ours, and we build it ourselves.
    static bool Prefix(NPCController __instance, ref ActivityLog.LogData __result)
    {
        if (!TakadaWitness.TakeJustTold(__instance)) return true;
        __result = Build(__instance);
        Plugin.Logger.LogInfo($"Takada: scrap testimony logged ({__result.RoomName})");
        return false;
    }

    // The game also builds logs from NPC memories elsewhere (the investigation log reads them all), and its builder
    // crashes on ours, which empties the whole day's log. A witness's crash becomes our log instead.
    static System.Exception Finalizer(NPCController __instance, ref ActivityLog.LogData __result, System.Exception __exception)
    {
        if (__exception == null || __instance == null || !TakadaWitness.Witnesses.ContainsKey(__instance.Pointer)) return __exception;
        __result = Build(__instance);
        return null;
    }

    static ActivityLog.LogData Build(NPCController npc)
    {
        var phase = TakadaWitness.Witnesses[npc.Pointer];
        var log = new ActivityLog.LogData
        {
            Type = ActivityLog.ELogType.NPCKiraWitness, // what the game's builder sets too
            Day = GameStateManager.Instance.CurrentDay,
            Phase = phase,
            RoomName = npc.MapArea?.AreaName ?? "",
            RoomNameText = npc.MapArea?.AreaNameText.Key ?? "", // a MapText key: the chat message sends it and every PC translates it
            // The notebook picks layout and icon by this type and drops the whole day on an unknown one, so a real type;
            // our tag (Mark) swaps the text. The chat message gets ChatType when it is sent (ScrapWitnessChatSendPatch).
            NPCInfo = new NPCController.SNPCInfo
            {
                Type = ENPCInfoType.WroteDeath,
                InfoState = phase,
                InfoDate = GameStateManager.Instance.CurrentDay,
                RoomID = npc.AreaID,
                NPC = npc,
            },
        };
        TakadaWitness.Mark(log);
        return log;
    }
}
// The meeting chat's testimony list filters by testimony type and skips this unfinished one, so ours goes in directly.
[HarmonyPatch(typeof(ChatNPCTestimonyManager), nameof(ChatNPCTestimonyManager.AddTestimony))]
static class ScrapWitnessChatPatch
{
    static bool Prefix(ChatNPCTestimonyManager __instance, ActivityLog.LogData logData)
    {
        if (!TakadaWitness.IsOurs(logData)) return true;
        // The game asks for the same testimony many times; keep one per day, phase and room.
        var list = __instance.TestimonyList;
        if (list == null || list.ToArray().Any(l => TakadaWitness.IsOurs(l) && l.Day == logData.Day && l.Phase == logData.Phase && l.RoomName == logData.RoomName)) return false;
        list.Add(logData);
        Plugin.Logger.LogInfo($"Takada: scrap testimony added to the meeting chat ({logData.RoomName})");
        return false;
    }
}

// A testimony posted in the meeting chat is rebuilt on every PC from its type, phase and room. Ours has its own type.
[HarmonyPatch(typeof(TextChatDataBuilder), nameof(TextChatDataBuilder.GetText))]
static class ScrapWitnessChatTextPatch
{
    static void Postfix(SendChatTextData chatTextData, ref string __result)
    {
        var log = chatTextData?.LogData;
        if (!TakadaWitness.IsOurs(log)) return; // the poster's own copy is tagged, everyone else's has ChatType
        __result = TakadaWitness.ChatText(log);
    }
}

// Posting a testimony sends its type, phase and room; mark ours with ChatType and send the room it was seen in
// (the game would send the poster's current room).
[HarmonyPatch(typeof(TextChatDataBuilder), nameof(TextChatDataBuilder.SetNPCTestimonyMsgData))]
static class ScrapWitnessChatSendPatch
{
    static void Postfix(SendChatTextData chatTextData, ref GRNetwork.ChatNPCTestimonyMsg msg)
    {
        var log = chatTextData?.LogData;
        if (msg == null || log == null || log.LogText == null || !TakadaWitness.IsOurs(log)) return;
        msg.Type = (byte)TakadaWitness.ChatType;
        msg.InfoState = (byte)log.Phase;
        msg.RoomNameText = log.RoomNameText;
    }
}

// Posting from the testimony list sends the log's own type, phase and room as they are. Ours carries a real type (the
// notebook needs one), so tag it with ChatType just while it is sent; every PC then rebuilds it as ours.
// SendChat, not SendNPCTestimonyChat: the native build inlined that one into SendChat, so a patch on it never runs.
[HarmonyPatch(typeof(GameStateManager), nameof(GameStateManager.SendChat))]
static class ScrapWitnessChatPostPatch
{
    static void Prefix(SendChatTextData chatTextData, out ENPCInfoType? __state)
    {
        __state = null;
        var log = chatTextData?.LogData;
        if (log == null || log.LogText == null || !TakadaWitness.IsOurs(log)) return;
        var info = log.NPCInfo;
        __state = info.Type;
        info.Type = TakadaWitness.ChatType;
        info.InfoState = log.Phase;
        log.NPCInfo = info;
    }

    static void Postfix(SendChatTextData chatTextData, ENPCInfoType? __state)
    {
        var log = chatTextData?.LogData;
        if (__state == null || log == null) return;
        var info = log.NPCInfo;
        info.Type = __state.Value;
        log.NPCInfo = info;
    }
}

// Fake testimony: the meeting chat's "[Testimony] at [Place] at [Time]" message offers a list of testimonies, and the
// pick's EnumData becomes the posted message's testimony type (TextChatDataBuilder.SetNPCTestimonyMsgData). A choice
// with our ChatType posts a message every PC already renders as the paper sentence, exactly like a real one.
// The list is the game's shared chat data, so the choice is added or removed each time the list is built.
[HarmonyPatch(typeof(ChatCreateWindow), nameof(ChatCreateWindow.CreateSelectableBtns))]
static class ScrapFakeTestimonyPatch
{
    const string Key = "mod_Testimony_Paper";

    static void Prefix(string customKey)
    {
        if (customKey != "Testimony") return;
        var list = TextChatManager.ChatContentData?.GetSelectableItemData(customKey)?.ContentNameTextList;
        if (list == null) return;
        var ours = list.ToArray().FirstOrDefault(c => c.EnumData == (int)TakadaWitness.ChatType);
        // Offered whether or not Takada is on, so the list never tells anyone she's in the match.
        var wanted = ShinigamiBehaviour.InPrivateRoom;
        if (wanted && ours == null)
            list.Add(new ContentNameTextWithIndex
            {
                Index = list.Count + 1, // the message sends this index; the game reads the list at Index - 1
                EnumData = (int)TakadaWitness.ChatType,
                NameText = new STextSetter(GRLocalization.ELocalizeTable.ChatText, Key),
            });
        else if (!wanted && ours != null) list.Remove(ours);
    }

    [HarmonyPostfix, HarmonyPatch(typeof(ResourceManager), nameof(ResourceManager.GetText), typeof(GRLocalization.ELocalizeTable), typeof(string), typeof(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Il2CppSystem.Object>))]
    static void Label(string keyName, ref string __result)
    {
        if (keyName == Key) __result = Lang.T("takada.chat.pick");
    }
}
