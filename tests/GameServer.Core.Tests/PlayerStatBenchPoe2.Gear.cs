using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Scenes and probes of what counts by the gear, the socketed supports and the flasks.</summary>
static partial class PlayerStatBenchPoe2
{
    // Support gems of these colours (1 red, 2 green, 3 blue), three to a skill gem: skill gems in the slots from 1 on.
    static Scene Supported(string name, int red, int green, int blue) => new(name, Colours: [.. Enumerable.Repeat(1, red), .. Enumerable.Repeat(2, green), .. Enumerable.Repeat(3, blue)]);

    static IEnumerable<SavedGem> ColouredSupports(IReadOnlyList<int> colours)
    {
        var gems = PresetWorldPoe2.Gems.Gems;
        var skills = gems.Where(g => g.Kind == Poe2Gems.SkillKind && g.Effect.Is("Spell") && g.Weapons is not { Count: > 0 }).OrderBy(g => g.Row).ToList();
        for (int k = 0; k < colours.Count; k++)
        {
            int slot = 2 + k / 5;
            if (k % 5 == 0) yield return new SavedGem(skills[k / 5].Hash, 1, slot);
            int nth = colours.Take(k).Count(c => c == colours[k]);
            yield return new SavedGem(gems.Where(g => g.Kind == Poe2Gems.SupportKind && g.Colour == colours[k]).OrderBy(g => g.Row).ElementAt(nth).Hash, 1, slot, k % 5);
        }
    }

    static IEnumerable<Scene> GearScenes() =>
    [
        Supported("nine red supports", 9, 0, 0), Supported("ten red supports", 10, 0, 0), Supported("nine green supports", 0, 9, 0), Supported("ten green supports", 0, 10, 0),
        Supported("nine blue supports", 0, 0, 9), Supported("ten blue supports", 0, 0, 10), Supported("four red supports", 4, 0, 0), Supported("five red supports", 5, 0, 0),
        Supported("four green supports", 0, 4, 0), Supported("five green supports", 0, 5, 0), Supported("four blue supports", 0, 0, 4), Supported("five blue supports", 0, 0, 5),
        Supported("five supports of each colour", 5, 5, 5), Supported("five, five and four supports", 5, 5, 4),
        Supported("most supports red", 3, 2, 1), Supported("most supports green", 1, 3, 2), Supported("most supports blue", 1, 2, 3), Supported("as many red as green supports", 3, 3, 1),
        Supported("as many blue as green supports", 0, 3, 3),
        new("life flask used, very low", Before: (s, t) => { s.Handle(Drink(0), t); s.SetPools(life: Math.Max(1, s.Sheet.MaximumLife / 10)); return t; }),
        new("life flasks empty", Before: (s, t) => { Empty(s, 0); return t; }),
        new("mana flask at nine charges", Before: (s, t) => { Charged(s, 1, 9); return t; }), new("mana flask at ten charges", Before: (s, t) => { Charged(s, 1, 10); return t; }),
        new("recharge begun", new Dictionary<string, int> { ["base_maximum_energy_shield"] = 5000 }, Before: (s, t) => { s.SetPools(shield: 100, lostAt: t - 60); return Play(s, t, t + 0.2); }),
        new("recharge begun three seconds ago", new Dictionary<string, int> { ["base_maximum_energy_shield"] = 5000 }, Before: (s, t) => { s.SetPools(shield: 100, lostAt: t - 60); return Play(s, t, t + 3); }),
        new("armoured", new Dictionary<string, int> { ["base_physical_damage_reduction_rating"] = 1000 }),
        new("armoured, with an energy shield", new Dictionary<string, int> { ["base_physical_damage_reduction_rating"] = 1000, ["base_maximum_energy_shield"] = 10_000 }),
        new("armoured, energy shield low", new Dictionary<string, int> { ["base_physical_damage_reduction_rating"] = 1000, ["base_maximum_energy_shield"] = 10_000 }, Before: (s, t) => { s.SetPools(shield: 3000, lostAt: t + 60); return t; }),
        new("with much energy shield", new Dictionary<string, int> { ["base_maximum_energy_shield"] = 10_000 }),
        Wearing("with a strong helmet", "Helmet", "Str"), Wearing("with an agile helmet", "Helmet", "Dex"), Wearing("with a wise helmet", "Helmet", "Int"),
        Wearing("with strong gloves", "Gloves", "Str"), Wearing("with strong boots", "Boots", "Str"), Wearing("with wise boots", "Boots", "Int"),
        new("a spell cast", AnyWearer, StrongestOf(10), Before: Calls, Also: "FireballPlayer"),
        new("life flasks empty, with a great mace", AnyWearer, StrongestOf(10), Before: (s, t) => { Empty(s, 0); return t; }),
        new("a hundred more of each attribute, with a great mace", new Dictionary<string, int> { ["additional_all_attributes"] = 100, ["global_no_attribute_requirements"] = 1 }, StrongestOf(10)),
    ];

