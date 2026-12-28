using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Scenes and probes of the Archon buffs and of the debuffs on the player.</summary>
static partial class PlayerStatBenchPoe2
{
    static Func<InstanceSessionPoe2, double, double> AsArchon(string buff, double after = 0) => (s, t) => { s.GainArchon(buff, t); return after > 0 ? Play(s, t, t + after) : t; };

    static Func<InstanceSessionPoe2, double, double> Cursed(string buff, params (string, int)[] stats) => (s, t) => { s.CursePlayer(buff, 20, stats, t); return t; };
    static Func<InstanceSessionPoe2, double, double> After(Func<InstanceSessionPoe2, double, IEnumerable<byte[]>> act) => (s, t) => { act(s, t).ToList(); return t; };

    static IEnumerable<Scene> DebuffScenes() =>
    [
        new("enfeebled", Before: Cursed(InstanceSessionPoe2.EnfeebleCurse, ("damage_+%_final_from_enfeeble", -20))),
        new("cursed with Vulnerability", new Dictionary<string, int> { ["base_physical_damage_reduction_rating"] = 1000 }, Before: Cursed(InstanceSessionPoe2.VulnerabilityCurse, ("base_total_armour_-", 200))),
        new("cursed with Temporal Chains", Before: Cursed(InstanceSessionPoe2.TemporalChainsCurse, ("action_speed_+%_final_from_temporal_chains", -30), ("buff_time_passed_+%_other_than_temporal_chains", -40))),
        new("cursed with Elemental Weakness", Before: Cursed(InstanceSessionPoe2.ElementalWeaknessCurse, ("elemental_resistance_%_from_curse", -30))),
        new("cursed with Despair", Before: Cursed(InstanceSessionPoe2.DespairCurse, ("base_chaos_damage_resistance_%", -30))),
        new("hindered", Before: After((s, t) => s.HinderPlayer(t))), new("maimed", Before: After((s, t) => s.MaimPlayer(t))),
        new("hindered with a totem", Weapon: BaseOf(5), Also: "ShockwaveTotemPlayer", Before: (s, t) => { t = Calls(s, t); s.HinderPlayer(t).ToList(); return t; }),
        Lasting("frozen, with much life", Hurt("", 2000, Poe2DamageType.Cold, "active_skill_hit_damage_freeze_multiplier_+%_final")),
        Lasting("bleeding and poisoned", Hurt("", 1000, Poe2DamageType.Physical, "attacks_inflict_bleeding_on_hit", "global_poison_on_hit")),
        Lasting("chilled with a totem", TotemThen("chilled")), Lasting("shocked with a totem", TotemThen("shocked")), Lasting("ignited with a totem", TotemThen("ignited")),
        new("as an Elemental Archon", Before: AsArchon(InstanceSessionPoe2.ElementalArchon)), new("as a Flame Archon", Before: AsArchon(InstanceSessionPoe2.FlameArchon)),
        new("with Heat"),
        new("hinders", new Dictionary<string, int> { ["spells_chance_to_hinder_on_hit_%"] = 100 }, Before: After((s, t) => s.HinderMonster(0, 0, t))),
        new("as an Archon of Undeath", Before: AsArchon(InstanceSessionPoe2.UndeathArchon)),
    ];

    static Scene TotemThen(string ailing) => Scenes0(ailing) is var s ? s with { Foe = s.Foe! with { SwingMs = 10_000 }, Weapon = BaseOf(5), Also = "ShockwaveTotemPlayer", Before = (x, t) => s.Before!(x, Calls(x, t, 240)) } : s;
    static Scene Scenes0(string ailing) => ailing switch
    {
        "chilled" => Hurt("", 3840, Poe2DamageType.Cold, "never_freeze"), "shocked" => Hurt("", 1000, Poe2DamageType.Lightning, "shock_chance_+%"), _ => Hurt("", 1000, Poe2DamageType.Fire, "ignite_chance_+%"),
    };
    static Func<Scene, IReadOnlyDictionary<string, int>?, double> LastsOnYou(Func<InstanceSessionPoe2, double, bool> there) => (scene, stats) =>
    {
        var (s, t) = Enter(scene with { Foe = scene.Foe! with { SwingMs = scene.Foe.SwingMs > 2000 ? scene.Foe.SwingMs : 60_000 } }, stats);
        return there(s, t) ? FirstSeen(s, t, at => !there(s, at)) : double.NaN;
    };

