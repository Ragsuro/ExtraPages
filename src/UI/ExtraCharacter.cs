using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Game;
using HarmonyLib;
using LunaOutGame;
using Photon.Pun;
using UnityEngine;

namespace ExtraPages;

// Extra characters on the game's avatar screen. The game never hears about them. The player's real avatar stays the one
// saved and sent to everyone; the extra one they picked is kept in this mod's config and shared as mod_avatar.
// In Training and private rooms, PCs with the mod and its files then build that player from chibi L's prefab (Carrier),
// and the extra character is drawn instead of L: see ExtraCharacterSkin.
// Each has a folder in assets/characters: model.bin, face.png and the textures. Without it, that character is off.
class ExtraCharacter
{
    // To add one: a line here, its folder, and <key>.name and <key>.desc in en.txt.
    static readonly ExtraCharacter[] all = { new(990001, "freddy"), new(990002, "bonnie") };

    internal readonly int Id;     // the avatar id: only the mod knows it, it never leaves this PC
    internal readonly string Key; // the folder, and what other players' mods are told
    SOCharacterModel data;
    Sprite face;

    ExtraCharacter(int id, string key) { Id = id; Key = key; }

    const int Carrier = 102; // chibi L
    const string PropKey = "mod_avatar";
    static BepInEx.Configuration.ConfigEntry<string> chosen;

    // The ones whose files are here, in the order of their tiles.
    internal static ExtraCharacter[] Installed = { };
    internal static ExtraCharacter ById(int id) => id < 990000 ? null : Installed.FirstOrDefault(c => c.Id == id);
    static ExtraCharacter ByKey(string key) => string.IsNullOrEmpty(key) ? null : Installed.FirstOrDefault(c => c.Key == key);

    // While set, every character the game looks up is this one: set around the game's own "make this player's model" methods.
    internal static ExtraCharacter Making;

    internal string File(string name) => Assets.PathTo("characters", Key, name);
    internal Sprite Face => face ??= Assets.Sprite(File("face.png"), keep: true);
    internal static bool Available => Installed.Length > 0 && ShinigamiBehaviour.InPrivateRoom;
    internal static ExtraCharacter Chosen { get => Available ? ByKey(chosen.Value) : null; set => chosen.Value = value?.Key ?? ""; }

    internal static void Bind(BepInEx.Configuration.ConfigFile config)
    {
        chosen = config.Bind("Extra Character", "Avatar", "", "The extra character you play as in Training and private rooms. Set by picking an avatar in the game.");
        Installed = all.Where(c => System.IO.File.Exists(c.File("model.bin"))).ToArray();
    }

    // The game's own entry for chibi L, under our id.
    internal SOCharacterModel Data
    {
        get
        {
            if (data != null) return data;
            var making = Making;
            Making = null; // the lookup below must find the real L
            var l = ResourceManager.PlayerCharacterList?.GetSOCharacterModel(Carrier);
            Making = making;
            if (l == null) return null;
            data = UnityEngine.Object.Instantiate(l);
            data.hideFlags = HideFlags.DontUnloadUnusedAsset;
            data.Id = Id;
            data.SortId = 0; // first in the list
            data.GroupId = 0; // no group, or it's one of L's colors: a click opens the color picker, and its tile stands for whichever L is equipped
            data.ModelRef = l.ModelRef;
            data.FaceImageRef = l.FaceImageRef;
            return data;
        }
    }

    // L's prefab is loaded, so a model can be made right now.
    bool Ready => Data != null && CharacterAssetManager.IsInstanced && CharacterAssetManager.Instance.GetModel(Data.ModelRef) != null;

    // The extra character this player wants to be, or null. By actor number, as in the game's cutscenes.
    static ExtraCharacter Wants(int actor)
    {
        if (!Available) return null;
        if (ShinigamiBehaviour.Offline) return actor == 1 ? Chosen : null; // always you in Training; the intro asks before you have spawned
        var player = PhotonNetwork.PlayerList.FirstOrDefault(p => p.ActorNumber == actor);
        if (player == null) return null;
        return player.IsLocal ? Chosen : ByKey(Net.Get(player, PropKey));
    }

    internal static ExtraCharacter WantsNow(int actor) => Wants(actor) is { Ready: true } c ? c : null;
    // Asked while the player is being spawned, before ShinigamiBehaviour.Me is known.
    // Without L's face picture too, the game makes no model at all and the player is invisible.
    internal static ExtraCharacter WantsNow(PlayerMovement p)
    {
        if (p.IsDummy) return null;
        var c = ShinigamiBehaviour.Offline ? (p.IsMyPlayer ? Chosen : null) : Wants(p.ActorID);
        return c is { Ready: true } && CharacterAssetManager.Instance.GetFaceImage(c.Data.FaceImageRef) != null ? c : null;
    }