    // A piece of armour with these defences, of the highest level.
    static Poe2Items.ItemType PieceOf(string className, string letters) => PresetWorldPoe2.Items.Values
        .Where(t => t.ClassName == className && t.DropLevel > 0 && System.Text.RegularExpressions.Regex.IsMatch(t.Id, "(?<!Str|Dex|Int)" + letters + "[0-9]+$") && Item.CanSerialize(t.Components))
        .OrderByDescending(t => t.DropLevel).ThenBy(t => t.Row).First();
    static Scene Wearing(string name, string className, string letters) => new(name, AnyWearer, OffHand: PieceOf(className, letters).Id);

    /// <summary>The Strength the scene's piece asks for.</summary>
    public static int StrengthAsked(Scene scene) => PresetWorldPoe2.Items.Values.First(t => t.Id == scene.OffHand) is var type
        ? Poe2ItemProperties.Requirements(Poe2Items.Create(type), type, PresetWorldPoe2.Mods).Strength : 0;

    static void Charged(InstanceSessionPoe2 s, int slot, int charges) => s.SetFlaskCharges(slot, charges);
    static void Empty(InstanceSessionPoe2 s, int slot) => Charged(s, slot, 0);

    // One slot's flask drunk, and something read a moment after.
    static Func<Scene, IReadOnlyDictionary<string, int>?, double> AfterDrink(int slot, Func<InstanceSessionPoe2, double, double> read, double after = 0) => (scene, stats) =>
    {
        var (s, t) = Enter(With(scene, ("base_maximum_life", 5000), ("base_maximum_mana", 5000)), stats);
        s.SetPools(life: s.Sheet.MaximumLife / 5, mana: s.Sheet.MaximumMana / 5);
        t = Play(s, t, t);
        s.Handle(Drink(slot), t);
        return read(s, after > 0 ? Play(s, t, t + after) : t);
    };

    static Func<Scene, IReadOnlyDictionary<string, int>?, double> LastsAfterDrink(int slot, Func<InstanceSessionPoe2, double, bool> there) => (scene, stats) =>
    {
        double t0 = 0;
        return AfterDrink(slot, (s, t) => { t0 = t; return there(s, t) ? FirstSeen(s, t, at => !there(s, at)) : 0; })(scene, stats);
    };

