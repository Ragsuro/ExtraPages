using System.Collections.Generic;
using System.Linq;
using Game;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using LunaOutGame;
using Photon.Pun;
using UnityEngine;
using HeaderCategory = LunaOutGame.RoomCreateDetailHeaderTabButton.HeaderCategory;
using PhotonHashtable = ExitGames.Client.Photon.Hashtable;

namespace ExtraPages;

internal enum RoleMode { Disabled, Enabled, Random } // same order as the game's None / One / Random, which the rows reuse

// The mod's room settings: a row per mod role (the Role tab) and each role's own settings (the Mod tab), kept in step with each player's config: the host shares its settings as room properties and every other player copies them into their own
// config, on joining and whenever the host changes them. A player's own config can't hand out a role the room turned off.
static class RoomRoleSettings
{
    internal static RoleMode Parse(string value) => value?.Trim().ToLowerInvariant() switch
    {
        "disabled" or "off" or "false" => RoleMode.Disabled, // off/false: older configs
        "random" => RoleMode.Random,
        _ => RoleMode.Enabled,
    };

    internal static string Label(RoleMode mode) => Lang.T("settings." + mode.ToString().ToLowerInvariant());

    static string Key(CustomRole role) => "mod_mode:" + role.Id;

    // Settings of one role: a number, or on/off (Switch, kept as 0/1). Shared the same way as the role rows.
    internal sealed class Counter
    {
        internal string Id, Section;  // name and section in the settings file
        internal string Group, Name;  // texts in assets/lang: "settings.<Group>" is the heading, "settings.<Group>.<Name>.title" and ".desc" the row
        internal bool Switch;
        string TextKey => $"settings.{Group}.{Name}";
        internal string Title => Lang.T(TextKey + ".title");
        internal string Detail => Lang.T(TextKey + ".desc");
        internal int Default, Min, Max;
        internal System.Action<BepInEx.Configuration.ConfigEntry<int>> Bound;
        internal BepInEx.Configuration.ConfigEntry<int> Entry;
        internal int Value { get => Entry.Value; set => Entry.Value = Mathf.Clamp(value, Min, Max); }
        internal string Key => "mod_count:" + Id;
        internal void Bind(BepInEx.Configuration.ConfigFile config)
        {
            Entry = config.Bind(Section, Id, Default, $"{Lang.En(TextKey + ".desc")} ({(Switch ? "0 = off, 1 = on" : $"{Min} to {Max}")}. In a room, everyone's setting follows the host's.)");
            Value = Entry.Value; // clamps a hand-edited value
            Bound?.Invoke(Entry);
        }
    }
    // The Mod tab lists these in this order, with a heading above each group.
    internal static readonly Counter[] Counters =
    {
        new() { Id = "Profile", Section = "L", Group = "l", Name = "profile", Switch = true, Default = 1, Min = 0, Max = 1,
            Bound = e => Profile.Setting = e },
        new() { Id = "Max criminal judgements", Section = "Kiyomi Takada", Group = "takada", Name = "criminals", Default = 5, Min = 0, Max = 8, // 8 = the game's per-day criminal cap for Kira
            Bound = e => TakadaScrap.MaxCriminals = e },
        new() { Id = "Max investigator judgements", Section = "Kiyomi Takada", Group = "takada", Name = "players", Default = 1, Min = 0, Max = 5,
            Bound = e => TakadaScrap.MaxPlayers = e },
        new() { Id = "Conceal carry level", Section = "Mello", Group = "mello", Name = "level", Default = MelloConcealCarry.DefaultLevel, Min = 1, Max = 99, // a team wins at 100
            Bound = e => MelloConcealCarry.LevelSetting = e },
        new() { Id = "Gunshot testimony", Section = "Mello", Group = "mello", Name = "gunshot", Switch = true, Default = 1, Min = 0, Max = 1,
            Bound = e => MelloGunshotPatch.Setting = e },
    };

