using Game;

namespace ExtraPages;

// The mod's roles. To add one: add an entry below (see CustomRole for what each field does).
// It then gets its cards, its on/off setting, its handing-out and its name automatically.
static class Roles
{
    static Roles() { } // forces the entries below to register before Plugin.Load reads CustomRole.All
    internal static void Register() { }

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
        Description = "One Investigator carries a fake ID, and knows who Raye Penber is. The first time Kira writes the name from her stolen ID, nothing happens and her real ID comes back; after that it can be stolen normally.",
    });

    // Naomi's fiancé: when she really dies, he gets a copy of her notebook (see RayeNotebook). No card: the host picks at random.
    internal static readonly CustomRole Raye = CustomRole.Add(new CustomRole
    {
        Name = "Raye Penber",
        BaseRole = EPlayerRoleDetail.Investigator,
        NoCard = true,
        Description = "Naomi Misora's fiancé, and he knows who she is. If Naomi really dies, he receives a copy of her notebook, whether or not anyone picks it up. Kira's team only learns that her notes were passed on.",
    });

    // Kiyomi Takada carries a Death Note scrap (see TakadaScrap). No card: the host picks at random.
    internal static readonly CustomRole Takada = CustomRole.Add(new CustomRole
    {
        Name = "Kiyomi Takada",
        BaseRole = EPlayerRoleDetail.KillerHelp_2,
        NoCard = true,
        Description = "Kiyomi Takada hides a scrap of the Death Note. Each match she can write a limited number of players and criminals on it (1 and 5 unless the room changes it). An ID she takes can only be written the next day. Anyone nearby can see her writing, and the victim dies in a random way.",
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
        Description = "An Investigator with a gun. Once per match, during a meeting, he can shoot any player. If they are on Kira's team, they die. If not, Matsuda pays with his own life.",
    });

    // Changes the game's own Mello (see MelloConcealCarry): no card, every Mello gets it.
    internal static readonly CustomRole Mello = CustomRole.Add(new CustomRole
    {
        Name = "Mello",
        Upgrades = new[] { EPlayerRoleDetail.Terrorist },
        Description = $"Once both teams reach level {MelloConcealCarry.UnlockLevel}, Mello can conceal carry once per match. He can't use his gun that round. If he's arrested at the next meeting, he's treated as an Investigator: handcuffed instead of thrown out of the match, and he can't use his gun the round after either.",
        Abilities =
        {
            new Ability
            {
                Name = "Conceal Carry",
                IconFile = "conceal_carry.png",
                Cooldown = 0f,
                UsesPerMatch = 1,
                CanUse = MelloConcealCarry.CanUse,
                Use = MelloConcealCarry.Use,
            },
        },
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
        return $"Eyes used on {target.GetPlayerName(false, false)}.";
    }
}
