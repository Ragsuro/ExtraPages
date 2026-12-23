using System.Collections.Generic;
using System.Linq;
using Game;
using HarmonyLib;
using Il2CppInterop.Runtime;
using UnityEngine;
using EGameState = Game.GameStateManager.EGameState;

namespace ExtraPages;

// Testimonies the mod adds for NPCs: someone writing on a piece of paper (Takada) and a gunshot (Mello). A player gets
// one by talking to the NPC, and it goes to their logbook and the meeting chat like any of the game's own. NPCs keep what
// they know separately on every PC, so Remember has to run on all of them.
static class NpcTestimony
{
    internal sealed class Kind
    {
        internal string Texts; // in assets/lang: "<Texts>.chat.day", "<Texts>.chat.day_at"...
        // Sent in the meeting chat message so every player's mod knows which sentence to write. It must be a real type:
        // every receiver validates the message, and a failed check reports the match as invalid to the game's server and
        // leaves the room. The game keeps these two out of the chat, so there they can only be ours.
        internal ENPCInfoType ChatType;
        internal System.Func<bool> Offered = () => true; // as a made-up testimony in the meeting chat
        internal string Marker => "mod_seen_" + Texts;   // LogText of a testimony log made from our memory
        internal string PickKey => PickPrefix + Texts;
    }
    internal const string PickPrefix = "mod_Testimony_";
    // Offered whether or not Takada is on, so the list never tells anyone she's in the match.
    internal static readonly Kind Paper = new() { Texts = "takada", ChatType = ENPCInfoType.Other };
    internal static readonly Kind Gunshot = new() { Texts = "mello", ChatType = ENPCInfoType.Tips, Offered = () => MelloGunshotPatch.On };
    internal static readonly Kind[] Kinds = { Paper, Gunshot };

    internal sealed class Memory
    {
        internal NPCController Npc; internal Kind Kind; internal EGameState Phase; internal bool Told;
        internal (string Name, string Key, int AreaId) Place; // where it happened
        internal bool Rumour; // the NPC was elsewhere and only heard of it
    }
    // The memories themselves use the game's "wrote in the Death Note, next room" type. shortcut: an NPC that has one of
    // ours and one of the game's under this type gives ours for both, fine while it's rare.
    internal const ENPCInfoType MemoryType = ENPCInfoType.WroteDeathInRoom;
    static readonly Dictionary<System.IntPtr, List<Memory>> memories = new(); // by NPC; the last one is the one it's telling
    internal static System.IntPtr JustTold; // the NPC whose next testimony log is ours

    // Only these can be talked to. The rest also skip the game's clean-up at the end of the day, so one of ours would stay.
    internal static bool CanTell(NPCController npc) => !npc.IsDead && npc.GathersInfo && npc.infoList != null;

    // Filled the way the game's own NPCController.OnKillWritten does. The game leaves Player2 empty for this type, so it
    // tells ours apart: the same player twice is the paper, shooter and victim the gunshot.
    internal static void Remember(NPCController npc, Kind kind, PlayerMovement player1, PlayerMovement player2, int areaId, int regionId)
    {
        AddTo(npc.infoList, new NPCController.SNPCInfo
        {
            Type = MemoryType,
            Player1 = player1,
            Player2 = player2,
            NPC = npc,
            RoomID = areaId,
            TestimonyRegionID = ValidRegion(npc, areaId, regionId),
            InfoDate = GameStateManager.Instance.CurrentDay,
            InfoState = GameStateManager.CurrentState,
        });
        if (!npc.HasInfoOfType(MemoryType)) Plugin.Logger.LogError("Testimony: the NPC's memory was not stored correctly");
        if (!memories.TryGetValue(npc.Pointer, out var list)) memories[npc.Pointer] = list = new();
        list.Add(new Memory
        {
            Npc = npc, Kind = kind, Phase = GameStateManager.CurrentState,
            Place = Room(areaId, regionId), Rumour = npc.AreaID != areaId || npc.TestimonyID != regionId,
        });
    }

