using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The Projectiles row a player skill fires: SkillArtVariations (by ActiveSkills row) → ProjectileArt
/// (ProjectilesArtVariations, variant 0) → Projectiles, as the projectile action's 0x141b18ad0 → 0x141f24500
/// "GetProjectileArtVariation" reads it (Poe2Spells.ProjectileRows; values from the Steam build 26744644 tables).</summary>
public class SkillProjectileRowsPoe2Tests
{
    [Theory]
    [InlineData("EssenceDrainPlayer", "Metadata/Projectiles/Siphon", 2, false, 2, 1125)]
    [InlineData("StormcallerArrowPlayer", "Metadata/Projectiles/ShockingArrow", 1, false, 1, 5400)]
    [InlineData("SnipePlayer", "Metadata/Projectiles/ChannelledSnipeDefaultProjectile", 1, false, 1, 3260)]
    [InlineData("FreezingSalvoPlayer", "Metadata/Projectiles/FreezingSalvo", 2, true, 2, 750)]
    [InlineData("FireballPlayer", "Metadata/Projectiles/GreaterFireball", 2, false, 2, 1040)]
    [InlineData("FireboltPlayer", "Metadata/Projectiles/Fireball", 2, false, 2, 1040)]
    [InlineData("LightningSpearPlayer", "Metadata/Projectiles/LightningBurstSpear", 3, false, 3, 3000)]
    [InlineData("FrostboltPlayer", "Metadata/Projectiles/GreaterFrostbolt", 2, false, 4, 280)]        // these: build 27491293
    [InlineData("WeaponGrantedChaosboltPlayer", "Metadata/Projectiles/WandProjectileChaosbolt", 2, false, 2, 3800)]
    [InlineData("SoulrendPlayer", "Metadata/Projectiles/Soulrend", 2, false, 2, 800)]
    [InlineData("EyeOfWinterPlayer", "Metadata/Projectiles/FrozenSphere", 2, false, 2, 225)]
    [InlineData("FreezingShardsPlayer", "Metadata/Projectiles/FreezingShards", 2, false, 2, 1600)]
    [InlineData("EmberFusilladePlayer", "Metadata/Projectiles/BlazingCluster", 2, false, 2, 3000)]
    [InlineData("ScatteringCalamityPlayer", "Metadata/Projectiles/ScatteringDevastation", 2, false, 2, 3000)]
    [InlineData("ShardOfWinterPlayer", "Metadata/Projectiles/WinterFusillade", 2, false, 2, 3000)]
    [InlineData("CoilingBoltsPlayer", "Metadata/Projectiles/WitchboltPhysical", 2, false, 2, 3800)]
    public void A_skill_fires_its_art_variations_projectile(string effect, string row, int collision, bool useTarget,
        int candidate, int speed)
    {
        Assert.Equal(new Poe2Spells.ProjectileRow(row, collision, useTarget, candidate), Poe2Spells.ProjectileRows[effect]);
        Assert.Equal(speed, Poe2Spells.ProjectileSpeeds[effect]);
    }
}
