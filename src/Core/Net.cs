using System.Collections.Generic;
using Photon.Pun;
using Photon.Realtime;
using PhotonHashtable = ExitGames.Client.Photon.Hashtable;

namespace ExtraPages;

// Who is in charge, and the mod's shared values: "mod_*" Photon custom properties, on the room (the match) or on a player.
// Always stored as text, the simplest thing to pass to the game's IL2CPP side.
static class Net
{
    static readonly Dictionary<string, string> training = new(); // Training has no room: its "room" values live here

    // The PC that runs the match: the room's host, or this PC in Training.
    internal static bool Host => ShinigamiBehaviour.Offline || PhotonNetwork.IsMasterClient;
    // The same, but never in Training.
    internal static bool RoomHost => !ShinigamiBehaviour.Offline && PhotonNetwork.IsMasterClient;

    // ---- Room values ----
    internal static string Get(string key) =>
        ShinigamiBehaviour.Offline ? training.GetValueOrDefault(key) : Read(PhotonNetwork.CurrentRoom.CustomProperties, key);

    // null removes the value. In a room it only arrives a moment later, on this PC too.
    internal static void Set(string key, string value)
    {
        if (ShinigamiBehaviour.Offline) { if (value == null) training.Remove(key); else training[key] = value; return; }
        var props = new PhotonHashtable();
        Put(props, key, value);
        Send(props);
    }

    // ActorIDs (see Players.Photon): -1 = nobody.
    internal static int GetId(string key) => int.TryParse(Get(key), out var id) ? id : -1;
    internal static void SetId(string key, int id) => Set(key, id < 0 ? null : id.ToString());

    // Between matches: the host removes what the last match left.
    internal static void Clear(params string[] keys)
    {
        if (!Host) return;
        foreach (var key in keys) if (Get(key) != null) Set(key, null);
    }

    // Several room values in one message.
    internal static void Put(PhotonHashtable props, string key, string value)
    {
        Il2CppSystem.Object k = key;
        props[k] = value == null ? null : (Il2CppSystem.Object)value;
    }
    internal static void Send(PhotonHashtable props) => PhotonNetwork.CurrentRoom.SetCustomProperties(props, null, null);

    // ---- Player values ----
    internal static string Get(Player player, string key) => Read(player.CustomProperties, key);
    internal static void SetMine(string key, string value)
    {
        var props = new PhotonHashtable();
        Put(props, key, value);
        PhotonNetwork.LocalPlayer.SetCustomProperties(props, null, null);
    }

    static string Read(PhotonHashtable props, string key)
    {
        Il2CppSystem.Object k = key;
        return props.ContainsKey(k) ? props[k]?.ToString() : null;
    }
}
