using System;
using System.Collections.Generic;
using System.Linq;
using Game;
using Photon.Pun;
using TMPro;
using UI;
using UnityEngine;
using PhotonHashtable = ExitGames.Client.Photon.Hashtable;

namespace ExtraPages;

// A mod role. The roles themselves are listed in Roles.cs; this class does everything they share:
// - a card in the Training menu and in multiplayer role selection, cloned from the base role's card
// - a Disabled / Enabled / Random line in the [Roles] settings, also a row in the room settings (see RoomRoleSettings)
// - handing the role out (the host picks one player per match and shares it as a room property)
// - showing its name instead of the base role's (name tag, intro text)
// - giving its abilities to whoever has it
// Underneath, the player plays the base role, so the game's own rules and networking are unchanged.
class CustomRole
{
    public string Name; // English: the settings file and the hints file go by it. Players see Title.
    public object[] DescriptionArgs = System.Array.Empty<object>(); // fills {0}... in its description text
    // Config key and network id; defaults to Name. Set it when Name has characters a config key can't take (an apostrophe
    // stops the whole mod loading).
    public string Key;
    internal string Id => Key ?? Name;
    // Its texts in assets/lang: "<Id without spaces or apostrophes>.name" and ".desc".
    internal string TextKey => Id.Replace(" ", "").Replace("'", "");
    internal string Title => Lang.T(TextKey + ".name");
    internal string Description => Lang.T(TextKey + ".desc", DescriptionArgs);
    public EPlayerRoleDetail BaseRole;
    public List<Ability> Abilities = new();         // shown to the player who has the role
    // Set to change one of the game's own roles instead: every player of these roles has it. No card, no handing out, no renaming.
    public EPlayerRoleDetail[] Upgrades = null; // "= null": no role uses it right now, which made the build warn
    internal bool IsUpgrade => Upgrades != null;
    // No card: the host gives it to one random player of the base role each match (role selection doesn't apply).
    public bool NoCard;
    public bool InTraining = false; // a NoCard role that still gets a Training card, for testing ("= false": the build warns while no role sets it)
    internal static IEnumerable<CustomRole> Cards => Active.Where(r => !r.IsUpgrade && !r.NoCard); // roles with a card
    internal static IEnumerable<CustomRole> TrainingCards => Active.Where(r => !r.IsUpgrade && (!r.NoCard || r.InTraining));
    internal static IEnumerable<CustomRole> HandedOut => Active.Where(r => !r.IsUpgrade);         // one player per match

    internal BepInEx.Configuration.ConfigEntry<string> Setting; // bound in Plugin.Load; older configs say true/false
    internal RoleMode Mode
    {
        get => RoomRoleSettings.Parse(Setting?.Value);
        set { if (Setting != null) Setting.Value = value.ToString(); }
    }
    internal static readonly List<CustomRole> All = new();
    internal bool IsOn => Mode != RoleMode.Disabled;
    // Random: the host rolls once per match whether the role is handed out at all (upgrades just count as on).
    bool? rolledIn;
    bool InThisMatch => Mode != RoleMode.Random || (rolledIn ??= Rng.NextDouble() < 0.5);
    // Our own random: Unity's may be reseeded by the game (spawn seeds), which made the picks repeat from match to match.
    static readonly System.Random Rng = new();
    // Roles in a fresh order each time, so the first in Roles.cs doesn't always get first pick of the players.
    static List<CustomRole> Shuffled(IEnumerable<CustomRole> roles) => roles.OrderBy(_ => Rng.Next()).ToList();
    internal static IEnumerable<CustomRole> Active => All.Where(r => r.IsOn);

    // Called by the entries in Roles.cs.
    internal static CustomRole Add(CustomRole role)
    {
        All.Add(role);
        foreach (var a in role.Abilities)
        {
            a.CanUse ??= me => !me.IsDead; // default: anyone alive who has the role
            var extra = a.CanUse;
            a.CanUse = me => role.Has(me) && extra(me);
            a.Id = role.Name + "/" + a.Name;
            Ability.All.Add(a);
        }
        return role;
    }

    // ---- Who has it this match ----
    internal int ActorId = -1; // kept current once a second by RefreshAll
    internal bool Has(PlayerMovement p) => p != null && (IsUpgrade ? IsOn && Upgrades.Contains(p.RoleDetail) : ActorId >= 0 && p.ActorID == ActorId);
    // The role whose name the player shows; none once they play another role (e.g. promoted to N), so the game's name shows.
    internal static CustomRole Of(PlayerMovement p) => All.FirstOrDefault(r => !r.IsUpgrade && r.Has(p) && p.RoleDetail == r.BaseRole);
    string HolderKey => "mod_holder:" + Id; // room property: actor number of the player who has it

