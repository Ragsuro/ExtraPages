using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Game;
using HarmonyLib;

namespace ExtraPages;

// shortcut: temporary research for the Naomi role. (diffed resets only on game restart: one diff per launch.) Logs every call to the game's ID, fake-ID and Death Note functions
// ("ID probe" lines in LogOutput.log) so we can see how stealing and writing names flow. Delete once Naomi works.
[HarmonyPatch]
static class IdProbe
{
    static readonly (System.Type type, string[] names)[] Targets =
    {
        (typeof(PlayerStatus), new[] { "CheckSwapFakeID" }),
        (typeof(GameContext), new[] { "PlayFakeIDTransfer" }),
        (typeof(PlayerMovement), new[] { "SetShowStolenID", "ReturnStolenID", "SetIsKnownStolenID", "GainIDFromCorpse", "ReturnIDFromCorpse",
            "AddNoteBookData", "KillPlayer", "ShowInfoGauge", "SetActiveGainInfoGauge", "set_IsIDStolen", "set_IsIDStolenToday", "set_HasFakeID", "set_ShowStolenID" }),
        (typeof(GameStateManager), new[] { "RegainFakeID", "ReduceFakeID", "SendAddWrittenDeath", "OnAddWrittenDeath", "OnRemoveWrittenDeath" }),
        (typeof(DeathNoteUI), new[] { "KillPlayer", "ProcessCurrentDeath", "SetupTargetIDs" }),
        (typeof(TakeIDButtons), new[] { "ChangeTakeID", "UpdateTakeIDIcon" }),
        (typeof(PlaySceneUI), new[] { "ShowIDStolen" }),
        (typeof(NoticeInfo), new[] { "ShowStoleNameNotice", "ShowDeadPlayer", "ShowNotice" }),
        (typeof(PlayerIcon), new[] { "ShowIDCardTaken" }),
        (typeof(AudioManager), new[] { "PlaySound" }), // which sound Kira hears on a real kill
    };

    static IEnumerable<MethodBase> TargetMethods() =>
        Targets.SelectMany(t => t.names.SelectMany(n => AccessTools.GetDeclaredMethods(t.type).Where(m => m.Name == n)))
               .Cast<MethodBase>();

    static bool diffed;

    // The first time the take-ID gauge is refused for Naomi after her fake was used, list every true/false value on her
    // that differs from another living player of her role: one of them is what blocks taking her real ID.
    static void DiffNaomi(PlayerMovement naomi)
    {
        if (diffed || !NaomiFakeIdPatch.FakeUsed) return;
        var other = UnityEngine.Object.FindObjectsOfType<PlayerMovement>().FirstOrDefault(p => p.ActorID != naomi.ActorID && p.RoleDetail == naomi.RoleDetail && !p.IsDead);
        if (other == null) return;
        diffed = true;
        // Plain values (true/false, numbers, enums) compared directly; lists by their item count.
        static string Show(object v) => v switch
        {
            null => "null",
            bool or int or float or byte or System.Enum => v.ToString(),
            _ => v.GetType().GetProperty("Count")?.GetValue(v) is int n ? $"{n} items" : v.GetType().GetProperty("Length")?.GetValue(v) is int l ? $"{l} items" : null,
        };
        foreach (var prop in typeof(PlayerMovement).GetProperties().Where(p => p.GetIndexParameters().Length == 0))
        {
            try
            {
                var a = Show(prop.GetValue(naomi)); var b = Show(prop.GetValue(other));
                if (a != null && b != null && a != b) Plugin.Logger.LogInfo($"ID probe diff: {prop.Name} = {a} on Naomi ({naomi.CharacterName}), {b} on {other.CharacterName}");
            }
            catch { }
        }
        try
        {
            static int Known(PlayerMovement p) => p.GetMyNoteBookData()?.PlayerDataList?.Length ?? -1;
            Plugin.Logger.LogInfo($"ID probe diff: own notebook entries = {Known(naomi)} on Naomi, {Known(other)} on {other.CharacterName}");
        }
        catch (System.Exception e) { Plugin.Logger.LogInfo($"ID probe diff: notebook read failed: {e.Message}"); }
        Plugin.Logger.LogInfo("ID probe diff: done");
    }

    // After the fake: every 2 s, the local player's own take-gauge check for Naomi vs another player of her role.
    static float nextWatch;

    // Lists on Naomi that contain Kira (by actor id, player or name) while the same list on the other player doesn't, or the reverse.
    static void ScanReverse(PlayerMovement naomi, PlayerMovement other, PlayerMovement me)
    {
        foreach (var prop in typeof(PlayerMovement).GetProperties().Where(p => p.GetIndexParameters().Length == 0))
        {
            try
            {
                var vn = prop.GetValue(naomi); var vo = prop.GetValue(other);
                if (vn == null || vo == null) continue;
                foreach (var m in vn.GetType().GetMethods().Where(m => (m.Name == "Contains" || m.Name == "ContainsKey") && m.GetParameters().Length == 1))
                {
                    var t = m.GetParameters()[0].ParameterType;
                    object k = t == typeof(int) ? me.ActorID : t == typeof(string) ? me.CharacterName : t.IsAssignableFrom(typeof(PlayerMovement)) ? me : null;
                    if (k == null) continue;
                    var a = (bool)m.Invoke(vn, new[] { k }); var b = (bool)m.Invoke(vo, new[] { k });
                    if (a != b) Plugin.Logger.LogInfo($"ID probe scan: Naomi.{prop.Name}.{m.Name}(Kira): Naomi {a}, other {b}");
                }
            }
            catch { }
        }
    }
    static bool scanned;

