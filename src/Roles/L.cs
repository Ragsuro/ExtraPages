using System.Collections.Generic;
using System.Linq;
using Game;
using HarmonyLib;
using Photon.Pun;
using EGameState = Game.GameStateManager.EGameState;

namespace ExtraPages;

// L's Profile (L or N): once per meeting, a Profile button on the card he hovers gives him one random fact about how that
// player has played so far: how many players they got close to, how much time they spent alone, how many tasks they did.
// Always true, always compared with the other living players, never about notebooks, stolen IDs or roles, so it's a lead
// and not an answer. Info only: nothing here changes the game.
// Every PC keeps count all match, whatever its role: a Successor who becomes L needs the whole match too.
static class Profile
{
    const string TasksKey = "mod_tasks"; // player property: tasks this player finished (only their own PC sees solo tasks)
    const int CloseTicks = 3;            // seconds near someone in a day before it counts as getting close
    const float AloneMargin = 0.08f;     // shares of time alone closer than this count as equal

    static readonly MeetingButton button = new("Profile", "profile.button", InputActions.EActions.Common_Interact, // F
        CanUse, Use, allowed: p => p.ActorID != lastTarget); // greyed out for last meeting's player
    static readonly System.Random rng = new();

    // ---- What everyone did (counted on this PC) ----
    static readonly Dictionary<int, int> contacts = new();             // players they got close to, added up per day
    static readonly Dictionary<int, (int alone, int all)> time = new(); // seconds alone, seconds counted
    static readonly Dictionary<(int, int), int> nearToday = new();     // seconds this pair was close today
    static readonly HashSet<(System.IntPtr, EGameState)> doneToday = new(); // my finished tasks, so none counts twice (by phase: a night task can reuse a day task's address)
    static int myTasks;
    static string published;

    // ---- L's uses ----
    static bool sawMeeting, used;
    static int target = -1, lastTarget = -1;                    // profiled in this meeting, and in the one before
    static readonly Dictionary<int, HashSet<string>> seen = new(); // facts already given per player

    internal static BepInEx.Configuration.ConfigEntry<int> Setting; // 0 = off; bound in Plugin.Load, synced by RoomRoleSettings

    static bool CanUse(PlayerMovement me) => Setting.Value != 0 && !used && me != null && !me.IsDead && me.IsL() && ShinigamiBehaviour.InMeeting && !ShinigamiBehaviour.Voted;

    // Once a second during a match.
    internal static void Tick(PlayerArray players, PlayerMovement me)
    {
        if (!CanUse(me)) button.Hide();
        PublishTasks();
        if (ShinigamiBehaviour.InMeeting) { sawMeeting = true; return; }
        // The game only refreshes who is near whom in Day and Night.
        if (GameStateManager.CurrentState is not (EGameState.Day or EGameState.Night)) return;
        if (sawMeeting) // first second after a meeting: a new day, and L can profile again
        {
            sawMeeting = used = false;
            lastTarget = target; target = -1;
            nearToday.Clear(); doneToday.Clear();
        }
        foreach (var p in players)
        {
            if (p.IsDead || p.isNPC || p.nearPlayerList == null) continue;
            var alone = true;
            foreach (var other in p.nearPlayerList)
            {
                if (other == null || other.IsDead || other.ActorID == p.ActorID) continue;
                alone = false;
                var pair = (p.ActorID, other.ActorID);
                if ((nearToday[pair] = nearToday.GetValueOrDefault(pair) + 1) == CloseTicks)
                    contacts[p.ActorID] = contacts.GetValueOrDefault(p.ActorID) + 1;
            }
            var t = time.GetValueOrDefault(p.ActorID);
            time[p.ActorID] = (t.alone + (alone ? 1 : 0), t.all + 1);
        }
    }

    // ---- Tasks ----
    // Kira's team gets the same tasks only when the room gives them fake ones; without those, the fact would point at Kira.
    static bool TasksAreFair => InGameSettings.IsInstanced && InGameSettings.Instance.KillerDummyTask == LunaOutGame.EKillerDummyTask.Enable;

    internal static void TaskDone(System.IntPtr task)
    {
        if (task != System.IntPtr.Zero && !doneToday.Add((task, GameStateManager.CurrentState))) return;
        myTasks++;
    }

    static void PublishTasks()
    {
        var value = myTasks.ToString();
        if (ShinigamiBehaviour.Offline || published == value) return;
        published = value; // "0" at the start of a match, which also replaces last match's count
        Net.SetMine(TasksKey, value);
    }

    static float? Tasks(PlayerMovement p)
    {
        if (ShinigamiBehaviour.Offline) return p.IsMyPlayer ? myTasks : 0; // Training dummies do no tasks
        var player = PhotonNetwork.PlayerList.FirstOrDefault(x => x.ActorNumber == p.ActorID);
        return player != null && int.TryParse(Net.Get(player, TasksKey), out var n) ? n : null;
    }

    // ---- The facts ----
    static float? Contacts(PlayerMovement p) => time.ContainsKey(p.ActorID) ? contacts.GetValueOrDefault(p.ActorID) : null;
    static float? Alone(PlayerMovement p) => time.TryGetValue(p.ActorID, out var t) ? (float)t.alone / t.all : null;