    // ---- The room's lobby: remake a model when its player changes their mind ----
    static readonly List<(RoomCharacterModel model, ExtraCharacter made)> lobby = new();

    internal static void LobbyModelMade(RoomCharacterModel model, ExtraCharacter made)
    {
        lobby.RemoveAll(m => m.model == null || m.model.Pointer == model.Pointer);
        lobby.Add((model, made));
    }

    // Once a second, from ShinigamiBehaviour.
    internal static void Tick()
    {
        if (Installed.Length == 0) return;
        ExtraCharacterSkin.Prune();
        if (!ShinigamiBehaviour.Offline)
        {
            var want = Chosen?.Key;
            if (Net.Get(PhotonNetwork.LocalPlayer, PropKey) != want) Net.SetMine(PropKey, want);
        }
        lobby.RemoveAll(m => m.model == null);
        foreach (var (model, made) in lobby.ToArray()) // remaking one changes the list
        {
            if (model.MyPlayer == null) continue;
            var want = Wants(model.MyPlayer.GameID);
            if (want == made || want is { Ready: false }) continue;
            model.lastModelId = 0; // or the game sees the same avatar and keeps the model
            model.StartCharacterCreate();
            LobbyModelMade(model, want); // one try per change: if it failed, don't remake it every second
        }
    }
}

// Their character data, for our ids or while one of their models is being made.
[HarmonyPatch(typeof(SOCharacterList), nameof(SOCharacterList.GetSOCharacterModel), typeof(int))]
static class ExtraCharacterDataPatch
{
    static void Postfix(int id, ref SOCharacterModel __result)
    {
        if ((ExtraCharacter.Making ?? ExtraCharacter.ById(id))?.Data is { } d) __result = d;
    }
}

// The places the game makes a player's model: the match, the room's lobby and the cutscenes.
[HarmonyPatch]
static class ExtraCharacterMakePatch
{
    [HarmonyPrefix, HarmonyPatch(typeof(PlayerMovement), nameof(PlayerMovement.SetupCharacterModel), typeof(int))]
    static void Match(PlayerMovement __instance) => ExtraCharacter.Making = ExtraCharacter.WantsNow(__instance);
    [HarmonyFinalizer, HarmonyPatch(typeof(PlayerMovement), nameof(PlayerMovement.SetupCharacterModel), typeof(int))]
    static void MatchDone() => ExtraCharacter.Making = null;

    [HarmonyPrefix, HarmonyPatch(typeof(TimelineCharaDuplicator), nameof(TimelineCharaDuplicator.CreateAndAddCharacterFromProps))]
    static void Cutscene(int actorId) => ExtraCharacter.Making = ExtraCharacter.WantsNow(actorId);
    [HarmonyFinalizer, HarmonyPatch(typeof(TimelineCharaDuplicator), nameof(TimelineCharaDuplicator.CreateAndAddCharacterFromProps))]
    static void CutsceneDone() => ExtraCharacter.Making = null;
    [HarmonyPostfix, HarmonyPatch(typeof(TimelineCharaDuplicator), nameof(TimelineCharaDuplicator.DuplicateModel))]
    static void CutsceneCopy(GameObject __result) => ExtraCharacterSkin.AddCopy(__result);

    [HarmonyPrefix, HarmonyPatch(typeof(OutGameCharacterModel), nameof(OutGameCharacterModel.CreateModel))]
    static void Lobby(OutGameCharacterModel __instance) =>
        ExtraCharacter.Making = __instance.TryCast<RoomCharacterModel>()?.MyPlayer is { } p ? ExtraCharacter.WantsNow(p.GameID) : null;
    [HarmonyFinalizer, HarmonyPatch(typeof(OutGameCharacterModel), nameof(OutGameCharacterModel.CreateModel))]
    static void LobbyDone(OutGameCharacterModel __instance)
    {
        if (__instance.TryCast<RoomCharacterModel>() is { } room) ExtraCharacter.LobbyModelMade(room, ExtraCharacter.Making);
        ExtraCharacter.Making = null;
    }

    // A match only loads what its players' real avatars need: add L's. Every match loads its NPCs last, before it waits for
    // it all (the players' own loading is inlined online, so it can't be patched).
    [HarmonyPostfix, HarmonyPatch(typeof(CharacterAssetManager), nameof(CharacterAssetManager.LoadAllNPCAsync))]
    static void Load(CharacterAssetManager __instance)
    {
        if (!ExtraCharacter.Available || ExtraCharacter.Installed[0].Data is not { } data) return; // all of them use L's
        __instance.LoadModelAsync(data.ModelRef);
        __instance.LoadFaceImageAsync(data.FaceImageRef);
    }

