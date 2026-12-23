using Game;

namespace ExtraPages;

// The mod's roles. To add one: add an entry below (see CustomRole for what each field does), and its name and
// description to assets/lang/en.txt ("<Key or Name without spaces>.name" and ".desc").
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
        Abilities = { ShinigamiEyesAbility(cooldown: 0f, usesPerMatch: 1) },
    });

    // One Investigator per match carries a fake ID (see NaomiFakeIdPatch). No card: the host picks at random.
    internal static readonly CustomRole Naomi = CustomRole.Add(new CustomRole
    {
        Name = "Naomi Misora",
        BaseRole = EPlayerRoleDetail.Investigator,
        NoCard = true,
    });

    // Naomi's fiancé: when she really dies, he gets a copy of her notebook (see RayeNotebook). No card: the host picks at random.
    internal static readonly CustomRole Raye = CustomRole.Add(new CustomRole
    {
        Name = "Raye Penber",
        BaseRole = EPlayerRoleDetail.Investigator,
        NoCard = true,
    });

    // Kiyomi Takada carries a Death Note scrap (see TakadaScrap). No card: the host picks at random.
    internal static readonly CustomRole Takada = CustomRole.Add(new CustomRole
    {
        Name = "Kiyomi Takada",
        BaseRole = EPlayerRoleDetail.KillerHelp_2,
        NoCard = true,
    });

    // L's successor: takes over as N when Kira kills L (see Successor). No card: the host picks at random, never someone
    // who already has a mod role.
    internal static readonly CustomRole Successor = CustomRole.Add(new CustomRole
    {
        Name = "L's Successor",
        Key = "L Successor",
        BaseRole = EPlayerRoleDetail.Investigator,
        NoCard = true,
    });

    // The rookie with a gun (see MatsudaGun). No card: the host picks one Investigator at random.
    internal static readonly CustomRole Matsuda = CustomRole.Add(new CustomRole
    {
        Name = "Touta Matsuda",
        BaseRole = EPlayerRoleDetail.Investigator,
        NoCard = true,
    });

    // Changes the game's own Mello (see MelloConcealCarry): no card, every Mello gets it.
    internal static readonly CustomRole Mello = CustomRole.Add(new CustomRole
    {
        Name = "Mello",
        Upgrades = new[] { EPlayerRoleDetail.Terrorist },
        Abilities =
        {
            new Ability
            {
                Name = "Conceal Carry",
                IconFile = "conceal_carry.png",
                // Not 1: the game uses that (and its controller button) for Mello's gun, so one press armed this and lost him the shot.
                Key = UnityEngine.InputSystem.Key.Digit3,
                Action = InputActions.EActions.Common_PageLeft_2, // 3, or the left trigger
                Cooldown = 0f,
                UsesPerMatch = 1,
                CanUse = MelloConcealCarry.CanUse,
                Use = MelloConcealCarry.Use,
            },
        },
    });

    static Ability ShinigamiEyesAbility(float cooldown, int usesPerMatch = 0) => new()
    {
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
        if (target == null) { Ability.Show(Lang.T("misa.look_first")); return null; }
        // shortcut: reads the role this client already holds for the target; if the game hides
        // other players' roles from clients this shows the wrong role and the host must answer instead.
        NameLabelPatch.Revealed.Add(target.ActorID);
        if (target.nameUI != null) NameLabelPatch.Apply(target.nameUI);
        return Lang.T("misa.used", target.PlainName());
    }
}
