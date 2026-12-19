using System.Collections.Generic;
using System.Linq;
using Game;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using LunaOutGame;
using Photon.Pun;
using UnityEngine;
using PhotonHashtable = ExitGames.Client.Photon.Hashtable;

namespace ExtraPages;

internal enum RoleMode { Disabled, Enabled, Random } // same order as the game's None / One / Random, which the rows reuse

// Mod roles in the room settings, next to the game's extra roles (Mello, Watari, NPA Chief...), kept in step with each
// player's [Roles] config: the host shares its settings as room properties and every other player copies them into their own
// config, on joining and whenever the host changes them. A player's own config can't hand out a role the room turned off.
static class RoomRoleSettings
{
    internal static RoleMode Parse(string value) => value?.Trim().ToLowerInvariant() switch
    {
        "disabled" or "off" or "false" => RoleMode.Disabled, // off/false: older configs
        "random" => RoleMode.Random,
        _ => RoleMode.Enabled,
    };

    static string Key(CustomRole role) => "mod_mode:" + role.Id;

    // Number settings (the Team Kira tab), shared the same way as the role rows.
    internal sealed class Counter
    {
        internal string Id, Title, Detail, Section;
        internal int Default, Min, Max;
        internal System.Action<BepInEx.Configuration.ConfigEntry<int>> Bound;
        internal BepInEx.Configuration.ConfigEntry<int> Entry;
        internal int Value { get => Entry.Value; set => Entry.Value = Mathf.Clamp(value, Min, Max); }
        internal string Key => "mod_count:" + Id;
        internal void Bind(BepInEx.Configuration.ConfigFile config)
        {
            Entry = config.Bind(Section, Id, Default, $"{Detail} ({Min} to {Max}. In a room, everyone's setting follows the host's.)");
            Value = Entry.Value; // clamps a hand-edited value
            Bound?.Invoke(Entry);
        }
    }
    internal static readonly Counter[] Counters =
    {
        new() { Id = "Max criminal judgements", Section = "Kiyomi Takada", Title = "Takada Maximum Criminal Judgements",
            Detail = "How many criminals Takada can write on her scrap in one match.", Default = 5, Min = 0, Max = 8, // 8 = the game's per-day criminal cap for Kira
            Bound = e => TakadaScrap.MaxCriminals = e },
        new() { Id = "Max investigator judgements", Section = "Kiyomi Takada", Title = "Takada Maximum Investigator Judgements",
            Detail = "How many players Takada can write on her scrap in one match. An ID she takes can only be written the next day.", Default = 1, Min = 0, Max = 5,
            Bound = e => TakadaScrap.MaxPlayers = e },
    };

    // Once a second, in a private room.
    internal static void Sync()
    {
        if (ShinigamiBehaviour.Offline || !ShinigamiBehaviour.InPrivateRoom) return;
        var props = PhotonNetwork.CurrentRoom.CustomProperties;
        PhotonHashtable changes = null;
        foreach (var role in CustomRole.All.Where(r => !r.IsUpgrade)) // upgrades have no setting (always on)
        {
            Il2CppSystem.Object key = Key(role);
            var shared = props.ContainsKey(key) ? props[key]?.ToString() : null;
            if (PhotonNetwork.IsMasterClient)
            {
                if (shared == role.Mode.ToString()) continue;
                changes ??= new PhotonHashtable();
                Il2CppSystem.Object value = role.Mode.ToString();
                changes[key] = value;
            }
            else if (shared != null && Parse(shared) != role.Mode)
            {
                Plugin.Logger.LogInfo($"Room settings: {role.Name} is {Parse(shared)} in this room (was {role.Mode})");
                role.Mode = Parse(shared);
            }
        }
        foreach (var c in Counters)
        {
            Il2CppSystem.Object key = c.Key;
            var shared = props.ContainsKey(key) ? props[key]?.ToString() : null;
            if (PhotonNetwork.IsMasterClient)
            {
                if (shared == c.Value.ToString()) continue;
                changes ??= new PhotonHashtable();
                Il2CppSystem.Object value = c.Value.ToString();
                changes[key] = value;
            }
            else if (int.TryParse(shared, out var v) && v != c.Value)
            {
                Plugin.Logger.LogInfo($"Room settings: {c.Title} is {v} in this room (was {c.Value})");
                c.Value = v;
            }
        }
        if (changes != null) PhotonNetwork.CurrentRoom.SetCustomProperties(changes, null, null);
    }

