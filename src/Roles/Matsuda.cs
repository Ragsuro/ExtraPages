using System.Collections.Generic;
using System.Linq;
using Game;
using HarmonyLib;
using Photon.Pun;
using UI;
using UnityEngine;

namespace ExtraPages;

// Matsuda's gun: once per match, during a meeting, he shoots any player with a Shoot button on the card he's hovering.
// A Kira-team target dies; anyone else, Matsuda dies. Only the host knows every role for sure and a kill must run on the
// host, so his PC posts the shot in a room property and the host fires it. KillPlayer is networked; every PC hears the
// gunshot. Shooting Kira plays Kira's death scene (the one Mello's kill plays) on every PC, then ends the match with the
// Investigators' win, right there in the meeting.
// Every other death waits for the meeting to close: the game has no mid-meeting death of its own, and one stalled the
// meeting's end (playtest, 7-9 players) and left a Matsuda who shot himself on a black screen. The gunshot still rings.
static class MatsudaGun
{
    // Room properties. Key: "<shooterId>:<targetId>", the host removes it once fired. BangKey: the shot the host fired, so
    // every PC plays the gunshot. KiraKey: Kira's actor id once he was shot, so every PC plays his death scene.
    const string Key = "mod_matsuda_shot", BangKey = "mod_matsuda_bang", KiraKey = "mod_matsuda_kira";
    const string MissKey = "mod_matsuda_miss"; // Matsuda's actor id once he missed: he fakes his death until the meeting ends
    static string heardBang;   // the last bang this PC played
    static string seenKira;    // the Kira death scene this PC already started
    static AudioClip shotClip; // assets/sounds/matsuda_shot.wav, loaded on first use
    static AudioSource speaker;
    static bool used;          // this PC's Matsuda has fired this match
    static int pendingVictim = -1, pendingShooter = -1; // host: a non-Kira death, fired once the meeting has closed
    static readonly MeetingButton button = new("Shoot", "matsuda.shoot", InputActions.EActions.Common_Interact, CanShoot, Shoot); // F

    static bool Meeting => ShinigamiBehaviour.InMeeting;
    static MeetingInputContent Input => ShinigamiBehaviour.MeetingInput;
    // Voting or skipping ends his chance to shoot: the game doesn't hide our button, so we do.
    static bool CanShoot(PlayerMovement me) => !used && me != null && !me.IsDead && Roles.Matsuda.Has(me) && Meeting && !ShinigamiBehaviour.Voted;

    static void Shoot(PlayerMovement target)
    {
        var me = ShinigamiBehaviour.Me;
        used = true;
        button.Hide();
        var shot = $"{me.ActorID}:{target.ActorID}";
        Net.Set(Key, shot);
        heardBang = shot; // the host's bang for this shot won't play twice here
        PlayGunshot();
        Ability.Show(Lang.T("matsuda.shot", target.PlainName()), 5f);
        Plugin.Logger.LogInfo($"Matsuda: aiming at {target.PlainName()}");
    }

