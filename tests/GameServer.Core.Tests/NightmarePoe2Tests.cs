using GameServer.Core.Protocol.Instance;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Nightmare: Glory from Shades, and the demonic Shades it makes of them.</summary>
public class NightmarePoe2Tests
{
    const string Effect = "NightmarePlayer";

    static List<uint> Demons(InstanceSessionPoe2 s) => [.. s.MinionIds.Where(id => s.MinionVariety(id) == InstanceSessionPoe2.DemonShadeVariety)];

    static InstanceSessionPoe2 World(int level, int shades, params Poe2Monster[] monsters)
    {
        var s = Fight(Effect, level, monsters);
        Run(s, 0.1, 0.5);
        for (int k = 0; k < shades; k++) s.CreateShade(Slot(), (200, 206 + 6 * k), 0.5);
        s.FillGlory(0.5);
        return s;
    }

    // Ten for each Shade, a hundred needed.
    [Theory]
    [Trait("Confirms", Effect)]
    [InlineData(1)]
    [InlineData(20)]
    public void Ten_Shades_fill_its_Glory_and_a_use_spends_it(int level)
    {
        if (!Ready) return;
        var s = Fight(Effect, level, [Still(400, 400)]);
        Run(s, 0.1, 0.5);
        for (int k = 1; k <= 9; k++) { s.CreateShade(Slot(), (210, 200), 0.5); Assert.Equal(10 * k, s.GloryOf(Effect)); }
        Use(s, 0.6, 3, 10);
        Assert.Empty(Demons(s));
        for (int k = 0; k < 3; k++) s.CreateShade(Slot(), (210, 200), 3);
        Assert.Equal(100, s.GloryOf(Effect));
        Use(s, 3.1, 6, 10);
        Assert.NotEmpty(Demons(s));
        // Spent, and then the new Shade's.
        Assert.Equal(10, s.GloryOf(Effect));
    }

    [Theory]
    [Trait("Confirms", Effect)]
    [InlineData(1)]
    [InlineData(20)]
    public void It_makes_a_Shade_and_turns_all_of_them_into_demons_for_fifteen_seconds(int level)
    {
        if (!Ready) return;
        var s = World(level, 2, Still(400, 400));
        double from = double.NaN, end = double.NaN;
        s.Handle(PresetWorldPoe2.UseAt(Slot(), 10, 0), 1);
        s.Handle(Release, 1.05);
        for (double t = 1.06; t < 25 && double.IsNaN(end); t += 0.01)
        {
            s.Tick(t);
            int count = Demons(s).Count;
            if (double.IsNaN(from) && count > 0) { from = t; Assert.Equal(3, count); Assert.Empty(s.Shades(t)); }
            if (!double.IsNaN(from) && count == 0) end = t;
        }
        Assert.InRange(end - from, 14.97, 15.03);
    }

    // Its use is the player's own attack with an action time: another skill pressed late in it waits for its end.
    [Fact]
    [Trait("Confirms", Effect)]
    public void Another_skill_late_in_its_use_waits_for_its_end()
    {
        if (!Ready) return;
        InstanceSessionPoe2 Used()
        {
            var s = Fight(Effect, 1, [Still(204, 200)], others: "FireballPlayer");
            Run(s, 0.1, 0.5);
            s.FillGlory(0.5);
            Assert.Contains(s.Handle(PresetWorldPoe2.UseAt(Slot(), 10, 0), 1), m => m is [0x01, 0xc8, ..]);
            s.Handle(Release, 1.02);
            return s;
        }
        var alone = Used();
        double end = 1.03;
        for (; end < 5 && (bool)WornStats.Call(alone, "PlayerActionInProgress", end)!; end += 0.01) alone.Tick(end);
        Assert.InRange(end, 1.3, 4);
        var s = Used();
        for (double t = 1.03; t < end - 0.1; t += 0.01) s.Tick(t);
        Assert.DoesNotContain(s.Handle(PresetWorldPoe2.UseOn(Slot(1), s.MonsterId(0), 204, 200), end - 0.1), m => m is [0x01, 0xc8, ..]);
        double next = double.NaN;
        for (double t = end - 0.09; t < end + 1 && double.IsNaN(next); t += 0.01)
            if (s.Tick(t).Any(m => m is [0x01, 0xc8, ..])) next = t;
        Assert.InRange(next, end - 0.015, end + 0.05);
    }

    // It is an attack of the dagger: the next one, asked for a tenth of a second before its end, waits for that end.
    [Fact]
    public void The_next_attack_waits_for_the_end_of_its_use()
    {
        if (!Ready) return;
        var s = World(1, 0, Still(203, 200));
        double seconds = PresetWorldPoe2.Items[Base(Gem(Effect).Weapons![0])].Weapon!.AttackMs / 1000.0, began = double.NaN;
        Assert.Single(s.Handle(PresetWorldPoe2.UseAt(Slot(), 10, 0), 1), Starts(Slot()));
        s.Handle(Release, 1.05);
        for (double t = 1.06; t < 1 + 2 * seconds && double.IsNaN(began); t += 0.01)
        {
            var sent = s.Tick(t).ToList();
            if (t >= 1 + seconds - 0.1 && t < 1 + seconds - 0.09)
                sent.AddRange(s.Handle(PresetWorldPoe2.UseOn(Poe2StartingSkills.WeaponAttackId, s.MonsterId(0), 203, 200), t));
            if (sent.Any(m => Starts(Poe2StartingSkills.WeaponAttackId)(m))) began = t;
        }
        Assert.InRange(began, 1 + seconds - 1e-9, 1 + seconds + 0.02);

        static Predicate<byte[]> Starts(uint skill) => m => m[0] == 0x01 && m[1] == 0xc8
            && m.AsSpan().IndexOf(Convert.FromHexString(skill.ToString("X8"))) >= 0;
    }