    // "more" = above more than half of the others, "less" = below more than half, "same" = neither.
    internal static string Compare(float value, IReadOnlyCollection<float> others, float margin) =>
        others.Count(o => value > o + margin) * 2 > others.Count ? "more"
        : others.Count(o => value < o - margin) * 2 > others.Count ? "less" : "same";

    static void Add(Dictionary<string, string> facts, string name, PlayerMovement p, List<PlayerMovement> others, System.Func<PlayerMovement, float?> stat, float margin)
    {
        var known = others.Select(stat).Where(v => v != null).Select(v => v.Value).ToList();
        if (stat(p) is not { } mine || known.Count < 2) return; // nothing to compare with
        facts[name] = $"profile.{name}.{Compare(mine, known, margin)}";
    }

    static void Use(PlayerMovement p)
    {
        var name = p.PlainName();

        var others = GameStateManager.Instance.PlayerList.ToArray().Where(o => o != null && !o.IsDead && o.ActorID != p.ActorID).ToList();
        var facts = new Dictionary<string, string>();
        Add(facts, "contacts", p, others, Contacts, 0f);
        Add(facts, "alone", p, others, Alone, AloneMargin);
        if (TasksAreFair) Add(facts, "tasks", p, others, Tasks, 0f);
        if (facts.Count == 0) { FactPanel.Show(Title(name), Lang.T("profile.no_data", name), null); return; }

        // A fact he hasn't had about this player yet; once he's had them all, any of them again.
        if (!seen.TryGetValue(p.ActorID, out var had)) seen[p.ActorID] = had = new HashSet<string>();
        if (facts.Keys.All(had.Contains)) had.Clear();
        var left = facts.Keys.Where(f => !had.Contains(f)).ToList();
        var fact = left[rng.Next(left.Count)];
        had.Add(fact);
        used = true; target = p.ActorID;
        button.Hide();
        var text = Lang.T(facts[fact], name);
        var logged = AddToLog(text);
        FactPanel.Show(Title(name), text, logged ? Lang.T("profile.saved") : null);
        Plugin.Logger.LogInfo($"Profile: {name}: {facts[fact]} ({string.Join(", ", facts.Values)})");
    }

    static string Title(string name) => Lang.T("profile.title", name);

    // ---- The Investigation Log (this PC's own; nobody else sees the entry) ----
    const string LogMarker = "mod_profile:"; // LogText of our entries: this, then the sentence
    internal static string LogLine(ActivityLog.LogData log) =>
        log?.LogText is { } t && t.StartsWith(LogMarker) ? Lang.T("profile.log", t.Substring(LogMarker.Length)) : null;

    static bool AddToLog(string text)
    {
        try
        {
            GameContext.Instance.AddActivityLog(new ActivityLog.LogData
            {
                // A real type, as the page picks each entry's icon by it: this one has L's team's icon, isn't a testimony
                // (so it can't be posted in the chat) and is used in meetings by the game too.
                Type = ActivityLog.ELogType.GainDetectiveCard,
                Day = GameStateManager.Instance.CurrentDay,
                Phase = EGameState.Arrest, // the page's Meeting section
                TimeStamp = 2,             // seconds left, newest last: just before the arrest, which the game stamps 1
                LogText = LogMarker + text,
            });
            return true;
        }
        catch (System.Exception e) { Plugin.Logger.LogError($"Profile: not added to the log: {e.Message}"); return false; }
    }

    internal static void LateTick()
    {
        // Voting time ran out, or the meeting ended, with the window still open.
        if (FactPanel.Open && (!ShinigamiBehaviour.InMeeting || ShinigamiBehaviour.Voted || ShinigamiBehaviour.MeetingInput.IsUnSelectableState)) FactPanel.Hide();
        button.LateTick();
    }

    internal static void ResetMatch()
    {
        contacts.Clear(); time.Clear(); nearToday.Clear(); doneToday.Clear(); seen.Clear(); button.Forget(); FactPanel.Hide();
        myTasks = 0; published = null; sawMeeting = used = false; target = lastTarget = -1;
    }
}

// Our log entries carry their own sentence; the game would build one from its type.
[HarmonyPatch(typeof(LogBaseService), nameof(LogBaseService.GetTextByLogData))]
static class ProfileLogTextPatch
{
    static bool Prefix(ActivityLog.LogData logData, ref string __result)
    {
        var line = Profile.LogLine(logData);
        if (line == null) return true;
        __result = line;
        return false;
    }
}

// My personal day and night tasks. This runs for every player on some tasks: only mine count here.
[HarmonyPatch(typeof(TaskProcessor), nameof(TaskProcessor.OnCompleteTask))]
static class ProfileTaskPatch
{
    static void Postfix(TaskProcessor __instance, byte playerID, bool isSuccess)
    {
        if (isSuccess && __instance.TaskType == TaskProcessor.ETaskSlotType.Testimony && ShinigamiBehaviour.Me?.ActorID == playerID) Profile.TaskDone(__instance.Pointer);
    }
}

// My talk-to-an-NPC tasks (each PC has its own list; Kira's fake ones go through here too).
[HarmonyPatch(typeof(TaskManager), nameof(TaskManager.SetNPCTaskStatus))]
static class ProfileNpcTaskPatch
{
    static void Postfix(TaskUI.ETaskTargetStatus status)
    {
        if (status == TaskUI.ETaskTargetStatus.Complete) Profile.TaskDone(System.IntPtr.Zero); // no object to tell them apart by
    }
}
