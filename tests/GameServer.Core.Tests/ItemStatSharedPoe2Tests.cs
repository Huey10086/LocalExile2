using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;
using Hits = GameServer.Core.Tests.ItemStatWeaponOnHitPoe2Tests;
using Unique = GameServer.Core.Tests.ItemStatUniqueHitsPoe2Tests;

namespace GameServer.Core.Tests;

/// <summary>The rules that stats of several uniques share: requirements, recovery that overflows, no energy shield, costs, curses, sockets.</summary>
[Collection(SharedState.Name)]
public class ItemStatSharedPoe2Tests : SharedState
{
    static bool Off => !PresetWorldPoe2.Ready || !ItemWorldPoe2.Ready;
    static Dictionary<string, int> Stats(params (string, int)[] stats) => stats.ToDictionary(s => s.Item1, s => s.Item2);
    static Accounts.SavedItem Placed(Accounts.SavedItem item, Poe2Items.ItemType type) => item with { InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(type)) };

    [Fact]
    public void Requirements_take_the_items_own_mods()
    {
        if (Off) return;
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        var mace = ItemWorldPoe2.Plain("One Hand Mace");
        var needs = mace.Requirements ?? new(0, 0, 0);
        Poe2Items.AttributeValues Of(params (string, int)[] local)
        {
            var s = Hits.World([Placed(Unique.Worn(mace, local), mace)], null);
            return Poe2ItemProperties.Requirements(s.Worn[Poe2Equipment.MainRow(0)].Single().Item, mace, ItemWorldPoe2.Mods, ItemWorldPoe2.Uniques);
        }
        Assert.Equal(needs, Of());
        Assert.Equal(needs with { Strength = needs.Strength + 100 }, Of(("local_strength_requirement_+", 100)));
        Assert.Equal(needs with { Intelligence = needs.Intelligence + 200 }, Of(("local_intelligence_requirement_+", 200)));
        Assert.Equal(new Poe2Items.AttributeValues(0, 0, 0), Of(("local_no_attribute_requirements", 1)));
    }

    // Echo of Kalandra's 90 and Horror's Flight's 1, whatever level the item says.
    [Theory]
    [InlineData(90, 1, 89, false)]
    [InlineData(90, 1, 90, true)]
    [InlineData(1, 65, 1, true)]
    public void The_level_requirement_may_be_overridden(int value, int says, int level, bool fits)
    {
        if (Off) return;
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        var ring = ItemWorldPoe2.Plain("Ring");
        var s = Hits.World([Placed(Unique.Worn(ring, [("local_level_requirement_override", value)]), ring)], null);
        var item = s.Worn[ItemWorldPoe2.RowOf(ring)].Single().Item with { RequiredLevel = says };
        Assert.Equal(fits, Poe2ItemProperties.MeetsRequirements(item, ring, level, 1000, 1000, 1000, ItemWorldPoe2.Mods, ItemWorldPoe2.Uniques));
    }

    // ---- Recovery that overflows, up to one and a half times the maximum ----

    [Theory]
    [InlineData("life_leech_can_overcap_life", "leech")]
    [InlineData("life_regeneration_can_overcap_life", "regeneration")]
    [InlineData("life_flask_recovery_can_overcap_life", "flask")]
    public void Recovery_overflows_the_maximum_life(string stat, string by)
    {
        if (Off) return;
        double Share(string? has, string recovery, double seconds)
        {
            var s = ItemWorldPoe2.World(recovery == "flask" ? [Flask("Greater Life Flask")] : []);
            if (has is not null) s.BonusPlayerStats[has] = 1;
            if (recovery == "regeneration") s.BonusPlayerStats["life_regeneration_rate_per_minute_%"] = 600;
            s.Tick(0.9);
            s.SetPools(life: s.Sheet.MaximumLife - 1);
            if (recovery == "leech") WornStats.Call(s, "Leech", InstanceCombatPoe2.LifePool, s.Sheet.MaximumLife * 3.0);
            if (recovery == "flask") s.Handle(Convert.FromHexString("008C0000000000"), 1);
            Bench.Play(s, 1, 1 + seconds);
            return (double)s.PlayerLife / s.Sheet.MaximumLife;
        }
        Assert.Equal(1, Share(null, by, 8), 1e-9);
        Assert.InRange(Share(stat, by, 8), by == "flask" ? 1.00001 : 1.49, 1.5);
        foreach (string other in new[] { "leech", "regeneration", "flask" }.Where(o => o != by)) Assert.Equal(1, Share(stat, other, 8), 1e-9);
    }

    [Fact]
    public void Mana_flasks_overflow_during_the_effect_of_the_chalice()
    {
        if (Off) return;
        int Most(bool chalice)
        {
            var s = ItemWorldPoe2.World([Flask("Greater Mana Flask", chalice ? [("local_unique_flask_mana_flask_recovery_can_overcap_mana_during_flask_effect", 1)] : [])]);
            s.Tick(0.9);
            s.SetPools(mana: s.Sheet.MaximumMana - 1);
            s.Handle(Convert.FromHexString("008C0000000001"), 1);
            Bench.Play(s, 1, 9);
            return s.PlayerMana - s.Sheet.MaximumMana;
        }
        Assert.Equal(0, Most(false));
        Assert.True(Most(true) > 0);
    }

    static Accounts.SavedItem Flask(string name, params (string, int)[] local)
    {
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        var type = ItemWorldPoe2.Types.Values.First(t => t.Name == name && t.Flask is not null);
        return Unique.Worn(type, local) with { InventoryId = InstanceFlasksPoe2.FlaskInventoryId, X = (byte)(type.Flask!.Type == 2 ? 1 : 0) };
    }

    [Theory]
    [InlineData("Life")]
    [InlineData("Mana")]
    public void A_flask_lasts_longer(string pool)
    {
        if (Off) return;
        double Seconds((string, int)[] local, int player = 0)
        {
            var s = ItemWorldPoe2.World([Flask($"Greater {pool} Flask", local)]);
            s.BonusPlayerStats["flask_duration_+%"] = player;
            foreach (string stat in new[] { "no_life_regeneration", "no_mana_regeneration" }) s.BonusPlayerStats[stat] = 1;
            s.Tick(0.9);
            s.SetPools(life: 1, mana: 1);
            s.Handle(Convert.FromHexString(pool == "Life" ? "008C0000000000" : "008C0000000001"), 1);
            return ((System.Collections.IEnumerable)SkillsEastWorldPoe2.Field(s, "_recoveries")!).Cast<object>().Sum(r => (double)r.GetType().GetField("Seconds")!.GetValue(r)!);
        }
        double plain = Seconds([]);
        Assert.Equal(plain * 1.5, Seconds([("local_flask_duration_+%", 50)]), 0.05);
        Assert.Equal(plain * 1.2, Seconds([], 20), 6);
    }

    [Fact]
    public void The_flask_goes_on_at_full_life()
    {
        if (Off) return;
        int Runs(params (string, int)[] local)
        {
            var s = ItemWorldPoe2.World([Flask("Greater Life Flask", local)]);
            s.Tick(0.9);
            s.SetPools(life: s.Sheet.MaximumLife - 1);
            s.Handle(Convert.FromHexString("008C0000000000"), 1);
            Bench.Play(s, 1, 2);
            Assert.Equal(s.Sheet.MaximumLife, s.PlayerLife);
            return ((System.Collections.ICollection)SkillsEastWorldPoe2.Field(s, "_recoveries")!).Count;
        }
        Assert.Equal((0, 1), (Runs(), Runs(("local_flask_effect_not_removed_at_full_life", 1))));
    }

    [Fact]
    public void There_is_no_energy_shield_but_its_maximum()
    {
        if (Off) return;
        (int Now, int Maximum) Of(int value)
        {
            var s = ItemWorldPoe2.World([Placed(ItemWorldPoe2.Item(ItemWorldPoe2.Plain("Amulet"), [ItemWorldPoe2.With(("base_maximum_energy_shield", 100))]), ItemWorldPoe2.Plain("Amulet"))]);
            s.BonusPlayerStats["cannot_have_current_energy_shield"] = value;
            s.SetPools(shield: 50, lostAt: 0);
            Bench.Play(s, 1, 20);
            return (s.PlayerEnergyShield, s.Sheet.MaximumEnergyShield);
        }
        var (plain, none) = (Of(0), Of(1));
        Assert.True(plain.Now == plain.Maximum && plain.Maximum >= 100, $"{plain}");
        Assert.Equal((0, plain.Maximum), none);
    }

    // ---- Costs, critical hits, curses ----

    [Theory]
    [InlineData(100)]
    [InlineData(10)]
    public void Skills_cost_a_share_of_the_mana_cost_as_life_too(int share)
    {
        if (Off) return;
        (int Mana, int Life) Paid(int value)
        {
            var (s, t) = Bench.Enter(Unique.Scene("plain", ("base_maximum_life", 1000), ("base_maximum_mana", 1000)), Stats(("base_skill_gain_life_cost_%_of_mana_cost", value)), "FireballPlayer");
            s.Arrange("mana", 0, "off");
            var (life, mana) = (s.PlayerLife, s.PlayerMana);
            s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 205, 200), t);
            return (mana - s.PlayerMana, life - s.PlayerLife);
        }
        var plain = Paid(0);
        Assert.True(plain is { Mana: > 0, Life: 0 }, $"{plain}");
        var with = Paid(share);
        Assert.Equal(plain.Mana, with.Mana);
        Assert.Equal(plain.Mana * share / 100.0, with.Life, 0.51);
    }

    [Fact]
    public void Critical_hits_of_the_weapon_have_no_bonus()
    {
        if (Off) return;
        double Hit(int critical, params (string, int)[] local) =>
            Unique.Swing(local, [("attack_minimum_added_physical_damage", 1000), ("attack_maximum_added_physical_damage", 1000), ("critical_strike_chance_+%", critical)]) is var (s, _, d)
                && s.LastAttackCritical == critical > 0 ? d : throw new InvalidOperationException("critical");
        Assert.True(Hit(1_000_000) > Hit(-100) * 1.5);
        Assert.Equal(Hit(-100), Hit(1_000_000, ("local_no_critical_strike_multiplier", 1)), 1.01);
    }

    [Fact]
    public void Curses_reach_hexproof_monsters()
    {
        if (Off) return;
        double Share(int hexproof, int ignore)
        {
            var s = Hits.World([], Hits.Level, monsterStats: ("hexproof", hexproof));
            s.BonusPlayerStats["ignore_hexproof"] = ignore;
            return s.MonsterCurseShare(0);
        }
        Assert.Equal((0, 1, 1), (Share(1, 0), Share(1, 1), Share(0, 0)));
    }

    // ---- Items ----

    [Theory]
    [InlineData("Helmet", "Body Armour", "body_armour")]
    [InlineData("Amulet", "Helmet", "helmet")]
    [InlineData("Ring", "Gloves", "gloves")]
    [InlineData("Belt", "Boots", "boots")]
    public void Sockets_give_what_they_give_another_piece(string worn, string like, string stat)
    {
        if (Off) return;
        stat = "local_item_benefit_socketable_as_if_" + stat;
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        // The base that has it as its implicit (Corona Amulet, Grasping Ring, Stalking Belt).
        var helmet = ItemWorldPoe2.Types.Values.FirstOrDefault(t => t.ClassName == worn && t.Implicits?.Any(m => m.Stats.Any(x => x?.Id == stat)) == true) ?? ItemWorldPoe2.Plain(worn);
        var body = ItemWorldPoe2.Plain(like);
        int n = 0;
        foreach (var rune in ItemWorldPoe2.Types.Values.Where(t => t.Socketable is not null))
        {
            var (own, bodys) = (Poe2ItemProperties.SocketedStats(rune, helmet), Poe2ItemProperties.SocketedStats(rune, body));
            Assert.Equal(bodys, Poe2ItemProperties.SocketedStats(rune, helmet, asClass: body.ItemClass));
            if (own.SequenceEqual(bodys)) continue;
            n++;
            Dictionary<string, int> Of(int flag)
            {
                // On a body armour's word it is a unique's, on the others the base's implicit.
                var saved = worn == "Helmet" ? Unique.Worn(helmet, flag != 0 ? [(stat, 1)] : []) : ItemWorldPoe2.Item(helmet, null, flag != 0 ? [new Accounts.SavedMod(helmet.Implicits!.First(m => m.Stats.Any(x => x?.Id == stat)).Hash, [1])] : []);
                var item = Hits.World([Placed(saved, helmet)], null).Worn[ItemWorldPoe2.RowOf(helmet)].Single().Item
                    with { Sockets = [new ItemSocket(default, Poe2Items.Create(rune))] };
                return Poe2ItemProperties.Stats(item, helmet, ItemWorldPoe2.Mods, ItemWorldPoe2.Uniques, ItemWorldPoe2.Types.Values.ToDictionary(t => t.Hash))
                    .Where(x => x.Id != stat).GroupBy(x => x.Id).ToDictionary(g => g.Key, g => g.Sum(x => x.Value));
            }
            foreach (var given in own) Assert.True(Of(0).ContainsKey(given.Id));
            foreach (var given in bodys) Assert.True(Of(1).ContainsKey(given.Id));
        }
        Assert.True(n > 0);
    }

    [Fact]
    public void Feral_holds_no_second_weapon()
    {
        if (Off) return;
        var (mace, shield) = (ItemWorldPoe2.Plain("One Hand Mace"), ItemWorldPoe2.Plain("TowerShield"));
        var feral = Stats(("keystone_feral", 1));
        Assert.Equal((true, false), (Poe2Equipment.Together(mace, mace), Poe2Equipment.Together(mace, mace, feral)));
        Assert.True(Poe2Equipment.Together(mace, shield, feral));
    }

    [Theory]
    [InlineData(50)]
    [InlineData(-50)]
    public void Minions_revive_faster(int percent)
    {
        if (Off) return;
        double Seconds(int value)
        {
            var (s, t) = Bench.Enter(Bench.Plain, Stats(("minion_resummon_speed_+%", value)), "SummonSkeletalWarriorsPlayer");
            t = Bench.Play(s, t, t + 1);
            var minion = ((System.Collections.IEnumerable)SkillsEastWorldPoe2.Field(s, "_minions")!).Cast<object>().First();
            WornStats.Call(s, "MinionDied", minion, t);
            return (double)SkillsEastWorldPoe2.Field(s, "_reviveAt")! - t;
        }
        Assert.Equal(InstanceSessionPoe2.ReviveSeconds, Seconds(0), 1e-6);
        Assert.Equal(InstanceSessionPoe2.ReviveSeconds / (1 + percent / 100.0), Seconds(percent), 1e-6);
    }

    [Fact]
    public void Sprinting_is_faster()
    {
        if (Off) return;
        double Sprint(int value)
        {
            var s = ItemWorldPoe2.World([]);
            s.BonusPlayerStats["sprint_movement_speed_+%"] = value;
            s.Tick(0.9);
            double walk = s.Walk.Speed;
            s.Handle(Convert.FromHexString("00630080B400000000"), 1);
            s.Handle(Convert.FromHexString("01A500000001030400FF0000000007FFFFFFE8"), 1);
            Bench.Play(s, 1.05, 1.8);
            Assert.True(s.Sprinting);
            return Math.Round(s.Walk.Speed / walk - 1, 4);
        }
        Assert.Equal((0.5, 0.7), (Sprint(0), Sprint(20)));
    }

    [Fact]
    public void Avatar_of_Fire_deals_fire_alone()
    {
        if (Off) return;
        double Hit(string type, int keystone) => Bench.Strike(Unique.Scene("with a mace", ($"attack_minimum_added_{type}_damage", 1000), ($"attack_maximum_added_{type}_damage", 1000), ("critical_strike_chance_+%", -100)),
            Stats(("keystone_avatar_of_fire", keystone)), null).Hit;
        double mace = Bench.Strike(Unique.Scene("with a mace", ("critical_strike_chance_+%", -100)), Stats(), null).Hit;
        // Of the thousand cold 750 is converted and dealt, the rest is not; so of the mace's own.
        double added = 1000 * PlainAttackPoe2.Grown;
        Assert.Equal((added + mace) * 0.75, Hit("cold", 1), 2.01);
        Assert.Equal(added + mace * 0.75, Hit("fire", 1), 2.01);
        Assert.Equal(added + mace, Hit("cold", 0), 2.01);
    }

    [Fact]
    public void Lightning_hits_electrocute()
    {
        if (Off) return;
        bool Electrocuted(int value)
        {
            var use = Bench.Strike(Unique.Scene("plain", ("damage_+%", 100_000), ("hit_damage_electrocute_multiplier_+%", 1_000_000)), Stats(("base_lightning_damage_can_electrocute", value)), "SparkPlayer", after: 0.2);
            return use.Session.MonsterElectrocuted(0, use.At);
        }
        Assert.Equal((true, false), (Electrocuted(1), Electrocuted(0)));
    }
}