    int RoomHolder()
    {
        if (!PhotonNetwork.InRoom) return -1;
        Il2CppSystem.Object key = HolderKey;
        var props = PhotonNetwork.CurrentRoom.CustomProperties;
        return props.ContainsKey(key) && int.TryParse(props[key]?.ToString(), out var id) ? id : -1;
    }

    // Direct check for the local player, usable before RefreshAll has run (the intro plays right at match start).
    // Training has no Photon players: there you have the role whose card you picked.
    internal static CustomRole Local() => ShinigamiBehaviour.Offline
        ? (TrainingCard.TrainingRole is { IsOn: true } r ? r : HandedOut.FirstOrDefault(n => n.NoCard && ShinigamiBehaviour.Me != null && n.offlinePick == ShinigamiBehaviour.Me.ActorID))
        : HandedOut.FirstOrDefault(r => r.RoomHolder() == (PhotonNetwork.LocalPlayer?.ActorNumber ?? -2));

    // Once a second during a match, from ShinigamiBehaviour.
    internal static void RefreshAll(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppArrayBase<PlayerMovement> players, PlayerMovement me)
    {
        pickedAtStart = false; // the match is on: from here on ResetMatch may clear its picks when it ends
        if (!ShinigamiBehaviour.Offline && PhotonNetwork.IsMasterClient)
            foreach (var role in Shuffled(HandedOut)) role.AssignIfNeeded(players);
        foreach (var role in All) role.ActorId = role.HolderNow(players, me);
    }

    // Who has it right now. Also usable before RefreshAll has run (the start-of-match intro asks for it).
    internal int HolderNow(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppArrayBase<PlayerMovement> players, PlayerMovement me) =>
        !IsOn ? -1
        : ShinigamiBehaviour.Offline ? (TrainingCard.TrainingRole == this && me != null ? me.ActorID : NoCard ? PickOffline(players) : -1)
        : RoomHolder();

    internal static void ClearAll() { foreach (var r in All) r.ActorId = -1; }

    // Training: a no-card role goes to a random player of its base role, dummies included, so it can be tested alone.
    int offlinePick = -1;
    bool offlineForced; // set by ForceOffline: kept whatever role that dummy ends up with
    // Training: hands it to this actor now and keeps it there (used before the dummies have roles; see NaomiRayeIntro).
    internal void ForceOffline(int actor)
    {
        offlinePick = actor; offlineForced = true;
        Plugin.Logger.LogInfo($"{Name} goes to actor {actor} (training, set before the intro)");
    }
    int PickOffline(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppArrayBase<PlayerMovement> players)
    {
        if (players.Any(p => p.ActorID == offlinePick && (offlineForced || p.RoleDetail == BaseRole || p.ActorID == Successor.Promoted))) return offlinePick; // keeps it when promoted to L
        if (!InThisMatch) return offlinePick = -1;
        var pool = players.Where(p => p.RoleDetail == BaseRole && !p.IsDead && !(p.IsMyPlayer && TrainingCard.TrainingRole != null) && All.All(r => r == this || (r.ActorId != p.ActorID && r.offlinePick != p.ActorID))).ToList();
        offlinePick = pool.Count == 0 ? -1 : pool[Rng.Next(pool.Count)].ActorID;
        if (offlinePick >= 0) Plugin.Logger.LogInfo($"{Name} goes to {pool.First(p => p.ActorID == offlinePick).GetPlayerName(false, false)}, actor {offlinePick} (training)");
        return offlinePick;
    }

    // Between matches.
    // The host also clears the holders, or last match's holder keeps the role (and a Random role never rolls out).
    internal static void ResetMatch()
    {
        if (pickedAtStart) return; // between the host's start-of-game picks and the match itself: keep them
        foreach (var r in All) { r.offlinePick = r.pendingPick = -1; r.offlineForced = false; r.rolledIn = null; }
        if (ShinigamiBehaviour.Offline || !PhotonNetwork.IsMasterClient) return;
        PhotonHashtable props = null;
        foreach (var r in All.Where(r => r.RoomHolder() >= 0))
        {
            props ??= new PhotonHashtable();
            Il2CppSystem.Object key = r.HolderKey;
            props[key] = null; // null removes the property
        }
        if (props != null) PhotonNetwork.CurrentRoom.SetCustomProperties(props, null, null);
    }

