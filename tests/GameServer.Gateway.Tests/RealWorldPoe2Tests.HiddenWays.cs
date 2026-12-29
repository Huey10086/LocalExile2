using System.Text;
using System.Text.RegularExpressions;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using GameServer.Data.Terrain.Generation;

namespace GameServer.Gateway.Tests;

public sealed partial class RealWorldPoe2Tests
{
    // The areas of the campaign with a way of the served level inside a room's hide_teleports sector (all 112 areas looked at with seeds 1
    // and 2, 2026-12-29), each with the boss whose death must end the sector, else the client shows no way on (PORTING-POE2.md).
    [LocalWorldTheory]
    [InlineData("G1_13_2", "GuillotineExecutioner/GuillotineExecutioner")]
    [InlineData("G1_15", "Baron/BaronBossCorruptedWolfForm")]
    [InlineData("G2_3", "PerennialKingHumanBoss")]
    [InlineData("G3_5", "ChimeraWetlandsBoss/ChimeraWetlandsBoss")]
    [InlineData("G3_12", "VaalSunWorshipper/VaalSunWorshipperBoss")]
    [InlineData("G5_13", "EssiePaulius/EssiePaulius_Paulius")]
    [InlineData("G6_2", "Asala/AsalaDreamBoss")]
    [InlineData("G6_3", "Doryani/DoryaniDreamVersion/DreamDoryani")]
    [InlineData("G6_4", "KaruiJadePalaceBoss/TavakaiDreamBoss")]
    [InlineData("G6_6_2", "TheBeast/Phase1/TheBeastPhase1")]
    public async Task The_boss_of_an_arena_that_hides_a_way_ends_its_sector(string id, string boss)
    {
        using var manifest = OpenStage(out string stage);
        var previous = (Areas: Poe2Areas.LaterActs.ToArray(), Poe2Travel.Current, Poe2Travel.Enabled);
        try
        {
            Program.UsePoe2LaterActs(bundles.Read);
            var area = Poe2Areas.ById(id)!;
            uint seed = await Levels(stage).PlayableSeed(id, 1);
            var level = bundles.Generate(id, seed);
            var (exits, _) = Program.Poe2Layout("local-test", area.Hash, seed, ServerLevelsPoe2.From(level));
            var sectors = level.Rooms.SelectMany(HideTeleports).ToArray();
            var hidden = exits.Select(e => (Way: e, Kind: sectors.FirstOrDefault(s => s.Holds(e.GridX, e.GridY)).Kind)).Where(h => h.Kind > 0).ToArray();
            Assert.NotEmpty(hidden);

            string variety = "Metadata/Monsters/" + boss;
            Assert.Contains(Poe2Bosses.Load(LocalStage.Of(Poe2Bosses.DefaultPath)).InArea(id), b => b.Id == variety);
            var registry = new BossRegistryPoe2();
            InstanceSessionPoe2.RegisterLate(registry, Poe2BossesLate.Load(LocalStage.Of(Poe2BossesLate.DefaultPath)));
            var states = (InstanceSessionPoe2.BossScripts.Find(variety) ?? registry.Find(variety))!.FixedStates;
            Assert.All(hidden, h => Assert.Equal([("arena_sector_id", h.Kind), ("am_final_boss_in_fight", 1)], states));
            // On a later visit the boss is not placed: the way on is then walked into.
            Assert.All(exits.Where(e => e.ArenaBoss is not null), e => Assert.Contains(hidden, h => h.Way == e && h.Way.ArenaBoss == variety));
            Assert.Equal(Poe2ScriptedWays.HiddenInArena.Keys.Count(k => k.Area == id), exits.Count(e => e.ArenaBoss is not null));
        }
        finally { (Poe2Travel.Current, Poe2Travel.Enabled) = (previous.Current, previous.Enabled); Poe2Areas.ServeLaterActs(previous.Areas); }

        // The room's lines name the type SectorDisableInstantTeleports, or that and 2 or 3: the number its .ot files itself under.
        IEnumerable<(int Kind, Func<int, int, bool> Holds)> HideTeleports(PlacedArmRoom r)
        {
            if (bundles.Read(r.Path) is not { } bytes) yield break;
            string text = bytes is [0xff, 0xfe, ..] ? Encoding.Unicode.GetString(bytes) : Encoding.UTF8.GetString(bytes);
            foreach (Match m in Regex.Matches(text, "\"hide_teleports\" (-?\\d+) (-?\\d+) (-?\\d+) (-?\\d+) \"[^\"]*SectorDisableInstantTeleports([23]?)\""))
            {
                int N(int g) => int.Parse(m.Groups[g].Value);
                var (a, b) = (Orientation.Map(r.Code, N(1), N(2), r.Width, r.Height), Orientation.Map(r.Code, N(3), N(4), r.Width, r.Height));
                yield return (m.Groups[5].Length > 0 ? N(5) : 1, (x, y) => x - r.X >= Math.Min(a.X, b.X) && x - r.X <= Math.Max(a.X, b.X)
                    && y - r.Y >= Math.Min(a.Y, b.Y) && y - r.Y <= Math.Max(a.Y, b.Y));
            }
        }
    }
}