    // Once a second: dead players' meeting buttons go away, and the host fires a waiting shot.
    internal static void Tick(PlayerArray players, PlayerMovement me)
    {
        if (!CanShoot(me)) button.Hide();
        // A Matsuda who missed fakes his death for the rest of the meeting (he really dies once it closes, FirePending):
        // his PC skips his vote, moves his voice to the dead channel and shows him every card as a dead player sees it,
        // and every PC shows his own card as a dead player's.
        var missed = Meeting ? Missed() : -1;
        var locked = missed >= 0 && me != null && missed == me.ActorID;
        if (Meeting && (missed >= 0 || styled.Count > 0 || players.Any(p => p.IsDeadToday))) // skips the search in meetings with no death that day
        {
            foreach (var card in Object.FindObjectsOfType<MeetingPlayer>())
            {
                var fake = missed >= 0 && card.AssignedPlayer?.ActorID == missed;
                if (locked || fake || card.AssignedPlayer?.IsDead == true || me?.IsDead == true) card.SetActiveMeetingButtons(MeetingPlayerButton.EActiveType.Dead, true);
                FakeDeadCard(card, fake);
            }
            if (locked) Input?.MeetingSkipBtn?.SetActiveMeetingButtons(MeetingPlayerButton.EActiveType.Dead, true);
        }
        if (locked)
        {
            AutoSkip();
            DeadVoice();
        }
        if (!Net.Host) return;
        if (pendingVictim >= 0 && !Meeting && GameStateManager.CurrentState is GameStateManager.EGameState.Day or GameStateManager.EGameState.Night)
            FirePending(players);
        var shot = Net.Get(Key);
        if (shot == null) return;
        Net.Set(Key, null); // first, so a failed shot can't repeat
        var parts = shot.Split(':');
        if (parts.Length != 2 || !int.TryParse(parts[0], out var s) || !int.TryParse(parts[1], out var t)) return;
        var shooter = players.ById(s);
        var target = players.ById(t);
        if (shooter == null || target == null || shooter.IsDead || target.IsDead) return; // e.g. the meeting banished one
        var victim = target.IsKiraTeam() ? target : shooter;
        Net.Set(BangKey, shot); // everyone else hears the gunshot (LateTick)
        var isKira = victim.IsKira();
        Plugin.Logger.LogInfo($"Matsuda: {shooter.PlainName()} shot {target.PlainName()} ({target.RoleDetail}), {victim.PlainName()} dies{(isKira ? "" : " after the meeting")}");
        if (!isKira)
        {
            pendingVictim = victim.ActorID; pendingShooter = shooter.ActorID; // dies once the meeting is over (FirePending)
            if (victim.ActorID == shooter.ActorID) SetMissed(shooter.ActorID);
            return;
        }
        // Kira's death scene, the one the game plays when Mello kills Kira (OnStartTerroristKill -> DeathTimelineController
        // .AssignToPlayer, which picks TransitionToKillerDeath for Kira). Only the scene: the winner stays L's team (EndMatch).
        // Started before the kill, as Mello's kill does.
        shotAt = Time.unscaledTime;
        endAt = shotAt + EndDelay;
        sceneMax = SceneLength(); // LateTick ends the match after the scene, and never before the gunshot has rung
        var id = victim.ActorID.ToString();
        if (ShinigamiBehaviour.Offline) PlayKiraDeath(id); else Net.Set(KiraKey, id); // LateTick plays it on the other PCs
        // deathLocId -1: not one of the map's death spots (the game passes -1 for its own direct kills too).
        // The game only checks for a winner when L dies (Kira never dies in a normal match), so Kira's death is ours to end.
        victim.KillPlayer(false, shooter.ActorID, EDeathType.Gun, -1, CharacterModelBase.EDeathAnim.Gun);
    }

    const float EndDelay = 3.5f; // the gunshot reaches the other PCs about a second after the host fires, and rings for about 2s
    static float sceneMax = 10f; // host: end the match by then even if the death scene never reports its end
    static float endAt = -1f;    // host: the earliest the match ends after Kira was shot
    static float shotAt = -1f;   // host: when Kira was shot
    static bool sceneEnded;      // host: the "Kira was killed" timeline finished (MatsudaSceneEndPatch)

    // The scene's own length (plus a little), so a scene whose end event never comes doesn't hold the meeting for long.
    static float SceneLength()
    {
        try
        {
            var d = GameContext.Instance?.TimelineManager?.GetDuraiton(TimelineKeys.TransitionToKillerDeath) ?? 0;
            if (d > 0) return Mathf.Clamp((float)d + 0.5f, EndDelay, 15f);
        }
        catch (System.Exception e) { Plugin.Logger.LogWarning($"Matsuda: no scene length: {e.Message}"); }
        return 10f;
    }

    // Host, back in Day or Night after the meeting: the death the shot decided.
    static void FirePending(PlayerArray players)
    {
        var victim = players.ById(pendingVictim);
        var shooter = pendingShooter;
        pendingVictim = pendingShooter = -1;
        SetMissed(-1);
        if (victim == null || victim.IsDead) return; // e.g. the meeting banished them
        Plugin.Logger.LogInfo($"Matsuda: meeting over, {victim.PlainName()} dies from the shot");
        victim.KillPlayer(false, shooter, EDeathType.Gun, -1, CharacterModelBase.EDeathAnim.Gun);
    }

    static bool skipped; // this PC's Matsuda had his vote cast as a skip after his miss
    static readonly HashSet<System.IntPtr> styled = new(); // meeting cards we drew as dead

    // Matsuda's PC: his vote becomes a skip, the one the game casts for you when the meeting timer runs out
    // (MeetingInputContent.SkipVotingTimeOut: skips only if no vote was cast yet). Counting as voted is also what lets
    // the meeting end early once everyone else has voted.
    static void AutoSkip()
    {
        if (skipped) return;
        var input = Input;
        if (input == null) return;
        skipped = true;
        if (input.IsVoted) return; // he voted between the shot and the host's answer: that vote stands
        try
        {
            input.SkipVotingTimeOut();
            Plugin.Logger.LogInfo("Matsuda: missed, his vote is cast as a skip");
        }
        catch (System.Exception e) { Plugin.Logger.LogWarning($"Matsuda: auto-skip failed: {e.Message}"); }
    }