    /// <summary>What a damage over time of 1000 (and a half, for the whole points) on the player takes of its life in its one second.</summary>
    public static double OverTime(InstanceSessionPoe2 s, double t, string kind, int withered)
    {
        for (int k = 0; k < withered; k++) s.WitherPlayer(60, t).ToList();
        int was = s.PlayerLife;
        Ask<IEnumerable<byte[]>>(s, "AddPlayerDot", kind, 1000.5, 1.0, false, "ignited", t).ToList();
        Play(s, t, t + 2);
        return was - s.PlayerLife;
    }

    static double FirstSeen(InstanceSessionPoe2 s, double t, Func<double, bool> there, double most = 60)
    {
        for (double from = t; t < from + most; t = Play(s, t, t + 0.05)) if (there(t)) return t - from;
        return double.NaN;
    }

    // Percent of the rolls that bring an Archon after what `act` does.
    static Func<Scene, IReadOnlyDictionary<string, int>?, double> ArchonChance(string gem, string archon, params (string, int)[] more) => (scene, stats) =>
    {
        double low = 0, high = 1;
        for (int k = 0; k < 12; k++)
        {
            double roll = (low + high) / 2;
            bool gained = false;
            Left(gem, (s, t) => { gained = s.Archon(t) == archon; return 0; }, null, more)(scene with { Before = (s, t) => { s.ChargeRandom = new Rolls(roll); return t; } }, stats);
            if (gained) low = roll; else high = roll;
        }
        return Math.Round(low * 100);
    };

