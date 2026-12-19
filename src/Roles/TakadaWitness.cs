using System.Linq;
using Game;
using HarmonyLib;
using Photon.Pun;
using UnityEngine;

namespace ExtraPages;

// When Takada writes on her scrap, NPCs in the same room can later testify "I saw someone writing on a piece of paper".
// NPCs keep what they saw separately on every PC and only hers knows the scrap was used, so her PC posts the room in a
// room property and every PC (hers included) gives its NPCs the memory when it changes. No NPC in the room, no witness.
static class TakadaWitness
{
    const string Key = "mod_takada_seen"; // room property: "<token>:<actorId>:<areaId>:<testimonyRegionId>", a new token per write
    // The game's text boxes are TextMeshPro, so rich-text color tags work. shortcut: the red is a guess at the game's own.
    const string Line = "I saw someone writing on a <color=#E8383D>piece of paper</color>.";
    // Like the game's own testimonies, it says when: the phase the NPC saw it in.
    internal static string Text(GameStateManager.EGameState phase) => (phase == GameStateManager.EGameState.Night ? "During the night, " : "During the day, ") + Line;
    const string Marker = "mod_takada_scrap"; // LogText of a testimony log made from our memory
    static string lastSeen;

    // On Takada's PC, as she writes with the scrap.
    internal static void Report(PlayerMovement takada)
    {
        var value = $"{Random.Range(0, int.MaxValue)}:{takada.ActorID}:{takada.AreaId}:{takada.TestimonyId}";
        if (ShinigamiBehaviour.Offline) { Add(takada.ActorID, takada.AreaId, takada.TestimonyId); return; }
        var props = new ExitGames.Client.Photon.Hashtable();
        Il2CppSystem.Object key = Key;
        props[key] = (Il2CppSystem.Object)value;
        PhotonNetwork.CurrentRoom.SetCustomProperties(props, null, null);
    }

    // Once a second during a match: add the testimony when the room property changes.
    internal static void Tick()
    {
        if (ShinigamiBehaviour.Offline) return;
        Il2CppSystem.Object key = Key;
        var props = PhotonNetwork.CurrentRoom.CustomProperties;
        var value = props.ContainsKey(key) ? props[key]?.ToString() : null;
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
        var text = $"I saw someone writing on a <color=#E8383D>piece of paper</color> during the {(phase == GameStateManager.EGameState.Night ? "night" : "day")}";
        return string.IsNullOrEmpty(place) ? text + "." : $"{text} at <color=#E8383D>{place}</color>.";
    }
    internal static void Mark(ActivityLog.LogData log) { if (log != null) log.LogText = Marker; }
    // Between matches. The host clears the property so the next match starts clean.
    internal static void ResetMatch()
    {
        lastSeen = null;
        Witnesses.Clear(); Untold.Clear(); JustTold = System.IntPtr.Zero;
        if (ShinigamiBehaviour.Offline || !PhotonNetwork.IsMasterClient) return;
        Il2CppSystem.Object key = Key;
        if (!PhotonNetwork.CurrentRoom.CustomProperties.ContainsKey(key)) return;
        var props = new ExitGames.Client.Photon.Hashtable();
        props[key] = null; // null removes the property
        PhotonNetwork.CurrentRoom.SetCustomProperties(props, null, null);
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
        if (keyName == Key) __result = "I saw someone write on a piece of paper.";
    }
}