    // Host, as it starts the game (still in the lobby; MatchmakerObject.StartPlayGame): every role is handed out now, from the
    // base roles the game has already put in each player's properties, so the room property reaches every PC before its
    // start-of-match intro (which can then show the role, e.g. Naomi and Raye together). Players who aren't found here
    // are still covered by AssignIfNeeded once the match runs.
    static bool pickedAtStart;
    internal static void AssignAtStart()
    {
        if (ShinigamiBehaviour.Offline || !PhotonNetwork.IsMasterClient || !ShinigamiBehaviour.InPrivateRoom) return;
        pickedAtStart = false;
        ResetMatch(); // a fresh roll and fresh holders for this match (also after a failed start)
        var net = GRNetwork.NetworkManager.GetPlayerList()?.ToArray() ?? new GRNetwork.IPlayer[0];
        var bases = new Dictionary<int, EPlayerRoleDetail>(); // actor number -> base role
        foreach (var p in PhotonNetwork.PlayerList)
        {
            var ip = net.FirstOrDefault(i => i.UserId == p.UserId);
            if (int.TryParse(ip?.GetCustomProperty(GRNetwork.ENetworkProperties.RoleDetailPropertyName)?.ToString(), out var d))
                bases[p.ActorNumber] = (EPlayerRoleDetail)d;
        }
        var taken = new HashSet<int>();
        var props = new PhotonHashtable();
        foreach (var role in Shuffled(HandedOut))
        {
            if (!role.InThisMatch) continue;
            var pool = bases.Where(b => b.Value == role.BaseRole && !taken.Contains(b.Key)
                                        && (role.NoCard || !RoleSelectionOn || Wished(b.Key, role))).Select(b => b.Key).ToList();
            if (pool.Count == 0) continue;
            var pick = role.pendingPick = pool[Rng.Next(pool.Count)];
            taken.Add(pick);
            Il2CppSystem.Object key = role.HolderKey;
            Il2CppSystem.Object value = pick.ToString();
            props[key] = value;
            Plugin.Logger.LogInfo($"{role.Name} goes to actor {pick} (at game start)");
        }
        Plugin.Logger.LogInfo($"Roles at game start: {bases.Count} players' base roles read");
        if (props.Count > 0) PhotonNetwork.CurrentRoom.SetCustomProperties(props, null, null);
        pickedAtStart = true;
    }

    // The host's own last pick: the room property only arrives a moment later, and until then another role must not take that player.
    int pendingPick = -1;

    // Host only: keep one player per role. With role selection on, only someone who picked the card can get it;
    // with random roles, any (human, living) player of the base role. A player never gets two mod roles.
    void AssignIfNeeded(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppArrayBase<PlayerMovement> players)
    {
        var current = RoomHolder() is >= 0 and var held ? held : pendingPick;
        if (players.Any(p => p.ActorID == current && (p.RoleDetail == BaseRole || p.ActorID == Successor.Promoted))) return; // keeps it when promoted to L
        if (!InThisMatch) return;
        var taken = All.Where(r => r != this).Select(r => r.RoomHolder() is >= 0 and var h ? h : r.pendingPick).ToHashSet();
        var pool = players.Where(p => p.RoleDetail == BaseRole && !p.IsDead && !p.isNPC && !p.IsDummy && !taken.Contains(p.ActorID)
                                      && (NoCard || !RoleSelectionOn || Wished(p.ActorID, this))).ToList();
        if (pool.Count == 0) return;

        var pick = pendingPick = pool[Rng.Next(pool.Count)].ActorID;
        Plugin.Logger.LogInfo($"{Name} goes to actor {pick} ({(!NoCard && RoleSelectionOn ? "picked the card" :$"random {BaseRole}")})");
        var props = new PhotonHashtable();
        Il2CppSystem.Object key = HolderKey;
        Il2CppSystem.Object value = pick.ToString(); // stored as a string: simplest to box across the IL2CPP boundary
        props[key] = value;
        PhotonNetwork.CurrentRoom.SetCustomProperties(props, null, null);
    }

    // ---- Name: the role's name in place of the base role's ----
    // Swaps only the plain base-role name inside the game's colored text, so the team color survives.
    // Revealed with a role that isn't theirs (the game's "FakeRevealedRole" name, e.g. a Kira Follower faking evidence).
    internal static bool ShowsFakeRole(PlayerMovement p) => p.IsRoleRevealed && p.RevealedRoleDetail != p.RoleDetail;
    // Revealed by evidence: the evidence clears their side, so everyone sees the base role ("Investigator"). The mod name
    // stays for whoever knew it already: themselves, a partner (Naomi <-> Raye) and anyone who saw it with the eyes.
    internal static bool HideModName(PlayerMovement p) =>
        p.IsRoleRevealed && !p.IsMyPlayer && !NameLabelPatch.Known.Contains(p.ActorID) && !NameLabelPatch.Revealed.Contains(p.ActorID);