    // Once a second, in a private room.
    internal static void Sync()
    {
        if (ShinigamiBehaviour.Offline || !ShinigamiBehaviour.InPrivateRoom) return;
        PhotonHashtable changes = null;
        foreach (var role in CustomRole.All.Where(r => !r.IsUpgrade)) // upgrades have no setting (always on)
        {
            var shared = Net.Get(Key(role));
            if (PhotonNetwork.IsMasterClient)
            {
                if (shared == role.Mode.ToString()) continue;
                changes ??= new PhotonHashtable();
                Net.Put(changes, Key(role), role.Mode.ToString());
            }
            else if (shared != null && Parse(shared) != role.Mode)
            {
                Plugin.Logger.LogInfo($"Room settings: {role.Name} is {Parse(shared)} in this room (was {role.Mode})");
                role.Mode = Parse(shared);
            }
        }
        foreach (var c in Counters)
        {
            var shared = Net.Get(c.Key);
            if (PhotonNetwork.IsMasterClient)
            {
                if (shared == c.Value.ToString()) continue;
                changes ??= new PhotonHashtable();
                Net.Put(changes, c.Key, c.Value.ToString());
            }
            else if (int.TryParse(shared, out var v) && v != c.Value)
            {
                Plugin.Logger.LogInfo($"Room settings: {c.Title} is {v} in this room (was {c.Value})");
                c.Value = v;
            }
        }
        if (changes != null) Net.Send(changes);
    }

    // ---- Rows on the room settings screens ----
    // Each row reuses the game's Mello row (None / One / Random) under a made-up button id, with its value going to the config.
    const int FirstId = 200;
    internal static List<CustomRole> RowRoles => CustomRole.All.Where(r => r.NoCard).ToList();
    internal static ERoomCreateItemButtonID IdFor(CustomRole r) => (ERoomCreateItemButtonID)(FirstId + RowRoles.IndexOf(r));
    internal static bool IsRow(ERoomCreateItemButtonID id) => (int)id >= FirstId;
    const int FirstCounterId = 240; // after the role rows
    static Counter CounterFor(ERoomCreateItemButtonID id) => (int)id >= FirstCounterId && (int)id - FirstCounterId < Counters.Length ? Counters[(int)id - FirstCounterId] : null;
    internal static ERoomCreateItemButtonID IdFor(Counter c) => (ERoomCreateItemButtonID)(FirstCounterId + System.Array.IndexOf(Counters, c));
    static readonly List<Il2CppSystem.Object> kept = new(); // our rows, kept alive so a game row can never reuse their address
    static readonly Dictionary<System.IntPtr, Counter> counterRows = new();
    internal static Counter RowCounter(Il2CppSystem.Object item) => item != null && counterRows.TryGetValue(item.Pointer, out var c) ? c : null;
    static CustomRole RoleFor(ERoomCreateItemButtonID id) => (int)id >= FirstId && (int)id - FirstId < RowRoles.Count ? RowRoles[(int)id - FirstId] : null;
    // shortcut: rows are never forgotten (a few per opened window); fine for a session, prune if it ever matters.
    static readonly Dictionary<System.IntPtr, CustomRole> rows = new();
    internal static CustomRole RowRole(Il2CppSystem.Object item) => item != null && rows.TryGetValue(item.Pointer, out var r) ? r : null;

    // A room's details (what players in the lobby can open) are one long list without tabs: our rows go at its end.
    internal static void AddRows(ref Il2CppStructArray<ERoomCreateItemButtonID> items)
    {
        if (items == null || !items.Contains(ERoomCreateItemButtonID.NPCKillLimit)) return; // called twice: only the detailed list
        items = items.Concat(RowRoles.Select(IdFor)).Concat(Counters.Select(IdFor)).ToArray();
    }

    static readonly HashSet<System.IntPtr> flatRows = new(); // rows in that list: no headings, so the title names the role
    internal static string TitleKey(Il2CppSystem.Object row, Counter c) => TextPrefix + (flatRows.Contains(row.Pointer) ? "Flat:" : "Title:") + c.Id;

    internal static IRoomCreateItem NewRow(ERoomCreateItemButtonID id, bool flat = false)
    {
        if (CounterFor(id) is { } c)
        {
            var counter = new RoomCreateItem_NPCKillLimit(); // the game's own number row, under our id
            kept.Add(counter);
            counterRows[counter.Pointer] = c;
            if (flat) flatRows.Add(counter.Pointer);
            return counter.Cast<IRoomCreateItem>();
        }
        var role = RoleFor(id);
        if (role == null) return null;
        var row = new RoomCreateItem_TerroristMode();
        kept.Add(row);
        rows[row.Pointer] = role;
        return row.Cast<IRoomCreateItem>();
    }

