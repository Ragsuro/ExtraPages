using System.Linq;
using Photon.Pun;
using UnityEngine;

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
        if (ShinigamiBehaviour.Offline || !PhotonNetwork.InRoom) return;

        var me = PhotonNetwork.LocalPlayer;
        if (!ShinigamiBehaviour.InPrivateRoom)
        {
            // Photon keeps player properties from one room to the next: take ours back (ExtraCharacter does its own).
            foreach (var key in new[] { PropKey, CustomRole.WishKey }) if (Net.Get(me, key) != null) Net.SetMine(key, null);
            allMatch = false;
            if (!inMatch && ShinigamiBehaviour.RoomIsPrivate) status = Lang.T("version.host_no_mod"); // or friends wonder why nothing works
            return;
        }
        if (VersionOf(me) != Plugin.Version) Net.SetMine(PropKey, Plugin.Version);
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

    internal static string VersionOf(Photon.Realtime.Player p) => Net.Get(p, PropKey);

    static GUIStyle style;
    internal static void Draw()
    {
        if (status == "") return;
        style ??= new GUIStyle { fontSize = 18, alignment = TextAnchor.UpperCenter }; // made once: OnGUI runs several times a frame
        style.normal.textColor = allMatch ? new Color(0.6f, 1f, 0.6f) : new Color(1f, 0.45f, 0.4f);
        GUI.Label(new Rect(0, 8, Screen.width, 30), status, style);
    }
}