    // ---- Rows on the room settings screens ----
    // Each row reuses the game's Mello row (None / One / Random) under a made-up button id, with its value going to the config.
    const int FirstId = 200;
    static List<CustomRole> RowRoles => CustomRole.All.Where(r => r.NoCard).ToList();
    internal static ERoomCreateItemButtonID IdFor(CustomRole r) => (ERoomCreateItemButtonID)(FirstId + RowRoles.IndexOf(r));
    internal static bool IsRow(ERoomCreateItemButtonID id) => (int)id >= FirstId;
    const int FirstCounterId = 240; // after the role rows
    static Counter CounterFor(ERoomCreateItemButtonID id) => (int)id >= FirstCounterId && (int)id - FirstCounterId < Counters.Length ? Counters[(int)id - FirstCounterId] : null;
    internal static ERoomCreateItemButtonID IdFor(Counter c) => (ERoomCreateItemButtonID)(FirstCounterId + System.Array.IndexOf(Counters, c));
    static readonly Dictionary<System.IntPtr, Counter> counterRows = new();
    internal static Counter RowCounter(Il2CppSystem.Object item) => item != null && counterRows.TryGetValue(item.Pointer, out var c) ? c : null;
    static CustomRole RoleFor(ERoomCreateItemButtonID id) => (int)id >= FirstId && (int)id - FirstId < RowRoles.Count ? RowRoles[(int)id - FirstId] : null;
    // shortcut: rows are never forgotten (a few per opened window); fine for a session, prune if it ever matters.
    static readonly Dictionary<System.IntPtr, CustomRole> rows = new();
    internal static CustomRole RowRole(Il2CppSystem.Object item) => item != null && rows.TryGetValue(item.Pointer, out var r) ? r : null;

    // Our rows go right after the game's last extra-role row, on every screen that lists them.
    // Training's settings window has no Role tab, so there they go at the end of its Common tab.
    internal static void AddRows(ref Il2CppStructArray<ERoomCreateItemButtonID> items, bool training = false)
    {
        if (items == null) return;
        var list = items.ToList();
        var at = training ? (list.SequenceEqual(RoomCreateUtils.RoomCreateItemsDetail_Common) ? list.Count - 1 : -1)
            : list.FindLastIndex(i => i is ERoomCreateItemButtonID.TerroristMode or ERoomCreateItemButtonID.DetectiveHelpMode or ERoomCreateItemButtonID.InvestigatorStrongMode);
        if (list.Any(i => (int)i >= FirstId)) return;
        var counters = Enumerable.Range(0, Counters.Length).Select(i => (ERoomCreateItemButtonID)(FirstCounterId + i)).ToList();
        var changed = false;
        if (at >= 0)
        {
            list.InsertRange(at + 1, Enumerable.Range(0, RowRoles.Count).Select(i => (ERoomCreateItemButtonID)(FirstId + i)));
            changed = true;
        }
        // The Team Kira tab (rooms and Training alike): right after the game's NPC kill limit, or at the end of the tab.
        var kill = list.IndexOf(ERoomCreateItemButtonID.NPCKillLimit);
        var kiraTab = RoomCreateUtils.RoomCreateItemsDetail_Killer is { } k && list.SequenceEqual(k);
        if (kiraTab || (kill >= 0 && !list.SequenceEqual(RoomCreateUtils.RoomCreateItemsDetail_Common ?? new Il2CppStructArray<ERoomCreateItemButtonID>(0))))
        {
            list.InsertRange(kill >= 0 ? kill + 1 : list.Count, counters);
            changed = true;
        }
        if (changed) items = new Il2CppStructArray<ERoomCreateItemButtonID>(list.ToArray());
    }

    internal static IRoomCreateItem NewRow(ERoomCreateItemButtonID id)
    {
        if (CounterFor(id) is { } c)
        {
            var counter = new RoomCreateItem_NPCKillLimit(); // the game's own number row, under our id
            counterRows[counter.Pointer] = c;
            return counter.Cast<IRoomCreateItem>();
        }
        var role = RoleFor(id);
        if (role == null) return null;
        var row = new RoomCreateItem_TerroristMode();
        rows[row.Pointer] = role;
        return row.Cast<IRoomCreateItem>();
    }

    // Texts for the title and detail keys our rows report.
    const string TextPrefix = "ExtraPages_";
    internal static string TitleKey(CustomRole r) => TextPrefix + "Title:" + r.Id;
    internal static string DetailKey(CustomRole r) => TextPrefix + "Detail:" + r.Id;
    internal static string Text(string key)
    {
        if (key == null || !key.StartsWith(TextPrefix)) return null;
        var counter = Counters.FirstOrDefault(c => key == TextPrefix + "Title:" + c.Id || key == TextPrefix + "Detail:" + c.Id);
        if (counter != null) return key.Contains("Title:") ? counter.Title : counter.Detail;
        var role = CustomRole.All.FirstOrDefault(r => key == TitleKey(r) || key == DetailKey(r));
        if (role == null) return null;
        return key == TitleKey(role) ? role.Name
            : $"{role.Description}\nEnabled: in every match. Random: in about half of the matches. Disabled: never.";
    }
}