    // Not list.Add: for a struct, Il2CppInterop's version also copies the object header in front of it, so every field lands
    // 16 bytes too far. Our type number (12) then sat where Player2 goes, and the game crashed on it at its next clean-up of
    // unused memory. Same call, with the struct's real address.
    static unsafe void AddTo(Il2CppSystem.Collections.Generic.List<NPCController.SNPCInfo> list, NPCController.SNPCInfo info)
    {
        var add = IL2CPP.il2cpp_class_get_method_from_name(IL2CPP.il2cpp_object_get_class(list.Pointer), "Add", 1);
        if (add == System.IntPtr.Zero) throw new System.MissingMethodException("List<SNPCInfo>.Add");
        var args = stackalloc void*[1];
        args[0] = (void*)IL2CPP.il2cpp_object_unbox(info.Pointer);
        var error = System.IntPtr.Zero;
        IL2CPP.il2cpp_runtime_invoke(add, list.Pointer, args, ref error);
        Il2CppException.RaiseExceptionIfNecessary(error);
        System.GC.KeepAlive(info); // or it could be collected while the game copies it
    }

    // The game looks the region up and crashes on a missing one. Keep the given one if it exists, else any real region
    // that counts as this NPC's room.
    static int ValidRegion(NPCController npc, int areaId, int regionId)
    {
        var map = Object.FindObjectOfType<GameMap>();
        if (map == null || map.GetTestimonyRegion(regionId) != null) return regionId;
        for (var id = 0; id < 64; id++)
            if (map.GetTestimonyRegion(id) != null && npc.IsMatchingArea(areaId, id)) return id;
        return regionId;
    }

    internal static Memory Telling(NPCController npc) => npc != null && memories.TryGetValue(npc.Pointer, out var list) ? list[^1] : null;

    // NPCs a player could be sent to for something they haven't told on this PC yet.
    internal static List<NPCController> Waiting() =>
        memories.Values.Where(l => l.Any(m => !m.Told)).Select(l => l[0].Npc).Where(n => n != null && !n.IsDead && n.IsTaskSpawnable).ToList();

    // The next one to tell: anything untold first, then each in turn. Told is set when it's spoken, not here: the game
    // also picks for Kira's made-up logs, which no player hears.
    internal static Memory Next(NPCController npc, bool untoldOnly = false)
    {
        if (npc == null || !memories.TryGetValue(npc.Pointer, out var list)) return null;
        var next = list.FirstOrDefault(m => !m.Told) ?? (untoldOnly ? null : list[0]);
        if (next == null) return null;
        list.Remove(next); list.Add(next);
        return next;
    }

    // Which of ours the game built this log from, if any.
    internal static Kind BuiltFrom(ActivityLog.LogData log)
    {
        if (log == null) return null;
        var info = log.NPCInfo;
        if (info.Type != MemoryType || info.Player2 is null) return null;
        return info.Player1 is not null && info.Player1.Pointer == info.Player2.Pointer ? Paper : Gunshot;
    }

    // Our own logs are marked; a posted one, rebuilt from the chat message, has the chat type.
    internal static Kind KindOf(ActivityLog.LogData log) => log == null ? null : Kinds.FirstOrDefault(k => log.LogText == k.Marker || log.NPCInfo.Type == k.ChatType);
    internal static bool IsMarked(ActivityLog.LogData log) => log?.LogText != null && Kinds.Any(k => log.LogText == k.Marker);

    // The testimony a chat message is about. The chat window reuses one message and keeps the last testimony posted from the
    // list in it, so for any other kind of message (a made-up testimony, plain chat) the log is a leftover.
    internal static ActivityLog.LogData LogOf(SendChatTextData message) => message?.ChatMsgType == EChatMsgType.NPCTestimony ? message.LogData : null;

    static string When(EGameState phase) => phase == EGameState.Night ? "night" : "day";
    static EGameState PhaseOf(ActivityLog.LogData log) => IsMarked(log) ? log.Phase : log.NPCInfo.InfoState;
    // Our own log holds the room's MapText key; a posted one was rebuilt from the message, which already translated it.
    static string PlaceOf(ActivityLog.LogData log) =>
        IsMarked(log) && !string.IsNullOrEmpty(log.RoomNameText) ? ResourceManager.GetText(GRLocalization.ELocalizeTable.MapText, log.RoomNameText) : log.RoomName;