    // Matsuda's PC, once a second in the meeting: talk in the dead players' channel and hear everyone, the voice groups a
    // dead player gets in a meeting (PlayerVCController.SetMeetingVCGroup: send Dead, listen AllDeadChannel = All + Dead).
    // The game's own switch checks that the player is really dead, so it's done here, and redone if the game puts him back.
    // When the meeting closes the game resets his voice (SetMeetingVCGroup(false)), and the real death follows.
    static void DeadVoice()
    {
        if (ShinigamiBehaviour.Offline) return;
        try
        {
            if (!GRNetwork.VoiceChatManager.IsConnected) return;
            if (GRNetwork.VoiceChatManager.GetTargetSendGroup() == (int)GRNetwork.EVCGroups.Dead) return;
            GRNetwork.VoiceChatManager.SetTargetSendGroup((int)GRNetwork.EVCGroups.Dead);
            GRNetwork.VoiceChatManager.ResetTargetListenGroups(PlayerVCController.AllDeadChannel);
            Plugin.Logger.LogInfo("Matsuda: voice moved to the dead players' channel");
        }
        catch (System.Exception e) { Plugin.Logger.LogWarning($"Matsuda: dead voice failed: {e.Message}"); }
    }

    // Every PC: Matsuda's meeting card as a dead player's. The cross icon (NameplateUI.DeadIcon, which UpdateStateIcon shows
    // for the dead), the face in the card's dead colour (what ResetVotes does for the dead), the card's dark overlay and a
    // struck-through name. A card that isn't his any more gets the name back (the game redraws the rest itself).
    static void FakeDeadCard(MeetingPlayer card, bool fake)
    {
        try
        {
            var plate = card.NamePlate;
            if (!fake)
            {
                if (!styled.Remove(card.Pointer)) return;
                if (plate?.PlayerName != null) plate.PlayerName.fontStyle &= ~TMPro.FontStyles.Strikethrough;
                return;
            }
            if (styled.Add(card.Pointer)) Plugin.Logger.LogInfo($"Matsuda: {card.AssignedPlayer?.PlainName()}'s card shown as dead");
            if (plate != null)
            {
                if (plate.DeadIcon != null && !plate.DeadIcon.activeSelf) plate.DeadIcon.SetActive(true);
                if (plate.FaceIcon != null) plate.FaceIcon.color = card.DeadPlayerColor;
                if (plate.PlayerName != null) plate.PlayerName.fontStyle |= TMPro.FontStyles.Strikethrough;
            }
            if (card.BlackOut != null && !card.BlackOut.activeSelf) card.BlackOut.SetActive(true);
        }
        catch (System.Exception e) { Plugin.Logger.LogWarning($"Matsuda: dead card failed: {e.Message}"); }
    }

    // The death controller stays in TransitionToKillerDeath after the timeline ends (it waits for the end of the match),
    // so its IsPlaying never drops: the timeline's own end event is the signal instead.
    internal static void TimelineEnded(string key)
    {
        if (endAt > 0 && key == TimelineKeys.TransitionToKillerDeath) sceneEnded = true;
    }

    // Every PC: the death scene Mello's kill plays for Kira.
    static void PlayKiraDeath(string id)
    {
        seenKira = id;
        try
        {
            var kira = GameStateManager.Instance?.PlayerList?.ToArray().FirstOrDefault(p => p.ActorID.ToString() == id);
            var dtc = GameContext.Instance?.DeathTimelineController;
            if (kira == null || dtc == null) { Plugin.Logger.LogWarning($"Matsuda: no Kira death scene (Kira {kira != null}, controller {dtc != null})"); return; }
            if (dtc.IsPlaying) dtc.EndDeathTimelineControllerRoutine(); // the game does the same before its own
            dtc.AssignToPlayer(kira);
            Plugin.Logger.LogInfo($"Matsuda: Kira death scene for {kira.PlainName()}");
        }
        catch (System.Exception e) { Plugin.Logger.LogWarning($"Matsuda: Kira death scene failed: {e.Message}"); }
    }

    static void EndMatch()
    {
        var gsm = GameStateManager.Instance;
        gsm.SetWinner(GameStateManager.EWinner.Detective, GameStateManager.EWinReason.BurnedNote, 0, false);
        // The game itself ends the match only from Day/Night (PlayScene.CheckWinner: host, winner set -> ChangeState(EndGame)),
        // so a winner set in a meeting waits for the meeting to close. Take that same step now. ChangeState is networked.
        // shortcut: the meeting screen is left to the EndGame state to close; untested with a second PC.
        gsm.ChangeState(GameStateManager.EGameState.EndGame);
    }

