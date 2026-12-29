using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The auras that sceptres grant (InstanceSessionPoe2.SceptreAuras.cs), each against the same fight with a sceptre that
/// grants another one; the amounts are those of the skills' data at the level that the sceptre's item level gives.</summary>
public class SceptreAurasPoe2Tests
{
    const string Sceptres = "Metadata/Items/Weapons/OneHandWeapons/Sceptres/FourSceptre", Fire = "6a", Ice = "6b", Lightning = "6c",
        Impurity = "Unique1", Discipline = "2", Transience = "12", Malice = "4", HeartOfIce = "8", Fulmination = "10";

    static bool Ready => PresetWorldPoe2.Ready;
    static uint Slot(int slot) => InstanceGemsPoe2.GemSkillId((byte)slot);
    static void Run(InstanceSessionPoe2 s, double from, double to) { for (double t = from; t < to; t += 1 / 30.0) s.Tick(t); }

    static Poe2Monster Still(int x, int y = 200, uint life = 100_000_000) => new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 60,
        new MonsterObjectPoe2(x, y, life, MonsterObjectPoe2.BaseComponents) { Rarity = MonsterRarity.Normal }) { LevelStats = new(60, 1000, 0, 0, 0, 0, 0) };

    static InstanceSessionPoe2 With(string sceptre, string skill = "IceNovaPlayer", int level = 10, params Poe2Monster[] monsters)
    {
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Warrior, [new(PresetWorldPoe2.Gems.Gems.Single(g => g.Effect.Id == skill).Hash, level, 0)],
            monsters.Length > 0 ? monsters : [Still(205)]);
        s.Arrange("wear", 0.01, Sceptres + sceptre);
        s.Arrange("mana", 0.01, "on");
        Run(s, 0.1, 1);
        return s;
    }

    // A stat of the worn sceptre's aura at its level.
    static int Amount(InstanceSessionPoe2 s, string effect, string stat) => PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == effect)
        .At(s.WeaponSkillLevel)!.Combat!.Sets![0].Stats[stat];

    static int[] Cast(InstanceSessionPoe2 s, double at, int monsters)
    {
        var before = Enumerable.Range(0, monsters).Select(s.MonsterLife).ToArray();
        s.Handle(PresetWorldPoe2.UseOn(Slot(0), s.MonsterId(0), 205, 200), at);
        s.Handle(Convert.FromHexString("01AC00"), at + 0.1);
        Run(s, at + 0.1, at + 2.4);
        return [.. before.Select((life, i) => life - s.MonsterLife(i))];
    }

    // A sceptre changed for another with none in between: every main hand's own skill has the same id.
    [Theory]
    [InlineData(Fire)]
    [InlineData(null)]
    public void A_sceptre_changed_for_another_brings_its_own_skill(string? first)
    {
        if (!Ready) return;
        const string Rattling = "1";
        uint own = Poe2StartingSkills.WeaponGrantedSkillId;
        int Taken(InstanceSessionPoe2 s) => (int)WornStats.Call(s, "MitigatePart", Poe2DamageType.Fire, 1000, 5.0)!;
        InstanceSessionPoe2 Changed(string from, string to)
        {
            var s = With(from);
            s.BonusSpirit = 1000;
            Run(s, 1, 4);
            s.Arrange("wear", 4, Sceptres + to);
            Run(s, 4, 9);
            return s;
        }
        if (first is null)      // the warriors go with their sceptre
        {
            var s = Changed(Rattling, Malice);
            Assert.Empty(s.MinionsOf(own));
            Assert.Contains(own, s.ActivePersistent);
            return;
        }
        var warriors = Changed(first, Rattling);
        Assert.Equal(2, warriors.MinionsOf(own).Count);
        Assert.Equal(Taken(With(Rattling)), Taken(warriors));                 // the purity's resistance is gone
        Assert.Equal(Taken(With(Fire)), Taken(Changed(Malice, Fire)));        // from one aura to another
    }

    // The aura is on as long as the sceptre is worn: a use of it, by a key it lies on, does not switch it off.
    [Fact]
    public void A_sceptres_own_aura_stays_on_when_it_is_used()
    {
        if (!Ready) return;
        uint own = Poe2StartingSkills.WeaponGrantedSkillId;
        var s = With(Fire);
        Assert.Contains(own, s.ActivePersistent);
        for (int use = 0; use < 3; use++)
        {
            s.Handle(PresetWorldPoe2.UseAt(own, 5, 0), 1 + use);
            s.Handle(Convert.FromHexString("01AC00"), 1.1 + use);
            Assert.Contains(own, s.ActivePersistent);
            Run(s, 1.1 + use, 2 + use);
            Assert.Contains(own, s.ActivePersistent);
        }
    }

    // The buff that the client shows an aura by goes and comes with it, in the hand and with the weapon set.
    [Theory]
    [InlineData(Fire, Ice, "player_aura_fire_resist", "player_aura_cold_resist")]
    [InlineData(Fire, Discipline, "player_aura_fire_resist", "player_aura_energy_shield")]
    [InlineData("1", Discipline, null, "player_aura_energy_shield")]
    public void The_buff_of_an_aura_goes_with_its_sceptre_and_the_other_ones_comes(string from, string to, string? goes, string comes)
    {
        if (!Ready || !ItemWorldPoe2.Ready) return;
        void Check(InstanceSessionPoe2 s, Action<double> change)
        {
            Run(s, 1, 3);
            if (goes is not null) Assert.Contains(goes, s.BuffsOn(s.PlayerId));
            Assert.DoesNotContain(comes, s.BuffsOn(s.PlayerId));
            change(3);
            Run(s, 3.01, 5);
            Assert.Contains(comes, s.BuffsOn(s.PlayerId));
            if (goes is not null) Assert.DoesNotContain(goes, s.BuffsOn(s.PlayerId));
            Assert.Empty(s.MinionsOf(Poe2StartingSkills.WeaponGrantedSkillId));
        }
        var hand = With(from);
        Check(hand, at => hand.Arrange("wear", at, Sceptres + to));
        SavedItem In(string sceptre, byte row) => ItemWorldPoe2.Item(ItemWorldPoe2.Types[Sceptres + sceptre], []) with { InventoryId = ItemWorldPoe2.Inventory(row) };
        var sets = ItemWorldPoe2.World([In(from, Poe2Equipment.Weapon1Row), In(to, Poe2Equipment.Weapon2Row)]);
        Check(sets, at => sets.Handle(Convert.FromHexString("00FE0001"), at));
    }

    [Theory]
    [Trait("Confirms", "PurityOfFirePlayer")]
    [InlineData(Fire, Poe2DamageType.Fire, "PurityOfFirePlayer")]
    [Trait("Confirms", "PurityOfIcePlayer")]
    [InlineData(Ice, Poe2DamageType.Cold, "PurityOfIcePlayer")]
    [Trait("Confirms", "PurityOfLightningPlayer")]
    [InlineData(Lightning, Poe2DamageType.Lightning, "PurityOfLightningPlayer")]
    [Trait("Confirms", "ImpurityPlayer")]
    [InlineData(Impurity, Poe2DamageType.Chaos, "ImpurityPlayer")]
    public void A_purity_takes_its_percent_off_the_hits_of_its_type(string sceptre, Poe2DamageType type, string effect)
    {
        if (!Ready) return;
        // What is left of a hit of 1000 of one type on the player.
        int Taken(string worn, Poe2DamageType of) => (int)WornStats.Call(With(worn), "MitigatePart", of, 1000, 1.0)!;
        int percent = Amount(With(sceptre), effect, $"base_skill_buff_{type.ToString().ToLowerInvariant()}_damage_resistance_%_to_apply");
        Assert.Equal(percent * 10, Taken(Malice, type) - Taken(sceptre, type));
        var other = type == Poe2DamageType.Fire ? Poe2DamageType.Cold : Poe2DamageType.Fire;
        Assert.Equal(Taken(Malice, other), Taken(sceptre, other));
    }

    [Fact]
    [Trait("Confirms", "DisciplinePlayer")]
    public void Discipline_gives_energy_shield_that_no_increase_scales_and_that_takes_a_hit()
    {
        if (!Ready) return;
        (int Shield, int Lost) Hit(string sceptre, int increase)
        {
            var s = With(sceptre);
            if (increase > 0) { s.BonusPlayerStats["maximum_energy_shield_+%"] = increase; WornStats.Call(s, "ForgetCombatStats"); WornStats.Call(s, "BuiltUpChanged", 1.0); }
            Run(s, 1, 12);
            var (life, shield) = (s.PlayerLife, s.PlayerEnergyShield);
            WornStats.Call(s, "GroundDamagePlayer", 10, 12.0);
            return (shield, life - s.PlayerLife);
        }
        Assert.Equal((0, 10), Hit(Malice, 0));
        int shield = Amount(With(Discipline), "DisciplinePlayer", "base_skill_buff_total_maximum_energy_shield_+_to_apply");
        Assert.Equal((shield, 0), Hit(Discipline, 0));
        Assert.Equal((shield, 0), Hit(Discipline, 100));
    }

    [Fact]
    [Trait("Confirms", "TransiencePlayer")]
    public void Transience_quickens_skills_and_their_cooldowns()
    {
        if (!Ready) return;
        (double Action, double Cooldown) Times(string sceptre)
        {
            var s = With(sceptre, "FrostBombPlayer");
            Cast(s, 1, 1);
            double action = s.LastPlayerAction!.Value.Seconds, start = 1;
            for (double t = 3.4; t < 30; t += 1 / 30.0)
            {
                s.Tick(t);
                bool used = s.Handle(PresetWorldPoe2.UseOn(Slot(0), s.MonsterId(0), 205, 200), t).Any(m => m[0] == 1 && m[1] == 0xc8);
                s.Handle(Convert.FromHexString("01AC00"), t);
                if (used) return (action, t - start);
            }
            return (action, 0);
        }
        var plain = Times(Malice);
        var with = Times(Transience);
        int Of(string stat) => Amount(With(Transience), "TransiencePlayer", $"base_skill_aura_buff_{stat}_+%_to_apply");
        Assert.Equal(1 + Of("skill_speed") / 100.0, plain.Action / with.Action, 2);
        Assert.True(plain.Cooldown > 3, $"{plain.Cooldown}");
        Assert.InRange(plain.Cooldown / with.Cooldown, 0.98 + Of("cooldown_recovery_speed") / 100.0, 1.02 + Of("cooldown_recovery_speed") / 100.0);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    [Trait("Confirms", "MalicePlayer")]
    public void Malice_weakens_the_enemies_in_the_presence()
    {
        if (!Ready) return;
        // One every 0.7 s that lasts 4 s: five at once. The monster 80 cells away is out of the presence.
        var s = With(Malice, monsters: [Still(205), Still(280)]);
        Run(s, 1, 8);
        Assert.InRange(s.MonsterCriticalWeakness(0, 8), 5, 6);
        Assert.Contains("critical_weakness", s.BuffsOn(s.MonsterId(0)));
        Assert.Equal(0, s.MonsterCriticalWeakness(1, 8));
        var none = With(Transience);
        Run(none, 1, 8);
        Assert.Equal(0, none.MonsterCriticalWeakness(0, 8));
        // Ten at most, each +1 % of all hits, on top of the chance and not a part of it.
        // The chance in percent: the highest roll that is still critical.
        double Share(int stacks)
        {
            var f = With(Transience);
            if (stacks > 0) WornStats.Call(f, "WeakenToCriticals", 0, stacks, 0u, 1.0, 1e6);
            double low = 0, high = 1;
            while (high - low > 1e-8)
            {
                f.CombatRandom = new SameRoll((low + high) / 2);
                WornStats.Call(f, "PlayerAttackRoll", 0, 0u, (200, 200), 1.0, 100);
                if (f.LastAttackCritical) low = (low + high) / 2; else high = (low + high) / 2;
            }
            return low * 100;
        }
        double plain = Share(0);
        Assert.InRange(plain, 1, 50);
        Assert.Equal(5, Share(5) - plain, 5);
        Assert.Equal(10, Share(25) - plain, 5);
    }

    // Ice Nova's own chance is 12 %: a roll just under it plus the stacks (ten at most) is critical, one just over is not.
    [Theory]
    [Trait("Confirms", "MalicePlayer")]
    [InlineData(0, 0.119, true)]
    [InlineData(0, 0.121, false)]
    [InlineData(5, 0.169, true)]
    [InlineData(5, 0.171, false)]
    [InlineData(25, 0.219, true)]
    [InlineData(25, 0.221, false)]
    public void Critical_Weakness_adds_to_a_spells_chance_too(int stacks, double roll, bool critical)
    {
        if (!Ready) return;
        var s = With(Transience);
        s.CombatRules = true;
        if (stacks > 0) WornStats.Call(s, "WeakenToCriticals", 0, stacks, 0u, 1.0, 1e6);
        s.CombatRandom = new SameRoll(roll);
        Assert.True(Cast(s, 2, 1)[0] > 0);
        Assert.Equal(critical, s.LastSpellCritical);
    }

    internal sealed class SameRoll(double value) : SteadyRandom
    {
        public override double NextDouble() => value;
    }

    [Fact]
    [Trait("Confirms", "HeartOfIcePlayer")]
    public void Heart_of_Ice_chills_what_is_in_the_presence_and_lets_it_freeze_sooner()
    {
        if (!Ready) return;
        // Without the levels' data a monster's life is its threshold: 75 to 112 cold is much to the weak one, and below 30 % to the other.
        Poe2Monster Weak(int x) => Still(x, life: 200);
        var s = With(HeartOfIce, monsters: [Weak(205), Weak(280), Still(195)]);
        Run(s, 1, 3);
        Assert.InRange(s.MonsterChillSlow(0, 3), 0.37, 0.5);
        Assert.Contains("chilled", s.BuffsOn(s.MonsterId(0)));
        Assert.Equal(0, s.MonsterChillSlow(1, 3));
        Assert.Equal(0, s.MonsterChillSlow(2, 3));
        Assert.Equal(0, With(Malice, monsters: [Weak(205)]).MonsterChillSlow(0, 1));

        // Hits of a thousandth of the freeze threshold each, one after another, until the monster is frozen.
        int Hits(string sceptre, int x)
        {
            var f = With(sceptre, monsters: [Still(x)]);
            int n = 0;
            for (; n < 5000 && !f.IsMonsterFrozen(0, 1); n++) WornStats.Call(f, "BarColdLightning", 0, 100_000, 0, 1.0, false, 0.0, 0u, 1.0);
            return n;
        }
        int plain = Hits(Malice, 205);
        Assert.InRange(plain, 100, 4999);
        double less = 1 + Amount(s, "HeartOfIcePlayer", "enemies_in_presence_freeze_threshold_+%_final") / 100.0;
        Assert.InRange(Hits(HeartOfIce, 205) / (double)plain, less - 0.005, less + 0.005);       // "10% less Freeze Threshold" at level 1
        Assert.Equal(plain, Hits(HeartOfIce, 280));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    [Trait("Confirms", "FulminationPlayer")]
    public void Fulmination_hits_up_to_eight_other_shocked_enemies()
    {
        if (!Ready) return;
        // Fireball on the first; the others stand behind the player, out of its burst, eleven of them shocked and one not.
        Poe2Monster[] around = [Still(205), .. Enumerable.Range(0, 12).Select(n => Still(172 + n % 4 * 2, 193 + n / 4 * 7))];
        double[] Mean(string sceptre, bool firstShocked)
        {
            var s = With(sceptre, "FireballPlayer", 10, around);
            var sum = new double[around.Length];
            double at = 1;
            for (int k = 0; k < 40; k++, at += 2.5)
            {
                for (int i = firstShocked ? 0 : 1; i < 12; i++) s.ShockMonster(i, at + 2.5);
                var lost = Cast(s, at, around.Length);
                for (int i = 0; i < sum.Length; i++) sum[i] += lost[i] / 40.0;
            }
            return sum;
        }
        var with = Mean(Fulmination, true);
        Assert.Equal(8, with.Skip(1).Count(d => d > 0));
        Assert.Equal(0, with[12]);
        double shared = 1 + Amount(With(Fulmination), "FulminationPlayer", "skill_wrath_aura_shared_damage_+%_to_other_shocked_enemies_in_presence") / 100.0;
        Assert.All(with.Skip(1).Where(d => d > 0), d => Assert.InRange(d / (with[0] / 2), shared - 0.01 - 1 / (with[0] / 2), shared + 0.01));     // a hit is rounded down: less than a point
                 // at level 1 90 % less of one of its two hits, the ball's and the burst's
        Assert.Equal(0, Mean(Malice, true).Skip(1).Sum());
        Assert.Equal(0, Mean(Fulmination, false).Skip(1).Sum());
    }
}
