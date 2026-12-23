using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Game;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace ExtraPages;

// An extra character's model.bin, read once.
class ExtraCharacterModel
{
    static readonly Dictionary<ExtraCharacter, ExtraCharacterModel> read = new();
    internal static ExtraCharacterModel Of(ExtraCharacter c) => read.TryGetValue(c, out var m) ? m : read[c] = new(c);

    readonly ExtraCharacter character;
    internal readonly string[] names;
    internal readonly int[] parents;
    internal readonly Vector3[] rest; // where each bone's joint is, in the model's own space
    internal readonly List<(string name, Mesh mesh, string[] textures)> parts = new();
    readonly Dictionary<string, Material> materials = new();
    readonly Dictionary<string, Texture2D> textures = new();
    Material like; // L's, which they were copied from

    ExtraCharacterModel(ExtraCharacter c)
    {
        character = c;
        using var r = new BinaryReader(File.OpenRead(c.File("model.bin")), Encoding.ASCII);
        int bones = r.ReadInt32();
        names = new string[bones]; parents = new int[bones]; rest = new Vector3[bones];
        var bind = new Matrix4x4[bones];
        Vector3 V3() => new(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
        for (int i = 0; i < bones; i++)
        {
            names[i] = r.ReadString(); parents[i] = r.ReadInt32(); rest[i] = V3(); // a parent always comes before its children
            bind[i] = Matrix4x4.Translate(-rest[i]);
        }
        for (int count = r.ReadInt32(); count > 0; count--)
        {
            var name = r.ReadString();
            int n = r.ReadInt32();
            var pos = new Vector3[n]; var normal = new Vector3[n]; var uv = new Vector2[n]; var weights = new BoneWeight[n];
            for (int i = 0; i < n; i++)
            {
                pos[i] = V3(); normal[i] = V3(); uv[i] = new Vector2(r.ReadSingle(), r.ReadSingle());
                weights[i] = new BoneWeight
                {
                    boneIndex0 = r.ReadInt32(), boneIndex1 = r.ReadInt32(), boneIndex2 = r.ReadInt32(), boneIndex3 = r.ReadInt32(),
                    weight0 = r.ReadSingle(), weight1 = r.ReadSingle(), weight2 = r.ReadSingle(), weight3 = r.ReadSingle(),
                };
            }
            var mesh = new Mesh { name = $"{c.Key}_{name}", hideFlags = HideFlags.DontUnloadUnusedAsset };
            mesh.vertices = pos; mesh.normals = normal; mesh.uv = uv; mesh.boneWeights = weights; mesh.bindposes = bind;
            var textures = new string[r.ReadInt32()];
            mesh.subMeshCount = textures.Length;
            for (int s = 0; s < textures.Length; s++)
            {
                textures[s] = r.ReadString();
                var triangles = new int[r.ReadInt32()];
                for (int i = 0; i < triangles.Length; i++) triangles[i] = r.ReadInt32();
                mesh.SetTriangles((Il2CppStructArray<int>)triangles, s);
            }
            mesh.RecalculateBounds();
            parts.Add((name, mesh, textures));
        }
    }

    // The game's own character material with one of its textures, so lights and effects treat it like any other character.
    // From L's prefab: a match fades its characters out by their materials, so one already in it may be invisible right now.
    internal Material MaterialFor(string texture)
    {
        // Leaving a room unloads L, and with him the shader these use: copy them again from the L that is loaded now.
        if (like != null && materials.TryGetValue(texture, out var m) && m != null) return m;
        if (like == null) { foreach (var old in materials.Values) UnityEngine.Object.Destroy(old); materials.Clear(); }
        like = CharacterAssetManager.Instance.GetModel(character.Data.ModelRef)
            .GetComponentsInChildren<SkinnedMeshRenderer>(true).First(r => r.name == "body").sharedMaterial;
        if (!textures.TryGetValue(texture, out var tex)) tex = textures[texture] = Assets.Texture(character.File(texture), keep: true);
        m = UnityEngine.Object.Instantiate(like);
        m.name = $"M_ch_{character.Key}_{texture}";
        m.hideFlags = HideFlags.DontUnloadUnusedAsset;
        m.SetTexture("_ColorMap", tex);
        m.SetTexture("_EmissiveColorMap", tex);
        return materials[texture] = m;
    }

}

// An extra character, drawn over one chibi L model. The game's animations set the length of every bone as well as its
// angle, so moving L's own bones would squash the character to L's proportions. Instead it has a skeleton of its own, with
// the same bone names, and every frame each of its bones is turned as far as L's bone has turned from its rest pose.
class ExtraCharacterSkin
{
    const string Prefix = "Extra_"; // of everything added to L, so the game never finds these when it searches for L's

