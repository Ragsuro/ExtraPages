using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.Networking;

namespace ExtraPages;

// A player's own music: files in plugins/ExtraPages/assets/music/<part> replace the game's music for that part, on this PC only.
// The game's track still "plays", but paused: the game keeps deciding which part is on, and we follow it.
static class CustomMusic
{
    // Every track the game plays. The sound bank also has RoleSelection, BeingManipulated and Judged, but nothing uses them.
    static readonly Dictionary<EAudioBGM, string> Folders = new()
    {
        [EAudioBGM.bgm_000_Title] = "main_menu",
        [EAudioBGM.bgm_002_InvestigationPhase01] = "investigation",
        [EAudioBGM.bgm_003_InvestigationPhase02] = "investigation_id_stolen",
        [EAudioBGM.bgm_004_ConferencePhase] = "meeting",
        [EAudioBGM.bgm_005_CommandCard01] = "command_card_kira",
        [EAudioBGM.bgm_006_CommandCard02] = "command_card_l",
        [EAudioBGM.se_047_JudgmentRoad] = "death_scene",
    };
    static readonly Dictionary<string, int> Formats = new(StringComparer.OrdinalIgnoreCase) { [".mp3"] = 13, [".ogg"] = 14, [".wav"] = 20 }; // Unity's AudioType

    // Unity's audio file loader. The game was built without its C# class (DownloadHandlerAudioClip), but the engine still has it.
    delegate IntPtr CreateHandler(IntPtr handler, IntPtr url, int audioType);
    delegate void SetStream(IntPtr handler, bool value);
    delegate IntPtr GetClip(IntPtr handler);
    const string Loader = "UnityEngine.Networking.DownloadHandlerAudioClip::";
    static CreateHandler createHandler;
    static SetStream setStream;
    static GetClip getClip;

    static bool started, failed, paused;
    static AudioSource speaker;
    static AudioListener ear;
    static float nextEarCheck;
    static EAudioBGM part;                 // what the game is playing
    static readonly List<string> files = new(); // this part's files; empty: the game's own music plays
    static readonly HashSet<string> unreadable = new();
    static string file;
    static UnityWebRequest request;
    static bool loading;

    // Every frame, after the game picked its music.
    internal static void Tick()
    {
        if (failed) return;
        try { Follow(); }
        catch (Exception e)
        {
            failed = true;
            Plugin.Logger.LogError($"Music: custom music is off until the next start: {e}");
            try { Stop(); if (CriAudioManager.IsInstanced) CriAudioManager.Instance.bgmSource.Pause(false); } catch { }
        }
    }

    static void Follow()
    {
        if (!started) { started = true; Start(); }
        if (!CriAudioManager.IsInstanced) return;
        var cri = CriAudioManager.Instance;
        var game = cri.bgmSource;
        if (game == null || game.player == null) return;

        var now = ShinigamiBehaviour.InPrivateRoom && cri.IsPlayingBGM ? cri.LastPlayedBGM : EAudioBGM.None;
        if (now != part)
        {
            part = now;
            Stop();
            files.Clear();
            files.AddRange(FilesFor(now)); // read again each time, so music can be added while the game runs
            if (files.Count > 0) Load();
        }
        else if (loading) { if (request.isDone) Play(); }
        else if (files.Count > 0 && !speaker.isPlaying) Load(); // the track ended

        // Every frame, as a track the game has just started may not take the pause yet.
        if (files.Count > 0) { game.Pause(true); paused = true; }
        else if (paused) { game.Pause(false); paused = false; }
        if (speaker == null) return;
        speaker.volume = Mathf.Clamp01(game.volume); // the Master and Music sliders, and the game's fades
        // Unity plays nothing without a listener and wants only one, and not every scene of the game has one (its sounds use CRI's).
        if (Time.unscaledTime < nextEarCheck) return;
        nextEarCheck = Time.unscaledTime + 1f;
        ear.enabled = files.Count > 0 && !UnityEngine.Object.FindObjectsOfType<AudioListener>().Any(l => l.Pointer != ear.Pointer && l.isActiveAndEnabled);
    }