    // The notebook and the meeting chat, with time and place like the game's own.
    internal static string Text(Kind kind, EGameState phase, string place)
    {
        var key = $"{kind.Texts}.chat.{When(phase)}";
        return string.IsNullOrEmpty(place) ? Lang.T(key) : Lang.T(key + "_at", place);
    }
    // What the NPC says when talked to. For writing, the game's own line says "nearby" and leaves the place to the notebook,
    // but a rumour names it.
    internal static string Speech(Memory m) =>
        m.Kind != Paper ? Text(m.Kind, m.Phase, m.Place.Name) :
        m.Rumour ? Lang.T($"takada.heard.{When(m.Phase)}", m.Place.Name) : Lang.T($"takada.says.{When(m.Phase)}");
    internal static string Text(ActivityLog.LogData log) => Text(KindOf(log), PhaseOf(log), PlaceOf(log));

    // The streets are one big area, so there the game names the part of the street instead.
    static (string Name, string Key, int AreaId) Room(int areaId, int regionId)
    {
        var map = Object.FindObjectOfType<GameMap>();
        var area = map == null ? null : map.GetMapAreaFromId(areaId);
        if (area == null) return ("", "", areaId);
        var street = area.IsOutDoors && !area.IsOutDoorRoom ? map.GetTestimonyRegion(regionId) : null;
        return street != null ? (street.AreaName ?? "", street.AreaNameText.Key ?? "", areaId) : (area.AreaName ?? "", area.AreaNameText.Key ?? "", areaId);
    }
    internal static string RoomName(NPCController npc) => Room(npc.AreaID, npc.TestimonyID).Name;

    internal static ActivityLog.LogData BuildLog(NPCController npc, Kind kind, EGameState phase, (string Name, string Key, int AreaId) place)
    {
        return new ActivityLog.LogData
        {
            Type = ActivityLog.ELogType.NPCKiraWitness, // what the game's builder sets too
            Day = GameStateManager.Instance.CurrentDay,
            Phase = phase,
            RoomName = place.Name,
            RoomNameText = place.Key, // a MapText key: the chat message sends it and every PC translates it
            LogText = kind.Marker,
            // The notebook picks layout and icon by this type and drops the whole day on an unknown one, so a real type;
            // the marker swaps the text. The chat message gets ChatType when it is sent (TestimonyChatPostPatch).
            NPCInfo = new NPCController.SNPCInfo
            {
                Type = ENPCInfoType.WroteDeath,
                InfoState = phase,
                InfoDate = GameStateManager.Instance.CurrentDay,
                RoomID = place.AreaId,
                NPC = npc,
            },
        };
    }

    internal static void ResetMatch() { memories.Clear(); JustTold = System.IntPtr.Zero; }
}

// The game makes NPCs forget all they saw when the day ends. Ours too, or one nobody heard would be told the next day as if
// it had just happened. It runs on every PC.
[HarmonyPatch(typeof(GameMap), nameof(GameMap.OnDayEnd))]
static class TestimonyForgetPatch
{
    static void Postfix() => NpcTestimony.ResetMatch();
}

// Our testimonies have no text in the game's tables; show our line instead. The logbook and the chat's testimony list each
// build it through a different service.
[HarmonyPatch]
static class TestimonyTextPatch
{
    static IEnumerable<System.Reflection.MethodBase> TargetMethods() => new[]
    {
        AccessTools.Method(typeof(LogWitnessService), nameof(LogWitnessService.GetTextByLogData)),
        AccessTools.Method(typeof(LogBaseService), nameof(LogBaseService.GetTextByLogDataWitness)),
    };

    // A prefix that skips the game's builder: it has no text for our types and may throw on them.
    static bool Prefix(ActivityLog.LogData logData, ref string __result)
    {
        if (NpcTestimony.KindOf(logData) == null) return true;
        __result = NpcTestimony.Text(logData);
        return false;
    }
}

// The logbook's heading above that line. The game's own goes by the log's type and says "Obtain Kira Intel from NPCs.", which
// fits Takada but not Mello, who isn't on Kira's team.
[HarmonyPatch(typeof(LogBaseService), nameof(LogBaseService.GetTextByLogData))]
static class TestimonyHeadingPatch
{
    static void Postfix(ActivityLog.LogData logData, ref string __result)
    {
        if (NpcTestimony.KindOf(logData) == NpcTestimony.Gunshot) __result = Lang.T("mello.log.heading");
    }
}