[HarmonyPatch]
static class RoomRoleRowsPatch
{
    // The three screens that list room settings: creating a room, its detailed settings, and a room's details.
    [HarmonyPrefix, HarmonyPatch(typeof(RoomCreateWindow), nameof(RoomCreateWindow.AddItems))]
    static void CreateWindow(ref Il2CppStructArray<ERoomCreateItemButtonID> itemButtons) => Safe(ref itemButtons);

    [HarmonyPrefix, HarmonyPatch(typeof(RoomCreateWindowDetailUI), nameof(RoomCreateWindowDetailUI.AddItems))]
    static void DetailWindow(RoomCreateWindowDetailUI __instance, ref Il2CppStructArray<ERoomCreateItemButtonID> itemButtons) => Safe(ref itemButtons, __instance.IsForTraining);

    [HarmonyPrefix, HarmonyPatch(typeof(RoomDetailWindow), nameof(RoomDetailWindow.AddItems))]
    static void RoomDetails(ref Il2CppStructArray<ERoomCreateItemButtonID> itemButtons) => Safe(ref itemButtons);

    static void Safe(ref Il2CppStructArray<ERoomCreateItemButtonID> items, bool training = false)
    {
        try { RoomRoleSettings.AddRows(ref items, training); }
        catch (System.Exception e) { Plugin.Logger.LogError($"Room settings rows failed: {e}"); }
    }

    // Where the screens make a row's logic from its button id (the detailed settings screen caches them by id).
    [HarmonyPrefix, HarmonyPatch(typeof(RoomCreateUtils), nameof(RoomCreateUtils.CreateRoomCreateItemProcessing))]
    static bool Create(ERoomCreateItemButtonID buttonID, ref IRoomCreateItem __result) => (__result = RoomRoleSettings.NewRow(buttonID)) == null;

    static readonly Dictionary<ERoomCreateItemButtonID, IRoomCreateItem> cached = new();
    [HarmonyPrefix, HarmonyPatch(typeof(RoomCreateWindowDetailUI), nameof(RoomCreateWindowDetailUI.GetProcessing))]
    static bool Get(ERoomCreateItemButtonID buttonId, ref IRoomCreateItem __result)
    {
        if (!RoomRoleSettings.IsRow(buttonId)) return true;
        if (!cached.TryGetValue(buttonId, out __result) || __result == null) cached[buttonId] = __result = RoomRoleSettings.NewRow(buttonId);
        return __result == null;
    }

    [HarmonyPrefix, HarmonyPatch(typeof(ResourceManager), nameof(ResourceManager.GetText), typeof(GRLocalization.ELocalizeTable), typeof(string), typeof(Il2CppReferenceArray<Il2CppSystem.Object>))]
    static bool Text(string keyName, ref string __result) => (__result = RoomRoleSettings.Text(keyName)) == null;
}

// The reused Mello row, when it is one of ours: our title, our value, and changes go to the role's setting.
[HarmonyPatch(typeof(RoomCreateItem_TerroristMode))]
static class RoomRoleRowPatch
{
    [HarmonyPostfix, HarmonyPatch(nameof(RoomCreateItem_TerroristMode.ItemButtonID), MethodType.Getter)]
    static void Id(RoomCreateItem_TerroristMode __instance, ref ERoomCreateItemButtonID __result)
    {
        if (RoomRoleSettings.RowRole(__instance) is { } r) __result = RoomRoleSettings.IdFor(r);
    }

    [HarmonyPostfix, HarmonyPatch(nameof(RoomCreateItem_TerroristMode.TitleKey), MethodType.Getter)]
    static void Title(RoomCreateItem_TerroristMode __instance, ref string __result)
    {
        if (RoomRoleSettings.RowRole(__instance) is { } r) __result = RoomRoleSettings.TitleKey(r);
    }

    [HarmonyPostfix, HarmonyPatch(nameof(RoomCreateItem_TerroristMode.DetailKey), MethodType.Getter)]
    static void Detail(RoomCreateItem_TerroristMode __instance, ref string __result)
    {
        if (RoomRoleSettings.RowRole(__instance) is { } r) __result = RoomRoleSettings.DetailKey(r);
    }

    [HarmonyPostfix, HarmonyPatch(nameof(RoomCreateItem_TerroristMode.HasChangedValue), MethodType.Getter)]
    static void Changed(RoomCreateItem_TerroristMode __instance, ref bool __result)
    {
        if (RoomRoleSettings.RowRole(__instance) != null) __result = false; // saved straight to the config, nothing pending
    }

    [HarmonyPostfix, HarmonyPatch(nameof(RoomCreateItem_TerroristMode.Setup))]
    static void Setup(RoomCreateItem_TerroristMode __instance)
    {
        if (RoomRoleSettings.RowRole(__instance) is { } r) __instance.selectionIndex = (int)r.Mode;
    }

