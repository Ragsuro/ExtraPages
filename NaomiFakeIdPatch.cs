using Game;
using HarmonyLib;
using Photon.Pun;
using PhotonHashtable = ExitGames.Client.Photon.Hashtable;

namespace ExtraPages;

// Naomi Misora's fake ID. The first ID taken from her is the fake: the first Death Note kill on her while her ID is out
// is cancelled (no death, no message) and the game gives her ID back, so her real ID can now be taken and written.
// While the fake is out her ID counts as stolen, so the game itself stops anyone taking it again.
// Every modded client runs the same check, so they all cancel the same kill.
[HarmonyPatch(typeof(PlayerMovement), nameof(PlayerMovement.KillPlayer))]
static class NaomiFakeIdPatch
{
    const string UsedKey = "mod_naomi_fake_used"; // room property, set by the host once the fake has been written
    static bool usedHere;                         // this client already cancelled the fake kill this match

    static bool Used()
    {
        if (usedHere) return true;
        if (ShinigamiBehaviour.Offline) return false;
        Il2CppSystem.Object key = UsedKey;
        return PhotonNetwork.CurrentRoom.CustomProperties.ContainsKey(key);
    }

    static bool Prefix(PlayerMovement __instance, EDeathType deathType)
    {
        // HeartAttack = a Death Note kill (seen in the ID probe log); other deaths go through as normal.
        if (deathType != EDeathType.HeartAttack || !ShinigamiBehaviour.InPrivateRoom) return true;
        if (!Roles.Naomi.Has(__instance) || !__instance.IsIDStolen || Used()) return true;

        usedHere = true;
        if (!ShinigamiBehaviour.Offline && PhotonNetwork.IsMasterClient) SetRoomUsed(true);
        __instance.ReturnStolenID();
        ShowFakeDeathToKira(__instance);
        Plugin.Logger.LogInfo($"Naomi: fake ID written for {__instance.CharacterName}; kill cancelled, ID returned");
        return false;
    }

    // Kira's team still gets the game's "player died" popup, so they believe the kill worked. Everyone else sees nothing.
    static void ShowFakeDeathToKira(PlayerMovement naomi)
    {
        var me = ShinigamiBehaviour.Me;
        if (me == null || me.RoleDetail is not (EPlayerRoleDetail.Killer or EPlayerRoleDetail.Killer_2 or EPlayerRoleDetail.KillerHelp or EPlayerRoleDetail.KillerHelp_2)) return;
        try
        {
            var notice = UnityEngine.Object.FindObjectOfType<NoticeInfo>();
            if (notice != null) notice.ShowDeadPlayer(naomi);
            Plugin.Logger.LogInfo($"Naomi: fake death popup shown to Kira's team ({(notice != null ? "ok" : "no NoticeInfo found")})");
        }
        catch (System.Exception e) { Plugin.Logger.LogError($"Naomi: fake death popup failed: {e.Message}"); }
    }

    static void SetRoomUsed(bool used)
    {
        var props = new PhotonHashtable();
        Il2CppSystem.Object key = UsedKey;
        props[key] = used ? (Il2CppSystem.Object)"1" : null; // null removes the property
        PhotonNetwork.CurrentRoom.SetCustomProperties(props, null, null);
    }

    // Between matches. The host clears the room flag for the next match.
    internal static void ResetMatch()
    {
        usedHere = false;
        if (!ShinigamiBehaviour.Offline && PhotonNetwork.IsMasterClient && Used()) SetRoomUsed(false);
    }
}
