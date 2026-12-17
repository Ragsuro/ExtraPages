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
    public string Name, Description;
    // Config key and network id; defaults to Name. Set it when Name has characters a config key can't take (an apostrophe
    // stops the whole mod loading).
    public string Key;
    internal string Id => Key ?? Name;
    public EPlayerRoleDetail BaseRole;
    public string IntroVerb = "You are";            // start-of-match intro: "<IntroVerb> <Name>"
    public List<Ability> Abilities = new();         // shown to the player who has the role
    // Set to change one of the game's own roles instead: every player of these roles has it. No card, no handing out, no renaming.
    public EPlayerRoleDetail[] Upgrades = null; // "= null": no role uses it right now, which made the build warn
    internal bool IsUpgrade => Upgrades != null;
    // No card: the host gives it to one random player of the base role each match (role selection doesn't apply).
    public bool NoCard;
    public bool InTraining; // a NoCard role that still gets a Training card, for testing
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
    bool InThisMatch => Mode != RoleMode.Random || (rolledIn ??= UnityEngine.Random.value < 0.5f);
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
        if (!ShinigamiBehaviour.Offline && PhotonNetwork.IsMasterClient)
            foreach (var role in HandedOut) role.AssignIfNeeded(players);
        foreach (var role in All)
            role.ActorId = !role.IsOn ? -1
                : ShinigamiBehaviour.Offline ? (TrainingCard.TrainingRole == role && me != null ? me.ActorID : role.NoCard ? role.PickOffline(players) : -1)
                : role.RoomHolder();
    }

    internal static void ClearAll() { foreach (var r in All) r.ActorId = -1; }

    // Training: a no-card role goes to a random player of its base role, dummies included, so it can be tested alone.
    int offlinePick = -1;
    int PickOffline(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppArrayBase<PlayerMovement> players)
    {
        if (players.Any(p => p.ActorID == offlinePick && (p.RoleDetail == BaseRole || p.ActorID == Successor.Promoted))) return offlinePick; // keeps it when promoted to L
        if (!InThisMatch) return offlinePick = -1;
        var pool = players.Where(p => p.RoleDetail == BaseRole && !p.IsDead && !(p.IsMyPlayer && TrainingCard.TrainingRole != null) && All.All(r => r == this || (r.ActorId != p.ActorID && r.offlinePick != p.ActorID))).ToList();
        offlinePick = pool.Count == 0 ? -1 : pool[UnityEngine.Random.Range(0, pool.Count)].ActorID;
        if (offlinePick >= 0) Plugin.Logger.LogInfo($"{Name} goes to {pool.First(p => p.ActorID == offlinePick).CharacterName}, actor {offlinePick} (training)");
        return offlinePick;
    }

    // Between matches.
    // The host also clears the holders, or last match's holder keeps the role (and a Random role never rolls out).
    internal static void ResetMatch()
    {
        foreach (var r in All) { r.offlinePick = r.pendingPick = -1; r.rolledIn = null; }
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

        var pick = pendingPick = pool[UnityEngine.Random.Range(0, pool.Count)].ActorID;
        Plugin.Logger.LogInfo($"{Name} goes to actor {pick} ({(!NoCard && RoleSelectionOn ? "picked the card" :$"random {BaseRole}")})");
        var props = new PhotonHashtable();
        Il2CppSystem.Object key = HolderKey;
        Il2CppSystem.Object value = pick.ToString(); // stored as a string: simplest to box across the IL2CPP boundary
        props[key] = value;
        PhotonNetwork.CurrentRoom.SetCustomProperties(props, null, null);
    }

    // ---- Name: the role's name in place of the base role's ----
    // Swaps only the plain base-role name inside the game's colored text, so the team color survives.
    internal string Rename(string colored)
    {
        var plain = RoleNameUtils.GetRoleNameByRoleDetail(BaseRole, true);
        return string.IsNullOrEmpty(plain) || !colored.Contains(plain) ? Name : colored.Replace(plain, Name);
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
        if (card.roleNameText != null) card.roleNameText.text = Name;

        SelectRoleDescription desc = null;
        if (pair.Description != null)
        {
            desc = UnityEngine.Object.Instantiate(pair.Description.gameObject, pair.Description.transform.parent).GetComponent<SelectRoleDescription>();
            desc.name = Name + " Description";
            TrainingCard.StripLocalizers(desc.gameObject);
            desc.gameObject.SetActive(false);
            var plain = RoleNameUtils.GetRoleNameByRoleDetail(BaseRole, true);
            var texts = desc.GetComponentsInChildren<TextMeshProUGUI>(true).ToArray();
            foreach (var t in texts.Where(t => !string.IsNullOrEmpty(plain) && t.text.Contains(plain))) t.text = t.text.Replace(plain, Name);
            var body = texts.OrderByDescending(t => t.text.Length).FirstOrDefault(); // longest text = the explanation
            if (body != null && body.text.Length > 40) body.text = Description;
        }
        return (card, desc);
    }

    // Base role's card in a menu's card list (not the "random" card).
    internal SelectRolePairObject FindBasePair(Il2CppSystem.Collections.Generic.List<SelectRolePairObject> pairs) =>
        pairs.ToArray().FirstOrDefault(p => p.RoleType == BaseRole && !p.IsRandom);
}
