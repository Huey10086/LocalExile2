using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit.Abstractions;

namespace GameServer.Core.Tests;

/// <summary>The bow's own attack of a new Ranger with a Crude Bow: what it deals, how fast it goes and what it costs.</summary>
public sealed class NewRangerBowPoe2Tests(ITestOutputHelper output)
{
    const uint Shot = Poe2StartingSkills.WeaponAttackId;
    const int Life = 1_000_000;

    static InstanceSessionPoe2 World(Random dice, params (int X, int Y)[] monsters)
    {
        var row = Poe2Classes.Of(CharacterClass.Ranger);
        var bow = PresetWorldPoe2.Items["Metadata/Items/Weapons/TwoHandWeapons/Bows/FourBow1"];
        var sheet = Poe2CharacterStats.For(row, 1, []);
        var player = new PlayerObjectPoe2(200, 200, Life: (uint)sheet.MaximumLife, Mana: (uint)sheet.MaximumMana, Stats: sheet.Stats,
            ClassRow: row.Index, Skills: Poe2StartingSkills.For(row, bow, gems: PresetWorldPoe2.Gems));
        var session = new InstanceSessionPoe2(player, objectType: row.ObjectType, weapon: bow, random: dice, gemTable: PresetWorldPoe2.Gems,
            itemTypes: PresetWorldPoe2.Items, monsters: [.. monsters.Select(m => new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 1,
                new MonsterObjectPoe2(m.X, m.Y, Life, MonsterObjectPoe2.BaseComponents)))]);
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        return session;
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(10)]
    [InlineData(60)]
    public void It_deals_the_bows_damage_at_the_bows_speed_and_costs_nothing(int cells)
    {
        if (!PresetWorldPoe2.Ready) return;
        // The lowest and the highest roll of the damage, fifty shots each.
        foreach (var (part, damage) in new[] { (0.0, 6), (0.9999, 9) })
        {
            var s = World(new ItemWorldPoe2.Always(part), (200 + cells, 200), (200 + cells + 12, 200));
            int mana = s.PlayerMana;
            bool held = true;
            var hits = new List<(double At, int Damage)>();
            var starts = new List<double>();
            foreach (var m in s.Handle(PresetWorldPoe2.UseOn(Shot, s.MonsterId(0), 200 + cells, 200), 0)) if (m[0] == 1 && m[1] == 0xc8) starts.Add(0);
            int before = s.MonsterLife(0);
            for (double t = 0.002; t < 45; t += 0.002)
            {
                if (held && t >= 42) { held = false; s.Handle(Convert.FromHexString("01AC00"), t); }     // the last shot still flies
                foreach (var m in s.Tick(t)) if (m[0] == 1 && m[1] == 0xc8) starts.Add(t);
                if (s.MonsterLife(0) is var now && now < before) { hits.Add((t, before - now)); before = now; }
            }
            output.WriteLine($"{cells} cells: {hits.Count} hits, first at {hits[0].At:0.000} s, {hits.Min(h => h.Damage)}-{hits.Max(h => h.Damage)}, mean {hits.Average(h => h.Damage):0.00}, "
                + $"every {(hits[^1].At - hits[0].At) / (hits.Count - 1):0.0000} s, {starts.Count} starts, mana {mana} to {s.PlayerMana}, behind it lost {Life - s.MonsterLife(1)}");
            // The Crude Bow's 6 to 9 at its 833 ms, as before the bow's own attack had its gem's data; the release is the clip's.
            Assert.True(hits.Count > 45, $"{hits.Count}");
            Assert.All(hits, h => Assert.Equal(damage, h.Damage));
            Assert.Equal(0.833, (hits[^1].At - hits[0].At) / (hits.Count - 1), 3);
            Assert.Equal(starts.Count, hits.Count);
            Assert.Equal(mana, s.PlayerMana);
            Assert.Equal(Life, s.MonsterLife(1));                              // it stops at the first
        }
    }
}