// What the NPC says when talked to. The game's own text for this type is about the black notebook, so ours replaces
// it outright instead of running after it. That method also files the testimony (logbook and meeting chat), so do that too.
[HarmonyPatch(typeof(NPCController), nameof(NPCController.GetTextOfType))]
static class TestimonySpeechPatch
{
    static bool Prefix(NPCController __instance, ENPCInfoType type, ref string __result)
    {
        if (type != NpcTestimony.MemoryType || NpcTestimony.Telling(__instance) is not { } memory) return true;
        memory.Told = true;
        __result = NpcTestimony.Speech(memory);
        NpcTestimony.JustTold = __instance.Pointer; // so TestimonyLogPatch builds the log
        __instance.AddKillerWitnessLog(new NPCController.SNPCInfo { Type = NpcTestimony.MemoryType, NPC = __instance });
        return false;
    }
}

// NPCs pick a random thing they know, weighted by type, and this type rarely or never comes up. A witness tells ours
// the first time it's talked to on this PC; after that it's back in the normal random pick.
[HarmonyPatch(typeof(NPCController), nameof(NPCController.PickRandomInfoType))]
static class TestimonyFirstPatch
{
    static void Postfix(NPCController __instance, ref ENPCInfoType __result)
    {
        if (NpcTestimony.Next(__instance, untoldOnly: __result != NpcTestimony.MemoryType) == null) return;
        __result = NpcTestimony.MemoryType;
        NpcTestimony.JustTold = __instance.Pointer; // in case the log is built before the text
    }
}

// Only a few NPCs can be talked to each day and night, picked at random on each PC, so a witness was rarely one of them.
// Half of the picks now go to one that has something of ours to tell; the game skips repeats and picks again.
[HarmonyPatch(typeof(GameMap), nameof(GameMap.GetTaskTargetNPC))]
static class TestimonyTalkablePatch
{
    static void Postfix(ref NPCController __result)
    {
        var waiting = NpcTestimony.Waiting();
        if (waiting.Count > 0 && Random.value < 0.5f) __result = waiting[Random.Range(0, waiting.Count)];
    }
}

// When a witness tells it, the game turns the memory into a testimony log (for the logbook and the meeting chat).
[HarmonyPatch]
static class TestimonyLogPatch
{
    static IEnumerable<System.Reflection.MethodBase> TargetMethods() => new[]
    {
        AccessTools.Method(typeof(NPCController), nameof(NPCController.GetKillerWitnessLog)),
        AccessTools.Method(typeof(NPCController), nameof(NPCController.GetNPCWitnessLog)),
    };

    // The memory struct can't be read from a patch (it comes through garbled), so go by "this NPC just told our
    // line": the log the game builds right after that is ours, and we build it ourselves.
    static bool Prefix(NPCController __instance, ref ActivityLog.LogData __result)
    {
        if (__instance == null || NpcTestimony.JustTold != __instance.Pointer || NpcTestimony.Telling(__instance) is not { } memory) return true;
        NpcTestimony.JustTold = System.IntPtr.Zero;
        __result = NpcTestimony.BuildLog(__instance, memory.Kind, memory.Phase, memory.Place);
        Plugin.Logger.LogInfo($"Testimony: {memory.Kind.Texts} logged ({__result.RoomName})");
        return false;
    }

    // The game also builds logs from everything an NPC knows elsewhere (the investigation log, Kira's own testimony list).
    // The log it builds from one of ours becomes ours, and so does a crash, which would empty the whole day's log.
    static System.Exception Finalizer(NPCController __instance, ref ActivityLog.LogData __result, System.Exception __exception)
    {
        if (__exception == null)
        {
            if (NpcTestimony.BuiltFrom(__result) is { } kind) __result = NpcTestimony.BuildLog(__instance, kind, __result.NPCInfo.InfoState, (__result.RoomName, __result.RoomNameText, __result.NPCInfo.RoomID));
            return null;
        }
        if (NpcTestimony.Next(__instance) is not { } memory) return __exception;
        __result = NpcTestimony.BuildLog(__instance, memory.Kind, memory.Phase, memory.Place);
        return null;
    }
}

