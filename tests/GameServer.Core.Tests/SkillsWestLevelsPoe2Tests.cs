using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>What the levels of the Duelist's, the Druid's and the Shadow's attacks change: the damage of each stat set, mana, the attack's time
/// and the cooldown, at the first and the last level, as the server deals, takes and waits them. The numbers stand here as the client's
/// tables have them (build 27491293); what each skill does with them has its own tests.</summary>
public class SkillsWestLevelsPoe2Tests
{
    static InstanceSessionPoe2 World(string effect, int level)
    {
        var s = Fight(effect, level, [Still(206, 200)]);
        s.BonusPlayerStats["damage_+%"] = 99_900;       // a thousand times, so that whole numbers say enough
        Run(s, 0.1, 0.5);
        return s;
    }

    // Those that are used with Frenzy Charges only.
    static void Charge(InstanceSessionPoe2 s, string effect, double at)
    {
        if (effect is "SlicingWindsPlayer" or "EvisceratePlayer") s.GainCharges(ChargeTypePoe2.Frenzy, 3, at);
        // They cost Rage while they go on.
        if (effect is "BearRampagePlayer" or "WyvernFlameBreathPlayer") WornStats.Set(s, "_rage", 30);
    }

    static object Of(object use, string name) => use.GetType().GetProperty(name)!.GetValue(use)!;

    // The gem as the session has it, not as the test's own table does.
    static object UseOf(InstanceSessionPoe2 s, string effect)
    {
        var gem = ((ValueTuple<Poe2Gems.Gem, int, byte>)WornStats.Call(s, "GemOf", Slot())!).Item1;
        Assert.Equal(effect, gem.Effect.Id);
        return WornStats.Call(s, "TriggeredUse", Slot(), gem, 0.5)!;
    }

