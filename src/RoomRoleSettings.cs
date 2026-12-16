using System.Collections.Generic;
using System.Linq;
using Game;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using LunaOutGame;
using Photon.Pun;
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

    // Once a second, in a private room.
    internal static void Sync()
    {
        if (ShinigamiBehaviour.Offline || !ShinigamiBehaviour.InPrivateRoom) return;
        var props = PhotonNetwork.CurrentRoom.CustomProperties;
        PhotonHashtable changes = null;
        foreach (var role in CustomRole.All)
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
        if (changes != null) PhotonNetwork.CurrentRoom.SetCustomProperties(changes, null, null);
    }

    // ---- Rows on the room settings screens ----
    // Each row reuses the game's Mello row (None / One / Random) under a made-up button id, with its value going to the config.
    const int FirstId = 200;
    static List<CustomRole> RowRoles => CustomRole.All.Where(r => r.NoCard).ToList();
    internal static ERoomCreateItemButtonID IdFor(CustomRole r) => (ERoomCreateItemButtonID)(FirstId + RowRoles.IndexOf(r));
    internal static bool IsRow(ERoomCreateItemButtonID id) => (int)id >= FirstId;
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
        if (at < 0 || list.Any(i => (int)i >= FirstId)) return;
        list.InsertRange(at + 1, Enumerable.Range(0, RowRoles.Count).Select(i => (ERoomCreateItemButtonID)(FirstId + i)));
        items = new Il2CppStructArray<ERoomCreateItemButtonID>(list.ToArray());
    }

    internal static IRoomCreateItem NewRow(ERoomCreateItemButtonID id)
    {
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
