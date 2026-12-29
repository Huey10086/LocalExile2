using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Scenes and probes of nodes whose mechanic was there before their measurement: recoup, kills, states of the last seconds, heralds.</summary>
static partial class PlayerStatBenchPoe2
{
    // A state of the last seconds, noted as the server's own event does.
    static double Notes(InstanceSessionPoe2 s, double t, string field, int times = 1)
    {
        object noted = Field(s, field)!;
        noted.GetType().GetMethod("Add")!.Invoke(noted, [t, times]);
        return t;
    }

    static double Stamps(InstanceSessionPoe2 s, double t, string field)
    {
        typeof(InstanceSessionPoe2).GetField(field, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(s, t);
        return t;
    }

    // Every roll of a world entered on this thread but whether a hit lands: so a chance is the highest roll that still changes what a probe reads.
    [ThreadStatic] static double? _everyRoll;

    static void SetRolls(InstanceSessionPoe2 s, double roll)
    {
        foreach (var f in typeof(InstanceSessionPoe2).GetFields(System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance))
            if (f.FieldType == typeof(Random) && !f.Name.Contains("CombatRandom")) f.SetValue(s, new Rolls(roll));
    }

    static Func<Scene, IReadOnlyDictionary<string, int>?, double> ChanceThat(Func<Scene, IReadOnlyDictionary<string, int>?, double> probe) => (scene, stats) =>
    {
        double At(double roll) { _everyRoll = roll; try { return probe(scene, stats); } finally { _everyRoll = null; } }
        double never = At(0.9999), low = 0, high = 1;
        if (At(0).Equals(never)) return 0;
        for (int k = 0; k < 10; k++) { double roll = (low + high) / 2; if (At(roll).Equals(never)) high = roll; else low = roll; }
        return Math.Round(low * 100);
    };

    static string BootsOf(string letters) => PresetWorldPoe2.Items.Values
        .Where(t => t.ClassName == "Boots" && t.DropLevel > 0 && System.Text.RegularExpressions.Regex.IsMatch(t.Id, "Boots" + letters + "[0-9]+$") && Item.CanSerialize(t.Components))
        .OrderByDescending(t => t.DropLevel).ThenBy(t => t.Row).First().Id;

    static readonly Dictionary<string, int> Bleeds = Of(("base_chance_to_inflict_bleeding_%", 100), ("base_bleeding_effect_+%", -100));

    static Scene Rolling(Scene scene) => scene with { Before = (s, t) =>
    {
        if (scene.Before is { } first) t = first(s, t);
        s.Handle(PresetWorldPoe2.UseAt(Poe2StartingSkills.DodgeRollId, 0, 20), t);
        return Play(s, t, t + 0.1);
    } };

    static IEnumerable<Scene> BuiltScenes() =>
    [
        new("stunned just now", Before: (s, t) => Notes(s, t, "_stunsTaken")), new("stunned five seconds ago", Before: (s, t) => Play(s, Notes(s, t, "_stunsTaken"), t + 5)),
        new("heavily stunned just now, with a mace", Weapon: BaseOf(5), Before: (s, t) => Stamps(s, t, "_heavyStunnedAt")), new("heavily stunned five seconds ago, with a mace", Weapon: BaseOf(5), Before: (s, t) => Play(s, Stamps(s, t, "_heavyStunnedAt"), t + 5)),
        new("blocked just now", Before: (s, t) => Stamps(s, t, "_blockedAt")),
        new("poison possible, with a mace", Of(("base_chance_to_poison_on_hit_%", 100)), BaseOf(5)),
        new("two kills noted, with a sword", Of(("sword_notable_area_of_effect_+%_per_enemy_killed_recently_cap", 1000)), BaseOf(3), Before: (s, t) => Play(s, Notes(s, t, "_kills", 2), t + 0.1)),
        new("heavy hits", Of(("attack_minimum_added_physical_damage", 1000), ("attack_maximum_added_physical_damage", 1000))),
        new("no kill, with a sword", Of(("sword_notable_area_of_effect_+%_per_enemy_killed_recently_cap", 1000)), BaseOf(3)),
        new("an enemy bleeding for three seconds, with a mace", Bleeds, BaseOf(5), Before: (s, t) => Play(s, Swing(s, t), t + 3)),
        new("an enemy bleeding for one second, with a mace", Bleeds, BaseOf(5), Before: Swing),
        Rolling(Lasting("rolling, chilled", Hurt("", 3840, Poe2DamageType.Cold), ("base_cannot_be_frozen", 1), ("stun_threshold_+%", 100_000))),
        Rolling(new("rolling")),
        new("two hazards triggered just now", Before: (s, t) => Notes(s, t, "_hazardsTriggered", 2)), new("two hazards triggered nine seconds ago", Before: (s, t) => Play(s, Notes(s, t, "_hazardsTriggered", 2), t + 9)),
        new("blocked with a raised shield just now", OffHand: BaseOf("TowerShield"), Before: (s, t) => Stamps(s, t, "_activeBlockAt")),
        new("blocked twice just now", Before: (s, t) => Notes(s, t, "_blocks", 2)), new("blocked twice eleven seconds ago", Before: (s, t) => Play(s, Notes(s, t, "_blocks", 2), t + 11)),
        new("twenty Glory consumed, with a mace", Weapon: BaseOf(5), Before: (s, t) => Notes(s, t, "_gloryConsumed", 20)),
        new("twenty Glory consumed seven seconds ago, with a mace", Weapon: BaseOf(5), Before: (s, t) => Play(s, Notes(s, t, "_gloryConsumed", 20), t + 7)),
        new("two Glory skills used", Before: (s, t) => Notes(s, t, "_glorySkills", 2)), new("two Glory skills used seven seconds ago", Before: (s, t) => Play(s, Notes(s, t, "_glorySkills", 2), t + 7)),
        new("half as much armour again", Of(("physical_damage_reduction_rating_+%", 50))),
        new("evasion body armour with twice its armour", new Dictionary<string, int>(AnyWearer) { ["body_armour_+%"] = 100 }, OffHand: BodyOf("Dex")),
        new("with a totem, in boots", AnyWearer, BaseOf(5), OffHand: BootsOf("Str"), Also: "ShockwaveTotemPlayer", Before: Calls), new("in boots, with a mace", AnyWearer, BaseOf(5), OffHand: BootsOf("Str")),
        new("as a bear for a second and a half", Weapon: Talisman, Class: CharacterClass.Druid, Also: "BearMaulPlayer", Before: (s, t) => { WornStats.Call(s, "NoteForm", InstanceGemsPoe2.GemSkillId(1), t); return Play(s, t, t + 1.5); }),
        new("one enemy near, with Raging Cry", Supports: ["Raging Cry"]), new("ten enemies near, with Raging Cry", Supports: ["Raging Cry"], Targets: Around(10)), new("ten enemies near", Targets: Around(10)),
        new("a mace and a shield", Weapon: BaseOf(5), OffHand: BaseOf("TowerShield")),
        new("the enemy heavily stunned, with a one-hand mace", Weapon: BaseOf(5), Before: (s, t) => { s.PutMonster(0, "heavily stunned", t); return t; }),
        new("the enemy's armour broken", Before: (s, t) => { s.PutMonster(0, "broken", t); return t; }), new("a melee hit just now", Before: (s, t) => Stamps(s, t, "_meleeHitAt")),
        new("a melee hit nine seconds ago", Before: (s, t) => Play(s, Stamps(s, t, "_meleeHitAt"), t + 9)),
        new("two Glory skills used twenty-one seconds ago", Before: (s, t) => Play(s, Notes(s, t, "_glorySkills", 2), t + 21)),
        new("a Frenzy Charge held", Before: (s, t) => { s.GainCharges(ChargeTypePoe2.Frenzy, 1, t); return t; }),
    ];

    static Dictionary<string, Func<Scene, IReadOnlyDictionary<string, int>?, double>> BuiltProbes() => new()
    {
        // The target is hit once, so that it bleeds or is poisoned, then killed.
        ["life on killing one hit before"] = (scene, stats) =>
        {
            var (s, t) = Enter(scene with { Targets = [new Target()] }, stats);
            t = Swing(s, t);
            s.SetMonsterLife(0, 1);
            s.SetPools(life: s.Sheet.MaximumLife / 2);
            int before = s.PlayerLife;
            Killing(0)(s, t);
            return s.PlayerLife - before;
        },
        ["life lost behind an energy shield"] = (scene, stats) => Taken(Poe2DamageType.Physical, s => s.PlayerLife)(With(scene, ("base_maximum_energy_shield", 5000)), stats),
        ["life from a flask in its first second"] = (scene, stats) =>
        {
            var (s, t) = Enter(With(scene, ("base_maximum_life", 20_000)), stats);
            s.SetPools(life: s.Sheet.MaximumLife / 2);
            t = Play(s, t, t);
            int before = s.PlayerLife;
            s.Handle(Drink(0), t);
            Play(s, t, t + 1);
            return s.PlayerLife - before;
        },
        ["seconds a buried blade stands"] = (scene, stats) =>
        {
            var (s, t) = Enter(scene with { Weapon = BaseOf(GemOf("EarthrendPlayer").Weapons![0]) }, stats, "EarthrendPlayer");
            WornStats.Call(s, "TriggerBlade", InstanceGemsPoe2.GemSkillId(0), "EarthrendPlayer", (210, 205), t);
            double from = t;
            if (s.BuriedBlades.Count == 0) return double.NaN;
            while (s.BuriedBlades.Count > 0 && t < from + 60) t = Play(s, t, t + 0.05);
            return t - from;
        },
        // The first target shatters; what its burst takes of the one beside it.
        ["Herald of Ice's burst"] = (scene, stats) =>
        {
            var (s, t) = Enter(scene with { Weapon = BaseOf(5), Also = "HeraldOfIcePlayer", Targets = [new Target(Life: 1), new Target(214, 200)], Before = Calls, Roll = 0.5 }, stats);
            s.FreezeMonster(0, t + 10);
            Killing(1)(s, t);
            return Lost(s, 1);
        },
        ["swings that hit a nimble one"] = (scene, stats) =>
        {
            var (s, t) = Enter(scene with { Weapon = BaseOf(5), Targets = [new Target(Evasion: 100_000_000)] }, stats);
            int hits = 0;
            for (int k = 0; k < 8; k++) { int was = s.MonsterLife(0); t = Swing(s, t); if (s.MonsterLife(0) < was) hits++; }
            return hits;
        },
        ["old bleeding aggravated"] = (scene, stats) =>
        {
            var (s, t) = Enter(scene, stats);
            Swing(s, t);
            return ((System.Collections.IEnumerable)Field(s, "_spellDots")!).Cast<object>().Any(d => (bool)d.GetType().GetField("Aggravated")!.GetValue(d)!) ? 1 : 0;
        },
        ["infusions from a mana flask"] = Still((s, t) => { s.SetPools(mana: 1); s.Handle(Drink(1), t); return InfusionsPoe2.All.Sum(s.Infusions); }),
        ["seconds a pin of three adds to a curse"] = (scene, stats) =>
        {
            var (s, t) = Enter(scene, stats);
            s.PutMonster(0, "cursed", t);
            double was = s.MonsterCursedUntil(0, t);
            WornStats.Call(s, "HoldCurses", 0, 3.0, t);
            return s.MonsterCursedUntil(0, t) - was;
        },
        ["immune to Electrocute"] = Still((s, t) => s.PlayerAilmentImmune(PlayerAilmentPoe2.Electrocute, t) ? 1 : 0),
        // Twenty thousand hits of 1 to 1000, in steps of 20.
        ["average hit on you"] = (scene, stats) =>
        {
            var (s, t) = Enter(With(scene, ("base_maximum_life", 100_000), ("stun_threshold_+%", 1_000_000)), stats);
            double lost = 0;
            for (int k = 0; k < 20_000; k++)
            {
                s.SetPools(life: s.Sheet.MaximumLife);
                WornStats.Call(s, "DamagePlayer", new Poe2Monsters.Attack(1, 1000, 1000, 10, 0, 0), t, 0, false);
                lost += s.Sheet.MaximumLife - s.PlayerLife;
            }
            return Math.Round(lost / 20_000 / 20);
        },
        // Rolled from the action's number, as the client does: the chance itself, percent.
        ["aftershock chance of a bear's slam"] = (scene, stats) => Enter(scene with { Weapon = Talisman, Class = CharacterClass.Druid }, stats, "BearLandslidePlayer").Session.GemModifiers(InstanceGemsPoe2.GemSkillId(0)).Stat("slam_aftershock_chance_%"),
        ["wave of frost reach"] = Across("WaveOfFrostPlayer", 3, 16), ["falling thunder reach"] = Across("FallingThunderPlayer", 3, 16), ["staggering palm reach"] = Across("StaggeringPalmPlayer", 3, 16),
        ["perforate reach"] = Across("PerforatePlayer", 3, 3), ["earthrend reach"] = Across("EarthrendPlayer", 3, 3), ["guillotine drop reach"] = Across("GuillotineDropPlayer", 3, 3), ["haemorrhage reach"] = Across("HaemorrhagePlayer", 3, 3), ["eviscerate reach"] = Across("EvisceratePlayer", 3, 3),
        ["engage reach"] = Across("EngagePlayer", 3, 3), ["sandblast reach"] = Across("SandblastPlayer", 3, 3),

        // ---- totems, warcries, banners, Glory ----
        ["life after a warcry"] = WarcryGives(s => s.PlayerLife), ["mana after a warcry"] = WarcryGives(s => s.PlayerMana),
        ["attacks a warcry empowers here"] = (scene, stats) => { var (s, t) = Enter(scene with { Weapon = BaseOf(Mace) }, stats, "InfernalCryPlayer"); UseGem(s, t); Play(s, t, t + 2); return s.EmpoweredAttacks; },
        ["rage from a warcry"] = (scene, stats) => { var (s, t) = Enter(scene with { Weapon = BaseOf(Mace) }, stats, "InfernalCryPlayer"); UseGem(s, t); Play(s, t, t + 1); return s.CurrentRage; },
        ["ignited after a warcry"] = (scene, stats) =>
        {
            var (s, t) = Enter(With(scene with { Weapon = BaseOf(Mace) }, ("base_maximum_life", 20_000)), stats, "InfernalCryPlayer");
            if (s.PlayerState("is_ignited", t) == 0) return double.NaN;
            UseGem(s, t);
            return s.PlayerState("is_ignited", Play(s, t, t + 0.1)) != 0 ? 100 : 0;
        },
        ["seconds a banner lingers"] = (scene, stats) =>
        {
            var (s, t) = PlantedNow(scene, stats);
            // The banner is somewhere else at once: the player has left its area.
            object banner = Field(s, "_banner")!;
            banner.GetType().GetProperty("Cell")!.SetValue(banner, (5000, 5000));
            double from = t;
            while (BannerStat(s, "accuracy_rating_+%") != 0 && t < from + 9) t = Play(s, t, t + 0.05);
            return t - from;
        },
        ["resistance a banner adds"] = (scene, stats) => BannerStat(PlantedNow(scene, stats).Session, "base_resist_all_elements_%"),
        ["Glory once a banner has gone"] = (scene, stats) =>
        {
            var (s, t) = PlantedNow(scene, stats);
            while (s.WarBanner is not null) t = Play(s, t, t + 0.05);
            return s.Glory;
        },
        ["life from a banner"] = BannerGives(s => s.PlayerLife), ["mana from a banner"] = BannerGives(s => s.PlayerMana),
        ["life from the human form"] = (scene, stats) =>
        {
            var (s, t) = Enter(With(scene with { Weapon = Talisman, Class = CharacterClass.Druid }, ("no_inherent_rage_loss", 1), ("no_life_regeneration", 1)), stats, "BearMaulPlayer");
            WornStats.Call(s, "NoteForm", InstanceGemsPoe2.GemSkillId(0), t);
            s.GainRageNow(20, t);
            s.SetPools(life: s.Sheet.MaximumLife / 10);
            int was = s.PlayerLife;
            WornStats.Call(s, "NoteForm", Poe2StartingSkills.PunchId, t + 1);
            return Math.Round(100.0 * (s.PlayerLife - was) / s.Sheet.MaximumLife);      // percent of the maximum
        },
        ["Glory kept by its skill"] = (scene, stats) =>
        {
            var (s, t) = Enter(scene with { Weapon = BaseOf(GemOf("HammerOfTheGodsPlayer").Weapons![0]) }, stats, "HammerOfTheGodsPlayer");
            s.FillGlory(t);
            UseGem(s, t);
            return s.GloryOf("HammerOfTheGodsPlayer");
        },
        ["Glory in five seconds"] = (scene, stats) =>
        {
            var (s, t) = Enter(scene with { Weapon = BaseOf(GemOf("HammerOfTheGodsPlayer").Weapons![0]) }, stats, "HammerOfTheGodsPlayer");
            Play(s, t, t + 5);
            return s.GloryOf("HammerOfTheGodsPlayer");
        },
        ["Glory from a boosted skill"] = (scene, stats) =>
        {
            var (s, t) = Enter(With(scene with { Weapon = BaseOf(GemOf("LeapSlamPlayer").Weapons![0]), Also = "LeapSlamPlayer", Inner = PresetWorldPoe2.Gems.Gems.First(g => g.Name == "Fist of War I").Effect.Id }), stats, "HammerOfTheGodsPlayer");
            Calls(s, t);
            return s.GloryOf("HammerOfTheGodsPlayer");
        },
        ["Onslaught's seconds from a boosted kill"] = (scene, stats) =>
        {
            var (s, t) = Boosted(scene, stats);
            s.SetMonsterLife(0, 1);
            s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(1), s.MonsterId(0), 203, 200), t);
            s.Handle(Release, t + 0.1);
            double from = double.NaN;
            for (double end = t + 30; t < end; t = Play(s, t, t + 0.05))
            {
                bool on = s.HasPlayerBuff("onslaught", t);
                if (double.IsNaN(from) && on) from = t; else if (!double.IsNaN(from) && !on) return t - from;
            }
            return 0;
        },
        // The most in flight at once: one, and the two it becomes where it strikes.
        ["arrows in flight"] = (scene, stats) =>
        {
            var (s, t) = Enter(scene with { Weapon = BaseOf(Bow), Targets = [new Target(215)] }, stats);
            s.Handle(PresetWorldPoe2.UseOn(Poe2StartingSkills.WeaponAttackId, s.MonsterId(0), 205, 200), t);
            s.Handle(Release, t + 0.1);
            int most = 0;
            for (double end = t + 3; t < end; t = Play(s, t, t + 1 / 60.0)) most = Math.Max(most, ((System.Collections.ICollection)Field(s, "_skillProjectiles")!).Count);
            return most;
        },
        ["life a totem gets back in ten seconds"] = OfMinion((s, m, t) =>
        {
            var life = m.GetType().GetField("Life")!;
            int half = (int)life.GetValue(m)! / 2;
            life.SetValue(m, half);
            Play(s, t, t + 10);
            return (int)life.GetValue(m)! - half;
        }, "ShockwaveTotemPlayer"),
        ["seconds of a light stun"] = (scene, stats) =>
        {
            var (s, t) = Enter(With(scene with { Foe = new Foe(6000) }, ("base_maximum_life", 14_000)), stats);
            for (double end = t + 5; !s.PlayerStunned(t);) t = t < end ? Play(s, t, t + 0.001) : throw new InvalidOperationException("no stun");
            double from = t;
            while (s.PlayerStunned(t)) t = Play(s, t, t + 0.001);
            return t - from;
        },
        ["seconds Combo lasts"] = (scene, stats) =>
        {
            var (s, t) = Enter(scene with { Weapon = BaseOf(16), Also = "TempestBellPlayer" }, stats, "IceStrikePlayer");
            UseGem(s, t);
            uint bell = InstanceGemsPoe2.GemSkillId(1);
            for (double end = t + 2; s.Combo(bell, t) == 0;) t = t < end ? Play(s, t, t + 0.01) : throw new InvalidOperationException("no Combo");
            double from = t;
            s.Handle(Release, t);
            while (s.Combo(bell, t) != 0) t = Play(s, t, t + 0.01);
            return t - from;
        },
        ["the bell's hit after four Combo"] = (scene, stats) =>
        {
            var (s, t) = Enter(With(scene with { Weapon = BaseOf(16), Roll = 0.5 }, Heavy), stats, "TempestBellPlayer");
            ((Dictionary<uint, (int, double)>)Field(s, "_combo")!)[InstanceGemsPoe2.GemSkillId(0)] = (4, t + 6);
            UseGem(s, t);
            Play(s, t, t + 2);
            return Lost(s) is > 0 and var lost ? lost : double.NaN;
        },
        ["percent a boosted slam intimidates by"] = (scene, stats) =>
        {
            var (s, t) = Boosted(With(scene, ("boosted_skills_%_chance_to_intimidate_on_hit", 100)), stats);
            t = Calls(s, t);
            return (int)WornStats.Call(s, "IntimidatedPercent", 0, t)!;
        },
        ["damage an enemy deals after a warcry"] = Cried((s, t) => 1000 * s.MonsterDamageMore(0, t)), ["walk an enemy keeps after a warcry"] = Cried((s, t) => 1000 * s.MonsterMoveSpeed(0, t)),
        ["walk an enemy keeps a second after a warcry"] = Cried((s, t) => 1000 * s.MonsterMoveSpeed(0, Play(s, t, t + 1.1))),
        ["ignited after a banner"] = (scene, stats) =>
        {
            bool was = false;
            var (s, t) = PlantedNow(With(scene, ("base_maximum_life", 1_000_000)), stats, s => was = s.PlayerState("is_ignited", (double)Field(s, "observationTime")!) != 0);
            return !was ? double.NaN : s.PlayerState("is_ignited", t) != 0 ? 100 : 0;
        },
        ["walk lost to a fireball"] = WalkLost("FireballPlayer"), ["walk lost to an arc"] = WalkLost("ArcPlayer"), ["walk lost to a frostbolt"] = WalkLost("FrostboltPlayer"),
        ["orbs of storms standing"] = (scene, stats) =>
        {
            var (s, t) = Enter(With(scene, ("base_maximum_mana", 10_000)), stats, "OrbOfStormsPlayer");
            int most = 0;
            for (int k = 0; k < 4; k++) { UseGem(s, t); t = Play(s, t, t + 1.5); most = Math.Max(most, s.SpellOrbs.Count); }
            return most;
        },
        ["frost bombs standing"] = (scene, stats) =>
        {
            var (s, t) = Enter(With(scene, ("base_maximum_mana", 10_000), ("base_cooldown_speed_+%", 10_000)), stats, "FrostBombPlayer");
            int most = 0;
            for (int k = 0; k < 4; k++) { UseGem(s, t); t = Play(s, t, t + 1); most = Math.Max(most, ((System.Collections.ICollection)Field(s, "_frostBombs")!).Count); }
            return most;
        },
        ["raging spirits at once"] = (scene, stats) =>
        {
            var (s, t) = Enter(With(scene with { Also = "RagingSpiritsPlayer", Before = Calls }, ("base_maximum_mana", 10_000), ("skill_effect_duration_+%", 1000)), stats, "FireballPlayer");
            int most = 0;
            for (int k = 0; k < 18; k++) { UseGem(s, t); t = Play(s, t, t + 1.5); most = Math.Max(most, s.MinionIds.Count); }
            return most;
        },
        ["resistances turned by a fire spell"] = (scene, stats) =>
        {
            var (s, t) = Enter(scene, stats, "FireballPlayer");
            UseGem(s, t);
            Play(s, t, t + 2);
            return ((int Monster, double At, bool Negates))Field(s, "_negated")! is { Negates: true } ? 1 : 0;
        },
        // By how many percent the curse takes more of the enemy's damage in its last moments than in its first.
        ["what Enfeeble gains with time"] = (scene, stats) =>
        {
            var (s, t) = Enter(scene, stats, "EnfeeblePlayer");
            UseGem(s, t);
            for (double end = t + 6; s.MonsterDamageMore(0, t) >= 1;) t = t < end ? Play(s, t, t + 1 / 30.0) : throw new InvalidOperationException("no curse");
            double first = s.MonsterDamageMore(0, t);
            t = Play(s, t, s.MonsterCursedUntil(0, t) - 0.2);
            return Math.Round(100 * (first - s.MonsterDamageMore(0, t)) / (1 - first), 6);
        },
        ["lightning arrow hit after a rare one's heavy stun"] = AfterStun(MonsterRarity.Rare),
        ["hit of a trap armed five seconds"] = Waited(5.3), ["critical hit of a trap armed five seconds"] = (scene, stats) => Waited(5.3)(With(scene, AlwaysCrits), stats),
        ["hit of a trap armed forty seconds"] = Waited(40.3),
        ["ice fragments at once"] = (scene, stats) =>
        {
            var (s, t) = Enter(scene with { Targets = [new Target(290)] }, stats, "IceFragmentsPlayer");
            UseGem(s, t);
            int most = 0;
            for (double end = t + 1.5; t < end;) { t = Play(s, t, t + 1 / 60.0); most = Math.Max(most, s.SkillProjectilesInFlight); }
            return most;
        },
        // What the skill's own seconds are multiplied by, in hundredths.
        ["length of a plant skill"] = Lengthened("VineArrowPlayer", Bow), ["length of a bear's skill"] = Lengthened("BearMaulPlayer", null), ["length of a nova"] = Lengthened("IceNovaPlayer", null),
        ["life left to a totem"] = OfMinion((s, m, t) => { WornStats.Call(s, "HurtMinion", m, int.MaxValue, t); return (int)m.GetType().GetField("Life")!.GetValue(m)!; }, "ShockwaveTotemPlayer"),
        ["life left to an old totem"] = OfMinion((s, m, t) => { t = Play(s, t, t + 4.5); WornStats.Call(s, "HurtMinion", m, int.MaxValue, t); return (int)m.GetType().GetField("Life")!.GetValue(m)!; }, "ShockwaveTotemPlayer"),
    };

    static Func<Scene, IReadOnlyDictionary<string, int>?, double> WarcryGives(Func<InstanceSessionPoe2, int> pool) => (scene, stats) =>
    {
        var (s, t) = Enter(With(scene with { Weapon = BaseOf(Mace) }, ("no_life_regeneration", 1), ("base_maximum_mana", 5000)), stats, "InfernalCryPlayer");
        s.SetPools(life: s.Sheet.MaximumLife / 4, mana: s.Sheet.MaximumMana / 4);
        UseGem(s, t);
        Play(s, t, t + 2);
        return pool(s);
    };

    static Func<Scene, IReadOnlyDictionary<string, int>?, double> Cried(Func<InstanceSessionPoe2, double, double> read) => (scene, stats) =>
    {
        var (s, t) = Enter(scene with { Weapon = BaseOf(Mace) }, stats, "InfernalCryPlayer");
        UseGem(s, t);
        for (double end = t + 3; s.EmpoweredAttacks == 0;) t = t < end ? Play(s, t, t + 1 / 30.0) : throw new InvalidOperationException("no cry");
        return read(s, t);
    };

    static Func<Scene, IReadOnlyDictionary<string, int>?, double> AfterStun(MonsterRarity rarity) => (scene, stats) =>
    {
        var (s, t) = Enter(With(scene with { Weapon = BaseOf(Bow), Roll = 0.5, Targets = [new Target(Rarity: rarity)] }, Heavy), stats, "LightningArrowPlayer");
        WornStats.Call(s, "OnMonsterHeavyStunned", 0, t);
        UseGem(s, t);
        Play(s, t, t + 2);
        return Lost(s);
    };

    // The trap lies with nobody near; the target comes when it has been armed for the time.
    static Func<Scene, IReadOnlyDictionary<string, int>?, double> Waited(double armed) => (scene, stats) =>
    {
        var (s, t) = Enter(scene with { Weapon = BaseOf(GemOf("FireTrapThrowPlayer").Weapons![0]), Roll = 0.5, Targets = [new Target(290)] }, stats, "FireTrapThrowPlayer");
        s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 30, 0), t);
        s.Handle(Release, t + 0.1);
        double from = double.NaN;
        for (double end = t + 5; double.IsNaN(from); t = Play(s, t, t + 0.01))
        {
            if (((System.Collections.IEnumerable)Field(s, "_traps")!).Cast<object>().FirstOrDefault() is { } trap) from = (double)trap.GetType().GetProperty("ArmedAt")!.GetValue(trap)!;
            else if (t > end) throw new InvalidOperationException("no trap lies");
        }
        t = Play(s, t, from + armed);
        s.PlaceMonster(0, s.Traps is [var cell, ..] ? cell : throw new InvalidOperationException("the trap has gone"), t);
        Play(s, t, t + 1);
        return Lost(s);
    };

    static Func<Scene, IReadOnlyDictionary<string, int>?, double> WalkLost(string gem) => (scene, stats) =>
    {
        var s = Enter(scene, stats, gem).Session;
        int R(string n) => s.RecordStat(InstanceGemsPoe2.GemSkillId(0), Poe2SkillStatKeys.ByName[n]);
        return -Poe2SkillRecordStats.PaceChangeWith(R(Poe2SkillRecordStats.PaceChange), R(Poe2SkillRecordStats.PacePenalty));
    };

    static Func<Scene, IReadOnlyDictionary<string, int>?, double> Lengthened(string gem, int? wieldable) => (scene, stats) =>
        100 * Enter(wieldable is int w ? scene with { Weapon = BaseOf(w) } : gem.StartsWith("Bear") ? scene with { Weapon = Talisman, Class = CharacterClass.Druid } : scene, stats, gem)
            .Session.GemModifiers(InstanceGemsPoe2.GemSkillId(0)).DurationMultiplier;

    static (InstanceSessionPoe2 Session, double At) PlantedNow(Scene scene, IReadOnlyDictionary<string, int>? stats, Action<InstanceSessionPoe2>? first = null)
    {
        var (s, t) = Bannered(scene, stats);
        for (int k = 0; k < 200; k++) { t = Play(s, t, t + 0.51); WornStats.Call(s, "GainGlory", 0, t); }
        first?.Invoke(s);
        s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.FurtherSkillId(1), 0, 0), t);
        for (double end = t + 3; t < end; t = Play(s, t, t + 1 / 30.0)) if (s.WarBanner is not null) return (s, Play(s, t, t + 0.05));
        throw new InvalidOperationException("no banner stands");
    }

    static double BannerStat(InstanceSessionPoe2 s, string id) => ((IEnumerable<(string Id, uint Key, int Value)>)WornStats.Call(s, "BuiltUpModifiers")!).Where(m => m.Id == id).Sum(m => m.Value);

    static Func<Scene, IReadOnlyDictionary<string, int>?, double> BannerGives(Func<InstanceSessionPoe2, int> pool) => (scene, stats) =>
    {
        int was = 0;
        var (s, _) = PlantedNow(With(scene, ("no_life_regeneration", 1), ("base_maximum_mana", 5000)), stats, s => { s.SetPools(life: s.Sheet.MaximumLife / 4, mana: s.Sheet.MaximumMana / 4); was = pool(s); });
        return pool(s) - was;
    };
}