    static IEnumerable<KeyValuePair<string, Func<Scene, IReadOnlyDictionary<string, int>?, double>>> DebuffProbes() => new Dictionary<string, Func<Scene, IReadOnlyDictionary<string, int>?, double>>
    {
        ["Elemental Archon once all the mana is spent"] = Still((s, t) =>
        {
            // The last point of as much as the maximum, and not a point before it.
            Ask<IEnumerable<byte[]>>(s, "ArchonOnMana", s.Sheet.MaximumMana - 1, t).ToList();
            bool early = s.Archon(t) is not null;
            Ask<IEnumerable<byte[]>>(s, "ArchonOnMana", 1, t).ToList();
            return !early && s.Archon(t) == InstanceSessionPoe2.ElementalArchon ? 1 : 0;
        }),
        // An ignite of 1000 for one second on a player with five Withered.
        ["an ignite once Withered"] = (scene, stats) =>
        {
            var (s, t) = Enter(With(scene, ("base_maximum_life", 20_000), ("no_life_regeneration", 1)), stats);
            return OverTime(s, t, "ignite", withered: 5);
        },
        ["fire resistance after an exposing hit"] = (scene, stats) =>
        {
            var (s, t) = Enter(With(scene with { Foe = new Foe(100, Poe2DamageType.Fire, new Dictionary<string, int> { ["inflict_exposure_on_hit_%_chance"] = 100 }) }, ("base_maximum_life", 20_000)), stats);
            double was = s.PlayerResistance(Poe2DamageType.Fire, t);
            return s.PlayerResistance(Poe2DamageType.Fire, NextHit(s, t)) - was;
        },
        ["Archon seconds"] = Still((s, t) => FirstSeen(s, t, at => s.Archon(at) is null)),
        ["Archon recovery seconds"] = Still((s, t) => { s.LoseArchon(t); return s.ArchonRecovering(t) ? FirstSeen(s, t, at => !s.ArchonRecovering(at)) : 0; }),
        ["immune to Ignite"] = Still((s, t) => s.PlayerAilmentImmune(PlayerAilmentPoe2.Ignite, t) ? 1 : 0), ["immune to Shock"] = Still((s, t) => s.PlayerAilmentImmune(PlayerAilmentPoe2.Shock, t) ? 1 : 0),
        ["immune to Chill and Freeze"] = Still((s, t) => s.PlayerAilmentImmune(PlayerAilmentPoe2.Chill, t) && s.PlayerAilmentImmune(PlayerAilmentPoe2.Freeze, t) ? 1 : 0),
        ["immune to Bleeding"] = Still((s, t) => s.PlayerAilmentImmune(PlayerAilmentPoe2.Bleed, t) ? 1 : 0),
        ["Elemental Archon's chance on an Ignite"] = ArchonChance("FireballPlayer", InstanceSessionPoe2.ElementalArchon, Ignites),
        ["action speed lost"] = Still((s, t) => -s.PlayerActionSlow(t)), ["Hinder on you"] = Still((s, t) => { s.HinderPlayer(t).ToList(); return -s.PlayerMovementSlow(t); }),
        ["Maim on you"] = Still((s, t) => { s.MaimPlayer(t).ToList(); return -s.PlayerMovementSlow(t); }), ["Blind on you"] = Still((s, t) => { s.BlindPlayer(t).ToList(); return s.PlayerBlinded(t) ? 1 : 0; }),
        ["blinded by your own Blind"] = Cast("FlashGrenadePlayer", 4, (s, t) => s.PlayerBlinded(t) ? 1 : 0, 18),
        ["curses after a mana flask"] = Still((s, t) => { s.SetPools(mana: 1); s.Handle(Drink(1), t); return s.PlayerCurses(t).Count; }),
        ["curses after channelling"] = (scene, stats) =>
        {
            var (s, t) = Enter(scene, stats, "FlameblastPlayer");
            s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 205, 200), t);
            return Then(() => t = Play(s, t, t + 3), () => s.PlayerCurses(t).Count);
        },
        ["Hinder's chance with a spell"] = (scene, stats) =>
        {
            double low = 0, high = 1;
            for (int k = 0; k < 12; k++)
            {
                double roll = (low + high) / 2;
                bool hindered = Left("FireballPlayer", (s, t) => s.MonsterHindered(0, t) < 1 ? 1 : 0, null)(scene with { Before = (s, t) => { s.DebuffRandom = new Rolls(roll); return t; } }, stats) > 0;
                if (hindered) low = roll; else high = roll;
            }
            return Math.Round(low * 100);
        },
        ["seconds of Hinder"] = Lasts("FireballPlayer", (s, t) => s.MonsterHindered(0, t) < 1, null, ("spells_chance_to_hinder_on_hit_%", 100)),
        ["bleeding on you"] = (scene, stats) => Enter(With(Scenes["bleeding"], ("base_maximum_life", 20_000)), stats) is var (s, t) ? s.PlayerDots(t).GetValueOrDefault("bleeding") : 0,
        ["damaging ailments on you"] = Still((s, t) => s.PlayerDots(t).Count), ["Freeze on you, seconds"] = LastsOnYou((s, t) => s.PlayerFrozen(t)),
        ["Shock on you, seconds"] = LastsOnYou((s, t) => s.PlayerShock(t) > 0), ["Chill on you, seconds"] = LastsOnYou((s, t) => s.PlayerChill(t) > 0), ["Ignite on you, seconds"] = LastsOnYou((s, t) => s.PlayerDots(t).ContainsKey("ignite")),
        // The shield at half: its recharge begins after its delay.
        ["Elemental Archon from the recharge"] = (scene, stats) => Enter(With(scene, ("base_maximum_energy_shield", 5000)), stats) is var (s, t)
            ? Then(() => s.SetPools(shield: 2500, lostAt: t), () => s.Archon(Play(s, t, t + 0.2)) is null && s.Archon(Play(s, t + 0.2, t + 8)) == InstanceSessionPoe2.ElementalArchon ? 1 : 0) : 0,
    };
}