    // Every list/set/dictionary on obj that contains Naomi (by actor id or player) but not the other player, or the reverse.
    static void Scan(object obj, string label, PlayerMovement naomi, PlayerMovement other)
    {
        if (obj == null) return;
        foreach (var prop in obj.GetType().GetProperties().Where(p => p.GetIndexParameters().Length == 0))
        {
            try
            {
                var v = prop.GetValue(obj);
                if (v == null) continue;
                foreach (var m in v.GetType().GetMethods().Where(m => (m.Name == "Contains" || m.Name == "ContainsKey") && m.GetParameters().Length == 1))
                {
                    var t = m.GetParameters()[0].ParameterType;
                    object x, y;
                    if (t == typeof(int)) { x = naomi.ActorID; y = other.ActorID; }
                    else if (t == typeof(string)) { x = naomi.CharacterName; y = other.CharacterName; }
                    else if (t.IsAssignableFrom(typeof(PlayerMovement))) { x = naomi; y = other; }
                    else continue;
                    var a = (bool)m.Invoke(v, new[] { x }); var b = (bool)m.Invoke(v, new[] { y });
                    if (a != b) Plugin.Logger.LogInfo($"ID probe scan: {label}.{prop.Name}.{m.Name}: Naomi {a}, other {b}");
                }
            }
            catch { }
        }
    }
    internal static void WatchKiraSide()
    {
        if (!NaomiFakeIdPatch.FakeUsed || UnityEngine.Time.time < nextWatch) return;
        nextWatch = UnityEngine.Time.time + 2f;
        var me = ShinigamiBehaviour.Me;
        var players = UnityEngine.Object.FindObjectsOfType<PlayerMovement>();
        var naomi = players.FirstOrDefault(p => Roles.Naomi.Has(p));
        var other = players.FirstOrDefault(p => naomi != null && p.ActorID != naomi.ActorID && p.RoleDetail == naomi.RoleDetail && !p.IsDead);
        if (me == null || naomi == null || other == null) return;
        string Line(PlayerMovement t)
        {
            try { return $"{t.CharacterName}: dist {UnityEngine.Vector3.Distance(me.transform.position, t.transform.position):0.0}, rate(in range) {me.GetInfoProgressRate(t, true):0.00}, rate {me.GetInfoProgressRate(t, false):0.00}, known {me.HasOthersNoteBookData(t.ActorID)}, item {me.HasInfoItem(t.ActorID)}, killed by me {t.IsKilledBy(me)}, hidden identity {t.IsHideIdentity()}, dead {t.IsDead}, can kill {me.CanKillPlayer(t)}, extra target {UnityEngine.Resources.FindObjectsOfTypeAll<DeathNoteUI>().Any(n => n.HasExtraDeathNoteTarget(t.ActorID))}, death list {GameStateManager.Instance?.DeathList?.Count}"; }
            catch (System.Exception e) { return $"{t.CharacterName}: read failed {e.Message}"; }
        }
        if (!scanned)
        {
            scanned = true;
            Scan(me, "Kira", naomi, other);
            Scan(GameStateManager.Instance, "GameStateManager", naomi, other);
            foreach (var n in UnityEngine.Resources.FindObjectsOfTypeAll<DeathNoteUI>()) Scan(n, "DeathNoteUI", naomi, other);
            // every game singleton (a static Instance property), and Naomi vs the other looked at from their side (lists holding Kira)
            foreach (var type in typeof(GameStateManager).Assembly.GetTypes().Where(t => t.Namespace == "Game"))
            {
                try { var inst = type.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)?.GetValue(null); if (inst != null && inst is not GameStateManager) Scan(inst, type.Name, naomi, other); }
                catch { }
            }
            ScanReverse(naomi, other, me);
            Plugin.Logger.LogInfo("ID probe scan: done");
        }
        Plugin.Logger.LogInfo($"ID probe watch ({me.CharacterName}, can see gauge {me.CanSeeNameGauge}, can steal {me.CanStealName}): Naomi {Line(naomi)} | other {Line(other)}");
    }

    static void Postfix(MethodBase __originalMethod, object __instance, object[] __args)
    {
        if (__originalMethod.Name == "ShowInfoGauge" && __args.Length > 1 && __args[0] is PlayerMovement target && __args[1] is false && Roles.Naomi.Has(target))
            DiffNaomi(target);
        try
        {
            var who = __instance is PlayerMovement p ? $"{p.CharacterName} ({p.RoleDetail}, actor {p.ActorID}, fakeID {p.HasFakeID}, stolen {p.IsIDStolen})" : "";
            var args = string.Join(", ", __args.Select(a => a is PlayerMovement q ? q.CharacterName : a?.ToString() ?? "null"));
            Plugin.Logger.LogInfo($"ID probe: {__originalMethod.DeclaringType?.Name}.{__originalMethod.Name}({args}) {who}");
        }
        catch (System.Exception e) { Plugin.Logger.LogInfo($"ID probe: {__originalMethod.Name} (log failed: {e.Message})"); }
    }
}