    static IEnumerable<string> FilesFor(EAudioBGM bgm)
    {
        if (!Folders.TryGetValue(bgm, out var folder)) return Array.Empty<string>();
        var dir = Assets.PathTo("music", folder);
        return Directory.Exists(dir) ? Directory.GetFiles(dir).Where(f => Formats.ContainsKey(Path.GetExtension(f)) && !unreadable.Contains(f)) : Array.Empty<string>();
    }

    static void Start()
    {
        foreach (var (bgm, folder) in Folders)
            if (FilesFor(bgm).ToArray() is { Length: > 0 } found) Plugin.Logger.LogInfo($"Music: {folder} uses {string.Join(", ", found.Select(Path.GetFileName))}");
        // The game mixes Unity's own audio in mono, as its sounds go through CRI. Changing it drops loaded clips, so it's done before there are any.
        try
        {
            var config = AudioSettings.GetConfiguration();
            config.speakerMode = AudioSpeakerMode.Stereo;
            if (!AudioSettings.Reset(config)) Plugin.Logger.LogWarning("Music: couldn't switch to stereo, custom music plays in mono");
        }
        catch (Exception e) { Plugin.Logger.LogWarning($"Music: custom music plays in mono: {e.Message}"); }
    }

    // Starts loading a random file, not the one that just played if there's another.
    static void Load()
    {
        Stop();
        createHandler ??= IL2CPP.ResolveICall<CreateHandler>(Loader + "Create");
        setStream ??= IL2CPP.ResolveICall<SetStream>(Loader + "set_streamAudio");
        getClip ??= IL2CPP.ResolveICall<GetClip>(Loader + "get_audioClip");
        var others = files.Where(f => f != file).ToArray();
        file = others.Length > 0 ? others[UnityEngine.Random.Range(0, others.Length)] : files[0];
        var url = new Uri(file).AbsoluteUri;
        // An empty handler object (its constructor would make a plain download buffer), pointed at the engine's audio loader.
        var handler = new DownloadHandlerBuffer(IL2CPP.il2cpp_object_new(Il2CppClassPointerStore<DownloadHandlerBuffer>.NativeClassPtr));
        handler.m_Ptr = createHandler(handler.Pointer, IL2CPP.ManagedStringToIl2Cpp(url), Formats[Path.GetExtension(file)]);
        setStream(handler.Pointer, true); // decoded as it plays: a whole decoded song would take around 100 MB
        request = new UnityWebRequest(url, "GET", handler, null);
        request.SendWebRequest();
        loading = true;
    }

    static void Play()
    {
        loading = false;
        var pointer = request.result == UnityWebRequest.Result.Success ? getClip(request.downloadHandler.Pointer) : IntPtr.Zero;
        var clip = pointer == IntPtr.Zero ? null : new AudioClip(pointer);
        if (clip == null || clip.length <= 0f)
        {
            Plugin.Logger.LogWarning($"Music: can't play {file} {request.error}");
            unreadable.Add(file);
            files.Remove(file);
            if (files.Count > 0) Load(); else Stop();
            return;
        }
        clip.hideFlags = HideFlags.DontUnloadUnusedAsset;
        if (speaker == null)
        {
            var go = new GameObject("ExtraPages_Music") { hideFlags = HideFlags.HideAndDontSave };
            UnityEngine.Object.DontDestroyOnLoad(go);
            speaker = go.AddComponent<AudioSource>();
            speaker.playOnAwake = false;
            speaker.spatialBlend = 0f;
            speaker.priority = 0;
            speaker.ignoreListenerPause = true;
            ear = go.AddComponent<AudioListener>();
        }
        nextEarCheck = 0f;
        speaker.clip = clip;
        speaker.loop = files.Count == 1;
        speaker.Play();
        Plugin.Logger.LogInfo($"Music: {part} plays {Path.GetFileName(file)}");
    }

    static void Stop()
    {
        loading = false;
        if (speaker != null && speaker.clip is { } clip)
        {
            speaker.Stop();
            speaker.clip = null;
            UnityEngine.Object.Destroy(clip);
        }
        request?.Dispose();
        request = null;
    }
}