    // Their face, in the match (meetings, HUD) and on the lobby's player icons.
    [HarmonyPrefix, HarmonyPatch(typeof(PlayerMovement), nameof(PlayerMovement.SetupCharacterModel), typeof(CharacterModel), typeof(Sprite), typeof(SOCharacterModel))]
    static void MatchFace(ref Sprite charaFaceImage, SOCharacterModel soCharaModel)
    {
        if (soCharaModel != null && ExtraCharacter.ById(soCharaModel.Id) is { } c) charaFaceImage = c.Face;
    }
    // shortcut: an icon already on screen keeps the old face until the lobby is opened again
    [HarmonyPrefix, HarmonyPatch(typeof(RoomPlayerIcon), nameof(RoomPlayerIcon.RefreshIcon))]
    static void LobbyFace(RoomPlayerIcon __instance)
    {
        if (__instance.AssignedPlayer is { } p && ExtraCharacter.WantsNow(p.GameID) is { } c) __instance.myFaceIcon = c.Face;
    }
}

// The model exists: put the character on it, and keep it moving with it (after the game's own neck turning).
[HarmonyPatch(typeof(CharacterModel))]
static class ExtraCharacterSkinPatch
{
    [HarmonyPostfix, HarmonyPatch(nameof(CharacterModel.SetupCharaModelData))]
    static void Setup(CharacterModel __instance, SOCharacterModel charaModelData)
    {
        if (charaModelData != null && ExtraCharacter.ById(charaModelData.Id) is { } c) ExtraCharacterSkin.Dress(__instance, c);
    }

    [HarmonyPostfix, HarmonyPatch(nameof(CharacterModel.LateUpdate))]
    static void LateUpdate(CharacterModel __instance) => ExtraCharacterSkin.Of(__instance)?.Follow();
}

// Their tiles on the avatar screen.
[HarmonyPatch(typeof(CharacterEditContent_CharacterAvatar))]
static class ExtraCharacterTilePatch
{
    static ExtraCharacter At(CharacterEditContent_CharacterAvatar content, int index) =>
        index >= 0 && index < content.itemDataList.Count ? ExtraCharacter.ById(content.itemDataList[index].ID) : null;

    // The game fills the list once, but looks up the selected tile every time the list is shown: add or remove their tiles
    // then, so it follows whether the mod is allowed right now (the screen can outlive a move from the menu to a public room).
    [HarmonyPrefix, HarmonyPatch(nameof(CharacterEditContent_CharacterAvatar.RefreshSelectIndex))]
    static void Showing(CharacterEditContent_CharacterAvatar __instance)
    {
        var tiles = __instance.itemDataList;
        int place = 0;
        foreach (var c in ExtraCharacter.Installed)
        {
            bool want = ExtraCharacter.Available && c.Data != null;
            if (want != tiles.ContainsID(c.Id))
            {
                if (want)
                {
                    tiles.Add(c.Data.Cast<ICharacterEditSortItem>(), true, 0);
                    var all = tiles.allItemDataList; // already sorted this time: put it in its place, before the game's own
                    var tile = all[all.Count - 1];
                    all.RemoveAt(all.Count - 1);
                    all.Insert(place, tile);
                }
                else
                {
                    for (int i = tiles.Count - 1; i >= 0; i--)
                        if (tiles[i].ID == c.Id) tiles.allItemDataList.RemoveAt(i);
                    tiles.usebleItemDataIDList.Remove(c.Id);
                }
                __instance.ItemCount = tiles.Count;
                Plugin.Logger.LogInfo($"Extra character: {c.Key} tile {(want ? "added" : "removed")} ({tiles.Count} avatars)");
            }
            place++;
        }
    }

    // Picking one must never reach the save file: that is also what the game sends online.
    [HarmonyPrefix, HarmonyPatch(nameof(CharacterEditContent_CharacterAvatar.OnSelected))]
    static bool OnSelected(CharacterEditContent_CharacterAvatar __instance, int selectionIndex)
    {
        var c = At(__instance, selectionIndex);
        if (ExtraCharacter.Available) ExtraCharacter.Chosen = c;
        if (c == null) return true;
        __instance.SelectIndex = selectionIndex;
        Plugin.Logger.LogInfo($"Extra character: {c.Key} picked (allowed here: {ExtraCharacter.Available})");
        return false;
    }

