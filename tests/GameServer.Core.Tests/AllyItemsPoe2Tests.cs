using System.Collections;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;

namespace GameServer.Core.Tests;

/// <summary>The stats of items about the player's allies, corpses, curses and Spirit (InstanceSessionPoe2.AllyItems.cs, and those that
/// had no test of their own): each with and without it, by the amount of its text. Data/item-stat-marks-minions.tsv names them.</summary>
public class AllyItemsPoe2Tests
{
    const string Warriors = "SummonSkeletalWarriorsPlayer", Snipers = "SummonSkeletalSnipersPlayer", Mace = "ArmourBreakerPlayer";
    const string Champion = "Metadata/Items/Armours/BodyArmours/FourBodyStr12", Regalia = "Metadata/Items/Weapons/TwoHandWeapons/TwoHandSwords/FourTwoHandSword14";

    static InstanceSessionPoe2 World(string effect, IReadOnlyList<Poe2Monster> monsters, string[] others, params (string Stat, int Value)[] stats)
    {
        var s = Fight(effect, 20, monsters, CharacterClass.Witch, null, others);
        (s.BonusSpirit, s.CombatRules, s.MonsterCriticals) = (2000, true, false);
        foreach (var (stat, value) in stats) s.BonusPlayerStats[stat] = value;
        Run(s, 0.1, 1);
        foreach (var m in Minions(s)) { Set(m, "FreeAt", 1000.0); Set(m, "Hit", null); }
        return s;
    }

    // Middle damage, and one roll for every chance.
    sealed class Fixed(double roll) : SteadyRandom
    {
        public override double NextDouble() => roll;
        public override int Next(int a, int b) => a + (b - 1 - a) / 2;
        public override int Next(int b) => b / 2;   // Enfeeble, the middle one of the five curses by name
    }

    static object? Call(InstanceSessionPoe2 s, string method, params object?[] with) => WornStats.Call(s, method, with);
    static List<object> Minions(InstanceSessionPoe2 s) => [.. ((IList)SkillsEastWorldPoe2.Field(s, "_minions")!).Cast<object>()];
    static T Get<T>(object of, string field) => (T)of.GetType().GetField(field)!.GetValue(of)!;
    static void Set(object of, string field, object? value) => of.GetType().GetField(field)!.SetValue(of, value);
    static uint IdOf(object minion) => Get<uint>(minion, "Id");
    static int Most(object minion) => (int)minion.GetType().GetProperty("MaximumLife")!.GetValue(minion)!;
    static void Place(object minion, int x, int y, double at) => Get<object>(minion, "Walk").GetType().GetMethod("Place")!.Invoke(Get<object>(minion, "Walk"), [(x, y), at]);

    // The base worn as it drops, with its implicit modifiers and further local stats beside them.
    static Poe2Items.ItemType Wear(InstanceSessionPoe2 s, string id, byte row, params (string Stat, int Value)[] more)
    {
        var type = PresetWorldPoe2.Items[id];
        if (more.Length > 0)
        {
            type = type with { Implicits = [.. type.Implicits ?? [], new("Test", 65001, [.. more.Select(m => new Poe2Items.ModRange(m.Stat, m.Value, m.Value))])] };
            ((Dictionary<uint, Poe2Items.ItemType>)SkillsEastWorldPoe2.Field(s, "_itemTypesByHash")!)[type.Hash] = type;
        }
        var sent = new List<byte[]>();
        SceneSetup.Undress(s, 0.05, sent);
        Assert.True(SceneSetup.PutOn(s, Poe2Items.Create(type) with { Mods = Poe2Items.RollImplicits(type, new Random(1)) }, type, row, sent));
        SceneSetup.Dressed(s, sent);
        return type;
    }

    // ---- the allies in the presence ----