    [Theory]
    [InlineData("BladePlungePlayer", 0, 1, 0.3)]
    [InlineData("BladePlungePlayer", 1, 1, 0.33)]
    [InlineData("BladePlungePlayer", 2, 1, 0.22)]
    [InlineData("BladePlungePlayer", 4, 1, 0.12)]
    [InlineData("BladePlungePlayer", 0, 20, 0.94)]
    [InlineData("BladePlungePlayer", 1, 20, 1.2)]
    [InlineData("BladePlungePlayer", 2, 20, 0.8)]
    [InlineData("BladePlungePlayer", 4, 20, 0.43)]
    [InlineData("WolfPouncePlayer", 0, 1, 1)]
    [InlineData("WolfPouncePlayer", 0, 20, 3.12)]
    [InlineData("BearRampagePlayer", 0, 1, 0.8)]
    [InlineData("BearRampagePlayer", 0, 20, 3.27)]
    [InlineData("OilBarragePlayer", 0, 1, 0.9)]
    [InlineData("OilBarragePlayer", 0, 20, 2.81)]
    [InlineData("OilBarragePlayer", 2, 20, 3.12)]
    [InlineData("WyvernFlameBreathPlayer", 0, 1, 0.3)]
    [InlineData("WyvernFlameBreathPlayer", 0, 20, 1.09)]
    [InlineData("BearFuryOfTheMountainPlayer", 0, 1, 0.55)]
    [InlineData("BearFuryOfTheMountainPlayer", 0, 20, 1.45)]
    [InlineData("WolfCrossSlashPlayer", 0, 1, 0.65)]
    [InlineData("WolfCrossSlashPlayer", 1, 1, 1.3)]
    [InlineData("WolfCrossSlashPlayer", 0, 20, 2.35)]
    [InlineData("WolfCrossSlashPlayer", 1, 20, 5.31)]
    [InlineData("CyclonePlayer", 0, 1, 0.18, 0.23)]
    [InlineData("CyclonePlayer", 1, 1, 0.1)]
    [InlineData("CyclonePlayer", 2, 1, 0.7)]
    [InlineData("CyclonePlayer", 0, 20, 0.56, 0.72)]
    [InlineData("CyclonePlayer", 1, 20, 0.31)]
    [InlineData("CyclonePlayer", 2, 20, 2.18)]
    [InlineData("RendingDashPlayer", 0, 1, 0.6)]
    [InlineData("RendingDashPlayer", 0, 20, 2.17)]
    [InlineData("WorldcutterPlayer", 0, 1, 0.8, 0.92)]
    [InlineData("WorldcutterPlayer", 2, 1, 0.12)]
    [InlineData("WorldcutterPlayer", 0, 20, 2.9, 3.33)]
    [InlineData("WorldcutterPlayer", 2, 20, 0.37)]
    [InlineData("RainOfSteelPlayer", 0, 1, 1)]
    [InlineData("RainOfSteelPlayer", 0, 20, 3.62)]
    [InlineData("BladeConduitPlayer", 0, 1, 1.2)]
    [InlineData("BladeConduitPlayer", 0, 20, 3.74)]
    [InlineData("WhirlingBladesPlayer", 0, 1, 0.3)]
    [InlineData("WhirlingBladesPlayer", 0, 20, 0.87)]
    [InlineData("BladeVortexPlayer", 0, 1, 0.08)]
    [InlineData("BladeVortexPlayer", 0, 20, 0.21)]
    [InlineData("VipersBitePlayer", 0, 1, 1)]
    [InlineData("VipersBitePlayer", 1, 1, 0.7)]
    [InlineData("VipersBitePlayer", 0, 20, 3.12)]
    [InlineData("VipersBitePlayer", 1, 20, 2.18)]
    [InlineData("CobraLashPlayer", 0, 1, 0.65)]
    [InlineData("CobraLashPlayer", 0, 20, 2.03)]
    [InlineData("GladiatorsProwessPlayer", 0, 1, 0.5)]
    [InlineData("GladiatorsProwessPlayer", 1, 1, 0.6)]
    [InlineData("GladiatorsProwessPlayer", 2, 1, 0.15)]
    [InlineData("GladiatorsProwessPlayer", 0, 20, 1.56)]
    [InlineData("GladiatorsProwessPlayer", 1, 20, 2.45)]
    [InlineData("GladiatorsProwessPlayer", 2, 20, 0.47)]
    [InlineData("SkewerPlayer", 0, 1, 0.9)]
    [InlineData("SkewerPlayer", 0, 20, 2.81)]
    [InlineData("FuriousSlamPlayer", 0, 1, 0.7)]
    [InlineData("FuriousSlamPlayer", 1, 1, 1.1)]
    [InlineData("FuriousSlamPlayer", 0, 20, 2.54)]
    [InlineData("FuriousSlamPlayer", 1, 20, 3.98)]
    [InlineData("LunarAssaultPlayer", 0, 1, 0.4)]
    [InlineData("LunarAssaultPlayer", 0, 20, 1.25)]
    [InlineData("RollingMagmaPlayer", 0, 1, 0.7)]
    [InlineData("RollingMagmaPlayer", 0, 20, 2.18)]
    [InlineData("WingBlastPlayer", 0, 1, 0.85)]
    [InlineData("WingBlastPlayer", 1, 1, 1.95)]
    [InlineData("WingBlastPlayer", 0, 20, 2.65)]
    [InlineData("WingBlastPlayer", 1, 20, 6.08)]
    [InlineData("WyvernDevourPlayer", 0, 1, 0.65)]
    [InlineData("WyvernDevourPlayer", 0, 20, 2.35)]
    [InlineData("ChannelledBloodiedBladePlayer", 0, 1, 0.6)]
    [InlineData("ChannelledBloodiedBladePlayer", 1, 1, 0.65)]
    [InlineData("ChannelledBloodiedBladePlayer", 0, 20, 1.87)]
    [InlineData("ChannelledBloodiedBladePlayer", 1, 20, 2.65)]
    [InlineData("ChannelledSandScourPlayer", 0, 1, 0.6)]
    [InlineData("ChannelledSandScourPlayer", 1, 1, 0.2)]
    [InlineData("ChannelledSandScourPlayer", 0, 20, 1.87)]
    [InlineData("ChannelledSandScourPlayer", 1, 20, 0.62)]
    [InlineData("ChargedSlashPlayer", 0, 1, 0.65)]
    [InlineData("ChargedSlashPlayer", 1, 1, 0.65)]
    [InlineData("ChargedSlashPlayer", 2, 1, 0.6)]
    [InlineData("ChargedSlashPlayer", 0, 20, 2.03)]
    [InlineData("ChargedSlashPlayer", 1, 20, 2.03)]
    [InlineData("ChargedSlashPlayer", 2, 20, 1.87)]
    [InlineData("EngagePlayer", 0, 1, 0.6)]
    [InlineData("EngagePlayer", 1, 1, 0.9)]
    [InlineData("EngagePlayer", 0, 20, 1.87)]
    [InlineData("EngagePlayer", 1, 20, 3.67)]
    [InlineData("EarthrendPlayer", 0, 1, 0.3)]
    [InlineData("EarthrendPlayer", 1, 1, 0.3)]
    [InlineData("EarthrendPlayer", 0, 20, 0.94)]
    [InlineData("EarthrendPlayer", 1, 20, 0.94)]
    [InlineData("HaemorrhagePlayer", 0, 1, 0.26)]
    [InlineData("HaemorrhagePlayer", 2, 1, 0.15)]
    [InlineData("HaemorrhagePlayer", 0, 20, 0.81)]
    [InlineData("HaemorrhagePlayer", 2, 20, 0.47)]
    [InlineData("PerforatePlayer", 0, 1, 0.45)]
    [InlineData("PerforatePlayer", 3, 1, 0.16)]
    [InlineData("PerforatePlayer", 4, 1, 0.85)]
    [InlineData("PerforatePlayer", 5, 1, 0.5)]
    [InlineData("PerforatePlayer", 0, 20, 1.4)]
    [InlineData("PerforatePlayer", 3, 20, 0.5)]
    [InlineData("PerforatePlayer", 4, 20, 2.65)]
    [InlineData("PerforatePlayer", 5, 20, 1.56)]
    [InlineData("SandblastPlayer", 1, 1, 0.1)]
    [InlineData("SandblastPlayer", 1, 20, 0.36)]
    [InlineData("EtherealKnivesPlayer", 0, 1, 0.3)]
    [InlineData("EtherealKnivesPlayer", 1, 1, 1.05)]
    [InlineData("EtherealKnivesPlayer", 0, 20, 0.79)]
    [InlineData("EtherealKnivesPlayer", 1, 20, 3.05)]
    [InlineData("ShroudPlayer", 0, 1, 0.3)]
    [InlineData("ShroudPlayer", 0, 20, 0.94)]
    [InlineData("ViperStrikePlayer", 0, 1, 0.6)]
    [InlineData("ViperStrikePlayer", 0, 20, 2.17)]
    [InlineData("BladeOfNightPlayer", 0, 1, 0.55)]
    [InlineData("BladeOfNightPlayer", 0, 20, 1.72)]
    [InlineData("PestilentVolleyPlayer", 0, 1, 0.2)]
    [InlineData("PestilentVolleyPlayer", 3, 1, 2.2)]
    [InlineData("PestilentVolleyPlayer", 0, 20, 0.62)]
    [InlineData("PestilentVolleyPlayer", 3, 20, 8.98)]
    public void Each_stat_set_deals_its_share_of_the_weapons_damage(string effect, int set, int level, double share, double on101 = 0)
    {
        if (!Ready) return;
        if (on101 > 0) share = ClientNumbers.By(share, on101);
        double Mean(string of, int at)
        {
            object use = UseOf(World(of, level), of);
            var (min, max) = ((int, int))use.GetType().GetMethod("Damage", [typeof(int)])!.Invoke(use, [at])!;
            return (min + max) / 2.0 / 1000;
        }
        double weapon = WeaponMean(Blade(effect));
        Assert.Equal(share * weapon, Mean(effect, set), 0.02 * share * weapon + 0.01);
    }