    // ---- The models wearing one, by CharacterModel ----
    static readonly Dictionary<IntPtr, ExtraCharacterSkin> worn = new();

    internal static ExtraCharacterSkin Of(CharacterModel model) =>
        worn.Count > 0 && worn.TryGetValue(model.Pointer, out var skin) && skin.frame != null ? skin : null;

    internal static void Prune()
    {
        foreach (var key in worn.Where(w => w.Value.frame == null).Select(w => w.Key).ToList()) worn.Remove(key);
    }

    internal static void Dress(CharacterModel model, ExtraCharacter character)
    {
        try
        {
            worn[model.Pointer] = new ExtraCharacterSkin(model, model.animator.transform, character);
            Plugin.Logger.LogInfo($"Extra character: {character.Key} made");
        }
        catch (Exception e) { Plugin.Logger.LogError($"Extra character: {e}"); } // they stay chibi L
    }

    // Cutscenes play with copies of a model that no longer have its CharacterModel, so these are moved from ShinigamiBehaviour.
    static readonly List<ExtraCharacterSkin> copies = new();

    internal static void AddCopy(GameObject copy)
    {
        if (copy == null) return;
        var character = ExtraCharacter.Installed.FirstOrDefault(c => copy.transform.Find(Prefix + c.Key) != null);
        if (character == null) return;
        try
        {
            copies.Add(new ExtraCharacterSkin(null, copy.transform, character));
            Plugin.Logger.LogInfo($"Extra character: {character.Key} made for a cutscene");
        }
        catch (Exception e) { Plugin.Logger.LogError($"Extra character: {e}"); } // it stands still
    }

    internal static void FollowCopies()
    {
        if (copies.Count == 0) return;
        copies.RemoveAll(c => c.frame == null);
        foreach (var c in copies) c.Follow();
    }

    readonly CharacterModel model;                // null for a cutscene's copy
    readonly Transform frame, items;              // L's model, and what holds his notebook, gun and magnifying glass
    readonly string[] names;                      // the bones
    readonly Vector3 hipsRest;                    // the character's own hips at rest
    readonly Transform[] from, own;               // L's bones and the character's, in the same order
    static Quaternion[] unrest;                   // undoes each L bone's rest angle (the same for every L)
    static Vector3 hipsFrom;                      // L's hips at rest
    readonly int head, leftHand, rightHand;
    readonly List<(Transform t, Vector3 home, int a, int b)> held = new(); // things to carry from L's bones to the character's
    float nextLook;