    [Theory]
    [InlineData(0, true, 0)]
    [InlineData(25, true, 25)]
    [InlineData(25, false, 0)]
    public void Allies_gain_a_share_of_their_damage_as_fire(int percent, bool near, double fire)
    {
        if (!Ready) return;
        var s = World(Warriors, [Still(300, 300)], [], ("allies_in_presence_damage_%_to_gain_as_fire", percent));
        var ally = Minions(s)[0];
        Place(ally, near ? 203 : 300, near ? 200 : 303, 1);
        var parts = (DamagePoe2)Call(s, "MinionParts", ally, 100.0, 1.0)!;
        Assert.Equal((100 + fire, fire), (parts.Total, parts.Fire));
        Set(ally, "TotemRadius", 30.0);   // a totem is an ally too
        Assert.Equal(fire, ((DamagePoe2)Call(s, "MinionParts", ally, 100.0, 1.0)!).Fire);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_champion_cuirass_lends_its_armour_to_the_allies(bool near)
    {
        if (!Ready) return;
        double Armour(bool worn, out int own, out int share)
        {
            var s = World(Warriors, [], []);
            (own, share) = (0, 0);
            if (worn)
            {
                Wear(s, Champion, Poe2Equipment.BodyArmourRow);
                own = (((int Armour, int, int))Call(s, "WornDefences", Poe2Equipment.BodyArmourRow)!).Armour;
                share = (int)Call(s, "WeaponLocal", Poe2Equipment.BodyArmourRow, "local_%_of_item_armour_granted_to_allies_in_presence")!;
            }
            Place(Minions(s)[0], near ? 203 : 300, 200, 1);
            return (double)Call(s, "AllyArmour", Minions(s)[0], 1.0)!;
        }
        double without = Armour(false, out _, out _), with = Armour(true, out int item, out int percent);
        Assert.InRange(percent, 10, 15);
        Assert.True(item >= 446);
        Assert.Equal(near ? item * percent / 100 : 0, with - without, 6);
    }

    [Theory]
    [InlineData(null, ChargeTypePoe2.Endurance, 2, 0)]
    [InlineData("share_charges_with_allies_in_your_presence", ChargeTypePoe2.Endurance, 2, 2)]
    [InlineData("share_charges_with_allies_in_your_presence", ChargeTypePoe2.Power, 2, 2)]
    [InlineData("endurance_only_conduit", ChargeTypePoe2.Endurance, 0, 2)]
    [InlineData("endurance_only_conduit", ChargeTypePoe2.Frenzy, 2, 0)]
    [InlineData("frenzy_only_conduit", ChargeTypePoe2.Frenzy, 0, 2)]
    [InlineData("frenzy_only_conduit", ChargeTypePoe2.Power, 2, 0)]
    [InlineData("power_only_conduit", ChargeTypePoe2.Power, 0, 2)]
    [InlineData("power_only_conduit", ChargeTypePoe2.Endurance, 2, 0)]
    [InlineData(Poe2PassiveStats.Conduit, ChargeTypePoe2.Frenzy, 0, 2)]
    public void Charges_go_to_the_allies_too_or_instead(string? stat, ChargeTypePoe2 type, int player, int ally)
    {
        if (!Ready) return;
        var s = World(Warriors, [], [], stat is null ? [] : [(stat, 1)]);
        var (near, far) = (Minions(s)[0], Minions(s)[1]);
        Place(near, 203, 200, 1);
        Place(far, 320, 200, 1);
        var sent = s.GainCharges(type, 2, 1);
        Assert.Equal((player, ally, 0), (s.Charges(type, 1), s.AllyCharges(IdOf(near), type, 1), s.AllyCharges(IdOf(far), type, 1)));
        bool Shown(uint id) => sent.Any(m => (m[0] << 8 | m[1]) == InstanceBuffsPoe2.AddBuffId && System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) == id);
        Assert.Equal((ally > 0, false), (Shown(IdOf(near)), Shown(IdOf(far))));
        s.GainCharges(type, 2, 2);
        Assert.Equal(ally > 0 ? 3 : 0, s.AllyCharges(IdOf(near), type, 2));      // three at most
        Assert.Equal(0, s.AllyCharges(IdOf(near), type, 17.1));                 // for 15 seconds
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void A_life_remnant_heals_the_allies_too(int stat)
    {
        if (!Ready) return;
        var s = World(Warriors, [Still(200, 201)], ["LifeRemnantsPlayer"], ("remnants_affect_allies_in_presence", stat));
        var (near, far) = (Minions(s)[0], Minions(s)[1]);
        Place(near, 206, 200, 1);
        Place(far, 320, 200, 1);
        foreach (var m in new[] { near, far }) Set(m, "Life", 1);
        WornStats.Set(s, "_playerLife", 10);
        Call(s, "LeaveLifeRemnant", 0, 1.0);
        Run(s, 1.03, 1.2);
        int gained = s.PlayerLife - 10;
        Assert.True(gained > 5);
        Assert.Equal((stat == 0 ? 1 : Math.Min(Most(near), 12), 1), (Get<int>(near, "Life"), Get<int>(far, "Life")));   // level 1: 11 life
    }

    // Monsters in a half circle before the archer: each projectile of a shot strikes one of them, however wide the fan.
    [Theory]
    [InlineData(0, 0, 0)]        // a plain shot, which lands without a volley
    [InlineData(100, 2, 2)]
    [InlineData(250, 3.3, 3.7)]
    public void Minions_fire_further_projectiles(int percent, double least, double most)
    {
        if (!Ready) return;
        double struck = 0;
        const int Shots = 60;
        var s = World(Snipers, [.. Enumerable.Range(0, 41).Select(k => Still(300 + (int)Math.Round(12 * Math.Cos((k - 20) * Math.PI / 40)), 300 + (int)Math.Round(12 * Math.Sin((k - 20) * Math.PI / 40)), level: 1))], [], ("minion_chance_to_fire_1_additional_projectile_%_with_rollover", percent));
        var archer = Minions(s)[0];
        Place(archer, 300, 300, 1);
        var attack = Get<Poe2Monster>(archer, "Monster").Attack!;
        for (int n = 0; n < Shots; n++)
        {
            int[] before = [.. Enumerable.Range(0, 41).Select(s.MonsterLife)];
            double at = 2 + n;
            Assert.Equal(percent > 0, (bool)Call(s, "MinionVolley", archer, attack, (300, 300), (312, 300), at)!);
            for (double t = at; t < at + 0.9; t += 0.05) Call(s, "ScheduledTick", t);
            struck += Enumerable.Range(0, 41).Count(i => s.MonsterLife(i) < before[i]);
        }
        Assert.InRange(struck / Shots, least, most);
    }

    // ---- corpses ----

    [Theory]
    [InlineData(true, "undead", 0.1)]
    [InlineData(true, "demon", 0.1)]
    [InlineData(true, "beast", 0)]
    [InlineData(false, "undead", 0)]
    public void A_regalia_longsword_purifies_whom_it_kills(bool purifies, string category, double share)
    {
        if (!Ready) return;
        const int Life = 100_000;
        var s = World(Mace, [Still(203, 200, Life, level: 1), Still(203, 214, level: 1), Still(203, 240, level: 1)], []);
        string variety = Still(0, 0).VarietyId;
        s.MonsterTags = new(new Dictionary<string, string[]> { [variety] = [category] });
        // The weapon that the gem asks for, with the sword's own implicit modifier.
        var implicits = PresetWorldPoe2.Items[Regalia].Implicits!.Single().Stats.Single();
        Assert.Equal(("local_weapon_purifies_corpse_on_killing_blow_chance_%", 100), (implicits.Id, implicits.Min));
        Wear(s, Base(Gem(Mace).Weapons![0]), Poe2Equipment.MainRow(0), purifies ? [(implicits.Id, implicits.Min)] : []);
        WornStats.SetMonsterLife(s, 0, 1);
        Use(s, 2, 4, 3);
        Assert.True(s.MonsterLife(0) <= 0);
        Assert.Equal(!purifies, (bool)Call(s, "UsableCorpse", 0)!);
        Assert.Equal((share * Life, 0.0), (Lost(s, 1), Lost(s, 2)));
    }

    // "Gain {0} Life (Mana) Flask Charges when you Consume a Corpse" (Briskwrap).
    [Theory]
    [InlineData("Detonate Dead")]
    [InlineData("Unearth")]
    public void A_worn_item_gives_flask_charges_for_a_consumed_corpse(string skill)
    {
        if (!Ready) return;
        const string Life = "gain_X_life_flask_charges_on_using_corpse", Mana = "gain_X_mana_flask_charges_on_using_corpse";
        Assert.Equal((23, 20, false), FlaskSupportsPoe2Tests.Consumes(skill, null, 0, (Life, 3)));
        Assert.Equal((20, 22, false), FlaskSupportsPoe2Tests.Consumes(skill, null, 0, (Mana, 2)));
    }

    // ---- curses on the player ----

    static readonly Dictionary<string, (string Stat, int Value)[]> Curses = new()
    {
        [InstanceSessionPoe2.EnfeebleCurse] = [("damage_+%_final_from_enfeeble", -20)], [InstanceSessionPoe2.VulnerabilityCurse] = [("base_total_armour_-", 16)],
        [InstanceSessionPoe2.TemporalChainsCurse] = [("action_speed_+%_final_from_temporal_chains", -40), ("buff_time_passed_+%_other_than_temporal_chains", -25)],
        [InstanceSessionPoe2.ElementalWeaknessCurse] = [("elemental_resistance_%_from_curse", -40)], [InstanceSessionPoe2.DespairCurse] = [("base_chaos_damage_resistance_%", -35)],
    };

    [Theory]
    [InlineData(0, true, false)]
    [InlineData(1, true, true)]
    [InlineData(1, false, true)]       // its time is over
    [InlineData(1, null, false)]       // no totem, a minion
    public void A_random_curse_falls_on_the_player_when_a_totem_dies(int level, bool? killed, bool cursed)
    {
        if (!Ready) return;
        var seen = new HashSet<string>();
        for (int seed = 0; seed < 30; seed++)
        {
            var s = World(Warriors, [], [], ("randomly_cursed_when_totems_die_curse_level", level));
            WornStats.Set(s, "_random", new Random(seed));
            var totem = Minions(s)[0];
            if (killed is not null) Set(totem, "TotemRadius", 30.0);
            if (killed == false) { Set(totem, "Expires", 1.5); Run(s, 1.5, 1.6); }
            else Call(s, "HurtMinion", totem, 1_000_000, 1.5, false);
            var curses = s.PlayerCurses(1.7);
            Assert.Equal(cursed ? 1 : 0, curses.Count);
            if (!cursed) continue;
            seen.Add(curses[0]);
            foreach (var (stat, value) in Curses[curses[0]]) Assert.Equal(value, (int)Call(s, "PlayerDebuffStat", stat)!);
            Assert.Empty(s.PlayerCurses(9.7));      // 8 seconds
            Assert.Single(s.PlayerCurses(9.3));
        }
        if (cursed) Assert.Equal(Curses.Keys.Order(), seen.Order());
    }

    [Fact]
    public void A_totems_curse_ignores_the_limit_of_one()
    {
        if (!Ready) return;
        var s = World(Warriors, [], [], ("randomly_cursed_when_totems_die_curse_level", 1));
        WornStats.Set(s, "_random", new Fixed(0));      // Enfeeble
        s.CursePlayer(InstanceSessionPoe2.DespairCurse, 30, Curses[InstanceSessionPoe2.DespairCurse], 1).ToList();
        Set(Minions(s)[0], "TotemRadius", 30.0);
        Call(s, "HurtMinion", Minions(s)[0], 1_000_000, 1.5, false);
        Assert.Equal(new[] { InstanceSessionPoe2.DespairCurse, InstanceSessionPoe2.EnfeebleCurse }.Order(), s.PlayerCurses(1.6).Order());
        s.CursePlayer(InstanceSessionPoe2.VulnerabilityCurse, 30, Curses[InstanceSessionPoe2.VulnerabilityCurse], 2).ToList();   // takes Despair's place alone
        Assert.Equal(new[] { InstanceSessionPoe2.EnfeebleCurse, InstanceSessionPoe2.VulnerabilityCurse }.Order(), s.PlayerCurses(2.1).Order());
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    public void Immune_to_curses(int stat, int curses)
    {
        if (!Ready) return;
        var s = World(Warriors, [], [], ("immune_to_curses", stat));
        s.CursePlayer(InstanceSessionPoe2.EnfeebleCurse, 30, Curses[InstanceSessionPoe2.EnfeebleCurse], 1).ToList();
        Assert.Equal(curses, s.PlayerCurses(1.1).Count);
    }

    [Theory]
    [InlineData("utility_charm_curse_immunity", true)]
    [InlineData("utility_charm_freeze_immunity", false)]
    public void A_cleansing_charm_is_used_when_the_player_is_cursed(string charm, bool used)
    {
        if (!Ready) return;
        var (s, t) = Bench.Enter(Bench.Plain with { Charm = charm });
        int Charges() => s.Flasks.First(f => f.X == 2).Item.Charges;
        int full = Charges();
        s.CursePlayer(InstanceSessionPoe2.EnfeebleCurse, 30, Curses[InstanceSessionPoe2.EnfeebleCurse], t).ToList();
        Assert.Equal((used, used ? 0 : 1), (Charges() < full, s.PlayerCurses(t + 0.1).Count));
        s.CursePlayer(InstanceSessionPoe2.EnfeebleCurse, 30, Curses[InstanceSessionPoe2.EnfeebleCurse], t + 1).ToList();   // immune for its 3 seconds
        Assert.Equal(used ? 0 : 1, s.PlayerCurses(t + 1.1).Count);
    }

    // ---- the player's curses ----

    [Theory]
    [InlineData("EnfeeblePlayer", 25, 1.25)]
    [InlineData("FireballPlayer", 25, 1)]
    public void Curse_skills_are_cast_faster(string skill, int percent, double faster)
    {
        if (!Ready) return;
        double Seconds(int stat)
        {
            var s = World(skill, [Still(210, 200, level: 1)], [], ("curse_cast_speed_+%", stat));
            s.Handle(PresetWorldPoe2.UseAt(Slot(), 10, 0), 2);
            return Convert.ToDouble(SkillsEastWorldPoe2.Field(s, "_attackFreeAt")) - 2;
        }
        double plain = Seconds(0);
        Assert.InRange(plain, 0.2, 3);
        Assert.Equal(faster, plain / Seconds(percent), 2);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Curses_that_never_expire(int stat)
    {
        if (!Ready) return;
        var s = World("EnfeeblePlayer", [Still(210, 200, level: 1)], [], ("curses_never_expire", stat));
        Use(s, 2, 6, 10);
        Assert.Contains("EnfeeblePlayer", s.MonsterDebuffs(0, 6));
        Assert.Equal(stat, s.MonsterDebuffs(0, 600).Count);
    }

    [Theory]
    [InlineData(0, 1, 1.5)]
    [InlineData(1, 2, 3)]
    public void Whispers_of_Doom_allows_a_second_curse_and_doubles_the_delay(int stat, int curses, double delay)
    {
        if (!Ready) return;
        var s = World("EnfeeblePlayer", [Still(210, 200, level: 1)], ["DespairPlayer"], ("keystone_hex_master", stat));
        double cast = double.NaN, landed = double.NaN;
        s.Handle(PresetWorldPoe2.UseAt(Slot(), 10, 0), 2);
        s.Handle(Release, 2.05);
        for (double t = 2.05; t < 9; t += 0.01)
        {
            s.Tick(t);
            if (double.IsNaN(cast) && ((ICollection)SkillsEastWorldPoe2.Field(s, "_pendingCurses")!).Count > 0) cast = t;
            if (double.IsNaN(landed) && s.MonsterDebuffs(0, t).Count > 0) landed = t;
        }
        Assert.Equal(delay, landed - cast, 1);
        Assert.Single(s.MonsterDebuffs(0, 9));
        Use(s, 14, 18, 10);
        Use(s, 18, 21.5, 10, slot: 1);
        Assert.Equal(curses, s.MonsterDebuffs(0, 21.5).Count);
    }

    // ---- Spirit ----

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void Hits_with_the_weapon_count_the_spirit(int each)
    {
        if (!Ready) return;
        double Hit((string, int)[] local, params (string Stat, int Value)[] stats)
        {
            var s = World(Mace, [Still(203, 200, level: 1)], [], stats);
            s.BonusSpirit = 105;
            Wear(s, Base(Gem(Mace).Weapons![0]), Poe2Equipment.MainRow(0), local);
            WornStats.Set(s, "_random", new Fixed(0.5));
            s.CombatRandom = new Fixed(0.5);
            Use(s, 2, 4, 3);
            int tens = s.SpiritMaximum / 10;
            Assert.InRange(tens, 10, 40);
            _tens = tens;
            return Lost(s, 0);
        }
        double plain = Hit([]);
        double with = Hit([("local_hits_minimum_added_physical_damage_per_10_spirit", each), ("local_hits_maximum_added_physical_damage_per_10_spirit", each)]);
        double flat = Hit([], ("attack_minimum_added_physical_damage", each * _tens), ("attack_maximum_added_physical_damage", each * _tens));
        Assert.True(with > plain + each * 10, $"{plain} {with}");
        Assert.Equal(flat, with);
    }
    int _tens;

    [Theory]
    [InlineData("plain")]
    [InlineData("with Herald of Ash")]       // which reserves some
    public void Spell_damage_counts_the_unreserved_spirit(string scene)
    {
        if (!Ready) return;
        var of = Bench.Scenes[scene];
        double Hit(int stat, out int free)
        {
            var hit = Bench.Strike(of, new Dictionary<string, int> { ["spell_damage_+%_per_10_unreserved_spirit"] = stat }, "FireballPlayer");
            free = hit.Session.SpiritMaximum - hit.Session.SpiritReserved;
            if (scene != "plain") Assert.True(hit.Session.SpiritReserved > 0);
            return hit.Hit;
        }
        double plain = Hit(0, out int unreserved), with = Hit(10, out _);
        double already = Bench.Strike(of, new Dictionary<string, int> { ["spell_damage_+%"] = unreserved / 10 * 10 }, "FireballPlayer").Hit;
        Assert.True(plain > 0 && with > plain * 2);
        Assert.Equal(already, with);
    }
}