    static IEnumerable<KeyValuePair<string, Func<Scene, IReadOnlyDictionary<string, int>?, double>>> GearProbes() => new Dictionary<string, Func<Scene, IReadOnlyDictionary<string, int>?, double>>
    {
        ["Guard from a life flask"] = AfterDrink(0, (s, t) => s.PlayerGuard(t)),
        ["Guard's seconds"] = LastsAfterDrink(0, (s, t) => s.PlayerGuard(t) > 0),
        ["Onslaught's seconds"] = LastsAfterDrink(0, (s, t) => s.HasPlayerBuff("onslaught", t)),
        ["mana from a life flask"] = (scene, stats) => { int was = 0; return AfterDrink(0, (s, t) => { was = s.PlayerMana; int gave = 0; for (double end = t + 12, at = t; at < end; at = Play(s, at, at + 0.1)) gave = Math.Max(gave, s.PlayerMana - was); return gave; })(With(scene, ("no_inherent_mana_regeneration", 1)), stats); },
        ["life from a mana flask in all"] = AfterDrink(1, (s, t) => { int was = s.PlayerLife; Play(s, t, t + 12); return s.PlayerLife - was; }),
        ["life from a life flask at once"] = (scene, stats) => { int was = 0; return AfterDrink(0, (s, t) => s.PlayerLife - was)(scene with { Before = (s, t) => { was = 0; return t; } }, stats); },
        ["mana flask's charges in ten seconds"] = (scene, stats) => { var (s, t) = Enter(scene, stats); int was = s.FlaskCharges(1); Play(s, t, t + 10.1); return s.FlaskCharges(1) - was; },
        ["life paid for a fireball"] = (scene, stats) => { var (s, t) = Enter(scene, stats, "FireballPlayer"); int was = s.PlayerLife; s.Arrange("mana", t, "off"); t = Play(s, t, t + 0.1); was = s.PlayerLife; UseGem(s, t); return was - s.PlayerLife; },
        ["mana paid for a fireball"] = (scene, stats) => { var (s, t) = Enter(scene, stats, "FireballPlayer"); int was = s.PlayerMana; s.Arrange("mana", t, "off"); t = Play(s, t, t + 0.1); was = s.PlayerMana; UseGem(s, t); return was - s.PlayerMana; },
        ["fireball's quality"] = (scene, stats) => Enter(scene, stats, "FireballPlayer").Session.GemQualityInUse(0),
        ["fireball's level"] = (scene, stats) => Enter(scene, stats, "FireballPlayer").Session.GemLevelInUse(0),
        ["ice nova's level"] = (scene, stats) => Enter(scene, stats, "IceNovaPlayer").Session.GemLevelInUse(0),
        ["essence drain's level"] = (scene, stats) => Enter(scene, stats, "EssenceDrainPlayer").Session.GemLevelInUse(0),
        ["fire trap's level"] = (scene, stats) => Enter(scene, stats, "FireTrapThrowPlayer").Session.GemLevelInUse(0),
        ["life lost to a chaos skill"] = (scene, stats) => { var (s, t) = Enter(With(scene, ("base_maximum_life", 5000)), stats, "EssenceDrainPlayer"); int was = s.PlayerLife; s.Arrange("mana", t, "off"); t = Play(s, t, t + 0.1); was = s.PlayerLife; UseGem(s, t); return Math.Round(100.0 * (was - s.PlayerLife) / s.Sheet.MaximumLife, 1); },
        ["shield lost to a chaos skill"] = (scene, stats) => { var (s, t) = Enter(With(scene, ("base_maximum_energy_shield", 5000)), stats, "EssenceDrainPlayer"); int was = s.PlayerEnergyShield; s.Arrange("mana", t, "off"); t = Play(s, t, t + 0.1); was = s.PlayerEnergyShield; UseGem(s, t); return Math.Round(100.0 * (was - s.PlayerEnergyShield) / s.Sheet.MaximumEnergyShield, 1); },
        ["shield lost to a fire skill"] = (scene, stats) => { var (s, t) = Enter(With(scene, ("base_maximum_energy_shield", 5000)), stats, "FireballPlayer"); int was = s.PlayerEnergyShield; s.Arrange("mana", t, "off"); t = Play(s, t, t + 0.1); was = s.PlayerEnergyShield; UseGem(s, t); return was - s.PlayerEnergyShield; },
        ["shield from a block"] = (scene, stats) => OnBlock(s => s.PlayerEnergyShield)(With(scene, ("base_maximum_energy_shield", 100), ("energy_shield_delay_-%", -90)), stats),
        ["immune to Poison"] = Still((s, t) => s.PlayerAilmentImmune(PlayerAilmentPoe2.Poison, t) ? 1 : 0),
        ["immune to Chill"] = Still((s, t) => s.PlayerAilmentImmune(PlayerAilmentPoe2.Chill, t) ? 1 : 0),
        ["most fire resistance"] = Resisting(Poe2DamageType.Fire), ["most cold resistance"] = Resisting(Poe2DamageType.Cold), ["most lightning resistance"] = Resisting(Poe2DamageType.Lightning),
        ["armour met by a hit"] = (scene, stats) => ArmourMet(scene, stats, projectile: false, 1), ["armour met by a projectile"] = (scene, stats) => ArmourMet(scene, stats, projectile: true, 1),
        ["armour met by a hit from seven metres"] = (scene, stats) => ArmourMet(scene, stats, projectile: false, 7),
    };

    static Func<Scene, IReadOnlyDictionary<string, int>?, double> Resisting(Poe2DamageType type) => (scene, stats) =>
        Enter(With(scene, ("base_resist_all_elements_%", 500)), stats) is var (s, t) ? s.PlayerResistance(type, t) : 0;

    // How many times its armour the player meets a hit with.
    static double ArmourMet(Scene scene, IReadOnlyDictionary<string, int>? stats, bool projectile, double metres)
    {
        var at = 200 - (int)Math.Round(InstanceSessionPoe2.AreaCells(10 * metres));
        var (s, t) = Enter(scene with { Targets = [new Target(at)] }, stats);
        return s.DefendsWithNow(0, projectile, t);
    }
}