// The meeting chat's testimony list filters by testimony type, so ours go in directly.
[HarmonyPatch(typeof(ChatNPCTestimonyManager), nameof(ChatNPCTestimonyManager.AddTestimony))]
static class TestimonyChatListPatch
{
    static bool Prefix(ChatNPCTestimonyManager __instance, ActivityLog.LogData logData)
    {
        if (NpcTestimony.KindOf(logData) is not { } kind) return true;
        // The game asks for the same testimony many times; keep one per day, phase and room.
        var list = __instance.TestimonyList;
        if (list == null || list.ToArray().Any(l => NpcTestimony.KindOf(l) == kind && l.Day == logData.Day && l.Phase == logData.Phase && l.RoomName == logData.RoomName)) return false;
        list.Add(logData);
        Plugin.Logger.LogInfo($"Testimony: {kind.Texts} added to the meeting chat ({logData.RoomName})");
        return false;
    }
}

// A testimony posted in the meeting chat is rebuilt on every PC from its type, phase and room.
[HarmonyPatch(typeof(TextChatDataBuilder), nameof(TextChatDataBuilder.GetText))]
static class TestimonyChatTextPatch
{
    static void Postfix(SendChatTextData chatTextData, ref string __result)
    {
        var log = NpcTestimony.LogOf(chatTextData);
        if (NpcTestimony.KindOf(log) != null) __result = NpcTestimony.Text(log);
    }
}

// Posting from the testimony list sends the log's own type, phase and room as they are. Ours carries a real type (the
// notebook needs one), so tag it with ChatType just while it is sent; every PC then rebuilds it as ours.
// SendChat, not SendNPCTestimonyChat: the native build inlined that one into SendChat, so a patch on it never runs.
[HarmonyPatch(typeof(GameStateManager), nameof(GameStateManager.SendChat))]
static class TestimonyChatPostPatch
{
    static void Prefix(SendChatTextData chatTextData, out ENPCInfoType? __state)
    {
        __state = null;
        var log = NpcTestimony.LogOf(chatTextData);
        if (!NpcTestimony.IsMarked(log)) return;
        var info = log.NPCInfo;
        __state = info.Type;
        info.Type = NpcTestimony.KindOf(log).ChatType;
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
// with our ChatType posts a message every PC already renders as our sentence, exactly like a real one.
// The list is the game's shared chat data, so the choices are added or removed each time the list is built.
[HarmonyPatch(typeof(ChatCreateWindow), nameof(ChatCreateWindow.CreateSelectableBtns))]
static class FakeTestimonyPatch
{
    static void Prefix(string customKey)
    {
        if (customKey != "Testimony") return;
        var list = TextChatManager.ChatContentData?.GetSelectableItemData(customKey)?.ContentNameTextList;
        if (list == null) return;
        foreach (var kind in NpcTestimony.Kinds)
        {
            var ours = list.ToArray().FirstOrDefault(c => c.EnumData == (int)kind.ChatType);
            var wanted = ShinigamiBehaviour.InPrivateRoom && kind.Offered();
            if (wanted && ours == null)
                list.Add(new ContentNameTextWithIndex
                {
                    Index = list.Count + 1, // the message sends this index; the game reads the list at Index - 1
                    EnumData = (int)kind.ChatType,
                    NameText = new STextSetter(GRLocalization.ELocalizeTable.ChatText, kind.PickKey),
                });
            else if (!wanted && ours != null) list.Remove(ours);
        }
    }

    [HarmonyPostfix, HarmonyPatch(typeof(ResourceManager), nameof(ResourceManager.GetText), typeof(GRLocalization.ELocalizeTable), typeof(string), typeof(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Il2CppSystem.Object>))]
    static void Label(string keyName, ref string __result)
    {
        if (keyName != null && keyName.StartsWith(NpcTestimony.PickPrefix, System.StringComparison.Ordinal))
            __result = Lang.T(keyName.Substring(NpcTestimony.PickPrefix.Length) + ".chat.pick");
    }
}