    [Theory]
    [InlineData("WolfPouncePlayer", 1, 15)]
    [InlineData("WolfPouncePlayer", 20, 102)]
    [InlineData("BearRampagePlayer", 1, 14)]
    [InlineData("BearRampagePlayer", 20, 97)]
    [InlineData("OilBarragePlayer", 1, 6)]
    [InlineData("OilBarragePlayer", 20, 41)]
    [InlineData("WyvernFlameBreathPlayer", 1, 23)]
    [InlineData("WyvernFlameBreathPlayer", 20, 157)]
    [InlineData("WolfCrossSlashPlayer", 1, 10)]
    [InlineData("WolfCrossSlashPlayer", 20, 67)]
    [InlineData("RendingDashPlayer", 1, 13)]
    [InlineData("RendingDashPlayer", 20, 92)]
    [InlineData("WorldcutterPlayer", 1, 20)]
    [InlineData("WorldcutterPlayer", 20, 140)]
    [InlineData("RainOfSteelPlayer", 1, 10)]
    [InlineData("RainOfSteelPlayer", 20, 73)]
    [InlineData("BladeConduitPlayer", 1, 18)]
    [InlineData("BladeConduitPlayer", 20, 124)]
    [InlineData("WhirlingBladesPlayer", 1, 10)]
    [InlineData("WhirlingBladesPlayer", 20, 71)]
    [InlineData("VipersBitePlayer", 1, 9)]
    [InlineData("VipersBitePlayer", 20, 63)]
    [InlineData("CobraLashPlayer", 1, 6)]
    [InlineData("CobraLashPlayer", 20, 42)]
    [InlineData("GladiatorsProwessPlayer", 1, 9)]
    [InlineData("GladiatorsProwessPlayer", 20, 62)]
    [InlineData("SkewerPlayer", 1, 18)]
    [InlineData("SkewerPlayer", 20, 121)]
    [InlineData("FuriousSlamPlayer", 1, 10)]
    [InlineData("FuriousSlamPlayer", 20, 69)]
    [InlineData("LunarAssaultPlayer", 1, 6)]
    [InlineData("LunarAssaultPlayer", 20, 46)]
    [InlineData("RollingMagmaPlayer", 1, 8)]
    [InlineData("RollingMagmaPlayer", 20, 83)]
    [InlineData("WingBlastPlayer", 1, 8)]
    [InlineData("WingBlastPlayer", 20, 55)]
    [InlineData("ChannelledBloodiedBladePlayer", 1, 9)]
    [InlineData("ChannelledBloodiedBladePlayer", 20, 62)]
    [InlineData("ChannelledSandScourPlayer", 1, 8)]
    [InlineData("ChannelledSandScourPlayer", 20, 54)]
    [InlineData("ChargedSlashPlayer", 1, 4)]
    [InlineData("ChargedSlashPlayer", 20, 33)]
    [InlineData("EngagePlayer", 1, 10)]
    [InlineData("EngagePlayer", 20, 69)]
    [InlineData("EarthrendPlayer", 1, 5)]
    [InlineData("EarthrendPlayer", 20, 34)]
    [InlineData("HaemorrhagePlayer", 1, 4)]
    [InlineData("HaemorrhagePlayer", 20, 30)]
    [InlineData("PerforatePlayer", 1, 4)]
    [InlineData("PerforatePlayer", 20, 29)]
    [InlineData("SandblastPlayer", 1, 8)]
    [InlineData("SandblastPlayer", 20, 60)]
    [InlineData("EtherealKnivesPlayer", 1, 5)]
    [InlineData("EtherealKnivesPlayer", 20, 35)]
    [InlineData("ShroudPlayer", 1, 12)]
    [InlineData("ShroudPlayer", 20, 81)]
    [InlineData("ViperStrikePlayer", 1, 5)]
    [InlineData("ViperStrikePlayer", 20, 40)]
    [InlineData("BladeOfNightPlayer", 1, 6)]
    [InlineData("BladeOfNightPlayer", 20, 42)]
    [InlineData("PestilentVolleyPlayer", 1, 10)]
    [InlineData("PestilentVolleyPlayer", 20, 68)]
    [InlineData("WolfArcticHowlPlayer", 1, 19)]
    [InlineData("WolfArcticHowlPlayer", 20, 85)]
    [InlineData("EntanglePlayer", 1, 9)]
    [InlineData("EntanglePlayer", 20, 95)]
    [InlineData("EclipsePlayer", 1, 17)]
    [InlineData("EclipsePlayer", 20, 116)]
    [InlineData("EvisceratePlayer", 1, 12)]
    [InlineData("EvisceratePlayer", 20, 85)]
    [InlineData("FerociousRoarMetaPlayer", 1, 19)]
    [InlineData("FerociousRoarMetaPlayer", 20, 85)]
    [InlineData("WhispersOfTheDamnedPlayer", 1, 19)]
    [InlineData("WhispersOfTheDamnedPlayer", 20, 85)]
    [InlineData("WolfLunarBlessingPlayer", 1, 24)]
    [InlineData("WolfLunarBlessingPlayer", 20, 166)]
    [InlineData("NightmarePlayer", 1, 17)]
    [InlineData("NightmarePlayer", 20, 121)]
    [InlineData("ShadowAssaultPlayer", 1, 4)]
    [InlineData("ShadowAssaultPlayer", 20, 31)]
    [InlineData("ShadowExtractionPlayer", 1, 12)]
    [InlineData("ShadowExtractionPlayer", 20, 82)]
    [InlineData("SlicingWindsPlayer", 1, 15)]
    [InlineData("SlicingWindsPlayer", 20, 65)]
    [InlineData("ShockAndAwePlayer", 1, 15)]
    [InlineData("ShockAndAwePlayer", 20, 65)]
    [InlineData("ThrashingVinesPlayer", 1, 14)]
    [InlineData("ThrashingVinesPlayer", 20, 152)]
    [InlineData("ThunderstormPlayer", 1, 12)]
    [InlineData("ThunderstormPlayer", 20, 129)]
    [InlineData("TornadoPlayer", 1, 10)]
    [InlineData("TornadoPlayer", 20, 110)]
    [InlineData("ConcussiveTrapThrowPlayer", 1, 8)]
    [InlineData("ConcussiveTrapThrowPlayer", 20, 57)]
    [InlineData("WalkingCalamityPlayer", 1, 24)]
    [InlineData("WalkingCalamityPlayer", 20, 166)]
    public void A_use_costs_its_mana(string effect, int level, int mana)
    {
        if (!Ready) return;
        var s = World(effect, level);
        s.Arrange("mana", 0.5, "off");
        s.FillGlory(0.5);
        Charge(s, effect, 0.5);
        int before = s.PlayerMana, least = before;
        s.Handle(PresetWorldPoe2.UseOn(Slot(), s.MonsterId(0), 206, 200), 0.5);
        s.Handle(Release, 0.52);
        for (double t = 0.53; t < 1.2; t += 0.01) { least = Math.Min(least, s.PlayerMana); s.Tick(t); }
        Assert.Equal(mana, before - least);
    }