    internal string Rename(string colored)
    {
        var plain = RoleNameUtils.GetRoleNameByRoleDetail(BaseRole, true);
        return string.IsNullOrEmpty(plain) || !colored.Contains(plain) ? Title : colored.Replace(plain, Title);
    }

    // ---- Multiplayer: which role each player picked in role selection (a Photon player property) ----
    const string WishKey = "mod_role";

    internal static void SetMyWish(CustomRole role)
    {
        if (!PhotonNetwork.InRoom || !ShinigamiBehaviour.InPrivateRoom) return;
        var props = new PhotonHashtable();
        Il2CppSystem.Object key = WishKey;
        Il2CppSystem.Object value = role?.Id ?? "";
        props[key] = value;
        PhotonNetwork.LocalPlayer.SetCustomProperties(props, null, null);
        Plugin.Logger.LogInfo($"Role selection: picked {role?.Name ?? "a normal role"}");
    }

    internal static bool Wished(int actorNumber, CustomRole role)
    {
        var player = PhotonNetwork.PlayerList.FirstOrDefault(p => p.ActorNumber == actorNumber);
        if (player == null) return false;
        Il2CppSystem.Object key = WishKey;
        return player.CustomProperties.ContainsKey(key) && player.CustomProperties[key]?.ToString() == role.Id;
    }

    // "Select" mode: players pick roles, so a mod role goes only to someone who picked its card.
    // "Skip" mode (random roles): it goes to a random player of its base role.
    internal static bool RoleSelectionOn =>
        InGameSettings.IsInstanced && InGameSettings.Instance.RoleSelectionMode == LunaOutGame.ERoleSelectionMode.Select;

    // ---- Cards (shared by the Training menu and multiplayer role selection) ----

    // Copies the base role's card and description panel, with this role's texts.
    internal (SelectRoleButton card, SelectRoleDescription desc) CloneCard(SelectRolePairObject pair, Action<ButtonBase> onSelected)
    {
        var src = pair.Button;
        var card = UnityEngine.Object.Instantiate(src.gameObject, src.transform.parent).GetComponent<SelectRoleButton>();
        card.name = Name + " Card";
        card.transform.SetSiblingIndex(src.transform.GetSiblingIndex() + 1);
        card.Initialize(false);
        card.Setup(new SelectRoleButtonData(src.AssignRoleData, false, 1));
        // Instantiate copies only serialized fields; the runtime "can be clicked" flags must be set again.
        card.SetInteractAll();
        card.SetInteractable(true);
        card.SetInteractByMenu(true);
        card.SetNavigatable(true);
        card.ChangeState(SelectRoleButtonState.Decidable);
        card.interactable = true;
        TrainingCard.StripLocalizers(card.gameObject); // or the game renames it back to the base role
        card.SetEventOnSelectedCallback(onSelected);
        if (card.roleNameText != null) card.roleNameText.text = Title;

        SelectRoleDescription desc = null;
        if (pair.Description != null)
        {
            desc = UnityEngine.Object.Instantiate(pair.Description.gameObject, pair.Description.transform.parent).GetComponent<SelectRoleDescription>();
            desc.name = Name + " Description";
            TrainingCard.StripLocalizers(desc.gameObject);
            desc.gameObject.SetActive(false);
            var plain = RoleNameUtils.GetRoleNameByRoleDetail(BaseRole, true);
            var texts = desc.GetComponentsInChildren<TextMeshProUGUI>(true).ToArray();
            foreach (var t in texts.Where(t => !string.IsNullOrEmpty(plain) && t.text.Contains(plain))) t.text = t.text.Replace(plain, Title);
            var body = texts.OrderByDescending(t => t.text.Length).FirstOrDefault(); // longest text = the explanation
            if (body != null && body.text.Length > 40) body.text = Description;
        }
        return (card, desc);
    }

    // Base role's card in a menu's card list (not the "random" card).
    internal SelectRolePairObject FindBasePair(Il2CppSystem.Collections.Generic.List<SelectRolePairObject> pairs) =>
        pairs.ToArray().FirstOrDefault(p => p.RoleType == BaseRole && !p.IsRandom);
}

// The host hands mod roles out as the game starts, before anyone's intro plays (see CustomRole.AssignAtStart).
[HarmonyLib.HarmonyPatch(typeof(LunaOutGame.MatchmakerObject), nameof(LunaOutGame.MatchmakerObject.StartPlayGame))]
static class RolesAtStartPatch
{
    static void Postfix()
    {
        try { CustomRole.AssignAtStart(); }
        catch (Exception e) { Plugin.Logger.LogError($"Roles at game start failed: {e}"); }
    }
}
