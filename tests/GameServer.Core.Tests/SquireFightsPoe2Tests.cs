using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;
using static GameServer.Core.Tests.SquirePoe2Tests;
using static GameServer.Core.Tests.WornStats;

namespace GameServer.Core.Tests;

/// <summary>How the Squire fights (InstanceSessionPoe2.SquireFights.cs): his basic attack, the skills in his gem and the three Commands.</summary>
[Collection(SharedState.Name)]
public sealed class SquireFightsPoe2Tests : SharedState
{
    const ushort Engagement = 40226, Defensive = 40002, Mastery = 29718;
    const uint Attack = InstanceSessionPoe2.SquireAttackId, Leap = InstanceSessionPoe2.SquireOwnId, Bulwark = Leap + 1, Cry = Leap + 2, First = InstanceSessionPoe2.SquireSocketId;

    public SquireFightsPoe2Tests() => (Poe2Squire.Enabled, MonsterObjectPoe2.AllowNoDataExtras) = (true, true);

    // The mace's hit is 1000 and a few more.
    static SavedItem Mace(params (string Stat, int Value)[] more) => Weapon("One Hand Mace", more);
    static SavedItem Weapon(string className, params (string Stat, int Value)[] more) => InHand(Poe2Squire.WeaponRow, className, 1000, more);
    static SavedItem InHand(byte row, string className, int damage, params (string Stat, int Value)[] more)
    {
        var light = ItemWorldPoe2.Types.Values.Where(t => t.ClassName == className && Poe2Items.IsGeneralGearBase(t)).OrderBy(t => t.DropLevel).ThenBy(t => t.Row).First();
        return In(row, ItemWorldPoe2.Item(light, [ItemWorldPoe2.With(("local_minimum_added_physical_damage", damage), ("local_maximum_added_physical_damage", damage)), .. more.Select(m => ItemWorldPoe2.With(m))]));
    }