    // Its own time, or the weapon's at its share of the speed.
    [Theory]
    [InlineData("BladePlungePlayer", 1, 0, 0, -10)]
    [InlineData("BladePlungePlayer", 20, 0, 0, -10)]
    [InlineData("WolfPouncePlayer", 1, 350, 0, 0)]
    [InlineData("WolfPouncePlayer", 20, 350, 0, 0)]
    [InlineData("BearRampagePlayer", 1, 0, 0, -30, 500)]
    [InlineData("FuriousSlamPlayer", 1, 400, 0, -30, 400)]
    [InlineData("WalkingCalamityPlayer", 1, 0, 0, -30, 300)]
    [InlineData("BearRampagePlayer", 20, 0, 0, -30, 500)]
    [InlineData("FuriousSlamPlayer", 20, 400, 0, -30, 400)]
    [InlineData("WalkingCalamityPlayer", 20, 0, 0, -30, 300)]
    [InlineData("OilBarragePlayer", 1, 0, 0, 200)]
    [InlineData("OilBarragePlayer", 20, 0, 0, 200)]
    [InlineData("WyvernFlameBreathPlayer", 1, 0, 0, 700)]
    [InlineData("WyvernFlameBreathPlayer", 20, 0, 0, 700)]
    [InlineData("BearFuryOfTheMountainPlayer", 1, 0, 0, -30)]
    [InlineData("BearFuryOfTheMountainPlayer", 20, 0, 0, -30)]
    [InlineData("WolfCrossSlashPlayer", 1, 0, 0, 10)]
    [InlineData("WolfCrossSlashPlayer", 20, 0, 0, 10)]
    [InlineData("CyclonePlayer", 1, 0, 0, 230)]
    [InlineData("CyclonePlayer", 20, 0, 0, 230)]
    [InlineData("RendingDashPlayer", 1, 0, 0, -10)]
    [InlineData("RendingDashPlayer", 20, 0, 0, -10)]
    [InlineData("WorldcutterPlayer", 1, 0, 2666, 0)]
    [InlineData("WorldcutterPlayer", 20, 0, 2666, 0)]
    [InlineData("RainOfSteelPlayer", 1, 0, 0, -50)]
    [InlineData("RainOfSteelPlayer", 20, 0, 0, -50)]
    [InlineData("BladeConduitPlayer", 1, 0, 0, -35)]
    [InlineData("BladeConduitPlayer", 20, 0, 0, -35)]
    [InlineData("WhirlingBladesPlayer", 1, 600, 0, 0)]
    [InlineData("WhirlingBladesPlayer", 20, 600, 0, 0)]
    [InlineData("BladeVortexPlayer", 1, 0, 0, 100)]
    [InlineData("BladeVortexPlayer", 20, 0, 0, 100)]
    [InlineData("VipersBitePlayer", 1, 0, 0, -30)]
    [InlineData("VipersBitePlayer", 20, 0, 0, -30)]
    [InlineData("CobraLashPlayer", 1, 0, 0, 0)]
    [InlineData("CobraLashPlayer", 20, 0, 0, 0)]
    [InlineData("GladiatorsProwessPlayer", 1, 450, 0, 0)]
    [InlineData("GladiatorsProwessPlayer", 20, 450, 0, 0)]
    [InlineData("SkewerPlayer", 1, 0, 0, -30)]
    [InlineData("SkewerPlayer", 20, 0, 0, -30)]
    [InlineData("LunarAssaultPlayer", 1, 0, 0, 10)]
    [InlineData("LunarAssaultPlayer", 20, 0, 0, 10)]
    [InlineData("RollingMagmaPlayer", 1, 0, 0, 0)]
    [InlineData("RollingMagmaPlayer", 20, 0, 0, 0)]
    [InlineData("WingBlastPlayer", 1, 300, 0, 0)]
    [InlineData("WingBlastPlayer", 20, 300, 0, 0)]
    [InlineData("WyvernDevourPlayer", 1, 0, 0, 70)]
    [InlineData("WyvernDevourPlayer", 20, 0, 0, 70)]
    [InlineData("ChannelledBloodiedBladePlayer", 1, 0, 0, -10, 500)]
    [InlineData("ChannelledBloodiedBladePlayer", 20, 0, 0, -10, 500)]
    [InlineData("ChannelledSandScourPlayer", 1, 250, 0, 0)]
    [InlineData("ChannelledSandScourPlayer", 20, 250, 0, 0)]
    [InlineData("ChargedSlashPlayer", 1, 0, 0, 15)]
    [InlineData("ChargedSlashPlayer", 20, 0, 0, 15)]
    [InlineData("EngagePlayer", 1, 0, 0, 0)]
    [InlineData("EngagePlayer", 20, 0, 0, 0)]
    [InlineData("EarthrendPlayer", 1, 0, 0, 10)]
    [InlineData("EarthrendPlayer", 20, 0, 0, 10)]
    [InlineData("HaemorrhagePlayer", 1, 0, 0, 25)]
    [InlineData("HaemorrhagePlayer", 20, 0, 0, 25)]
    [InlineData("PerforatePlayer", 1, 0, 0, 30)]
    [InlineData("PerforatePlayer", 20, 0, 0, 30)]
    [InlineData("EtherealKnivesPlayer", 1, 0, 0, -25)]
    [InlineData("EtherealKnivesPlayer", 20, 0, 0, -25)]
    [InlineData("ShroudPlayer", 1, 0, 0, -20)]
    [InlineData("ShroudPlayer", 20, 0, 0, -20)]
    [InlineData("ViperStrikePlayer", 1, 0, 0, -15)]
    [InlineData("ViperStrikePlayer", 20, 0, 0, -15)]
    [InlineData("BladeOfNightPlayer", 1, 0, 0, -20)]
    [InlineData("BladeOfNightPlayer", 20, 0, 0, -20)]
    [InlineData("PestilentVolleyPlayer", 1, 0, 0, -25)]
    [InlineData("PestilentVolleyPlayer", 20, 0, 0, -25)]
    [InlineData("EvisceratePlayer", 1, 0, 0, 40)]
    [InlineData("EvisceratePlayer", 20, 0, 0, 40)]
    [InlineData("ShadowAssaultPlayer", 1, 0, 0, 10)]
    [InlineData("ShadowAssaultPlayer", 20, 0, 0, 10)]
    [InlineData("ShadowExtractionPlayer", 1, 0, 0, -45)]
    [InlineData("ShadowExtractionPlayer", 20, 0, 0, -45)]
    public void An_attack_takes_its_time(string effect, int level, int addedMs, int attackTimeMs, int speed, int stanceMs = 0)
    {
        if (!Ready) return;
        var s = World(effect, level);
        object use = UseOf(s, effect), clock = WornStats.Call(s, "PlayerAttackClock", Slot(), Of(use, "Weapon"), Of(use, "Combat"))!;
        double weapon = PresetWorldPoe2.Items[Blade(effect)].Weapon!.AttackMs;
        // What a bear's skill takes longer on all fours counts before the speed, and so does a level's added time (Bloodied Blade's 500);
        // Furious Slam's 400 ms for turning into a bear come after it.
        double expected = (attackTimeMs > 0 ? attackTimeMs : weapon + stanceMs) / (1 + speed / 100.0) + addedMs;
        Assert.Equal(expected / 1000, (double)Of(clock, "Seconds"), 2);
    }