    // Runs right after the game copied the prefab, so L is still in his rest pose. Or for a copy of a model made here.
    ExtraCharacterSkin(CharacterModel model, Transform frame, ExtraCharacter character)
    {
        var look = ExtraCharacterModel.Of(character);
        names = look.names;
        hipsRest = look.rest[0];
        this.model = model;
        this.frame = frame;
        items = frame.Find("root");
        var bones = new Dictionary<string, Transform>();
        foreach (var t in items.Find("Bone").GetComponentsInChildren<Transform>(true)) bones.TryAdd(t.name, t);
        from = names.Select(n => bones[n]).ToArray();
        head = Array.IndexOf(names, "C_Head"); leftHand = Array.IndexOf(names, "L_Hand"); rightHand = Array.IndexOf(names, "R_Hand");
        if (frame.Find(Prefix + character.Key) is { } made)
        {
            var its = new Dictionary<string, Transform>();
            foreach (var t in made.GetComponentsInChildren<Transform>(true)) its.TryAdd(t.name, t);
            own = names.Select(n => its[Prefix + n]).ToArray();
            return;
        }

        var body = items.Find("mesh/body").GetComponent<SkinnedMeshRenderer>();
        unrest = from.Select(t => Quaternion.Inverse(Quaternion.Inverse(frame.rotation) * t.rotation)).ToArray();
        hipsFrom = frame.InverseTransformPoint(from[0].position);

        var materialsOf = look.parts.Select(p => p.textures.Select(look.MaterialFor).ToArray()).ToList();
        int layer = body.gameObject.layer;
        GameObject Child(string name, Transform parent)
        {
            var go = new GameObject(name) { layer = layer };
            go.transform.SetParent(parent, false);
            return go;
        }
        var root = Child(Prefix + character.Key, frame).transform;
        own = new Transform[names.Length];
        for (int i = 0; i < own.Length; i++)
        {
            int parent = look.parents[i];
            own[i] = Child(Prefix + names[i], parent < 0 ? root : own[parent]).transform;
            own[i].localPosition = parent < 0 ? look.rest[i] : look.rest[i] - look.rest[parent];
        }
        for (int p = 0; p < look.parts.Count; p++)
        {
            var go = Child(Prefix + look.parts[p].name, root);
            var r = go.AddComponent<SkinnedMeshRenderer>();
            r.sharedMesh = look.parts[p].mesh;
            r.bones = own;
            r.rootBone = own[0];
            r.sharedMaterials = materialsOf[p];
            r.renderingLayerMask = body.renderingLayerMask;
            r.updateWhenOffscreen = true; // its size follows the pose, so it never blinks out at the edge of the screen
        }

        // Last, so that anything failing above leaves a normal L.
        items.Find("mesh").gameObject.SetActive(false);
        model.animator.cullingMode = AnimatorCullingMode.AlwaysAnimate; // Unity would stop L's bones, now that nothing of him is visible
    }

    // Every frame, after the animation.
    internal void Follow()
    {
        if (!frame.gameObject.activeInHierarchy) return;
        for (int i = 0; i < own.Length; i++)
        {
            if (i == 0) // longer legs: his hips rise and fall by as much more
                own[0].localPosition = hipsRest + (frame.InverseTransformPoint(from[0].position) - hipsFrom) * (hipsRest.y / hipsFrom.y);
            own[i].rotation = from[i].rotation * unrest[i];
        }

        if (Time.unscaledTime >= nextLook) { nextLook = Time.unscaledTime + 1f; LookForHeld(); }
        foreach (var (t, home, a, b) in held)
        {
            if (t == null || !t.gameObject.activeSelf) continue;
            t.localPosition = home;
            t.position += (own[a].position - from[a].position + own[b].position - from[b].position) / 2f;
        }
    }

    // What L holds or wears hangs on his bones or, for the notebooks, gun and magnifying glass, sits beside them. The game
    // adds some of it a moment after making the model.
    // shortcut: moved, not resized, so hats made for L's big head look off on him
    void LookForHeld()
    {
        held.RemoveAll(h => h.t == null);
        void Add(Transform t, int a, int b)
        {
            if (!held.Any(h => h.t.Pointer == t.Pointer)) held.Add((t, t.localPosition, a, b));
        }
        for (int i = 0; i < items.childCount; i++)
        {
            var t = items.GetChild(i);
            if (!t.name.StartsWith("it_")) continue;
            bool book = t.name.Contains("note") || t.name.Contains("book"); // the book in one hand, the pen in the other
            Add(t, book ? leftHand : rightHand, rightHand);
        }
        for (int i = 0; i < from.Length; i++)
            for (int c = 0; c < from[i].childCount; c++)
            {
                var t = from[i].GetChild(c);
                if (Array.IndexOf(names, t.name) < 0) Add(t, i, i);
            }
        if (model != null && model.NameRoot != null) model.NameRoot = own[head]; // the name floats above this
    }
}
