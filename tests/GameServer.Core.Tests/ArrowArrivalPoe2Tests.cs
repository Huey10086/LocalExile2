using System.Globalization;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit.Abstractions;

namespace GameServer.Core.Tests;

/// <summary>When a player's flying attack strikes, with the Gateway's own wakes (a beat every 33 ms and the player's due work between two)
/// against the moment it touches the target. The client flies the projectile itself, by its row's ProjectileSpeed (Projectiles.datc64) times
/// 0.092 cells a second; a strike that waits for the next beat is not where the drawn arrow is.</summary>
public class ArrowArrivalPoe2Tests(ITestOutputHelper output)
{
    const double Beat = InstanceSessionPoe2.FrameMs / 1000.0;
    const string Bow = "Metadata/Items/Weapons/TwoHandWeapons/Bows/FourBow1";
    static readonly byte[] LetGo = Convert.FromHexString("01AC00");

    static bool Ready => PresetWorldPoe2.Ready && Protocol.Poe2Build.Is100;

    static InstanceSessionPoe2 World(string skill, int away)
    {
        var gem = PresetWorldPoe2.Gems.Gems.First(g => g.Kind == Poe2Gems.SkillKind && g.Effect.Id == skill);
        Poe2Monster[] monsters = [new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 60,
            new MonsterObjectPoe2(200 + away, 200, 1_000_000_000, MonsterObjectPoe2.BaseComponents) { Rarity = MonsterRarity.Normal })];
        var s = PresetWorldPoe2.WithTree(CharacterClass.Ranger, [], 90, [new SavedGem(gem.Hash, 1, 0)], monsters);
        s.CombatRules = true;
        s.PlayerClips = PresetWorldPoe2.Clips;
        (s.CombatRandom, s.ChargeRandom) = (new Random(1), new Random(1));
        s.Arrange("wear", 0.01, Bow);
        s.Arrange("mana", 0.01, "on");
        return s;
    }

    /// <summary>The lab reads when a projectile left and when it struck from the server's trace, a spell's as an arrow's.</summary>
    [Theory]
    [InlineData("LightningArrowPlayer")]
    [InlineData("FireballPlayer")]
    [InlineData("FrostboltPlayer")]
    [InlineData("EssenceDrainPlayer")]
    public void The_trace_names_each_shot_and_its_hit(string skill)
    {
        if (!Ready || !PresetWorldPoe2.Gems.Gems.Any(g => g.Kind == Poe2Gems.SkillKind && g.Effect.Id == skill)) return;
        var s = World(skill, 30);
        List<string> trace = [];
        s.MonsterTrace = trace.Add;
        s.Tick(0.999);
        s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 230, 200), 1);
        s.Handle(LetGo, 1.0001);
        for (double t = 1; t < 4; t += 0.005) s.Tick(t);
        int shot = trace.FindIndex(l => l.StartsWith($"lab-shot {skill} actor {InstanceSessionPoe2.DefaultPlayerId} late ", StringComparison.Ordinal));
        int hit = trace.FindIndex(l => l.StartsWith($"lab-hit {s.MonsterId(0)} by {skill} actor {InstanceSessionPoe2.DefaultPlayerId} from ", StringComparison.Ordinal));
        Assert.True(shot >= 0 && hit > shot, string.Join("\n", trace));
    }

    // When the target loses life: by a tick every tenth of a millisecond (step null), or woken as the Gateway's frame loop is.
    static double? Strikes(string skill, int away, double phase, bool gateway)
    {
        var s = World(skill, away);
        uint id = InstanceGemsPoe2.GemSkillId(0);
        double at = 1, before = s.MonsterLife(0), beat = at + phase, ran = double.NegativeInfinity, t = at;
        s.Tick(at - 0.001);
        s.Handle(PresetWorldPoe2.UseOn(id, s.MonsterId(0), 200 + away, 200), at);
        s.Handle(LetGo, at + 0.0001);
        while (t < at + 4)
        {
            if (!gateway) s.Tick(t += 0.0001);
            else if (s.PlayerDueAt(t) is { } due && due > ran && due < beat) { t = ran = Math.Max(t, due); s.DueTick(t); }
            else { t = ran = beat; beat += Beat; s.Tick(t); }
            if (s.MonsterLife(0) < before) return t;
        }
        return null;
    }

    [Theory]
    [InlineData("MeleeBowPlayer", 30)]
    [InlineData("LightningArrowPlayer", 30)]
    [InlineData("LightningArrowPlayer", 60)]
    [InlineData("IceShotPlayer", 30)]
    [InlineData("IceShotPlayer", 60)]
    [InlineData("ElectrocutingArrowPlayer", 30)]
    [InlineData("PoisonBurstArrowPlayer", 45)]
    public void An_arrow_strikes_when_it_touches_and_not_at_the_next_beat(string skill, int away)
    {
        if (!Ready || !PresetWorldPoe2.Gems.Gems.Any(g => g.Kind == Poe2Gems.SkillKind && g.Effect.Id == skill)) return;
        double touch = Assert.NotNull(Strikes(skill, away, 0, gateway: false));
        var late = new List<double>();
        foreach (double phase in new[] { 0.001, 0.008, 0.015, 0.022, 0.029 })
            late.Add((Assert.NotNull(Strikes(skill, away, phase, gateway: true)) - touch) * 1000);
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{skill} {away}: touches {(touch - 1) * 1000:0.0} ms after the use; by the Gateway's wakes {string.Join(", ", late.Select(l => l.ToString("+0.0;-0.0", CultureInfo.InvariantCulture)))} ms"));
        // Never before the touch (a tenth is this test's own tick), and at most one step of the flight after it: the server looks every half
        // cell, which the slowest of these arrows (ProjectileSpeed 3260) flies in 1.67 ms.
        Assert.All(late, l => Assert.InRange(l, -0.2, 0.5 / (3260 * 0.092) * 1000 + 0.1));
    }
}