    [Theory]
    [InlineData("WolfPouncePlayer", 1, 6)]
    [InlineData("WolfPouncePlayer", 20, 5.1)]
    [InlineData("WyvernFlameBreathPlayer", 1, 6)]
    [InlineData("WyvernFlameBreathPlayer", 20, 6)]
    [InlineData("WolfCrossSlashPlayer", 1, 2)]
    [InlineData("WolfCrossSlashPlayer", 20, 2)]
    [InlineData("RendingDashPlayer", 1, 5)]
    [InlineData("RendingDashPlayer", 20, 4.1)]
    [InlineData("BladeConduitPlayer", 1, 6)]
    [InlineData("BladeConduitPlayer", 20, 6)]
    [InlineData("WolfArcticHowlPlayer", 1, 8)]
    [InlineData("WolfArcticHowlPlayer", 20, 8)]
    [InlineData("FerociousRoarMetaPlayer", 1, 8)]
    [InlineData("FerociousRoarMetaPlayer", 20, 8)]
    [InlineData("WhispersOfTheDamnedPlayer", 1, 6)]
    [InlineData("WhispersOfTheDamnedPlayer", 20, 6)]
    [InlineData("WolfLunarBlessingPlayer", 1, 22)]
    [InlineData("WolfLunarBlessingPlayer", 20, 22)]
    public void It_comes_back_after_its_cooldown(string effect, int level, double seconds)
    {
        if (!Ready) return;
        bool Again(double after)
        {
            var s = World(effect, level);
            bool Starts(double at) => Use(s, at, at + 0.3, 6, target: 0).Any(m => m.Message is [0x01, 0xc8, ..]);
            Assert.True(Starts(1));
            Run(s, 1.3, 1 + after);
            return Starts(1 + after);
        }
        Assert.False(Again(seconds - 0.4));
        Assert.True(Again(seconds + 1.2));
    }

