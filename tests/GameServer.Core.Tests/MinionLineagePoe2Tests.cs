using System.Reflection;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The lineage supports of the minions' gems (InstanceSessionPoe2.MinionLineage.cs), each with and without it.</summary>
[Collection(SharedState.Name)]
public sealed class MinionLineagePoe2Tests : IDisposable
{
    readonly bool _extras = MonsterObjectPoe2.AllowNoDataExtras;
    public MinionLineagePoe2Tests() => MonsterObjectPoe2.AllowNoDataExtras = true;
    public void Dispose() => MonsterObjectPoe2.AllowNoDataExtras = _extras;

    const string Wolf = "SummonAzmerianWolfPlayer", Warriors = "SummonSkeletalWarriorsPlayer", Snipers = "SummonSkeletalSnipersPlayer";
    const string Zombie = "Metadata/Monsters/Zombies/CourtGuardZombieUnarmed";
    static readonly uint Command = InstanceGemsPoe2.FurtherSkillId(0);
    static bool Ready => SkillsWestWorldPoe2.Ready;

    static Poe2Gems.Gem Support(string name) => PresetWorldPoe2.Gems.Gems.First(g => g.Kind == Poe2Gems.SupportKind && g.Name == name && g.SupportData is not null);
    static Poe2Monster Still(int x, int y, uint life = 10_000_000) => new(Zombie, 1736, 60,
        new MonsterObjectPoe2(x, y, life, MonsterObjectPoe2.BaseComponents)) { LevelStats = new(60, 1000, 0, 0, 1000, 0, 0) };

