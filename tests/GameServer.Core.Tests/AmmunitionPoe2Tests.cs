using System.Buffers.Binary;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>The crossbow's ammunition as the client's CrossbowManager has it (InstanceSessionPoe2.Ammunition.cs): switching, reloading by hand
/// and by itself, the shot as a skill of its own, its cost and its quality.</summary>
public class AmmunitionPoe2Tests
{
    const uint Shot = 1u << 12;
    static readonly byte[] LetGo = Convert.FromHexString("01AC00");

    static uint Id(int slot) => InstanceGemsPoe2.GemSkillId(slot);

    static void To(InstanceSessionPoe2 s, double from, double until) { for (double t = from; t < until; t += 0.01) s.Tick(t); }

    // The skill ids of the player's actions in the answers.
    static List<uint> Started(IEnumerable<byte[]> sent)
    {
        var ids = new List<uint>();
        foreach (var m in sent)
        {
            if (m.Length < 17 || BinaryPrimitives.ReadUInt16BigEndian(m) != InstanceSkillsPoe2.ActionStartedId) continue;
            int at = 15 + ((BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(13)) & 0x80) != 0 ? 4 : 0);
            for (int i = 0; i < 4; i++) InstanceMovementPoe2.TryReadCompactInt(m, ref at, out _);
            uint id = BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(at));
            ids.Add((id & 0x40) != 0 ? id & ~0xffu : id);     // an ammunition's names its weapon set too (AmmunitionSetsPoe2Tests)
        }
        return ids;
    }

    static List<uint> Press(InstanceSessionPoe2 s, uint skill, double at)
    {
        var ids = Started(s.Handle(PresetWorldPoe2.UseAt(skill, 20, 0), at));
        s.Handle(LetGo, at + 0.005);
        return ids;
    }

    [Theory]
    [InlineData(1, 12)]
    [InlineData(20, 21)]
    public void Ammunition_loads_the_shot_fires_and_the_action_is_named_after_it(int level, int clip)
    {
        if (!Ready || !HasBolts) return;
        var s = InFight(["ArmourPiercingBoltsAmmoPlayer", "FragmentationRoundsAmmoPlayer"], level, 1, Still(230, 200));
        var log = new List<string>();
        s.AmmunitionLog = log.Add;
        Assert.Empty(Press(s, Id(0) | Shot, 0.5));                       // not active: nothing to fire
        Assert.Contains("not the active one", Assert.Single(log));
        Assert.Equal([Id(0)], Press(s, Id(0), 1));
        To(s, 1.01, 1.29);
        Assert.True(s.LastPlayerAction is { Seconds: 0.3 });             // crossbow_ammo_switch_time_ms
        To(s, 1.29, 1.35);
        Assert.Equal((clip, Id(0)), (s.LoadedBolts(Id(0)), s.ActiveAmmo));
        // Full: the gem's own id fires nothing, and says so; no bolt is lost and the shot goes on.
        log.Clear();
        Assert.Empty(Press(s, Id(0), 1.4));
        Assert.Contains($"{clip}/{clip} bolts: the active ammunition is full", Assert.Single(log));
        Assert.Equal(clip, s.LoadedBolts(Id(0)));
        // The client hears of its key by the number it sent, behind the shot.
        var shot = s.Answer(PresetWorldPoe2.UseAt(Id(0) | Shot, 20, 0), 1.5);
        Assert.Equal([Id(0) | Shot], Started(shot));
        Assert.Equal(InstanceInputAnswersPoe2.Used(s.PlayerId, InstanceSkillsPoe2.ReadUseSkill(PresetWorldPoe2.UseAt(Id(0) | Shot, 20, 0), out _)!, 220, 200), shot[^1]);
        Assert.Equal(InstanceInputAnswersPoe2.LetGo(s.PlayerId), s.Answer(LetGo, 1.505)[^1]);
        Assert.Single(log);
        Assert.Equal(clip - 1, s.LoadedBolts(Id(0)));
        // The crossbow's own attack is the shot while the ammunition is active.
        To(s, 1.51, 3);
        Assert.Equal([Id(0) | Shot], Press(s, Poe2StartingSkills.WeaponAttackId, 3));
        Assert.Equal(clip - 2, s.LoadedBolts(Id(0)));
        To(s, 3.01, 4.5);
        // Reusing it reloads by hand; the shot of an empty clip is the reload.
        Assert.Equal([Id(0)], Press(s, Id(0), 4.5));
        To(s, 4.51, 7);
        Assert.Equal(clip, s.LoadedBolts(Id(0)));
        Assert.Equal([Id(1)], Press(s, Id(1), 7));
        To(s, 7.01, 8);
        Assert.Equal([Id(1) | Shot], Press(s, Id(1) | Shot, 8));
        To(s, 8.01, 10);
        Assert.Equal(0, s.LoadedBolts(Id(1)));
        Assert.Equal([Id(1)], Press(s, Id(1) | Shot, 10));
        To(s, 10.01, 13);
        Assert.Equal(1, s.LoadedBolts(Id(1)));
    }

    // WeaponTypes gives the Makeshift Crossbow no reload time (FourCrossbow1); others have one.
    [Theory]
    [InlineData("FourCrossbow1")]
    [InlineData("FourCrossbow2")]
    public void Every_crossbows_attack_is_the_shot_of_the_active_ammunition(string crossbow)
    {
        if (!Ready || !HasBolts) return;
        var s = SkillsWestWorldPoe2.Fight("ArmourPiercingBoltsAmmoPlayer", 1, [Still(230, 200)], CharacterClass.Mercenary, ["Metadata/Items/Weapons/TwoHandWeapons/Crossbows/" + crossbow]);
        Assert.Equal([Id(0)], Press(s, Id(0), 1));
        To(s, 1.01, 2);
        Assert.Equal((12, Id(0)), (s.LoadedBolts(Id(0)), s.ActiveAmmo));
        Assert.Equal([Id(0) | Shot], Press(s, Poe2StartingSkills.WeaponAttackId, 2));
        Assert.Equal(11, s.LoadedBolts(Id(0)));
    }

    // The bolts are kept by skill id, the slot's: Fragmentation Rounds put in Armour Piercing Rounds' place come unloaded.
    [Fact]
    public void Another_ammunition_in_the_slot_is_not_loaded_with_the_last_ones_bolts()
    {
        if (!Ready || !HasBolts) return;
        var s = SkillsWestWorldPoe2.Fight("ArmourPiercingBoltsAmmoPlayer", 1, [Still(230, 200)], CharacterClass.Mercenary, ["Metadata/Items/Weapons/TwoHandWeapons/Crossbows/FourCrossbow2"]);
        Assert.Equal([Id(0)], Press(s, Id(0), 1));
        To(s, 1.01, 2);
        Assert.Equal(Id(0), s.ActiveAmmo);
        var put = s.Arrange("gems", 2, SkillsWestWorldPoe2.Gem("FragmentationRoundsAmmoPlayer").Id, "1").Result;
        Assert.True(put.Ok, put.Text);
        Assert.Equal((0, 0u), (s.LoadedBolts(Id(0)), s.ActiveAmmo));
        // The client's clip goes too: its shot has the same id.
        uint[] shots = InstanceSessionPoe2.AmmoPerSet ? [Id(0) | Shot | 0x40, Id(0) | Shot | 0x41, Id(0) | Shot | 0x42] : [Id(0) | Shot];
        byte[] dropped = InstanceTasksPoe2.DropBolts(s.PlayerId, shots);
        List<byte[]> sent = [];
        for (double t = 2.01; t < 3; t += 0.01) sent.AddRange(s.Tick(t));
        int records = sent.FindIndex(m => BinaryPrimitives.ReadUInt16BigEndian(m) == 0x2f9), drop = sent.FindIndex(m => m.AsSpan().SequenceEqual(dropped));
        Assert.True(drop > records, $"{records} {drop}");                // after the new shot's record, which would make an empty clip
        Assert.Equal([Id(0)], Press(s, Id(0), 3));                       // it loads
        To(s, 3.01, 4);
        Assert.Equal([Id(0) | Shot], Press(s, Id(0) | Shot, 4));
    }

    [Fact]
    public void Ammunition_left_behind_reloads_by_itself_after_its_reload_time()
    {
        if (!Ready || !HasBolts) return;
        var s = InFight(["ArmourPiercingBoltsAmmoPlayer", "FragmentationRoundsAmmoPlayer"], 1, 1, Still(230, 200));
        Press(s, Id(0), 1);
        To(s, 1.01, 2);
        Press(s, Id(0) | Shot, 2);
        To(s, 2.01, 4);
        Assert.Equal(11, s.LoadedBolts(Id(0)));
        Press(s, Id(1), 4);
        To(s, 4.01, 4.31);
        double wait = (double)Call(s, "AmmoReloadSeconds", Id(0))!;
        Assert.InRange(wait, 0.3, 2);
        double left = ((Dictionary<uint, double>)typeof(InstanceSessionPoe2).GetProperty("_reloadsAt", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(s)!)[Id(0)];
        To(s, 4.31, left - 0.02);
        Assert.Equal(11, s.LoadedBolts(Id(0)));
        To(s, left - 0.02, left + 0.03);
        Assert.Equal(12, s.LoadedBolts(Id(0)));
        // Going back to it is a switch, not a reload.
        To(s, left, 8);
        Press(s, Id(0), 8);
        Assert.True(s.LastPlayerAction is { Seconds: 0.3 });
    }

    [Fact]
    public void A_reload_that_is_cut_short_loads_nothing()
    {
        if (!Ready || !HasBolts) return;
        var s = InFight(["ArmourPiercingBoltsAmmoPlayer"], 1, 1, Still(230, 200));
        Press(s, Id(0), 1);
        s.Tick(1.05);
        Call(s, "CancelAttack", 1.06);
        To(s, 1.07, 3);
        Assert.Equal((0, 0u), (s.LoadedBolts(Id(0)), s.ActiveAmmo));
    }

    [Theory]
    [InlineData(1, 32)]
    [InlineData(20, 50)]
    public void Hailstorm_Rounds_reload_one_bolt_each_reload_time_and_never_by_hand(int level, int clip)
    {
        if (!Ready || !HasBolts) return;
        var s = InFight(["HailstormRoundsAmmoPlayer"], level, 1, Still(230, 200));
        Press(s, Id(0), 1);
        To(s, 1.01, 2);
        Assert.Equal(clip, s.LoadedBolts(Id(0)));
        ((Dictionary<uint, int>)typeof(InstanceSessionPoe2).GetProperty("_bolts", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(s)!)[Id(0)] = 0;
        Assert.Empty(Press(s, Id(0), 2));
        Assert.Empty(Press(s, Id(0) | Shot, 2.01));
        double each = (double)Call(s, "AmmoReloadSeconds", Id(0))!;
        s.Tick(2.02);
        To(s, 2.03, 2.02 + 5.5 * each);
        Assert.Equal(5, s.LoadedBolts(Id(0)));
        To(s, 2.02 + 5.5 * each, 2.02 + (clip + 3) * each);
        Assert.Equal(clip, s.LoadedBolts(Id(0)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_shot_costs_its_mana_and_the_loading_none(int level)
    {
        if (!Ready || !HasBolts) return;
        int cost = PresetWorldPoe2.Gems.Triggered("ArmourPiercingBoltsPlayer")!.At(level)!.Combat!.Mana;
        Assert.True(cost > 0);
        var s = InFight(["ArmourPiercingBoltsAmmoPlayer"], level, 1, Still(230, 200));
        s.Arrange("mana", 0.5, "off");
        int full = s.PlayerMana;
        Press(s, Id(0), 1);
        Assert.Equal(full, s.PlayerMana);
        To(s, 1.01, 2);
        Press(s, Id(0) | Shot, 2);
        Assert.Equal(full - cost, s.PlayerMana);
    }

    // The shot is a skill of its own: what a support gives it counts for it and not for the loading, and the other way round.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_supports_cost_is_the_shots_and_not_the_loadings(int level)
    {
        if (!Ready || !HasBolts) return;
        (int Load, int Shot) Paid(string? support)
        {
            var s = Supported(["FragmentationRoundsAmmoPlayer"], support, level, 1, Still(230, 200));
            s.Arrange("mana", 0.5, "off");
            int full = s.PlayerMana;
            Press(s, Id(0), 1);
            int load = full - s.PlayerMana;
            To(s, 1.01, 2);
            int before = s.PlayerMana;
            Assert.Equal([Id(0) | Shot], Press(s, Id(0) | Shot, 2));
            return (load, before - s.PlayerMana);
        }
        var (plain, with) = (Paid(null), Paid("SupportStreamlinedRoundsPlayer"));
        Assert.Equal((0, 0), (plain.Load, with.Load));
        double times = 1.0;                                            // its cost multiplier: 120 %, none in 1.0.1
        Assert.Equal(times > 1, with.Shot > plain.Shot);
        Assert.InRange(with.Shot, times * plain.Shot - 1, times * plain.Shot + 1);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_shot_and_its_loading_cool_down_each_for_itself(int level)
    {
        if (!Ready || !HasBolts) return;
        // Hourglass fits both: 10 s for the shot and 10 s for the loading.
        InstanceSessionPoe2 Fight(string? support)
        {
            var s = Supported(["FragmentationRoundsAmmoPlayer"], support, level, 1, Still(230, 200));
            Assert.Equal([Id(0)], Press(s, Id(0), 1));
            To(s, 1.01, 2);
            Assert.Equal([Id(0) | Shot], Press(s, Id(0) | Shot, 2));                         // the loading took nothing of the shot's
            To(s, 2.01, 4);
            return s;
        }
        var plain = Fight(null);
        Assert.Equal([Id(0)], Press(plain, Id(0), 4));
        To(plain, 4.01, 7);
        Assert.Equal([Id(0) | Shot], Press(plain, Id(0) | Shot, 7));

        var hourglass = Fight("SupportHourglassPlayer");
        Assert.Empty(Press(hourglass, Id(0), 4));
        To(hourglass, 4.01, 11.2);
        Assert.Equal([Id(0)], Press(hourglass, Id(0), 11.2));
        To(hourglass, 11.21, 14);
        Assert.Equal([Id(0) | Shot], Press(hourglass, Id(0) | Shot, 14));

        // Expanse fits what has an area, the shot alone: 8 s for it, and the ammunition is loaded as ever.
        var expanse = Fight("SupportExpansePlayer");
        Assert.Equal([Id(0)], Press(expanse, Id(0), 4));
        To(expanse, 4.01, 7);
        Assert.Empty(Press(expanse, Id(0) | Shot, 7));
        To(expanse, 7.01, 10.2);
        Assert.Equal([Id(0) | Shot], Press(expanse, Id(0) | Shot, 10.2));
    }

    // Critical hits and pins ask what the skill is: the bolt is a projectile, the skill that loads it is none.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_bolt_is_a_projectile_for_critical_hits_and_pins(int level)
    {
        if (!Ready || !HasBolts) return;
        InstanceSessionPoe2 Shoots(string? support, params (string Stat, int Value)[] stats)
        {
            var s = Supported(["ArmourPiercingBoltsAmmoPlayer"], support, level, 1, Still(230, 200));
            foreach (var (stat, value) in stats) s.BonusPlayerStats[stat] = value;
            Press(s, Id(0), 1);
            To(s, 1.01, 2);
            Assert.Equal([Id(0) | Shot], Press(s, Id(0) | Shot, 2));
            To(s, 2.01, 3);
            return s;
        }
        double Chance(string? support, params (string, int)[] stats) => Shoots(support, stats).PlayerAttackCriticalChance(Id(0), 3);
        double plain = Chance(null);
        Assert.True(plain > 0);
        Assert.Equal(2 * plain, Chance(null, ("projectile_attack_skill_critical_strike_chance_+%", 100)), 0.02);
        Assert.Equal(plain, Chance(null, ("melee_critical_strike_chance_+%", 100)), 0.02);
        Assert.Equal(1.6 * plain, Chance("SupportPinpointCriticalPlayer"), 0.02);
        int bonus = Shoots(null).PlayerAttackCriticalBonus(3, Id(0));
        Assert.Equal(bonus + 50, Shoots(null, ("projectile_attack_skill_critical_strike_multiplier_+", 50)).PlayerAttackCriticalBonus(3, Id(0)));
        Assert.Equal(0, Shoots(null).MonsterPinShare(0));
        Assert.True(Shoots(null, ("all_projectile_damage_can_pin", 1)).MonsterPinShare(0) > 0);
    }

    // Without its CrossbowManager the client drops every shot (code 7, 0x141cf23a0). It makes none itself, and counts by itself once it has one.
    [Fact]
    public void The_client_gets_its_crossbow_manager_once_and_only_with_ammunition()
    {
        if (!Ready || !HasBolts) return;
        List<byte[]> Managers(string gem)
        {
            var s = InFight([gem], 1, 1, Still(230, 200));
            var sent = new List<byte[]>();
            for (double t = 0.1; t < 1; t += 0.05) sent.AddRange(s.Tick(t));
            sent.AddRange(s.Handle(PresetWorldPoe2.UseAt(Id(0), 20, 0), 1));
            for (double t = 1.05; t < 3; t += 0.05) sent.AddRange(s.Tick(t));
            byte[] own = InstanceTasksPoe2.AddCrossbow(s.PlayerId);
            return [.. sent.Where(m => m.AsSpan().SequenceEqual(own))];
        }
        Assert.EndsWith("0873" + "001C" + "0000000000000000" + "0300000000000000" + "000000000000000000000000", Convert.ToHexString(Assert.Single(Managers("ArmourPiercingBoltsAmmoPlayer"))));
        Assert.Empty(Managers("EmergencyReloadPlayer"));
    }

    // No reload fills the clip of the client itself (0x141c8f1c9, 0x142287320): it dropped every shot after the first clip.
    [Fact]
    public void The_client_is_told_the_bolts_of_each_load_and_takes_only_those_of_its_shots()
    {
        if (!Ready || !HasBolts) return;
        var s = InFight(["HighVelocityRoundsAmmoPlayer"], 1, 1, Still(230, 200));
        var got = new List<(double At, byte[] M)>();
        void Go(double from, double until) { for (double t = from; t < until; t += 0.01) got.AddRange(s.Tick(t).Select(m => (t, m))); }
        byte[] Told(int bolts) => InstanceTasksPoe2.SetBolts(s.PlayerId, Id(0) | Shot | (InstanceSessionPoe2.AmmoPerSet ? 0x40u : 0), bolts);
        double[] When(byte[] message) => [.. got.Where(g => g.M.AsSpan().SequenceEqual(message)).Select(g => g.At)];
        Assert.EndsWith("0873" + "000C" + "0A000000" + Convert.ToHexString(BitConverter.GetBytes(Id(0) | Shot | 0x40u)) + "01000000",
            Convert.ToHexString(InstanceTasksPoe2.SetBolts(s.PlayerId, Id(0) | Shot | 0x40u, 1)));
        Go(0.1, 1);
        Press(s, Id(0), 1);
        Assert.Empty(When(Told(1)));
        Go(1.01, 1.5);
        Assert.Single(When(Told(1)));                                // the switch
        Assert.Equal([Id(0) | Shot], Press(s, Id(0) | Shot, 1.5));
        Go(1.51, 4);
        Assert.Equal(0, s.LoadedBolts(Id(0)));
        Assert.Single(When(Told(1)));                                // the client takes a shot's bolt itself
        Assert.Empty(When(Told(0)));
        Assert.Equal([Id(0)], Press(s, Id(0), 4));                   // the reload
        Go(4.01, 7);
        Assert.Equal(1, s.LoadedBolts(Id(0)));
        Assert.Equal(2, When(Told(1)).Length);
    }

    // The client takes a shot's bolt at the contact: a number that came before it would lose that bolt twice. Graven Stakes' is the only shot whose
    // contact is not its start.
    [Fact]
    public void A_bolt_gained_between_a_shots_start_and_its_contact_is_told_after_the_contact()
    {
        if (!Ready || !HasBolts) return;
        var s = InFight(["GravenStakesAmmoPlayer"], 1, 1, Still(230, 200));
        byte[] start = InstanceTasksPoe2.SetBolts(s.PlayerId, Id(0) | Shot | (InstanceSessionPoe2.AmmoPerSet ? 0x40u : 0), 0)[..^4];
        Press(s, Id(0), 1);
        To(s, 1.01, 2);
        int full = s.LoadedBolts(Id(0));
        Assert.Equal([Id(0) | Shot], Press(s, Id(0) | Shot, 2));
        Assert.InRange(s._boltTakenAt, 2.1, 2.5);
        Assert.Equal(full - 1, s.LoadedBolts(Id(0)));
        Call(s, "LoadBolts", Id(0), 1, 2.01);
        var told = new List<(double At, int Bolts)>();
        for (double t = 2.01; t < 3; t += 0.01)
            told.AddRange(s.Tick(t).Where(m => m.AsSpan().StartsWith(start)).Select(m => (t, BinaryPrimitives.ReadInt32LittleEndian(m.AsSpan(m.Length - 4)))));
        var (at, bolts) = Assert.Single(told);
        Assert.InRange(at, s._boltTakenAt, s._boltTakenAt + 0.011);
        Assert.Equal(full, bolts);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_client_gets_a_record_for_each_shot_and_what_loads_it(int level)
    {
        if (!Ready || !HasBolts) return;
        var s = InFight(["ArmourPiercingBoltsAmmoPlayer", "HailstormRoundsAmmoPlayer"], level, 1, Still(230, 200));
        s.Tick(0.1);
        var skills = ((PlayerObjectPoe2)typeof(InstanceSessionPoe2).GetField("_player", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(s)!).Skills!;
        int Stat(uint id, uint key) => skills.Single(k => k.Id == id).SkillStats?.FirstOrDefault(x => x.Key == key).Value ?? 0;
        var shot = PresetWorldPoe2.Gems.Triggered("ArmourPiercingBoltsPlayer")!.At(level)!;
        Assert.Equal((shot.EffectsPerLevelRow, shot.StatSetRows[0]), (skills.Single(k => k.Id == (Id(0) | Shot)).EffectsPerLevelRow, skills.Single(k => k.Id == (Id(0) | Shot)).StatSetsPerLevelRow));
        Assert.Equal((300, level == 1 ? 12 : 21), (Stat(Id(0), 0x48f3u), Stat(Id(0), 0x48d3u)));
        Assert.Equal((int)Math.Round((double)Call(s, "AmmoReloadSeconds", Id(0))! * 1000), Stat(Id(0), 0x4bd7u));
        Assert.Equal((0, 1, 0), (Stat(Id(0), 0x56dcu), Stat(Id(0), 0x4dabu), Stat(Id(0), 0x4c47u)));
        Assert.Equal((1, 0), (Stat(Id(1), 0x56dcu), Stat(Id(1), 0x4dabu)));
        Assert.True(Stat(Id(1), 0x4c47u) > 0);
    }
}