    [Theory]
    [InlineData("EntanglePlayer", 0.9)]
    [InlineData("EclipsePlayer", 0.75)]
    [InlineData("SlicingWindsPlayer", 0.75)]
    [InlineData("ShockAndAwePlayer", 0.75)]
    [InlineData("ThunderstormPlayer", 0.9)]
    [InlineData("TornadoPlayer", 0.75)]
    public void The_next_cast_begins_at_the_end_of_the_last(string effect, double seconds)
    {
        if (!Ready) return;
        foreach (int level in new[] { 1, 20 })
        {
            var s = World(effect, level);
            var starts = new List<double>();
            void See(IEnumerable<byte[]> sent, double t)
            {
                foreach (var m in sent)
                    if (m is [0x01, 0xc8, ..] && System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) == s.PlayerId) starts.Add(t);
            }
            s.FillGlory(1);
            Charge(s, effect, 1);
            See(s.Handle(PresetWorldPoe2.UseOn(Slot(), s.MonsterId(0), 206, 200), 1), 1);
            Assert.Single(starts);
            s.FillGlory(1.1);
            Charge(s, effect, 1.1);
            for (double t = 1.01; t < 3 && starts.Count < 2; t += 0.01)
            {
                if (Math.Abs(t - 1.2) < 0.005) See(s.Handle(PresetWorldPoe2.UseOn(Slot(), s.MonsterId(0), 206, 200), t), t);
                Charge(s, effect, t);
                See(s.Tick(t), t);
            }
            Assert.Equal(2, starts.Count);
            Assert.InRange(starts[1] - starts[0], seconds - 0.02, seconds + 0.04);
        }
    }

    // With the increase that makes two of three hits critical at the skill's own chance: none would be without it, all at half as much again.
    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData("WolfArcticHowlPlayer", 10)]
    [InlineData("EntanglePlayer", 10)]
    [InlineData("ThrashingVinesPlayer", 10)]
    [InlineData("ThunderstormPlayer", 9)]
    public void Its_hits_are_critical_at_its_own_chance(string effect, double chance)
    {
        if (!Ready) return;
        const int Worlds = 60;
        int critical = 0;
        for (int n = 0; n < Worlds; n++)
        {
            Seed = n + 1;
            try
            {
                var s = Fight(effect, 20, [Still(206, 200)]);
                s.CombatRules = true;           // hits are critical only with them
                s.BonusPlayerStats["critical_strike_chance_+%"] = (int)Math.Round(100 * (200 / 3.0 / chance - 1));
                Use(s, 1, 6, 6, hold: effect == "ThrashingVinesPlayer" ? 2 : 0.05, target: 0);
                Assert.True(Lost(s, 0) > 0);
                if (s.LastSpellCritical) critical++;
            }
            finally { Seed = 0; }
        }
        Assert.InRange(critical, Worlds * 0.47, Worlds * 0.86);
    }

    [Theory]
    [Trait("Confirms", "ConcussiveTrapThrowPlayer")]
    [InlineData(1)]
    [InlineData(20)]
    public void Three_concussive_traps_can_be_thrown_and_each_comes_back_after_six_seconds(int level)
    {
        if (!Ready) return;
        var s = World("ConcussiveTrapThrowPlayer", level);
        bool Starts(double at) => Use(s, at, at + 1.2, 6, target: 0).Any(m => m.Message is [0x01, 0xc8, ..]);
        Assert.True(Starts(1));
        Assert.True(Starts(2.2));
        Assert.True(Starts(3.4));
        Assert.False(Starts(4.6));
        Run(s, 5.8, 7.4);
        Assert.True(Starts(7.4));
        Assert.False(Starts(8.6));
    }
}