    static InstanceSessionPoe2 World(string skill, string? support, params Poe2Monster[] monsters)
    {
        var gem = PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == skill);
        List<SavedGem> gems = [new(gem.Hash, 20, 0), .. support is null ? Array.Empty<SavedGem>() : [new(Support(support).Hash, 1, 0, 0)]];
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Witch, gems, monsters.Length > 0 ? monsters : [Still(400, 200)]);
        (s.CombatRules, s.PlayerClips) = (true, PresetWorldPoe2.Clips);
        return s;
    }

    static List<byte[]> Run(InstanceSessionPoe2 s, double from, double until)
    {
        var sent = new List<byte[]>();
        for (double t = from; t < until; t += 0.05) sent.AddRange(s.Tick(t));
        return sent;
    }

    static uint First(InstanceSessionPoe2 s) => s.MinionsOf(InstanceGemsPoe2.GemSkillId(0))[0];
    static object Minion(InstanceSessionPoe2 s, uint id) => WornStats.Call(s, "FindMinion", id)!;
    static T Of<T>(object o, string field) => (T)o.GetType().GetField(field, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(o)!;
    static T Call<T>(InstanceSessionPoe2 s, string method, params object?[] args) => (T)WornStats.Call(s, method, args)!;
    static int Row(string buff) => Poe2Buffs.Load(PresetWorldPoe2.Table("buffs.json")).Find(buff)!.Row;
    static bool Adds(byte[] m, uint on, string buff) => (m[0] << 8 | m[1]) == InstanceBuffsPoe2.AddBuffId
        && System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) == on && (m[15] << 8 | m[16]) == Row(buff);

    static int Deals(InstanceSessionPoe2 s, uint minion, double now)
    {
        int before = s.MonsterLife(0);
        WornStats.Call(s, "MinionDamagesMonster", Minion(s, minion), 0, 1000, now);
        return before - s.MonsterLife(0);
    }

    // What the player's life and the minion's lose by a hit on the player.
    static (int Player, int Minion) PlayerHit(InstanceSessionPoe2 s, uint minion)
    {
        int player = s.PlayerLife, life = s.MinionLife(minion)!.Value;
        WornStats.Call(s, "DamagePlayer", new Poe2Monsters.Attack(400, 400, 1000, 7, 21391, 26777), 2.0, 0, false);
        return (player - s.PlayerLife, life - s.MinionLife(minion)!.Value);
    }

    // "deal no Damage", "cannot be Damaged".
    [Fact]
    public void Brutus_brain_minions_neither_deal_nor_take_damage()
    {
        if (!Ready) return;
        foreach (string? support in new[] { null, "Brutus' Brain" })
        {
            var s = World(Warriors, support);
            Run(s, 0.05, 2);
            uint minion = First(s);
            int taken = MinionCostSupportsPoe2Tests.Takes(s, minion, Poe2DamageType.Fire, 20, 2), life = s.MinionLife(minion)!.Value;
            WornStats.Call(s, "HurtMinion", Minion(s, minion), 5, 2.0, true);
            Assert.Equal((support is null, support is null ? 5 : 0), (taken > 0, life - s.MinionLife(minion)!.Value));
            Assert.Equal(support is null, Deals(s, minion, 2) > 0);
        }
        SupportProof.Of("Brutus' Brain", "minions_cannot_be_damaged", "minions_deal_no_damage");
    }

    // Undying for 20 seconds with 40 % attack and cast speed, and a Soul (1 %) for each enemy that dies in its presence (4 metres).
    [Fact]
    public void Tecrods_revenge_fights_on_faster_and_eats_souls()
    {
        if (!Ready) return;
        var s = World(Warriors, "Tecrod's Revenge", [.. Enumerable.Range(0, 3).Select(k => Still(204 + k, 206, 1000)), Still(600, 200, 1000), Still(400, 400)]);
        Run(s, 0.05, 2);
        uint minion = First(s);
        var m = Minion(s, minion);
        double Speed(double now) => Call<double>(s, "MinionSpeedMore", m, now);
        double alive = Speed(2);
        void Kill(int i, double now) => _ = s.DamageMonsterQuietly(i, s.MonsterLife(i), now).Count();
        Kill(0, 2);
        Assert.Equal(alive, Speed(2), 6);                                   // alive it has no Soul Eater
        WornStats.Call(s, "HurtMinion", m, 1_000_000, 2.0, true);
        Assert.Equal(1, s.MinionLife(minion));
        Assert.Equal(alive + 0.40, Speed(2), 6);
        Kill(1, 2); Kill(2, 2); Kill(3, 2);                                 // the last is far away
        Assert.Equal(alive + 0.42, Speed(2), 6);
        Assert.Contains(Run(s, 2, 2.2), x => Adds(x, minion, "soul_eater"));
        Assert.Equal(alive + 0.42, Speed(6.4), 6);
        Assert.Equal(alive + 0.41, Speed(6.6), 6);
        Assert.Equal(alive + 0.40, Speed(7.1), 6);
        Run(s, 2.2, 21.9);
        Assert.Contains(minion, s.MinionIds);
        Run(s, 21.9, 22.2);
        Assert.DoesNotContain(minion, s.MinionIds);

        var plain = World(Warriors, null);
        Run(plain, 0.05, 2);
        uint dies = First(plain);
        WornStats.Call(plain, "HurtMinion", Minion(plain, dies), 1_000_000, 2.0, true);
        Assert.DoesNotContain(dies, plain.MinionIds);
        SupportProof.Of("Tecrod's Revenge", "support_last_gasp_minion_soul_eater_while_undying", "support_last_gasp_duration_ms", "support_last_gasp_attack_and_cast_speed_+%_while_undying");
    }

    // 30 % less life, a tenth of the player's hits, and twice that back as life over 8 seconds.
    [Fact]
    public void Romiras_requital_gives_back_twice_what_the_companion_takes()
    {
        if (!Ready) return;
        (int Life, (int Player, int Minion) Hit, double Recoups, double Later) Of(string? support)
        {
            var s = World(Wolf, support);
            Run(s, 1, 2);
            uint wolf = First(s);
            int life = s.MinionLife(wolf)!.Value;
            var hit = PlayerHit(s, wolf);
            double all = s.RecoupLeft;
            Run(s, 2, 6);
            return (life, hit, all, s.RecoupLeft);
        }
        var (plain, with) = (Of(null), Of("Romira's Requital"));
        Assert.Equal(0, plain.Recoups);
        Assert.Equal(0, plain.Hit.Minion);
        Assert.Equal(plain.Life * 0.7, with.Life, 1.0);
        Assert.Equal(plain.Hit.Player * 0.1, with.Hit.Minion, 1.0);
        Assert.Equal(2.0 * with.Hit.Minion, with.Recoups, 6);
        Assert.InRange(with.Later, with.Recoups * 0.48, with.Recoups * 0.52);
        SupportProof.Of("Romira's Requital", "support_trusty_companion_minion_life_+%_final", "support_loyalty_parent_damage_takes_%_from_companion_life",
            "loyalty_%_of_redirected_damage_recouped_as_life_for_owner");
    }

    // Gigantic (20 % more life and damage), 4 evasion rating and 4 deflection rating for each 10 of the player's.
    [Fact]
    public void Tangmazus_thurible_makes_it_gigantic_evasive_and_deflecting()
    {
        if (!Ready) return;
        (int Life, double Damage, double Evasion, double Player, int Hit, bool Shown) Of(string? support, int deflection)
        {
            var s = World(Wolf, support);
            s.BonusPlayerStats["base_evasion_rating"] = 1234;
            s.BonusPlayerStats["additional_deflection_rating"] = deflection;
            var sent = Run(s, 1, 2);
            uint wolf = First(s);
            var m = Minion(s, wolf);
            int life = s.MinionLife(wolf)!.Value;
            double evasion = Call<double>(s, "AllyEvasion", m, 2.0);
            s.CombatRandom = new ItemWorldPoe2.Always(0);
            return (life, Call<double>(s, "MinionDamageMore", m, 2.0), evasion, s.PlayerEvasion(2),
                MinionCostSupportsPoe2Tests.Takes(s, wolf, Poe2DamageType.Fire, 1000, 2), sent.Any(x => Adds(x, wolf, "support_tangmazu_thurible_visuals")));
        }
        const string Thurible = "Tangmazu's Thurible";
        var (plain, with, deflects) = (Of(null, 5000), Of(Thurible, 0), Of(Thurible, 5000));
        Assert.Equal((false, true), (plain.Shown, with.Shown));
        Assert.Equal(plain.Life * 1.2, with.Life, 1.0);
        Assert.Equal(plain.Damage * 1.2, with.Damage, 6);
        Assert.True(with.Player >= 1234);
        Assert.Equal(plain.Evasion + 4 * Math.Floor(with.Player / 10), with.Evasion, 6);
        Assert.Equal(plain.Hit, with.Hit);
        Assert.Equal(with.Hit * 0.6, deflects.Hit, 1.0);
        SupportProof.Of(Thurible, "companions_are_gigantic", "companion_tangmazu_thurible_visual_effect",
            "companion_evasion_rating_+_per_10_summoner_evasion_rating", "companion_deflection_rating_+_per_10_summoner_deflection_rating");
    }

    // "10% increased Critical Hit Chance for each time you've Critically Struck Recently with an Attack, up to 100%", "5% increased
    // Critical Bonus ..., up to 50%".
    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(3, 30, 15)]
    [InlineData(12, 100, 50)]
    public void Viridis_lead_counts_the_players_critical_attacks(int criticals, int chance, int bonus)
    {
        if (!Ready) return;
        foreach (bool supported in new[] { false, true })
        {
            var s = World(Wolf, supported ? "Viridi's Lead" : null);
            Run(s, 1, 2);
            uint wolf = First(s);
            var m = Minion(s, wolf);
            s.CombatRandom = new ItemWorldPoe2.Always(0);
            for (int k = 0; k < criticals; k++) WornStats.Call(s, "HitMonsterOnce", 0, 10, 10, 0, (398, 200), true, 2.0);
            if (criticals > 0) Assert.True(s.LastAttackCritical);
            double own = Of<Poe2Monster>(m, "Monster").Variety!.Critical / 100.0 * (1 + (supported ? chance : 0) / 100.0);
            double Critical(double roll, double now) { s.CombatRandom = new ItemWorldPoe2.Always(roll / 100); return Call<double>(s, "AllyCritical", m, 0, now); }
            Assert.True(own > 0);
            Assert.Equal(1, Critical(own + 0.01, 2));
            double expected = 1 + Math.Round(Poe2CombatRules.PlayerMinionCriticalBonus * (1 + (supported ? bonus : 0) / 100.0)) / 100;
            Assert.Equal(expected, Critical(own - 0.01, 2), 6);
            Assert.Equal(1 + Poe2CombatRules.PlayerMinionCriticalBonus / 100.0, Critical(0, 6.1), 6);   // no longer recent
        }
        if (criticals == 12) SupportProof.Of("Viridi's Lead", "minion_critical_strike_chance_+%_per_recent_attack_crit_up_to_cap", "minion_critical_strike_chance_+%_per_recent_attack_crit_cap",
            "minion_critical_strike_multiplier_+_per_recent_attack_crit_up_to_cap", "minion_critical_strike_multiplier_+_per_recent_attack_crit_cap");
    }

    // Enemies within 2 metres are Blinded, and Ignited as by fire damage of a tenth of the minion's maximum life.
    [Fact]
    public void Cathas_brilliance_blinds_and_ignites_round_the_companion()
    {
        if (!Ready) return;
        foreach (string? support in new[] { null, "Catha's Brilliance" })
        {
            var s = World(Wolf, support, Still(208, 200), Still(290, 200));
            var sent = Run(s, 1, 4);
            uint wolf = First(s);
            bool on = support is not null;
            Assert.Equal((on, false), (s.MonsterBlinded(0, 4), s.MonsterBlinded(1, 4)));
            Assert.Equal(on ? s.MinionLife(wolf)!.Value * 0.1 * InstanceSessionPoe2.IgnitePerSecond : 0, s.MonsterSpellDot(0), 3);
            Assert.Equal(0, s.MonsterSpellDot(1));
            Assert.Equal(on, sent.Any(x => Adds(x, wolf, "cathas_brilliance_visual")));
            if (on) { Run(s, 4, 10); Assert.True(s.MonsterBlinded(0, 10)); }      // it is put on again
        }
        SupportProof.Of("Catha's Brilliance", "minion_cathas_brilliance_blind_aura_radius", "support_minions_ignite_for_%_max_life", "infernal_legion_minion_burning_effect_radius");
    }

    // Unholy Might, 30 % of all damage as extra chaos damage, for 15 seconds on the player and on the minion that obeys.
    [Fact]
    public void Kurgals_leash_gives_unholy_might_on_a_command()
    {
        if (!Ready) return;
        foreach (string? support in new[] { null, "Kurgal's Leash" })
        {
            var s = World(Snipers, support, Still(230, 200));
            Run(s, 0.05, 4);
            int Player(double now) => Call<Dictionary<string, int>>(s, "CombatStatsLocked", now).GetValueOrDefault("non_skill_base_all_damage_%_to_gain_as_chaos");
            int Obeying(double now) => s.MinionsOf(InstanceGemsPoe2.GemSkillId(0)).Count(id => Call<int>(s, "UnholyMightOf", Minion(s, id), now) > 0);
            s.Arrange("mana", 4, "on");
            int own = Player(4);
            var sent = s.Handle(PresetWorldPoe2.UseOn(Command, s.MonsterId(0), 230, 200), 4).ToList();
            sent.AddRange(s.Handle(Convert.FromHexString("01AC00"), 4.05));
            sent.AddRange(Run(s, 4.05, 6));
            bool on = support is not null;
            Assert.Equal(on ? 15000 : 0, Of<SkillModifiers>(Minion(s, First(s)), "Supports").Stat("gain_unholy_might_for_X_ms_on_command"));
            Assert.Contains(s.MinionsOf(InstanceGemsPoe2.GemSkillId(0)), id => Of<double>(Minion(s, id), "CommandAt") > 0);     // one obeyed
            Assert.Equal((own + (on ? 30 : 0), on ? 1 : 0), (Player(6), Obeying(6)));
            Assert.Equal(on, sent.Any(x => Adds(x, s.PlayerId, "unholy_might")));
            Run(s, 6, 21.5);
            if (on) Assert.Equal(0, Obeying(21.5));
            Assert.Equal(own, Player(21.5));
        }
        SupportProof.Of("Kurgal's Leash", "gain_unholy_might_for_X_ms_on_command", "minion_gain_unholy_might_for_X_ms_on_command");
    }

    // The command costs mana: the supports of the minion's gem raise it.
    [Theory]
    [InlineData("Bidding I", 1.3)]
    [InlineData("Kurgal's Leash", 1.2)]
    public void A_support_of_commands_raises_the_mana_a_command_takes(string support, double multiplier)
    {
        if (!Ready) return;
        int Paid(string? with)
        {
            var s = World(Snipers, with, Still(230, 200));
            s.BonusPlayerStats["base_maximum_mana"] = 20_000;
            s.BonusPlayerStats["base_mana_regeneration_rate_per_minute"] = 0;
            WornStats.Call(s, "ForgetCombatStats");
            Run(s, 0.05, 4);
            WornStats.Set(s, "_playerMana", 5000);
            s.Handle(PresetWorldPoe2.UseOn(Command, s.MonsterId(0), 230, 200), 4);
            return 5000 - (int)WornStats.Get(s, "_playerMana")!;
        }
        int plain = Paid(null);
        Assert.True(plain > 50, $"{plain}");      // the command's cost at this level is 85
        Assert.Equal((int)(plain * multiplier), Paid(support));
        SupportProof.Of(support, SupportProof.Cost);
    }
}