    // Option labels: ours read Disabled / Enabled / Random instead of the Mello row's None / One / Random.
    [HarmonyPostfix, HarmonyPatch(nameof(RoomCreateItem_TerroristMode.GetText))]
    static void Label(RoomCreateItem_TerroristMode __instance, ETerroristMode terroristMode, ref string __result)
    {
        if (RoomRoleSettings.RowRole(__instance) != null) __result = ((RoleMode)(int)terroristMode).ToString();
    }

    [HarmonyPrefix, HarmonyPatch(nameof(RoomCreateItem_TerroristMode.OnCounterChange))]
    static bool Change(RoomCreateItem_TerroristMode __instance, int newValue)
    {
        if (RoomRoleSettings.RowRole(__instance) is not { } r) return true;
        __instance.selectionIndex = newValue;
        // Only the host's setting counts in a room; anyone else's is overwritten by the next sync anyway.
        if (ShinigamiBehaviour.Offline || PhotonNetwork.IsMasterClient) r.Mode = (RoleMode)newValue;
        Plugin.Logger.LogInfo($"Room settings: {r.Name} set to {(RoleMode)newValue}");
        return false;
    }
}

// The reused NPC kill limit row, when it is one of ours: our title, range and value, and changes go to our setting.
[HarmonyPatch(typeof(RoomCreateItem_NPCKillLimit))]
static class RoomCounterRowPatch
{
    const string Prefix = "ExtraPages_";

    [HarmonyPostfix, HarmonyPatch(nameof(RoomCreateItem_NPCKillLimit.ItemButtonID), MethodType.Getter)]
    static void Id(RoomCreateItem_NPCKillLimit __instance, ref ERoomCreateItemButtonID __result)
    {
        if (RoomRoleSettings.RowCounter(__instance) is { } c) __result = RoomRoleSettings.IdFor(c);
    }

    [HarmonyPostfix, HarmonyPatch(nameof(RoomCreateItem_NPCKillLimit.TitleKey), MethodType.Getter)]
    static void Title(RoomCreateItem_NPCKillLimit __instance, ref string __result)
    {
        if (RoomRoleSettings.RowCounter(__instance) is { } c) __result = Prefix + "Title:" + c.Id;
    }

    [HarmonyPostfix, HarmonyPatch(nameof(RoomCreateItem_NPCKillLimit.DetailKey), MethodType.Getter)]
    static void Detail(RoomCreateItem_NPCKillLimit __instance, ref string __result)
    {
        if (RoomRoleSettings.RowCounter(__instance) is { } c) __result = Prefix + "Detail:" + c.Id;
    }

    [HarmonyPostfix, HarmonyPatch(nameof(RoomCreateItem_NPCKillLimit.MinValue), MethodType.Getter)]
    static void Min(RoomCreateItem_NPCKillLimit __instance, ref int __result)
    {
        if (RoomRoleSettings.RowCounter(__instance) is { } c) __result = c.Min;
    }

    [HarmonyPostfix, HarmonyPatch(nameof(RoomCreateItem_NPCKillLimit.MaxValue), MethodType.Getter)]
    static void Max(RoomCreateItem_NPCKillLimit __instance, ref int __result)
    {
        if (RoomRoleSettings.RowCounter(__instance) is { } c) __result = c.Max;
    }

    [HarmonyPostfix, HarmonyPatch(nameof(RoomCreateItem_NPCKillLimit.HasChangedValue), MethodType.Getter)]
    static void Changed(RoomCreateItem_NPCKillLimit __instance, ref bool __result)
    {
        if (RoomRoleSettings.RowCounter(__instance) != null) __result = false; // saved straight to the config, nothing pending
    }

    [HarmonyPostfix, HarmonyPatch(nameof(RoomCreateItem_NPCKillLimit.Setup))]
    static void Setup(RoomCreateItem_NPCKillLimit __instance)
    {
        if (RoomRoleSettings.RowCounter(__instance) is { } c) __instance.currentValue = c.Value;
    }

    [HarmonyPrefix, HarmonyPatch(nameof(RoomCreateItem_NPCKillLimit.OnCounterChange))]
    static bool Change(RoomCreateItem_NPCKillLimit __instance, int newValue)
    {
        if (RoomRoleSettings.RowCounter(__instance) is not { } c) return true;
        __instance.currentValue = newValue;
        // Only the host's setting counts in a room; anyone else's is overwritten by the next sync anyway.
        if (ShinigamiBehaviour.Offline || PhotonNetwork.IsMasterClient) c.Value = newValue;
        Plugin.Logger.LogInfo($"Room settings: {c.Title} set to {newValue}");
        return false;
    }
}
