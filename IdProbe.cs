using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Game;
using HarmonyLib;

namespace ExtraPages;

// shortcut: temporary research for the Naomi role. Logs every call to the game's ID, fake-ID and Death Note functions
// ("ID probe" lines in LogOutput.log) so we can see how stealing and writing names flow. Delete once Naomi works.
[HarmonyPatch]
static class IdProbe
{
    static readonly (System.Type type, string[] names)[] Targets =
    {
        (typeof(PlayerMovement), new[] { "SetShowStolenID", "ReturnStolenID", "SetIsKnownStolenID", "GainIDFromCorpse", "ReturnIDFromCorpse",
            "AddNoteBookData", "KillPlayer", "set_IsIDStolen", "set_IsIDStolenToday", "set_HasFakeID", "set_ShowStolenID" }),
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

    static void Postfix(MethodBase __originalMethod, object __instance, object[] __args)
    {
        try
        {
            var who = __instance is PlayerMovement p ? $"{p.CharacterName} ({p.RoleDetail}, actor {p.ActorID}, fakeID {p.HasFakeID}, stolen {p.IsIDStolen})" : "";
            var args = string.Join(", ", __args.Select(a => a is PlayerMovement q ? q.CharacterName : a?.ToString() ?? "null"));
            Plugin.Logger.LogInfo($"ID probe: {__originalMethod.DeclaringType?.Name}.{__originalMethod.Name}({args}) {who}");
        }
        catch (System.Exception e) { Plugin.Logger.LogInfo($"ID probe: {__originalMethod.Name} (log failed: {e.Message})"); }
    }
}
