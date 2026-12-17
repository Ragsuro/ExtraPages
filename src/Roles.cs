using Game;

namespace ExtraPages;

// The mod's roles. To add one: add an entry below (see CustomRole for what each field does).
// It then gets its cards, its on/off setting, its handing-out and its name automatically.
static class Roles
{
    static Roles() { } // forces the entries below to register before Plugin.Load reads CustomRole.All
    internal static void Register() { }
    
    // internal static readonly CustomRole ShinigamiEyes = CustomRole.Add(new CustomRole
    // {
    //     Name = "Shinigami Eyes",
    //     BaseRole = EPlayerRoleDetail.Investigator,
    //     IntroVerb = "You possess",
    //     Description = "An Investigator with the eyes of a Shinigami. Look at a player and press the Eyes key to reveal their true role. Recharges after use.",
    //     Abilities = { ShinigamiEyesAbility(cooldown: 10f) },
    // });

    // The Kira Follower with the Shinigami Eyes. No card: the host picks one Follower at random (Takada is the other kind).
    internal static readonly CustomRole Misa = CustomRole.Add(new CustomRole
    {
        Name = "Misa Amane",
        BaseRole = EPlayerRoleDetail.KillerHelp,
        NoCard = true,
        Description = "A Kira Follower with the Shinigami Eyes. Once per match she can look at a player and see their true role.",
        Abilities = { ShinigamiEyesAbility(cooldown: 0f, usesPerMatch: 1) },
    });

    // One Investigator per match carries a fake ID (see NaomiFakeIdPatch). No card: the host picks at random.
    internal static readonly CustomRole Naomi = CustomRole.Add(new CustomRole
    {
        Name = "Naomi Misora",
        BaseRole = EPlayerRoleDetail.Investigator,
        NoCard = true,
        Description = "One Investigator carries a fake ID. The first time Kira writes the name from her stolen ID, nothing happens and her real ID comes back; after that it can be stolen normally.",
    });

    // Naomi's fiancé: when she really dies, he gets a copy of her notebook (see RayeNotebook). No card: the host picks at random.
    internal static readonly CustomRole Raye = CustomRole.Add(new CustomRole
    {
        Name = "Raye Penber",
        BaseRole = EPlayerRoleDetail.Investigator,
        NoCard = true,
        Description = "Naomi Misora's fiancé. If Naomi really dies, he receives a copy of her notebook, whether or not anyone picks it up. Kira's team only learns that her notes were passed on.",
    });

    // Kira's spokesperson carries a one-use Death Note scrap (see TakadaScrap). No card: the host picks at random.
    internal static readonly CustomRole Takada = CustomRole.Add(new CustomRole
    {
        Name = "Kiyomi Takada",
        BaseRole = EPlayerRoleDetail.KillerHelp_2,
        NoCard = true,
        Description = "Kira's spokesperson hides a scrap of the Death Note. Once per match she can open the Death Note with it and write one name. Anyone nearby can see her writing, the scrap is gone once used, and the victim dies in a random way.",
    });

    // L's successor: takes over as N when Kira kills L (see Successor). No card: the host picks at random, never someone
    // who already has a mod role.
    internal static readonly CustomRole Successor = CustomRole.Add(new CustomRole
    {
        Name = "L's Successor",
        Key = "L Successor",
        BaseRole = EPlayerRoleDetail.Investigator,
        NoCard = true,
        Description = "An Investigator trained to take over from L. If Kira kills L while the Successor lives, the match goes on and the Successor becomes N (or L, after N). Killing the new N ends the match.",
    });

    // The rookie with a gun (see MatsudaGun). No card: the host picks one Investigator at random.
    internal static readonly CustomRole Matsuda = CustomRole.Add(new CustomRole
    {
        Name = "Touta Matsuda",
        BaseRole = EPlayerRoleDetail.Investigator,
        NoCard = true,
        InTraining = true, // testing: pick him directly in Training
        Description = "An Investigator with a gun. Once per match, during a meeting, he can shoot any player. If they are on Kira's team, they die. If not, Matsuda pays with his own life.",
    });

    static Ability ShinigamiEyesAbility(float cooldown, int usesPerMatch = 0, bool shared = false) => new()
    {
        SharedUses = shared,
        Name = "Shinigami Eyes",
        IconFile = "shinigami_eyes.png",
        Cooldown = cooldown,
        UsesPerMatch = usesPerMatch,
        Use = RevealGazedPlayer,
    };

    // Shows the true role of the player you're looking at above their head (see NameLabelPatch).
    static string RevealGazedPlayer(PlayerMovement me)
    {
        var target = me.GetGazingPlayer();
        if (target == null) { Ability.Show("Look at a player first."); return null; }
        // shortcut: reads the role this client already holds for the target; if the game hides
        // other players' roles from clients this shows the wrong role and the host must answer instead.
        NameLabelPatch.Revealed.Add(target.ActorID);
        if (target.nameUI != null) NameLabelPatch.Apply(target.nameUI);
        return $"Eyes used on {target.CharacterName}.";
    }
}