    [HarmonyPrefix, HarmonyPatch(nameof(CharacterEditContent_CharacterAvatar.GetMainSpriteForItem))]
    static bool Picture(CharacterEditContent_CharacterAvatar __instance, int index, ref Sprite __result)
    {
        if (At(__instance, index) is not { } c) return true;
        __result = c.Face;
        return false;
    }

    [HarmonyPrefix, HarmonyPatch(nameof(CharacterEditContent_CharacterAvatar.GetItemNameText))]
    static bool Name(CharacterEditContent_CharacterAvatar __instance, int index, ref string __result)
    {
        if (At(__instance, index) is not { } c) return true;
        __result = Lang.T(c.Key + ".name");
        return false;
    }

    [HarmonyPrefix, HarmonyPatch(nameof(CharacterEditContent_CharacterAvatar.GetItemDetailText))]
    static bool Detail(CharacterEditContent_CharacterAvatar __instance, int index, ref string __result)
    {
        if (At(__instance, index) is not { } c) return true;
        __result = Lang.T(c.Key + ".desc");
        return false;
    }

    // The game looks these up by id in its shop and save data, where they aren't.
    [HarmonyPrefix, HarmonyPatch(nameof(CharacterEditContent_CharacterAvatar.IsItemNew))]
    static bool New(CharacterEditContent_CharacterAvatar __instance, int index, ref bool __result) => No(__instance, index, ref __result);
    [HarmonyPrefix, HarmonyPatch(nameof(CharacterEditContent_CharacterAvatar.IsPremiumItem))]
    static bool Premium(CharacterEditContent_CharacterAvatar __instance, int index, ref bool __result) => No(__instance, index, ref __result);
    [HarmonyPrefix, HarmonyPatch(nameof(CharacterEditContent_CharacterAvatar.HasSpecialAnimationButton))]
    static bool Special(CharacterEditContent_CharacterAvatar __instance, int index, ref bool __result) => No(__instance, index, ref __result);

    static bool No(CharacterEditContent_CharacterAvatar content, int index, ref bool result)
    {
        if (At(content, index) == null) return true;
        result = false;
        return false;
    }
}

// The rest of the avatar screen: it asks which avatar is equipped, and tells the game which one was clicked.
[HarmonyPatch]
static class ExtraCharacterScreenPatch
{
    static ExtraCharacter asking; // only these three may hear about it: the same method also fills in what is sent online

    [HarmonyPrefix, HarmonyPatch(typeof(CharacterEditContent_CharacterAvatar), nameof(CharacterEditContent_CharacterAvatar.RefreshSelectIndex))]
    static void Tile() => asking = ExtraCharacter.Chosen;
    [HarmonyFinalizer, HarmonyPatch(typeof(CharacterEditContent_CharacterAvatar), nameof(CharacterEditContent_CharacterAvatar.RefreshSelectIndex))]
    static void TileDone() => asking = null;

    [HarmonyPrefix, HarmonyPatch(typeof(CharacterEditCharacterSample), nameof(CharacterEditCharacterSample.ResetUIDefault))]
    static void Preview() => asking = ExtraCharacter.Chosen;
    [HarmonyFinalizer, HarmonyPatch(typeof(CharacterEditCharacterSample), nameof(CharacterEditCharacterSample.ResetUIDefault))]
    static void PreviewDone() => asking = null;

    [HarmonyPrefix, HarmonyPatch(typeof(CharacterEditContentItemListUI), nameof(CharacterEditContentItemListUI.SetupCurrentEquipment))]
    static void Mark() => asking = ExtraCharacter.Chosen;
    [HarmonyFinalizer, HarmonyPatch(typeof(CharacterEditContentItemListUI), nameof(CharacterEditContentItemListUI.SetupCurrentEquipment))]
    static void MarkDone() => asking = null;

    [HarmonyPostfix, HarmonyPatch(typeof(CharacterEditItemUtils), nameof(CharacterEditItemUtils.GetCurrentEquipItemId))]
    static void Equipped(ECharacterEditContentType contentType, ref int __result)
    {
        if (asking != null && contentType == ECharacterEditContentType.Character_Avatar) __result = asking.Id;
    }

    // The room sends the clicked avatar to everyone: give it the real one.
    [HarmonyPrefix, HarmonyPatch(typeof(CharacterEditUI), nameof(CharacterEditUI.OnChangedItem))]
    static void Clicked(ECharacterEditContentType content, ref int selectionValue)
    {
        if (content == ECharacterEditContentType.Character_Avatar && ExtraCharacter.ById(selectionValue) != null)
            selectionValue = CharacterEditItemUtils.GetCurrentEquipItemId(content);
    }
}