    // The use is an attack with the weapon's data; another one pressed while it runs begins at its end, whenever it was pressed.
    [Fact]
    [Trait("Confirms", Effect)]
    public void A_use_pressed_during_it_begins_at_its_end()
    {
        if (!Ready) return;
        double Gap(double press)
        {
            var s = World(1, 0, Still(400, 400));
            var starts = new List<double>();
            void See(IEnumerable<byte[]> sent, double t) => starts.AddRange(sent.Where(m => m[0] == 0x01 && m[1] == 0xc8
                && System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) == s.PlayerId).Select(_ => t));
            See(s.Handle(PresetWorldPoe2.UseAt(Slot(), 10, 0), 1), 1);
            Assert.Single(starts);
            s.FillGlory(1);
            bool pressed = false;
            for (double t = 1.01; t < 5; t += 0.01)
            {
                if (!pressed && t >= 1 + press) { pressed = true; See(s.Handle(PresetWorldPoe2.UseAt(Slot(), 10, 0), t), t); Assert.Single(starts); }
                See(s.Tick(t), t);
                if (starts.Count > 1) return starts[1] - starts[0];
            }
            return double.NaN;
        }
        double early = Gap(0.1), late = Gap(0.4);
        Assert.InRange(early, 0.41, 3);
        Assert.InRange(late - early, -0.011, 0.011);
    }

    // Aimed at an enemy far away, the player stays where it stands.
    [Fact]
    [Trait("Confirms", Effect)]
    public void A_use_on_an_enemy_does_not_walk_to_it()
    {
        if (!Ready) return;
        var s = World(1, 0, Still(260, 200));
        Use(s, 1, 2.5, 60, target: 0);
        Assert.NotEmpty(Demons(s));
        Assert.Equal((200, 200), s.PlayerCellAt(2.5));
    }

    // Shares of the weapon's damage: 50 % and 156 %, at 30 % of its speed.
    [Theory]
    [Trait("Speed", "Slow")]
    [Trait("Confirms", Effect)]
    [Trait("Confirms", "NightmareStrikePlayer")]
    [InlineData(1, 0.50)]
    [InlineData(20, 1.56)]
    public void A_demon_strikes_for_its_share_of_the_weapons_damage_at_its_pace(int level, double share)
    {
        if (!Ready) return;
        // Middle dice: each strike deals its mean.
        var s = WornStats.Roll(World(level, 0, Still(210, 200)), new ItemWorldPoe2.Always(0.5));
        s.Handle(PresetWorldPoe2.UseAt(Slot(), 10, 0), 1);
        s.Handle(Release, 1.05);
        var at = new List<double>();
        double before = 0;
        for (double t = 1.06; t < 14 && at.Count < 3; t += 0.01)
        {
            s.Tick(t);
            double lost = Lost(s, 0);
            if (lost > before) { at.Add(t); before = lost; }
        }
        Assert.Equal(3, at.Count);
        double hit = before / 3, pause = (at[2] - at[0]) / 2;
        string item = Base(Gem(Effect).Weapons![0]);
        double attack = PresetWorldPoe2.Items[item].Weapon!.AttackMs / 1000.0 / 0.3;
        Assert.InRange(hit / WeaponMean(item), share * 0.92, share * 1.08);
        Assert.InRange(pause, attack - 0.02, attack + 0.3);
    }

    // 3 % for each Darkness spent, five seconds long.
    [Theory]
    [Trait("Confirms", Effect)]
    [InlineData(1)]
    [InlineData(20)]
    public void Darkness_spent_strengthens_the_demons_for_five_seconds(int level)
    {
        if (!Ready) return;
        var s = World(level, 0, Still(400, 400));
        Use(s, 1, 4, 10);
        uint demon = Assert.Single(Demons(s));
        s.GainDarkness(20, 4);
        var sent = new List<byte[]>();
        Assert.Equal(20, s.SpendDarkness(20, 4, sent));
        Assert.Equal(60, s.DemonInfusion(demon, 4));
        Assert.Equal(60, s.DemonInfusion(demon, 8.9));
        Assert.Equal(0, s.DemonInfusion(demon, 9.1));
    }

    [Fact]
    public void What_increases_damage_with_Shades_reaches_a_Shades_attack_and_a_demons()
    {
        if (!Ready) return;
        double Demon(int more)
        {
            var s = World(20, 0, Still(210, 200));
            if (more > 0) s.BonusPlayerStats["damage_with_shades_+%"] = more;
            Use(s, 1, 8, 10);
            return Lost(s, 0);
        }
        Assert.True(Demon(100) > Demon(0) * 1.6);
    }
}