    static SavedGem Socket(string effect, int socket, int level = 20) =>
        new(PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == effect).Hash, level, InstanceGemsPoe2.FirstAscendancySlot, socket);

    static InstanceSessionPoe2 Fight(IReadOnlyList<SavedItem>? items = null, IReadOnlyList<SavedGem>? sockets = null, int level = 90, (int X, int Y)[]? at = null, double roll = 0.9999)
    {
        var s = With(level, items, sockets is null ? null : [Own(level == 1 ? 1 : 20), .. sockets], monsters: ItemWorldPoe2.Dummies(null, at ?? [(210, 200)]));
        s.CombatRandom = new ItemWorldPoe2.Always(roll);
        return s;
    }

    static uint U32(byte[] m, int at) => (uint)(m[at] << 24 | m[at + 1] << 16 | m[at + 2] << 8 | m[at + 3]);

    // The skills he started, in order: the action's message begins with his id, and the skill's is the last but a u16 and a u8
    // (the cells between are of no fixed length).
    static List<uint> Used(InstanceSessionPoe2 s, IEnumerable<byte[]> sent)
    {
        uint him = Him(s);
        byte[] like = InstanceSkillsPoe2.ActionStarted(him, 1, 1, 1, 1, 0x11223344, 0);
        Assert.Equal((him, 0x11223344u), (U32(like, 2), U32(like, like.Length - 7)));
        return [.. sent.Where(m => m.Length >= like.Length && m[0] == like[0] && m[1] == like[1] && U32(m, 2) == him).Select(m => U32(m, m.Length - 7))];
    }

    static int Lost(InstanceSessionPoe2 s, int i = 0) => 100_000_000 - s.MonsterLife(i);

    // The damage of his first use of the basic attack, before his second.
    static int FirstHit(InstanceSessionPoe2 s)
    {
        for (double t = 1; t < 12; t += 0.02) { s.Tick(t); if (Lost(s) > 0) return Lost(s); }
        return 0;
    }

    [Fact]
    public void He_hits_with_his_weapon_and_without_one_with_his_fists()
    {
        if (!Ready) return;
        // The first skill in the last 8 seconds: 20 % more.
        int fists = FirstHit(Fight()), mace = FirstHit(Fight([Mace()]));
        Assert.InRange(fists, 2, 9);
        Assert.InRange(mace, 1200, 1300);
        Assert.InRange(FirstHit(Fight(level: 2)), 2, 9);
    }

    [Theory]
    [InlineData("physical_damage_+%")]
    [InlineData("damage_+%")]
    public void The_increases_on_his_items_and_the_players_for_minions_are_one_sum(string stat)
    {
        if (!Ready) return;
        double bare = FirstHit(Fight([Mace()]));
        var ring = ItemWorldPoe2.With((stat, 50));
        var glove = In(Poe2Squire.GlovesRow, ItemWorldPoe2.Item(ItemWorldPoe2.Types.Values.Where(t => t.ClassName == "Gloves" && Poe2Items.IsGeneralGearBase(t)).OrderBy(t => t.DropLevel).ThenBy(t => t.Row).First(), [ring]));
        InstanceSessionPoe2 Of(IReadOnlyList<SavedItem> items, int minions)
        {
            var s = Fight(items);
            if (minions > 0) s.BonusPlayerStats["minion_damage_+%"] = minions;
            return s;
        }
        Assert.InRange(FirstHit(Of([Mace(), glove], 0)) / bare, 1.48, 1.52);
        Assert.InRange(FirstHit(Of([Mace()], 50)) / bare, 1.48, 1.52);
        Assert.InRange(FirstHit(Of([Mace(), glove], 50)) / bare, 1.97, 2.03);   // not 1.5 × 1.5
        // What he wears does nothing for the player's own damage.
        Assert.Equal(Fight([Mace()]).PlayerObject.Stats!.Count, Fight([Mace(), glove]).PlayerObject.Stats!.Count);
    }

    [Fact]
    public void His_weapons_attack_time_is_his()
    {
        if (!Ready) return;
        int Uses(params SavedItem[] items)
        {
            var s = Fight(items);
            Run(s, 1, 3);
            return Used(s, Run(s, 3, 23)).Count(id => id == Attack);
        }
        int fists = Uses(), mace = Uses(Mace()), fast = Uses(Mace(("local_attack_speed_+%", 20)));
        Assert.InRange(fists, 28, 34);   // 606 ms
        Assert.True(mace < fists, $"{mace} {fists}");
        Assert.InRange((double)fast / mace, 1.1, 1.3);
    }

    // Two attacks used in turn: 40 % more with both in the last 8 seconds, 20 % with one.
    [Fact]
    public void Each_different_skill_in_eight_seconds_is_twenty_percent_more()
    {
        if (!Ready) return;
        var s = Fight([Mace()]);
        Run(s, 1, 4);
        var him = Call(s, "FindMinion", Him(s))!;
        double More(double at) => (double)Call(s, "SquireMore", him, at)!;
        Assert.Equal(1.2, More(4), 9);
        var used = (Dictionary<uint, double>)typeof(InstanceSessionPoe2).GetField("_squireUsedAt", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(s)!;
        used.Clear();
        Assert.Equal(1.0, More(4), 9);
        (used[1], used[2], used[3]) = (4, 6, 6);
        Assert.Equal(1.6, More(12), 9);
        Assert.Equal(1.4, More(12.1), 9);
        Assert.Equal(1.0, More(14.1), 9);
    }

    [Fact]
    public void A_melee_attack_in_his_gem_is_used_and_a_spell_or_a_shot_is_not()
    {
        if (!Ready) return;
        List<uint> Of(string effect, params SavedItem[] items)
        {
            var s = Fight(items, [Socket(effect, 0)]);
            Run(s, 1, 3);
            return Used(s, Run(s, 3, 9));
        }
        Assert.Contains(First, Of("EarthquakePlayer", Mace()));
        Assert.DoesNotContain(First, Of("EarthquakePlayer"));   // it needs a mace
        Assert.All(Of("LightningArrowPlayer", Mace()), id => Assert.Equal(Attack, id));
        Assert.All(Of("SparkPlayer", Mace()), id => Assert.Equal(Attack, id));
    }

    [Fact]
    public void A_mark_goes_only_on_an_enemy_without_it()
    {
        if (!Ready) return;
        var mark = PresetWorldPoe2.Gems.Gems.First(g => g.Is("Mark") && Poe2SkillKinds.Of(g.Effect.Id)?.Kind == Poe2SkillKinds.Kind.Mark);
        var s = Fight([Mace()], [Socket(mark.Effect.Id, 0)]);
        var used = Used(s, [.. Run(s, 1, 3), .. Run(s, 3, 6)]);
        Assert.Equal(1, used.Count(id => id == First));
        Assert.Contains(Attack, used);
        Assert.Contains(((System.Collections.IEnumerable)Call(s, "DebuffsOn", 0, 6.0)!).Cast<object>(), d => d.ToString()!.Contains(mark.Effect.Id));
    }

    // At the first and the last level the gem has: its multiplier over the basic attack's.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_support_beside_it_supports_his_skill_and_not_his_basic_attack(int level)
    {
        if (!Ready) return;
        var strike = PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == "EarthquakePlayer");
        var s = Fight([Mace()], [Socket(strike.Effect.Id, 0, level)]);
        Run(s, 1, 3);
        var him = Call(s, "FindMinion", Him(s))!;
        var skills = Skills(s);
        Assert.Equal([Attack, Leap, Bulwark, Cry, First], skills.Select(k => k.Id));
        var socketed = skills[^1];
        int multiplier = strike.At(level)!.Combat!.Hits.First(h => (h.Flags & Poe2Gems.HitFlags.Hidden) == 0).Multiplier;
        Assert.InRange(Damage(s, him, socketed.Skill, multiplier) / Damage(s, him, skills[0].Skill, 0), (1 + multiplier / 10000.0) * 0.98, (1 + multiplier / 10000.0) * 1.02);
    }

    static List<(uint Id, object Skill)> Skills(InstanceSessionPoe2 s)
    {
        var squire = Call(s, "SquireNow")!;
        var list = (System.Collections.IEnumerable)Call(s, "SquireSkills", squire)!;
        return [.. list.Cast<object>().Select(k => ((uint)k.GetType().GetProperty("Id")!.GetValue(k)!, k))];
    }

    static double Damage(InstanceSessionPoe2 s, object him, object skill, int multiplier, object? empowered = null, IReadOnlyDictionary<string, int>? added = null)
    {
        var (low, high) = ((DamagePoe2, DamagePoe2))Call(s, "SquireDamage", him, skill, new Poe2Gems.Hit(multiplier, 0), 0, empowered, added)!;
        return (low.Total + high.Total) / 2;
    }

    // ---- the Commands ----

    static InstanceSessionPoe2 Commander(int level, IReadOnlyList<SavedItem> items, (int X, int Y)[] at, bool nodes = true)
    {
        var (c, ascendancy) = Owner();
        var s = PresetWorldPoe2.WithTree(c, [Mentor, .. nodes ? new int[] { Engagement, Defensive, Mastery } : [], ascendancy], level, null, ItemWorldPoe2.Dummies(null, at), items);
        s.CombatRules = true;
        s.CombatRandom = new ItemWorldPoe2.Always(0.9999);
        Run(s, 1, 3);
        return s;
    }

    static uint CommandId(InstanceSessionPoe2 s, string effect) =>
        s.PlayerSkills.First(k => InstanceGemsPoe2.SlotOf(k.Id) is >= InstanceGemsPoe2.FirstAscendancySlot and < InstanceGemsPoe2.GemSlotCount && (Call(s, "GemOf", k.Id) as (Poe2Gems.Gem Gem, int Level, byte Slot)?)?.Gem.Effect.Id == effect).Id;

    static List<byte[]> Command(InstanceSessionPoe2 s, string effect, int x, int y, double at) =>
        [.. s.Handle(new LoginWriter().U16(InstanceSkillsPoe2.UseSkillId).U8(0).U32(CommandId(s, effect)).U16(0x0400).U8(0xff).U8(0).U32((uint)x).U32((uint)y).ToArray(), at) ?? []];

    [Theory]
    [InlineData(2)]
    [InlineData(90)]
    public void Rapid_Reposition_makes_him_leap_where_it_is_aimed(int level)
    {
        if (!Ready) return;
        var s = Commander(level, level > 10 ? [Mace()] : [], [(230, 200)]);
        var him = Call(s, "FindMinion", Him(s))!;
        Assert.NotEmpty(Command(s, "CommandSquireLeapSlamPlayer", 28, 0, 3));
        var sent = Run(s, 3.05, 6);
        Assert.Contains(Leap, Used(s, sent));
        Assert.True(Lost(s) > 0);
        Assert.InRange(((MonsterWalk)him.GetType().GetField("Walk")!.GetValue(him)!).Cell(6).X, 215, 240);
    }

    [Fact]
    public void Bolstered_Bulwark_makes_him_hit_in_front_of_him()
    {
        if (!Ready) return;
        var shield = In(Poe2Squire.OffhandRow, ItemWorldPoe2.Item(ItemWorldPoe2.Types.Values.Where(t => t.ClassName == "TowerShield" && Poe2Items.IsGeneralGearBase(t)).OrderBy(t => t.DropLevel).ThenBy(t => t.Row).First()));
        var s = Commander(90, [Mace(), shield], [(208, 200)]);
        Assert.NotEmpty(Command(s, "CommandSquireShieldWallPlayer", 8, 0, 3));
        Assert.Contains(Bulwark, Used(s, Run(s, 3.05, 6)));
        Assert.True(Lost(s) > 0);
    }

    // Eight normal enemies have a Power of 8: one attack for every 6. 25 % gained as fire at level 1, 44 % at 20.
    [Theory]
    [InlineData(1, 25)]
    [InlineData(90, 44)]
    public void Fervent_Cry_empowers_his_next_attack_and_waits_eight_seconds(int level, int fire)
    {
        if (!Ready) return;
        var s = Commander(level, level > 10 ? [Mace()] : [], [.. Enumerable.Range(0, 8).Select(i => (208 + i % 4, 199 + i / 4))]);
        Assert.NotEmpty(Command(s, "CommandSquireWarcryPlayer", 8, 0, 3));
        var sent = new List<byte[]>();
        int most = 0, gained = 0;
        for (double t = 3.05; t < 8; t += 0.05)
        {
            sent.AddRange(s.Tick(t));
            if (Field(s, "_squireEmpowered") is > 0 and var n) (most, gained) = (Math.Max(most, n), Gives(s, "Fire"));
        }
        Assert.Equal(1, Used(s, sent).Count(id => id == Cry));
        Assert.Equal((1, fire), (most, gained));
        Assert.Equal(0, Field(s, "_squireEmpowered"));   // his next attack used it
        Assert.Empty(Command(s, "CommandSquireWarcryPlayer", 8, 0, 8));
        Assert.NotEmpty(Command(s, "CommandSquireWarcryPlayer", 8, 0, 14));

        var him = Call(s, "FindMinion", Him(s))!;
        if (level == 90) Assert.InRange(Damage(s, him, Skills(s)[0].Skill, 0, Cried(s)) / Damage(s, him, Skills(s)[0].Skill, 0), 1 + fire / 100.0 - 0.02, 1 + fire / 100.0 + 0.02);
    }

    static int Field(InstanceSessionPoe2 s, string name) =>
        (int)typeof(InstanceSessionPoe2).GetField(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(s)!;

    [Fact]
    public void Without_a_command_he_never_uses_his_own_three_and_without_him_a_command_does_nothing()
    {
        if (!Ready) return;
        var s = Commander(90, [Mace()], [(208, 200)]);
        Assert.All(Used(s, Run(s, 3, 15)), id => Assert.Equal(Attack, id));
        var gone = Commander(90, [Mace()], [(208, 200)]);
        MinionCostSupportsPoe2Tests.Takes(gone, Him(gone), Poe2DamageType.Fire, 100_000_000, 3);
        Assert.Empty(Command(gone, "CommandSquireLeapSlamPlayer", 8, 0, 3.1));
    }

    // The hits of his own two attacks over his basic attack's, at the first and the last level of his gem without other bonuses.
    [Theory]
    [InlineData(1, 0.7, 0.5)]
    [InlineData(90, 2.86, 2.04)]
    public void His_own_attacks_hit_for_what_their_level_says(int level, double leap, double bulwark)
    {
        if (!Ready) return;
        var s = Commander(level, [Mace()], [(210, 200)]);
        var him = Call(s, "FindMinion", Him(s))!;
        var skills = Skills(s).ToDictionary(k => k.Id, k => k.Skill);
        double Over(uint id) => Damage(s, him, skills[id], Multiplier(skills[id])) / Damage(s, him, skills[Attack], 0);
        Assert.InRange(Over(Leap), leap * 0.98, leap * 1.02);
        Assert.InRange(Over(Bulwark), bulwark * 0.98, bulwark * 1.02);

        static int Multiplier(object skill) => ((Poe2Gems.Combat)skill.GetType().GetProperty("Combat")!.GetValue(skill)!).Hits[0].Multiplier;
    }

    // "Squire's Command Skills have 15% increased Skill Speed" on each of the three nodes.
    [Fact]
    public void The_three_nodes_make_his_commands_faster_and_nothing_else()
    {
        if (!Ready) return;
        (double Command, double Own) Speed(bool nodes)
        {
            var s = Commander(90, [Mace()], [(210, 200)], nodes);
            var him = Call(s, "FindMinion", Him(s))!;
            return ((double)Call(s, "CommandSpeed", him, 3.0)!, (double)Call(s, "MinionSpeedMore", him, 3.0)!);
        }
        var (without, with) = (Speed(false), Speed(true));
        Assert.Equal(without.Own, with.Own, 9);
        Assert.Equal(without.Command + 0.45, with.Command, 9);
    }

    static object? Cried(InstanceSessionPoe2 s) =>
        typeof(InstanceSessionPoe2).GetField("_squireCry", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(s);
    static int Gives(InstanceSessionPoe2 s, string what) => Cried(s) is { } cry ? (int)cry.GetType().GetProperty(what)!.GetValue(cry)! : 0;
    static object? Of(object record, string property) => record.GetType().GetProperty(property)!.GetValue(record);

    // ---- a weapon in each hand ----

    // "While Dual Wielding, both weapons hit with 30% less damage": Earthquake with a mace of 1000 and one of 3000.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void With_two_weapons_a_slam_hits_with_both_and_his_basic_attack_with_each_in_turn(int level)
    {
        if (!Ready) return;
        var second = InHand(Poe2Squire.OffhandRow, "One Hand Mace", 3000);
        var s = Fight([Mace(), second], [Socket("EarthquakePlayer", 0, level)]);
        var alone = Fight([Mace()], [Socket("EarthquakePlayer", 0, level)]);
        Run(s, 1, 3);
        Run(alone, 1, 3);
        var (him, he) = (Call(s, "FindMinion", Him(s))!, Call(alone, "FindMinion", Him(alone))!);
        var (slam, basic) = (Skills(s)[^1].Skill, Skills(s)[0].Skill);
        Assert.True((bool)Of(slam, "Both")!);
        double main = Damage(s, him, slam, 0), off = Damage(s, him, Of(slam, "Other")!, 0);
        Assert.InRange(off / main, 2.9, 3.05);
        Assert.InRange(main / Damage(alone, he, Skills(alone)[^1].Skill, 0), 0.69, 0.71);
        Assert.Null(Of(Skills(alone)[^1].Skill, "Other"));
        Assert.InRange(Damage(s, him, Of(basic, "Other")!, 0) / Damage(s, him, basic, 0), 2.9, 3.05);

        // Every hit he makes: the basic attack's are of both sizes, one a swing.
        var plain = Fight([Mace(), second]);
        var hits = new List<int>();
        for (double t = 1; t < 20; t += 0.02) { int before = Lost(plain); plain.Tick(t); if (Lost(plain) > before) hits.Add(Lost(plain) - before); }
        Assert.True(hits.Count > 8, $"{hits.Count}");
        int least = hits.Min();
        Assert.InRange(hits.Count(h => h > 2 * least), hits.Count / 2 - 1, hits.Count / 2 + 1);
    }

    [Fact]
    public void A_second_weapon_that_a_skill_cannot_use_does_not_hit_with_it()
    {
        if (!Ready) return;
        var s = Fight([Mace(), InHand(Poe2Squire.OffhandRow, "One Hand Sword", 3000)], [Socket("EarthquakePlayer", 0)]);
        Run(s, 1, 3);
        Assert.Null(Of(Skills(s)[^1].Skill, "Other"));
        Assert.NotNull(Of(Skills(s)[0].Skill, "Other"));
    }

    // Eviscerate and Wind Serpent's Fury need charges and Tempest Bell Combo, which he has none of.
    [Theory]
    [InlineData("EvisceratePlayer", "One Hand Sword")]
    [InlineData("WindSerpentsFuryPlayer", "Spear")]
    [InlineData("TempestBellPlayer", "Warstaff")]
    public void A_skill_that_needs_charges_or_combo_is_not_used(string effect, string weapon)
    {
        if (!Ready) return;
        var s = Fight([Weapon(weapon)], [Socket(effect, 0)]);
        Run(s, 1, 3);
        Assert.DoesNotContain(First, Skills(s).Select(k => k.Id));
    }

    // Hammer of the Gods: 20 Glory, each enemy's Power for a heavy stun of his; it falls 2.5 seconds after the swing.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Hammer_of_the_Gods_waits_for_the_Glory_of_his_heavy_stuns(int level)
    {
        if (!Ready) return;
        var s = Fight([Mace()], [Socket("HammerOfTheGodsPlayer", 0, level)]);
        s.CombatRules = true;
        Run(s, 1, 2);
        var him = Call(s, "FindMinion", Him(s))!;
        var hammer = Skills(s).First(k => k.Id == First).Skill;
        Assert.False((bool)Call(s, "SquireReady", him, hammer, 2.0)!);
        var glory = (Dictionary<uint, double>)typeof(InstanceSessionPoe2).GetField("_squireGlory", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(s)!;
        glory.Clear();
        for (int n = 1; n < 20; n++) Call(s, "SquireStunned", 0);
        Assert.Equal(19, glory[First]);
        Assert.False((bool)Call(s, "SquireReady", him, hammer, 2.0)!);
        Call(s, "SquireStunned", 0);
        Call(s, "SquireStunned", 0);
        Assert.Equal(20, glory[First]);
        Assert.True((bool)Call(s, "SquireReady", him, hammer, 2.0)!);

        Call(s, "SquireDoes", him, hammer, 0, (210, 200), (207, 200), 2.0, false);
        Assert.Equal(0, glory[First]);
        double free = (double)Field2(him, "FreeAt");
        int before = Lost(s);
        double fell = 0;
        him.GetType().GetField("FreeAt")!.SetValue(him, 100.0);     // no other attack of his
        for (double t = 2.02; t < 12 && fell == 0; t += 0.02) { s.Tick(t); if (Lost(s) > before) fell = t; }
        Assert.InRange(fell - 2.0, 2.5, free - 2.0 + 2.55);
    }

    // ---- the two he holds ----

    // Him, 13 seconds later, with nothing of his under way and no action of his own to come.
    static object Alone(InstanceSessionPoe2 s)
    {
        Run(s, 1, 2);
        var him = Call(s, "FindMinion", Him(s))!;
        him.GetType().GetField("FreeAt")!.SetValue(him, 100.0);
        Run(s, 2, 14);
        return him;
    }

    // What one use does to each of these enemies, with what else he would do shut out; and when he lets go and hits.
    static (List<(double At, int Monster, int Damage)> Hits, double Finished, double Free) UseOnce(string effect, int level, string weapon, params (int X, int Y)[] at)
    {
        var s = Fight([Weapon(weapon)], [Socket(effect, 0, level)], at: at);
        s.PlayerClips = PresetWorldPoe2.Clips;
        // His skills were made on entering, before the clips.
        typeof(InstanceSessionPoe2).GetField("_squire", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(s, null);
        var him = Alone(s);
        ((MonsterWalk)him.GetType().GetField("Walk")!.GetValue(him)!).Place((204, 200), 14);
        var life = at.Select((_, i) => s.MonsterLife(i)).ToList();
        Call(s, "SquireDoes", him, Skills(s).First(k => k.Id == First).Skill, 0, at[0], (204, 200), 14.0, false);
        double free = (double)Field2(him, "FreeAt") - 14, finished = double.NaN;
        him.GetType().GetField("FreeAt")!.SetValue(him, 100.0);
        byte[] like = InstanceSkillsPoe2.FinishChannel(Him(s));
        var hits = new List<(double, int, int)>();
        for (double t = 14.01; t < 26; t += 0.01)
        {
            if (s.Tick(t).Any(m => m.Length == like.Length && m[0] == like[0] && m[1] == like[1] && U32(m, 2) == Him(s)) && double.IsNaN(finished)) finished = t - 14;
            for (int i = 0; i < at.Length; i++)
                if (s.MonsterLife(i) < life[i]) { hits.Add((t - 14, i, life[i] - s.MonsterLife(i))); life[i] = s.MonsterLife(i); }
        }
        return (hits, finished, free);
    }

    static double Share(string effect, int level, int set) =>
        1 + PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == effect).At(level)!.Combat!.Sets!.First(s => s.Set == set).Multiplier / 10_000.0;

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Perfect_Strike_is_let_go_in_time_and_sends_out_its_wave(int level)
    {
        if (!Ready || !Poe2AnimationClips.Enabled) return;
        double basic = FirstHit(Fight([Mace()]));
        var (hits, finished, free) = UseOnce("PerfectStrikePlayer", level, "One Hand Mace", (206, 200), (208, 200));
        Assert.Equal([0, 1], hits.Select(h => h.Monster).Order());      // the wave: the second is not the target
        Assert.InRange(hits[0].Damage / basic, Share("PerfectStrikePlayer", level, 1) * 0.97, Share("PerfectStrikePlayer", level, 1) * 1.03);
        Assert.True(finished > 0.5 && hits[0].At >= finished && hits[0].At <= free + 0.02, $"{finished} {hits[0].At} {free}");
    }

    // Three stages of 40 % more each, an aftershock for each a quarter of a second apart.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Supercharged_Slam_is_held_for_its_three_stages(int level)
    {
        if (!Ready || !Poe2AnimationClips.Enabled) return;
        double basic = FirstHit(Fight([Weapon("Two Hand Mace")]));
        var (hits, finished, _) = UseOnce("SuperchargedSlamPlayer", level, "Two Hand Mace", (206, 200));
        Assert.Equal(4, hits.Count);
        double expected = basic * Share("SuperchargedSlamPlayer", level, 0) * 2.2;
        Assert.All(hits, h => Assert.InRange(h.Damage, expected * 0.97, expected * 1.03));
        Assert.All(Enumerable.Range(1, 3), n => Assert.InRange(hits[n].At - hits[0].At, n * 0.25 - 0.02, n * 0.25 + 0.02));
        Assert.True(finished >= 1 && hits[0].At >= finished, $"{finished} {hits[0].At}");
    }

    // ---- a skill gem put into his by hand ----

    static object Private(InstanceSessionPoe2 s, string field) =>
        typeof(InstanceSessionPoe2).GetField(field, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(s)!;

    // The gem on the cursor and a click on his first socket; whether it went in.
    static bool PutIn(InstanceSessionPoe2 s, string effect, int level)
    {
        var gem = PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == effect);
        var item = (Item)Call(s, "GemItem", gem, level, new[] { "Base", "SkillGem", "Quality", "Sockets" })!;
        Assert.NotNull(((Poe2Inventory)Private(s, "_cursor")).Add(item, 1, 1, 1));
        var his = (Poe2Inventory)Private(s, "_ascendancySkills");
        uint id = his.Items.Single(e => PresetWorldPoe2.Gems.FindHash(e.Item.TypeHash)?.Effect.Id == Poe2Squire.Effect).Id;
        s.Handle(Convert.FromHexString("003900" + his.InventoryId.ToString("X8") + id.ToString("X8") + "00000000" + "FF0000"), 1);
        return s.Held is null;
    }

    // His gem's own words: "+25 to an Attribute for each socketed Skill or Support Gem of that Attribute", doubled for a gem of one attribute.
    [Fact]
    public void A_gem_in_his_gem_gives_25_of_each_of_its_two_attributes_or_50_of_its_only_one()
    {
        if (!Ready) return;
        (int, int, int) Of(params SavedGem[] sockets) => Fight([], sockets) is var s ? (Entry(s, Str), Entry(s, Dex), Entry(s, Int)) : default;
        Assert.Equal((120, 120, 120), Of());
        Assert.Equal((170, 120, 120), Of(Socket("EarthquakePlayer", 1)));
        Assert.Equal((120, 145, 145), Of(Socket("KillingPalmPlayer", 1)));
        Assert.Equal((170, 145, 145), Of(Socket("EarthquakePlayer", 1), Socket("KillingPalmPlayer", 2)));
    }

    // At level 20 Earthquake asks for 157 Strength. His own gem is always at the level the player's allows, 20 here: 120 and 50 for the gem.
    // So a gem the player's level allows never asks too much of him; only an item can, here with the 20 less Strength of a unique belt's
    // modifier on his mace, a made-up item: 150. The game's own such item is in the next test.
    // Killing Palm asks for 86 Dexterity and Intelligence: he has 120 and 25.
    [Fact]
    public void A_skill_gem_goes_into_his_gem_by_his_own_attributes()
    {
        if (!Ready) return;
        var s = Fight([Mace()], []);
        s.Tick(1);
        Assert.True(PutIn(s, "EarthquakePlayer", 5));
        s.Tick(2);
        Assert.Contains(First, Skills(s).Select(k => k.Id));
        var able = Fight([Mace()], []);
        able.Tick(1);
        Assert.True(PutIn(able, "EarthquakePlayer", 20));
        var strong = Fight([Mace(("additional_strength", -20)), Plain(Poe2Equipment.AmuletRow, "Amulet", ("additional_strength", 1000))], []);
        strong.Tick(1);
        Assert.True((bool)Call(strong, "MeetsGemRequirements", PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == "EarthquakePlayer"), 20)!);
        Assert.False(PutIn(strong, "EarthquakePlayer", 20));      // the player could use it, he cannot
        Assert.NotNull(strong.Held);
        var quick = Fight([], []);
        quick.Tick(1);
        Assert.True(PutIn(quick, "KillingPalmPlayer", 20));        // and here he can and the Warrior could not
        Assert.False((bool)Call(quick, "MeetsGemRequirements", PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == "KillingPalmPlayer"), 20)!);
    }

    // Titanrot Cataphract's "10% reduced Dexterity": (120 + 50) × 0.9 = 153. Sniper's Mark asks for 157 at level 20 and for 147 at 19.
    [Fact]
    public void With_Titanrot_Cataphract_he_lacks_the_Dexterity_for_a_gem_of_level_twenty()
    {
        if (!Ready) return;
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        var titanrot = ItemWorldPoe2.Uniques.ByName("Titanrot Cataphract")!;
        var armour = In(Poe2Squire.BodyArmourRow, ItemWorldPoe2.Item(ItemWorldPoe2.Types[titanrot.Base],
            titanrot.Mods.Select(m => new SavedMod(m.Hash, [.. m.Stats.Select(s => s.Max)])), unique: true, level: titanrot.Level, word: titanrot.Word));
        bool Takes(int level, params SavedItem[] items)
        {
            var s = Fight(items, []);
            s.Tick(1);
            Assert.Equal(items.Length, s.SquireWorn[Poe2Squire.BodyArmourRow].Count);
            return PutIn(s, "SnipersMarkPlayer", level);
        }
        Assert.True(Takes(20));
        Assert.False(Takes(20, armour));
        Assert.True(Takes(19, armour));
    }

    [Theory]
    [InlineData("SparkPlayer")]
    [InlineData("LightningArrowPlayer")]
    public void A_spell_or_a_shot_does_not_go_into_his_gem(string effect)
    {
        if (!Ready) return;
        var s = Fight([Mace()], []);
        s.Tick(1);
        Assert.False(PutIn(s, effect, 1));
    }

    // ---- Earthrend ----

    // The blade he plants stands with the player's; a charge, which the player's Charged Slash gives it, makes it fire for him.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void His_Earthrend_plants_a_blade_that_can_be_charged(int level)
    {
        if (!Ready) return;
        double basic = FirstHit(Fight([Weapon("One Hand Sword")]));
        (InstanceSessionPoe2 S, List<int> Damage) Of(bool charged)
        {
            var s = Fight([Weapon("One Hand Sword")], [Socket("EarthrendPlayer", 0, level)], at: [(212, 200), (262, 224)]);
            var him = Alone(s);
            int lost = Lost(s);
            Assert.Empty(s.BuriedBlades);
            Call(s, "SquireDoes", him, Skills(s).First(k => k.Id == First).Skill, 0, (212, 200), (204, 200), 14.0, false);
            him.GetType().GetField("FreeAt")!.SetValue(him, 100.0);
            var hits = new List<int>();
            for (double t = 14.02; t < 19; t += 0.02)
            {
                int before = Lost(s, 1);
                s.Tick(t);
                if (Lost(s, 1) > before) hits.Add(Lost(s, 1) - before);
                if (charged && s.BuriedBlades.Count == 1 && s.ChargedBlades(t) == 0 && t < 17)
                {
                    var blade = ((System.Collections.IEnumerable)Private(s, "_blades")).Cast<object>().First();
                    blade.GetType().GetField("ChargedUntil")!.SetValue(blade, 100.0);
                }
            }
            Assert.True(Lost(s) > lost);           // the fissure
            Assert.Single(s.BuriedBlades);
            return (s, hits);
        }
        Assert.Empty(Of(false).Damage);
        var beams = Of(true).Damage;
        Assert.True(beams.Count >= 3, $"{beams.Count}");
        double beam = Share2("TriggeredBladePillarPlayer", level, 1);
        Assert.All(beams, d => Assert.InRange(d / basic, beam * 0.9, beam * 1.1));
    }

    static double Share2(string effect, int level, int set) =>
        1 + PresetWorldPoe2.Gems.Triggered(effect)!.At(level)!.Combat!.Sets!.First(s => s.Set == set).Multiplier / 10_000.0;

    [Fact]
    public void His_warcry_shatters_the_protrusions_of_the_players_Karui_Standard()
    {
        if (!Ready) return;
        var (s, him, cry) = Crier("IntimidatePlayer", 1);
        var stones = (System.Collections.IList)Private(s, "_protrusions");
        var type = stones.GetType().GetGenericArguments()[0];
        stones.Add(Activator.CreateInstance(type, (208, 200), 0.0, 0u));
        stones.Add(Activator.CreateInstance(type, (300, 200), 0.0, 0u));
        Assert.Equal(2, s.Protrusions.Count);
        Call(s, "SquireCries", him, cry, 1.05);
        Assert.Equal((300, 200), Assert.Single(s.Protrusions));
    }

    // ---- his warcries ----

    static (int X, int Y)[] Eight => [.. Enumerable.Range(0, 8).Select(i => (208 + i % 4, 199 + i / 4))];

    static (InstanceSessionPoe2 S, object Him, object Cry) Crier(string effect, int level, IReadOnlyList<SavedItem>? items = null, params SavedGem[] more)
    {
        var s = Fight(items ?? [Mace()], [Socket(effect, 0, level), .. more], at: Eight);
        s.CombatRules = true;
        s.Tick(1);
        s.Tick(1.05);
        return (s, Call(s, "FindMinion", Him(s))!, Skills(s).First(k => k.Id == First).Skill);
    }

    static int Stat(object skill, string stat) => ((Poe2Gems.Gem)Of(skill, "Gem")!).Effect.Stat((Poe2Gems.Combat)Of(skill, "Combat")!, 0, stat);

    [Theory]
    [InlineData("InfernalCryPlayer", 1, "Fire", 30)]
    [InlineData("InfernalCryPlayer", 20, "Fire", 49)]
    [InlineData("WhispersOfTheDamnedPlayer", 1, "Chaos", 30)]
    [InlineData("WhispersOfTheDamnedPlayer", 20, "Chaos", 49)]
    public void A_cry_gives_his_next_attack_its_share_as_fire_or_chaos(string effect, int level, string what, int percent)
    {
        if (!Ready) return;
        var (s, him, cry) = Crier(effect, level);
        Call(s, "SquireCries", him, cry, 1.05);
        Assert.Equal((1, percent), (Field(s, "_squireEmpowered"), Gives(s, what)));
        var basic = Skills(s)[0].Skill;
        Assert.InRange(Damage(s, him, basic, 0, Cried(s)) / Damage(s, him, basic, 0), 1 + percent / 100.0 - 0.01, 1 + percent / 100.0 + 0.01);
        Assert.Equal(effect == "WhispersOfTheDamnedPlayer", s.MonsterLinked(0, 1.1));
    }

    // Combust: the weapon's hit times the level's share, 10 % more for each Power of the corpse.
    [Theory]
    [InlineData(1, 0.5)]
    [InlineData(20, 1.81)]
    public void An_enemy_his_Infernal_Cry_met_combusts_at_its_death(int level, double share)
    {
        if (!Ready) return;
        var (s, him, cry) = Crier("InfernalCryPlayer", level);
        Call(s, "SquireCries", him, cry, 1.05);
        Assert.True(s.HasBuff(s.MonsterId(0), "infernal_cry", 1.1));
        var combust = Of(cry, "Follows")!;
        int multiplier = ((Poe2Gems.Combat)Of(combust, "Combat")!).Hits[0].Multiplier;
        double over = Damage(s, him, combust, multiplier, null, new Dictionary<string, int> { ["infernal_cry_explosion_corpse_power"] = 1 }) / Damage(s, him, Skills(s)[0].Skill, 0);
        Assert.InRange(over, share * 1.1 * 0.98, share * 1.1 * 1.02);
        int before = Lost(s, 1);
        Call(s, "SquireCombusts", 0, 1.06);
        Assert.Equal(before, Lost(s, 1));
        s.Tick(1.1);
        int early = Lost(s, 1);
        s.Tick(1.3);
        Assert.True(Lost(s, 1) > early);
        // Once a corpse.
        Assert.False(((System.Collections.IDictionary)typeof(InstanceSessionPoe2).GetField("_squireDestabilised", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(s)!).Contains(0));
    }

    // Eight Power: one part of Guard and one attack for every 5; the Shield Wave adds 5 to 7 for every 15 armour of the shield.
    [Theory]
    [InlineData(1, 2)]
    [InlineData(20, 92)]
    public void Fortifying_Cry_guards_him_and_only_a_shield_attack_uses_it(int level, int guard)
    {
        if (!Ready) return;
        var shield = In(Poe2Squire.OffhandRow, ItemWorldPoe2.Item(ItemWorldPoe2.Types.Values.Where(t => t.ClassName == "TowerShield" && Poe2Items.IsGeneralGearBase(t)).OrderBy(t => t.DropLevel).ThenBy(t => t.Row).First()));
        var (s, him, cry) = Crier("FortifyingCryPlayer", level, [Mace(), shield], Socket("ShieldWallPlayer", 1));
        Call(s, "SquireCries", him, cry, 1.05);
        Assert.Equal((int)Math.Min(guard, 2 * (int)Field2(him, "MaximumLife")), (int)Field2(him, "Guard"));
        Assert.Equal(5.05, (double)Field2(him, "GuardUntil"), 6);
        Assert.Equal(1, Field(s, "_squireEmpowered"));
        Assert.False((bool)Call(s, "SquireEmpowered", Skills(s)[0].Skill)!);
        Assert.False((bool)Call(s, "SquireEmpowered", Skills(s).First(k => k.Id == Bulwark).Skill)!);   // the data does not type it as a shield skill
        Assert.True((bool)Call(s, "SquireEmpowered", Skills(s).First(k => k.Id == First + 1).Skill)!);
        Assert.Equal(false, Call(s, "SquireNeedsCry", Call(s, "SquireNow")!));
        var (alone, him2, cry2) = Crier("FortifyingCryPlayer", level, [Mace(), shield]);
        Call(alone, "SquireCries", him2, cry2, 1.05);
        Assert.Equal(true, Call(alone, "SquireNeedsCry", Call(alone, "SquireNow")!));   // nothing of his can use it up

        var wave = Of(cry, "Follows")!;
        var c = (Poe2Gems.Combat)Of(wave, "Combat")!;
        var (armour, _) = ((int, int))Call(s, "SquireShieldDefences")!;
        Assert.True(armour > 0);
        var (low, high) = c.Sets![0].Weapon!["physical"];
        double expected = (low + 5 * armour / 15 + high + 7 * armour / 15) / 2.0 * (1 + c.Hits[0].Multiplier / 10_000.0);
        Assert.InRange(Damage(s, him, wave, c.Hits[0].Multiplier), expected * 0.95 - 1, expected * 1.05 + 1);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Intimidate_intimidates_and_his_next_attack_sends_out_shockwaves(int level)
    {
        if (!Ready) return;
        var (s, him, cry) = Crier("IntimidatePlayer", level);
        Assert.False(s.MonsterIntimidated(0, 1.05));
        Call(s, "SquireCries", him, cry, 1.05);
        Assert.True(s.MonsterIntimidated(0, 9.0) && !s.MonsterIntimidated(0, 9.1));
        Assert.Equal((1, Protocol.Poe2Build.Is101 && level == 20 ? 7 : 5), (Field(s, "_squireEmpowered"), Gives(s, "Shockwaves")));     // by level in 1.0.1
        // The basic attack hits one enemy; the shockwave round it reaches the others.
        int Struck(bool cried)
        {
            var (w, he, shout) = Crier("IntimidatePlayer", level);
            if (cried) Call(w, "SquireCries", he, shout, 1.05);
            Call(w, "SquireDoes", he, Skills(w)[0].Skill, 0, (208, 199), (207, 199), 1.05, true);
            var before = Enumerable.Range(0, 8).Select(i => w.MonsterLife(i)).ToList();
            ((MonsterWalk)he.GetType().GetField("Walk")!.GetValue(he)!).Place((207, 199), 1.05);
            for (double t = 1.06; t < 1.9 && Enumerable.Range(0, 8).All(i => w.MonsterLife(i) == before[i]); t += 0.02) w.Tick(t);
            return Enumerable.Range(0, 8).Count(i => w.MonsterLife(i) < before[i]);
        }
        Assert.Equal((1, 8), (Struck(false), Struck(true)));
    }

    // Its own damage (7 to 10 and 223 to 335), and nothing empowered while no enemy is heavily stunned.
    [Theory]
    [InlineData(1, 7, 10)]
    [InlineData(20, 223, 335)]
    public void Seismic_Cry_hits_and_empowers_slams_only_by_a_heavy_stun(int level, int low, int high)
    {
        if (!Ready) return;
        var (s, him, cry) = Crier("SeismicCryPlayer", level, null, Socket("EarthquakePlayer", 1));
        int before = Lost(s, 3);
        Call(s, "SquireCries", him, cry, 1.05);
        Assert.InRange(Lost(s, 3) - before, low, (int)(high * 1.2) + 1);
        Assert.Equal(0, Field(s, "_squireEmpowered"));

        for (int i = 0; i < 8; i++) _ = ((System.Collections.IEnumerable)Call(s, "StunMonster", i, 100_000_000, 0, 1.1)!).Cast<object>().Count();
        Assert.True((bool)Call(s, "MonsterHeavyStunned", 0, 1.2)!);
        Call(s, "SquireCries", him, cry, 1.2);
        Assert.Equal((1, 1), (Field(s, "_squireEmpowered"), Gives(s, "Aftershocks")));
        Assert.False((bool)Call(s, "SquireEmpowered", Skills(s)[0].Skill)!);
        Assert.True((bool)Call(s, "SquireEmpowered", Skills(s).First(k => k.Id == First + 1).Skill)!);
    }

    [Fact]
    public void The_five_warcries_in_his_gem_are_used_and_a_shapeshifted_one_is_not()
    {
        if (!Ready) return;
        (bool Used, bool Empowered) Of(string effect)
        {
            var s = Fight([Mace()], [Socket(effect, 0)], at: [.. Enumerable.Range(0, 8).Select(i => (208 + i % 4, 199 + i / 4))]);
            var sent = new List<byte[]>();
            bool empowered = false;
            for (double t = 1; t < 7; t += 0.05) { sent.AddRange(s.Tick(t)); empowered |= Field(s, "_squireEmpowered") > 0; }
            return (Used(s, sent).Contains(First), empowered);
        }
        Assert.Equal((true, true), Of("InfernalCryPlayer"));
        Assert.Equal((true, true), Of("WhispersOfTheDamnedPlayer"));
        Assert.Equal((true, true), Of("IntimidatePlayer"));
        Assert.True(Of("SeismicCryPlayer").Used);
        Assert.True(Of("FortifyingCryPlayer").Used);
        Assert.Equal((false, false), Of("WolfArcticHowlPlayer"));
    }

    // ---- the client ----

    // The script its row names is not in the game: the real client ended as he was made (2026-12-29).
    [Theory]
    [InlineData(1)]
    [InlineData(90)]
    public void The_client_is_told_of_the_players_Leap_Slam_in_place_of_his_own(int level)
    {
        if (!Ready) return;
        GrantedSkillPoe2 Told(bool refuses, string opened)
        {
            var s = Fight([Mace()], level: level);
            (s.RefusesClientEnders, s.Untried) = (refuses, InstanceSessionPoe2.UntriedFrom(opened));
            // The Gateway's sessions have both from the start; here he was made before with the bench's.
            typeof(InstanceSessionPoe2).GetField("_squire", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(s, null);
            Run(s, 1, 3);
            var skills = ((Poe2Monster)Field2(Call(s, "FindMinion", Him(s))!, "Monster")).Object.Skills!;
            Assert.Equal([Attack, Leap, Bulwark, Cry], skills.Select(k => k.Id));
            return skills[1];
        }
        // The same action for the client; the row of its own level.
        var (his, players) = (PresetWorldPoe2.Gems.Triggered(InstanceSessionPoe2.SquireLeapEffect)!, PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == "LeapSlamPlayer"));
        Assert.Equal(players.Effect.Action, his.Effect.Action);
        int at = level == 1 ? 1 : 20;
        foreach (string closed in (string[])["", "all"])
        {
            var told = Told(true, closed);
            Assert.Equal((players.At(at)!.EffectsPerLevelRow, players.At(at)!.StatSetRows[0]), (told.EffectsPerLevelRow, told.StatSetsPerLevelRow));
            Assert.Contains((InstanceSessionPoe2.CommandableSkill, 1), told.RecordStats!);
        }
        foreach (var own in (GrantedSkillPoe2[])[Told(true, InstanceSessionPoe2.SquireLeapEffect), Told(false, "")])
            Assert.Equal((his.At(at)!.EffectsPerLevelRow, his.At(at)!.StatSetRows[0]), (own.EffectsPerLevelRow, own.StatSetsPerLevelRow));
        Assert.Null(InstanceSessionPoe2.UntriedUnknown(InstanceSessionPoe2.SquireLeapEffect));
    }

    [Fact]
    public void His_actor_and_his_look_follow_his_equipment()
    {
        if (!Ready) return;
        var s = Fight();
        Run(s, 1, 3);
        uint him = Him(s);
        MonsterObjectPoe2 Seen() => ((Poe2Monster)Field2(Call(s, "FindMinion", him)!, "Monster")).Object;
        Assert.Equal([Attack, Leap, Bulwark, Cry], Seen().Skills!.Select(k => k.Id));
        Assert.Empty(Seen().Held!.Items);

        var armed = Fight([Mace(), Plain(Poe2Squire.GlovesRow, "Gloves")]);
        Run(armed, 1, 3);
        him = Him(armed);
        s = armed;
        Assert.Equal([0, 9], Seen().Held!.Items.Select(i => (int)i.Slot).Order());
        var bare = Seen();
        armed.Handle(Convert.FromHexString("002A00" + ItemWorldPoe2.Inventory(Poe2Squire.WeaponRow).ToString("X8") + armed.SquireWorn[Poe2Squire.WeaponRow][0].Id.ToString("X8") + "000000"), 3);
        var sent = Run(armed, 3, 4);
        Assert.Equal([9], Seen().Held!.Items.Select(i => (int)i.Slot));
        // His type has no Player component: his Inventories and Actor are not at the player's indexes.
        byte[] actor = InstanceGemsPoe2.ActorSkills(him, Seen().Skills!, [], (byte)Seen().ComponentIndex("Actor"));
        Assert.Contains(sent, m => m.SequenceEqual(actor));
        Assert.Contains(sent, m => m.SequenceEqual(InstanceEquipmentPoe2.Worn(him, [VisibleItem.Empty(0), .. Seen().Held!.Items.Select(i => new VisibleItem(i.Slot, i.Art, i.Stance, i.Type))],
            [.. Seen().Skills!.Select(k => k.Id)], (byte)Seen().ComponentIndex("Inventories"))));
        // Nothing changed: nothing is sent.
        Assert.DoesNotContain(Run(armed, 4, 5), m => m.SequenceEqual(actor));
        Assert.Equal(bare.ComponentIndex("Actor"), Seen().ComponentIndex("Actor"));
    }

    static MonsterObjectPoe2 HisObject(InstanceSessionPoe2 s) => ((Poe2Monster)Field2(Call(s, "FindMinion", Him(s))!, "Monster")).Object;
    static SavedItem[] Hands(string? main, string? off) =>
        [.. main is null ? [] : (SavedItem[])[Weapon(main)], .. off is null ? [] : (SavedItem[])[Plain(Poe2Squire.OffhandRow, off)]];

    // The client checks each attack against the hands of his Actor and shows none that does not fit them (the real client, 2026-12-29: he stood still while he
    // struck): his creation has them, and his skills name the record of his weapon set. Without one they are the client's own bare hands.
    [Theory]
    [InlineData("One Hand Mace", (byte)13, null, null)]
    [InlineData("Two Hand Mace", (byte)18, null, null)]
    [InlineData("One Hand Mace", (byte)13, "Buckler", (byte)95)]
    [InlineData("Spear", (byte)80, null, null)]
    [InlineData(null, InstanceSkillsPoe2.UnarmedType, null, null)]
    public void The_client_knows_his_hands_from_his_creation(string? main, byte mainType, string? off, byte? offType)
    {
        if (!Ready) return;
        var s = Fight(Hands(main, off), [Socket("EarthquakePlayer", 1)]);
        var sent = Run(s, 1, 3);
        var o = HisObject(s);
        Assert.Equal((mainType, offType ?? InstanceSkillsPoe2.NoWeaponType), (o.MainHandType, o.OffHandType));
        byte none = InstanceSkillsPoe2.NoWeaponType;
        byte[] hands = [o.MainHandType, o.OffHandType, 0, 0, 0, 0, o.MainHandType, o.OffHandType, 0, 0, 0, 0, none, none, 0, 0, 0, 0, 0];
        Assert.Contains(sent, m => m.Length > 100 && U32(m, 2) == Him(s) && m.AsSpan().IndexOf(hands) > 0);
        Assert.All(o.Skills!.Where(k => k.Id is Attack or >= First), k => Assert.Equal(main is null ? 0 : Poe2StartingSkills.WeaponSetSource(0), k.Source));
    }

    static object Field2(object of, string name) => of.GetType().GetField(name)?.GetValue(of) ?? of.GetType().GetProperty(name)!.GetValue(of)!;
}