    // Texts for the keys our rows, headings and tab report.
    const string TextPrefix = "ExtraPages_";
    internal static string TitleKey(CustomRole r) => TextPrefix + "Title:" + r.Id;
    internal static string DetailKey(CustomRole r) => TextPrefix + "Detail:" + r.Id;
    internal static string DetailKey(Counter c) => TextPrefix + "Detail:" + c.Id;
    internal static string LangKey(string key) => TextPrefix + "Lang:" + key; // a line of assets/lang
    internal static string Text(string key)
    {
        if (key == null || !key.StartsWith(TextPrefix)) return null;
        if (key.StartsWith(LangKey(""))) return Lang.T(key[LangKey("").Length..]);
        foreach (var c in Counters)
        {
            if (key == TextPrefix + "Title:" + c.Id) return c.Title;
            if (key == TextPrefix + "Flat:" + c.Id) return $"{c.Section}: {c.Title}";
            if (key == DetailKey(c)) return c.Detail;
        }
        var role = CustomRole.All.FirstOrDefault(r => key == TitleKey(r) || key == DetailKey(r));
        if (role == null) return null;
        return key == TitleKey(role) ? role.Title : $"{role.Description}\n{Lang.T("settings.modes")}";
    }
}

[HarmonyPatch]
static class RoomRoleRowsPatch
{
    [HarmonyPrefix, HarmonyPatch(typeof(RoomDetailWindow), nameof(RoomDetailWindow.AddItems))]
    static void RoomDetails(ref Il2CppStructArray<ERoomCreateItemButtonID> itemButtons)
    {
        try { RoomRoleSettings.AddRows(ref itemButtons); }
        catch (System.Exception e) { Plugin.Logger.LogError($"Room settings rows failed: {e}"); }
    }

    // Where the screens make a row's logic from its button id: a room's details, then the settings window (which caches them by id).
    [HarmonyPrefix, HarmonyPatch(typeof(RoomCreateUtils), nameof(RoomCreateUtils.CreateRoomCreateItemProcessing))]
    static bool Create(ERoomCreateItemButtonID buttonID, ref IRoomCreateItem __result) => (__result = RoomRoleSettings.NewRow(buttonID, flat: true)) == null;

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

// The settings window (rooms and Training) gets a Mod tab after the game's own, and the mod roles under the Role tab's own two
// headings. Training gets a Role tab too, so both look the same. Not for a public room: the mod is off there.
[HarmonyPatch]
static class ModTabPatch
{
    const HeaderCategory Mod = (HeaderCategory)4; // after the game's last one
    // Not the game's Role: its rows do nothing in Training, which always picks those roles itself (TrainingSelectUI.StartTraining).
    const HeaderCategory TrainingRole = (HeaderCategory)5;
    static bool on; // the open window has our tab

    [HarmonyPrefix, HarmonyPatch(typeof(RoomCreateWindowDetailUI), nameof(RoomCreateWindowDetailUI.Show))]
    static void Opening(RoomCreateWindowDetailUI __instance) => on = __instance.IsForTraining ||
        (__instance.targetBasicRoomSettings is { } room ? room.AccessAuthority == ERoomAccessAuthority.Private : ShinigamiBehaviour.InPrivateRoom);

    [HarmonyPostfix, HarmonyPatch(typeof(RoomCreateDetailHeader), nameof(RoomCreateDetailHeader.SetupItem))]
    static void AddTabs(RoomCreateDetailHeader __instance, bool isTraining)
    {
        if (!on) return;
        if (isTraining)
        {
            var roles = __instance.GetFreeTabButton();
            roles.SetCategory(HeaderCategory.Role); // for its name
            roles.Category = TrainingRole;
            roles.Show();
        }
        var tab = __instance.GetFreeTabButton();
        tab.SetCategory(Mod);
        tab.tabNameKey = RoomRoleSettings.LangKey("settings.tab");
        tab.RefreshName();
        tab.Show();
        // Training's bar is sized for three tabs. A room's is already the full width, which its tabs share.
        var bar = __instance.RectTransform;
        if (bar != null) bar.sizeDelta = new Vector2(__instance.MainSizeX, bar.sizeDelta.y);
    }

