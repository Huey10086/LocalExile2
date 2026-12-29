using System.Globalization;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>A crossbow's bolts and the other shots without a speed of their own flew at the wand's 3800 units a second, faster than the client draws
/// most of them: the target died before the bolt was there. The speeds: SkillArtVariations, ProjectilesArtVariations and Projectiles of build 27491293.</summary>
public class BoltSpeedsPoe2Tests
{
    [Theory]
    [InlineData("ArmourPiercingBoltsAmmoPlayer", 3250)]
    [InlineData("ExplosiveShotAmmoPlayer", 2340)]
    [InlineData("FragmentationRoundsAmmoPlayer", 4000)]
    [InlineData("GalvanicRoundsAmmoPlayer", 3500)]
    [InlineData("GlacialBoltAmmoPlayer", 4000)]
    [InlineData("HailstormRoundsAmmoPlayer", 1400)]
    [InlineData("HighVelocityRoundsAmmoPlayer", 4200)]
    [InlineData("IceShardsAmmoPlayer", 2925)]
    [InlineData("IncendiaryShotAmmoPlayer", 3420)]
    [InlineData("PermafrostBoltsAmmoPlayer", 2800)]
    [InlineData("RapidShotAmmoPlayer", 3250)]
    [InlineData("SiegeCascadeAmmoPlayer", 2000)]
    [InlineData("StormblastBoltsAmmoPlayer", 2000)]
    public void A_bolt_flies_at_the_clients_speed(string gem, int units)
    {
        if (!Ready || !HasBolts) return;
        var s = InFight([gem], 1, 1, Still(230, 200));
        var lines = new List<string>();
        s.MonsterTrace = lines.Add;
        uint id = InstanceGemsPoe2.GemSkillId(0);
        s.Handle(PresetWorldPoe2.UseAt(id, 20, 0), 1);
        s.Handle(Convert.FromHexString("01AC00"), 1.005);
        for (double t = 1.01; t < 3; t += 0.01) s.Tick(t);
        s.Handle(PresetWorldPoe2.UseAt(id | 1u << 12, 20, 0), 3);
        for (double t = 3.01; t < 5; t += 0.01) s.Tick(t);
        var shot = lines.Where(l => l.StartsWith("lab-shot ", StringComparison.Ordinal)).Select(l => l.Split(' ')).ToList();
        if (gem is not ("SiegeCascadeAmmoPlayer" or "HailstormRoundsAmmoPlayer" or "StormblastBoltsAmmoPlayer" or "ExplosiveShotAmmoPlayer")) Assert.NotEmpty(shot);
        // Fragments fly up to half their skill's active_skill_projectile_speed_+%_variation_final faster or slower, each at its own speed.
        double varies = gem switch { "PermafrostBoltsAmmoPlayer" or "FragmentationRoundsAmmoPlayer" => 0.30, "IncendiaryShotAmmoPlayer" => 0.20, _ => 0 };
        var speeds = shot.Select(l => double.Parse(l[^1], CultureInfo.InvariantCulture) * InstanceSessionPoe2.UnitsPerCell / units).ToList();
        Assert.All(speeds, v => Assert.InRange(v, 1 - varies - 0.001, 1 + varies + 0.001));
        if (varies > 0) Assert.InRange(speeds.Max() - speeds.Min(), varies, 2 * varies + 0.002);
        Assert.Equal(units, Poe2Spells.ProjectileSpeeds[gem.Replace("Ammo", "")]);
    }
}