    // Every frame (ShinigamiBehaviour.LateUpdate), after the game's own animation has placed the card's buttons.
    internal static void LateTick()
    {
        if (endAt > 0 && Time.unscaledTime >= endAt && (sceneEnded || Time.unscaledTime - shotAt >= sceneMax))
        {
            Plugin.Logger.LogInfo($"Matsuda: ending the match {Time.unscaledTime - shotAt:0.0}s after the shot");
            endAt = -1f;
            EndMatch();
        }
        // The host fires in a meeting: everyone in the room hears the shot (the shooter played it on the click already)
        // and sees Kira's death scene. Both keys are set in the same moment, so the meeting check covers both.
        if (!ShinigamiBehaviour.Offline && PhotonNetwork.InRoom && Meeting)
        {
            if (Net.Get(BangKey) is { } bang && bang != heardBang) { heardBang = bang; PlayGunshot(); }
            if (Net.Get(KiraKey) is { } kiraId && kiraId != seenKira) PlayKiraDeath(kiraId);
        }
        button.LateTick();
    }

    // The gunshot, from a plain 16-bit PCM WAV read by hand: no Unity loader or codec involved, which keeps it working under Proton.
    static void PlayGunshot()
    {
        try
        {
            shotClip ??= LoadWav(Assets.PathTo("sounds", "matsuda_shot.wav"));
            if (shotClip == null) return;
            if (speaker == null)
            {
                var go = new GameObject("ExtraPages_MatsudaSpeaker");
                Object.DontDestroyOnLoad(go);
                go.hideFlags = HideFlags.HideAndDontSave;
                speaker = go.AddComponent<AudioSource>();
                speaker.spatialBlend = 0f; // 2D: same loudness for everyone, wherever the camera is
                speaker.playOnAwake = false;
            }
            speaker.PlayOneShot(shotClip, SeVolume());
        }
        catch (System.Exception e) { Plugin.Logger.LogWarning($"Matsuda: gunshot failed: {e.Message}"); }
    }

    // The game's Master and Sound Effects sliders (Options), read when the shot plays.
    static float SeVolume()
    {
        var data = GR.SaveDataManager.Instance?.SystemData;
        if (data == null) return 1f;
        return Mathf.Clamp01(Unit(data.MasterVolume) * Unit(data.SEVolume));
    }

    // shortcut: the save's slider scale isn't documented; 0-1 is assumed, and 0-10 or 0-100 values are scaled down.
    static float Unit(float v) => v <= 1f ? v : v <= 10f ? v / 10f : v / 100f;

    static AudioClip LoadWav(string path)
    {
        if (!System.IO.File.Exists(path)) { Plugin.Logger.LogWarning($"Matsuda: no gunshot sound at {path}"); return null; }
        var b = System.IO.File.ReadAllBytes(path);
        int channels = 0, rate = 0, bits = 0, dataAt = -1, dataLen = 0;
        for (var i = 12; i + 8 <= b.Length;) // RIFF chunks after the "RIFF....WAVE" header
        {
            var id = System.Text.Encoding.ASCII.GetString(b, i, 4);
            var len = System.BitConverter.ToInt32(b, i + 4);
            if (id == "fmt ") { channels = System.BitConverter.ToInt16(b, i + 10); rate = System.BitConverter.ToInt32(b, i + 12); bits = System.BitConverter.ToInt16(b, i + 22); }
            else if (id == "data") { dataAt = i + 8; dataLen = System.Math.Min(len, b.Length - dataAt); break; }
            i += 8 + len + (len & 1);
        }
        if (bits != 16 || channels < 1 || rate <= 0 || dataAt < 0) { Plugin.Logger.LogWarning($"Matsuda: {path} isn't 16-bit PCM WAV"); return null; }
        var samples = new float[dataLen / 2];
        for (var i = 0; i < samples.Length; i++) samples[i] = System.BitConverter.ToInt16(b, dataAt + i * 2) / 32768f;
        var clip = AudioClip.Create("matsuda_shot", samples.Length / channels, channels, rate, false);
        clip.SetData(new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<float>(samples), 0);
        clip.hideFlags = HideFlags.DontUnloadUnusedAsset;
        return clip;
    }

    static int Missed() => Net.GetId(MissKey);
    static void SetMissed(int id) { if (Missed() != id) Net.SetId(MissKey, id); }

    // Between matches: the host drops a shot that never fired.
    internal static void ResetMatch()
    {
        used = false; pendingVictim = pendingShooter = -1; sceneMax = 10f; button.Forget(); heardBang = seenKira = null;
        endAt = shotAt = -1f; sceneEnded = false; skipped = false; styled.Clear();
        Net.Clear(Key, BangKey, KiraKey, MissKey);
    }
}

// The end of each death timeline (the game's own handler, on every PC): tells the host when Kira's death scene is over.
[HarmonyPatch(typeof(DeathTimelineController), nameof(DeathTimelineController.OnPlayEndEvent))]
static class MatsudaSceneEndPatch
{
    static void Postfix(string timelineKey) => MatsudaGun.TimelineEnded(timelineKey);
}