    // The game clears the list for a tab it doesn't know and adds nothing, so we only fill it.
    [HarmonyPostfix, HarmonyPatch(typeof(RoomCreateWindowDetailUI), nameof(RoomCreateWindowDetailUI.ChangeCurrentTab))]
    static void Fill(RoomCreateWindowDetailUI __instance, HeaderCategory category)
    {
        if (!on) return;
        try
        {
            if (category is HeaderCategory.Role or TrainingRole)
            {
                Heading(__instance, RoomRoleSettings.LangKey("settings.roles"));
                __instance.AddItems(RoomRoleSettings.RowRoles.Select(RoomRoleSettings.IdFor).ToArray());
            }
            if (category != Mod) return;
            foreach (var group in RoomRoleSettings.Counters.GroupBy(c => c.Group))
            {
                Heading(__instance, RoomRoleSettings.LangKey("settings." + group.Key));
                __instance.AddItems(group.Select(RoomRoleSettings.IdFor).ToArray());
            }
        }
        catch (System.Exception e) { Plugin.Logger.LogError($"Mod tab failed: {e}"); }
    }

    // Same steps as the game's AddCaption, which only knows its own two headings.
    static void Heading(RoomCreateWindowDetailUI window, string key)
    {
        var heading = window.GetFreeCaption();
        heading.Setup(key);
        heading.Show();
        heading.transform.SetAsLastSibling();
    }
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
        if (RoomRoleSettings.RowRole(__instance) != null) __result = RoomRoleSettings.Label((RoleMode)(int)terroristMode);
    }

    [HarmonyPrefix, HarmonyPatch(nameof(RoomCreateItem_TerroristMode.OnCounterChange))]
    static bool Change(RoomCreateItem_TerroristMode __instance, int newValue)
    {
        if (RoomRoleSettings.RowRole(__instance) is not { } r) return true;
        __instance.selectionIndex = newValue;
        // Only the host's setting counts in a room; anyone else's is overwritten by the next sync anyway.
        if (Net.Host) r.Mode = (RoleMode)newValue;
        Plugin.Logger.LogInfo($"Room settings: {r.Name} set to {(RoleMode)newValue}");
        return false;
    }
}

// The reused NPC kill limit row, when it is one of ours: our title, range and value, and changes go to our setting.
[HarmonyPatch(typeof(RoomCreateItem_NPCKillLimit))]
static class RoomCounterRowPatch
{
    [HarmonyPostfix, HarmonyPatch(nameof(RoomCreateItem_NPCKillLimit.ItemButtonID), MethodType.Getter)]
    static void Id(RoomCreateItem_NPCKillLimit __instance, ref ERoomCreateItemButtonID __result)
    {
        if (RoomRoleSettings.RowCounter(__instance) is { } c) __result = RoomRoleSettings.IdFor(c);
    }

    [HarmonyPostfix, HarmonyPatch(nameof(RoomCreateItem_NPCKillLimit.TitleKey), MethodType.Getter)]
    static void Title(RoomCreateItem_NPCKillLimit __instance, ref string __result)
    {
        if (RoomRoleSettings.RowCounter(__instance) is { } c) __result = RoomRoleSettings.TitleKey(__instance, c);
    }

    [HarmonyPostfix, HarmonyPatch(nameof(RoomCreateItem_NPCKillLimit.DetailKey), MethodType.Getter)]
    static void Detail(RoomCreateItem_NPCKillLimit __instance, ref string __result)
    {
        if (RoomRoleSettings.RowCounter(__instance) is { } c) __result = RoomRoleSettings.DetailKey(c);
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
        if (Net.Host) c.Value = newValue;
        Plugin.Logger.LogInfo($"Room settings: {c.Title} set to {newValue}");
        return false;
    }
}

// An on/off setting reads Enabled / Disabled instead of 1 / 0. Its own class: the method belongs to every number row.
[HarmonyPatch(typeof(RoomCreateItem_CounterBase), nameof(RoomCreateItem_CounterBase.GetValueString))]
static class RoomSwitchRowPatch
{
    static void Postfix(RoomCreateItem_CounterBase __instance, ref string __result)
    {
        if (RoomRoleSettings.RowCounter(__instance) is { Switch: true }) __result = RoomRoleSettings.Label(__instance.currentValue == 0 ? RoleMode.Disabled : RoleMode.Enabled);
    }
}
