using System.Linq;
using Photon.Pun;
using UnityEngine;
using PhotonHashtable = ExitGames.Client.Photon.Hashtable;

namespace ExtraPages;

// Every modded player shares their Extra Pages version as a Photon player property (private rooms only).
// While in a room's lobby, a line at the top of the screen shows whether everyone has the same version.
static class VersionCheck
{
    const string PropKey = "mod_extrapages";
    static string status = "";
    static bool allMatch;

    // Once a second, from ShinigamiBehaviour.
    internal static void Refresh(bool inMatch)
    {
        status = "";
        if (ShinigamiBehaviour.Offline || !PhotonNetwork.InRoom || !ShinigamiBehaviour.InPrivateRoom) return;

        var me = PhotonNetwork.LocalPlayer;
        if (VersionOf(me) != Plugin.Version)
        {
            var props = new PhotonHashtable();
            Il2CppSystem.Object key = PropKey;
            Il2CppSystem.Object value = Plugin.Version;
            props[key] = value;
            me.SetCustomProperties(props, null, null);
        }
        if (inMatch) return; // only shown in the room's lobby, not during a match

        var players = PhotonNetwork.PlayerList.ToArray();
        var missing = players.Where(p => VersionOf(p) == null && !p.IsLocal).Select(p => p.NickName).ToList();
        var different = players.Where(p => VersionOf(p) is { } v && v != Plugin.Version).Select(p => $"{p.NickName} ({VersionOf(p)})").ToList();
        allMatch = missing.Count == 0 && different.Count == 0;
        status = allMatch
            ? Lang.T("version.all_match", Plugin.Version, players.Length)
            : Lang.T("version.problems", Plugin.Version, string.Join("   ",
                new[] { missing.Count > 0 ? Lang.T("version.no_mod", string.Join(", ", missing)) : null,
                        different.Count > 0 ? Lang.T("version.different", string.Join(", ", different)) : null }.Where(s => s != null)));
    }

    static string VersionOf(Photon.Realtime.Player p)
    {
        Il2CppSystem.Object key = PropKey;
        return p.CustomProperties.ContainsKey(key) ? p.CustomProperties[key]?.ToString() : null;
    }

    static GUIStyle style;
    internal static void Draw()
    {
        if (status == "") return;
        style ??= new GUIStyle { fontSize = 18, alignment = TextAnchor.UpperCenter }; // made once: OnGUI runs several times a frame
        style.normal.textColor = allMatch ? new Color(0.6f, 1f, 0.6f) : new Color(1f, 0.45f, 0.4f);
        GUI.Label(new Rect(0, 8, Screen.width, 30), status, style);
    }
}
