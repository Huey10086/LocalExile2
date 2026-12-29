using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The skills that a unique weapon triggers (Anchor Drop, Molten Shower, Eternal Screams, Shattered Moon's crystals): gems of
/// gems.json that no uncut gem makes. Each has a record of its own in the player's skill list while the weapon is held, so that the
/// client has what a triggered action names. That it draws them so is not seen live yet.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // In a class of its own, as Blocks: the order of a partial class's static fields is not set.
    internal static class ItemSkills
    {
        public static readonly (string Stat, string Effect)[] All =
        [
            ("trigger_anchor_drop_on_heavy_stunning_rare_or_unique_enemy", "AnchorDropPlayer"),
            (MoltenShowerChance, "TriggeredMoltenShowerPlayer"),
            ("trigger_eternal_screams_on_applying_pin", "EternalScreamsPlayer"),
            ("trigger_blood_moon_crystals_on_hitting_bleeding_frozen_enemy", "TriggeredBloodMoonCrystalPlayer"),
            ("gain_X_instilling_chaos_when_any_charge_is_consumed", "ChaosSpearTriggerChaosSurgePlayer"),
            ("trigger_reload_infusion_on_reload", "GeminiSurgePlayer"),
            ("trigger_suspend_in_time_on_spell_cast", "SuspendInTimePlayer"),
            ("local_display_triggers_level_x_ember_fusillade_on_spell_cast", "UniqueDuskVigilTriggeredBlazingClusterPlayer"),
            ("local_display_triggers_level_x_lightning_bolt_on_critical_strike", "UniqueBreachLightningBoltPlayer"),
            ("local_display_triggers_level_x_spark_on_killing_shocked_enemy_with_enemy_location_as_origin", "UniqueEarthboundTriggeredSparkPlayer"),
            ("local_display_triggers_level_x_toad_on_kill", "ExplodingPoisonToadPlayer"),
            ("spells_trigger_raise_husk_when_they_kill_a_nearby_minion", "RaiseHuskPlayer"),
            ("trigger_geyser_on_flask_use", "GeyserPlayer"),
            ("display_trigger_blood_nova_on_using_life_flask", "TriggeredBloodNovaFromLifeFlaskPlayer"),
            ("", "BlazingGlarePlayer"),   // no stat names it: by the modifier that grants it
            ("", BlessingBeamEffect),     // by the one that grants Blessing of Lunaris
            (MountainsWakeStat, MountainsWakeEffect),
            (ThunderousImpactStat, ThunderousImpactEffect),
            (ValakosChargeStat, ValakosChargeEffect),
            (DecomposeStat, DecomposeEffect),
            ("unique_trigger_hold_your_applause_when_mark_activates", CurtainCallEffect),
            ("display_trigger_ice_fragments_on_hit_vs_frozen_enemy", "TriggeredIceFragmentsOnHitPlayer"),
            ("display_trigger_flesh_chunks_on_kill", "TriggeredFleshChunksOnKillPlayer"),
            ("display_trigger_impaling_blade_on_heavy_stun", "TriggeredImpalingBladeOnStunPlayer"),
            ("trigger_elemental_discharge_on_consume_ignite", "TriggeredElementalDischargeOnConsumeIgnitePlayer"),
            ("display_trigger_toxic_pustule_on_poison", "TriggeredToxicPustuleOnPoisonPlayer"),
            ("display_trigger_accelerated_growth_on_drench", "TriggeredAcceleratedGrowthOnDrenchPlayer"),
            ("trigger_engulfed_in_darkness_on_hit_with_chaos_skills", "EngulfedInDarknessFromHitWithChaosSkillsPlayer"),
            ("spend_power_charge_to_trigger_moonbeam_on_hit", "TriggeredMoonbeamFromPowerChargePlayer"),
            ("spend_endurance_charge_to_trigger_crater_on_slam_landing", "TriggeredCraterFromEnduranceChargePlayer"),
            ("display_trigger_skittering_stone_on_slam", "TriggeredSkitteringStoneOnSlamPlayer"),
        ];
    }

    private const int AnchorDrop = 0, MoltenShower = 1, EternalScreams = 2, BloodMoonCrystals = 3, EmbersAbove = 7, LightningBolt = 8, SparksOfTheDead = 9, PoisonToad = 10, HuskRaiser = 11, Geyser = 12, BloodNova = 13, BlazingGlare = 14, Moonbeam = 15;
    private const string MoltenShowerChance = "local_%_chance_to_trigger_molten_shower_on_hit_with_this_weapon_per_25_strength";

    /// <summary>The Actor skill id of the k-th skill that a unique weapon triggers: after the blocking skill's (ours; the ids only have
    /// to differ, and the gems' begin at +0x10).</summary>
    internal static uint ItemSkillId(int k) => Poe2StartingSkills.BlockingSkillId + 1 + (uint)k;

    private static bool IsItemSkill(uint skillId) => skillId - ItemSkillId(0) < (uint)ItemSkills.All.Length;

    // These trigger-only spells resolve through the ordinary hit, cooldown and delayed damage paths.
    // They need no item slot, visible skill or action to do so. Keep the unverified client actions
    // withheld and never fall back for a skill that needs a command, buff or object from the client.
    private static bool SimulatedItemSpell(int k) => k is BloodMoonCrystals or EmbersAbove or LightningBolt;

    // The k-th skill while the main hand gives it, at the level the item level gives (Poe2ModSkills). The "+N to Level of all ...
    // Skills" count on top.
    private (Poe2Gems.Gem Gem, int Level)? ItemSkill(int k)
    {
        // Raise Husk already runs in SpellDrains independently of its visible record. It still
        // needs the actual wand's level when its record is withheld, not the fixed fallback level.
        if (!Poe2PassiveStats.Enabled || k != HuskRaiser && !SimulatedItemSpell(k) && ItemSkillWithheld(ItemSkills.All[k].Effect)) return null;
        // A sceptre can be in either hand; the Lightning Bolt is an amulet's too (Choir of the Storm), the flasks' skills a belt's, and boots and body armour have their own.
        string stat = ItemSkills.All[k].Stat;
        byte row = new[] { Poe2Equipment.MainRow(_weaponSet), Poe2Equipment.OffRow(_weaponSet), Poe2Equipment.AmuletRow, Poe2Equipment.BeltRow, Poe2Equipment.BootsRow, Poe2Equipment.BodyArmourRow, Poe2Equipment.HelmRow }.FirstOrDefault(r => stat.Length > 0 ? WeaponLocal(r, stat) != 0 || stat == DecomposeStat && WeaponLocal(r, ConquerorsDecompose) != 0 : HasGrant(r, k == Moonbeam ? BlessingEffect : ItemSkills.All[k].Effect));
        if (row == 0 || Equipment[row].Items.FirstOrDefault()?.Item is not { Identified: true } item) return null;
        string effect = ItemSkills.All[k].Effect;
        return (_gemTable.Gems.FirstOrDefault(g => g.Effect.Id == effect) ?? _gemTable.Triggered(effect)) is { } gem ? (gem, EquippedLevel(gem, GrantedGemLevel(item.ItemLevel))) : null;
    }

    private (Poe2Gems.Gem Gem, int Level, byte Slot)? ItemSkillOf(uint skillId) =>
        ItemSkill((int)(skillId - ItemSkillId(0))) is { } own ? (own.Gem, own.Level, byte.MaxValue - 4) : null;

    // Their records for a hand: with the weapon's own.
    private IEnumerable<GrantedSkillPoe2> ItemSkillGrants(InstanceGemsPoe2.Hand hand)
    {
        for (int k = 0; k < ItemSkills.All.Length; k++)
            if (!ItemSkillWithheld(ItemSkills.All[k].Effect) && ItemSkill(k) is { } own && TriggerRecord(k, own, hand) is { } skill)
                yield return skill;
    }

    private GrantedSkillPoe2? TriggerRecord(int k, (Poe2Gems.Gem Gem, int Level) own, InstanceGemsPoe2.Hand hand)
    {
        var skill = InstanceGemsPoe2.Skill(own.Gem, own.Level, 0, hand, playerRecoveryPercent: PlayerCooldownRecovery(), playerStats: SkillPlayerStats());
        return skill is null ? null : skill with { Id = ItemSkillId(k) };
    }

    // Which of them the main hand gives (EquippedHands: a change of them alone is a change of the hands).
    private int ItemSkillsHeld() => Enumerable.Range(0, ItemSkills.All.Length).Aggregate(0, (held, k) => unchecked(held * 131 + (ItemSkill(k)?.Level ?? 0)));

    private ushort _itemSequence;   // of the action that the last trigger sent

    // One trigger of the k-th skill at a monster (-1: where the player is), when it has a use left: the action for the client, and its cast.
    private SkillCastPoe2? TriggerItemSkill(int k, int i, double now, List<byte[]> sent, (int X, int Y)? aimed = null)
    {
        uint id = ItemSkillId(k);
        if (_playerLife <= 0 || ItemSkill(k) is not { } own) return null;
        bool silent = ItemSkillWithheld(own.Gem.Effect.Id);
        if (silent && (!SimulatedItemSpell(k) || !own.Gem.Is("Triggered") || !own.Gem.Is("Spell"))) return null;
        var record = silent ? TriggerRecord(k, own, HandNow()) : _player.Skills?.FirstOrDefault(s => s.Id == id);
        if (record is null) return null;
        var from = Walk.Cell(now);
        var at = aimed ?? (i < 0 ? from : MonsterCell(i, now));
        var cast = CastOf(record, own.Gem.Effect.Id, 0, i >= 0 && MonsterAlive(i) ? MonsterId(i) : null, (at.X - from.X, at.Y - from.Y), now, repeat: false, null)
            with { Start = now, Seconds = 0, Triggered = true };
        if (!CooldownReady(cast, now)) return null;
        StartCooldown(cast);
        if (!silent) sent.Add(InstanceSkillsPoe2.TriggeredAction(PlayerId, id, _itemSequence = NextActionSequence(PlayerId), at.X, at.Y, TriggeredPartFlags));
        return cast;
    }

    // The k-th skill as the spell that leaves now, and its action in `sent`.
    private SpellCast? TriggerItemSpell(int k, int i, (int X, int Y) aimed, double now, List<byte[]> sent)
    {
        if (TriggerItemSkill(k, i, now, sent, aimed) is not { } cast || SpellDefOf(cast) is not { } def) return null;
        var (more, area) = SpellSupports(cast);
        return new SpellCast(cast, SupportMechanicsPoe2.WithDuration(def, cast.DurationMore), more, area);
    }

    // Dusk Vigil's "Trigger Ember Fusillade Skill on casting a Spell" (triggered_on_spell_cast_% 100): where the spell is aimed. A
    // triggered spell triggers none, nor does a channelled one (ours, as Suspend in Time).
    private IEnumerable<byte[]> EmbersOnCast(SpellCast c, double now)
    {
        var sent = new List<byte[]>();
        if (c.Cast.Triggered || !c.Cast.Is("Spell") || ItemSkill(EmbersAbove) is not { } own || !Chance(TriggerChance(own, "triggered_on_spell_cast_%"))
            || TriggerItemSpell(EmbersAbove, c.Target ?? -1, c.Cast.AimCell, now, sent) is not { } embers) return sent;
        sent.AddRange(SpellReleaseAt(embers, now));
        return sent;
    }

    // Earthbound's and Choir of the Storm's "Trigger Lightning Bolt Skill on Critical Hit": at the enemy hit, one that the hit killed too.
    private IEnumerable<byte[]> BoltOnCritical(int i, uint skillId, double now)
    {
        var sent = new List<byte[]>();
        if (IsItemSkill(skillId) || ItemSkill(LightningBolt) is not { } own || !Chance(TriggerChance(own, "triggered_on_critical_strike_%"))
            || TriggerItemSpell(LightningBolt, i, MonsterCell(i, now), now, sent) is not { } bolt) return sent;
        Schedule(now, t => SpellReleaseAt(bolt, t));   // after what the hit itself still does
        return sent;
    }

    // Earthbound's "Trigger Spark Skill on killing a Shocked Enemy": from where the enemy was, away from the player (ours: nothing names
    // a direction). Murkshaft's toad: "jumps around briefly, the toad then explodes, dealing Attack damage in an area and inflicting
    // Poison"; how long and where to is not in the data, so it explodes at once where the enemy died (ours).
    private IEnumerable<byte[]> ItemSkillsOnKill(int i, uint skillId, double now)
    {
        var sent = new List<byte[]>();
        if (IsItemSkill(skillId)) return sent;
        var at = MonsterCell(i, now);
        if (ItemBlast(FleshOnKill, i, at, now, sent) is { } flesh) ScatterFragments(flesh, at, ItemPieces(flesh), now);
        if (now < SpellAilmentOf(i).ShockUntil && ItemSkill(SparksOfTheDead) is { } spark && Chance(TriggerChance(spark, "triggered_on_killing_shocked_enemy_%_with_enemy_location_as_origin")))
        {
            var from = Walk.Cell(now);
            if (TriggerItemSpell(SparksOfTheDead, -1, (2 * at.X - from.X, 2 * at.Y - from.Y), now, sent) is { } sparks)
                Schedule(now, t => SpellReleaseAt(sparks with { Origin = at }, t));
        }
        if (ItemSkill(PoisonToad) is { } toad && Chance(TriggerChance(toad, "trigger_toad_spawn_chance_%"))
            && TriggerItemSkill(PoisonToad, i, now, sent) is not null && ItemAttack(PoisonToad, now) is { } use)
            Schedule(now, t => AttackArea(use, 0, at, SetRadius(use, 0), t));
        return sent;
    }

    private static int TriggerChance((Poe2Gems.Gem Gem, int Level) own, string stat) => own.Gem.Effect.Stat(own.Gem.At(own.Level)?.Combat, 0, stat);

    private AttackUse? ItemAttack(int k, double now) => TriggeredUse(ItemSkillId(k), ItemSkill(k)!.Value.Gem, now) is { } use ? use with { Sequence = _clientSequence } : null;

    // "Trigger Anchor Drop on Heavy Stunning a Rare or Unique Enemy": the anchor "falls from the sky onto your target, Slamming into
    // the ground after a short delay" (skill_unscalable_fall_time_ms), where the target was when it began to fall (ours).
    private IEnumerable<byte[]> DropAnchor(int i, double now)
    {
        var sent = new List<byte[]>();
        if (_monsters[i].Object.Rarity is not (MonsterRarity.Rare or MonsterRarity.Unique) || IsItemSkill(_lastHitSkill.GetValueOrDefault(i))
            || TriggerItemSkill(AnchorDrop, i, now, sent) is null || ItemAttack(AnchorDrop, now) is not { } use) return sent;
        var at = MonsterCell(i, now);
        Schedule(now + use.Value(0, SlamFallTime) / 1000.0, t =>
        {
            double radius = SetRadius(use, 0);
            List<byte[]> landed = [.. AttackArea(use, 0, at, radius, t)];
            var (min, max) = use.Damage(0);
            AfterSlam(use, new SkillHit(t, at, null, radius + AreaSlack, false, min, max, 0, null, 0, Use: use), Walk.Cell(t), t);
            return landed;
        });
        return sent;
    }

    // "{0}% chance per 25 Strength to Trigger Molten Shower on Hit with this Weapon": the projectiles fly
    // skill_mortar_minimum_ to maximum_projectile_distance from the enemy hit, any way, and explode there. Their flight takes no time
    // here (its speed is not in the data); a triggered skill triggers nothing.
    private IEnumerable<byte[]> ShowerOnHit(uint skillId, int i, double now)
    {
        var sent = new List<byte[]>();
        if (IsItemSkill(skillId) || StrikingHandLocal(MoltenShowerChance) is not (> 0 and var per) || !Chance(per * (CurrentSheet().Strength / 25))
            || TriggerItemSkill(MoltenShower, i, now, sent) is null || ItemAttack(MoltenShower, now) is not { } use) return sent;
        var from = MonsterCell(i, now);
        double least = use.Value(0, "skill_mortar_minimum_projectile_distance"), most = use.Value(0, "skill_mortar_maximum_projectile_distance");
        int count = AttackProjectileCount(use.SkillId, use.Value(0, "base_number_of_projectiles"), use.Sequence);
        for (int n = 0; n < count; n++)
        {
            double angle = (n + DebuffRandom.NextDouble()) * Math.Tau / count, far = AreaCells(least + DebuffRandom.NextDouble() * (most - least));
            var at = ((int)Math.Round(from.X + far * Math.Cos(angle)), (int)Math.Round(from.Y + far * Math.Sin(angle)));
            Schedule(now, t => AttackArea(use, 0, at, SetRadius(use, 0), t));
        }
        return sent;
    }

    // "Trigger Eternal Screams on applying Pin": "taking Physical Hit damage on an interval until they are no longer Pinned". The first
    // hit comes one interval after the pin (ours).
    private IEnumerable<byte[]> ScreamAtPinned(int i, double now)
    {
        var sent = new List<byte[]>();
        if (_pinned.GetValueOrDefault(i) is not { } pin || TriggerItemSkill(EternalScreams, i, now, sent) is not { Effect: { } effect } cast
            || Poe2Spells.Resolve(effect, cast.Combat) is not { Main: { } main } def) return sent;
        double every = def.First.Stat("active_skill_damage_tick_interval_ms") / 1000.0;
        if (every <= 0) return sent;
        var (more, area) = SpellSupports(cast);
        var spell = new SpellCast(cast, def, more, area);
        void Next(double at) => Schedule(at, t =>
        {
            if (!MonsterAlive(i) || _pinned.GetValueOrDefault(i) != pin || PinOf(i, t) is null) return [];
            Next(t + every);
            return SpellHit(spell, main, i, MonsterCell(i, t), t);
        });
        Next(now + every);
        return sent;
    }

    // ---- Shattered Moon ----

    internal sealed record Crystals(SpellCast Cast, SpellPayload Part, List<(int X, int Y)> Cells);
    internal readonly List<Crystals> _crystals = [];

    /// <summary>The Blood Moon's crystals that wait to detonate.</summary>
    public int WaitingCrystals { get { lock (_lock) return _crystals.Sum(c => c.Cells.Count); } }

    // "Trigger Blood Moon Crystals on Hitting a Bleeding Frozen Enemy": they fly skill_fragment_min_ to max_firing_distance any way, lie
    // there and detonate after base_skill_detonation_time, each for the level's thousandth part of the Bleeding damage the enemy had left
    // to take. Of crystals fired together only one damages an enemy (KeywordPopups Fragment); past the limit the oldest go (ours).
    private IEnumerable<byte[]> CrystalsOnHit(uint skillId, int i, bool frozen, double now)
    {
        var sent = new List<byte[]>();
        if (!frozen || IsItemSkill(skillId) || StrikingHandLocal(ItemSkills.All[BloodMoonCrystals].Stat) == 0) return sent;
        double left = BleedingLeft(i, now);
        if (left <= 0 || TriggerItemSkill(BloodMoonCrystals, i, now, sent) is not { Effect: { } effect } cast) return sent;
        if (Poe2Spells.Resolve(effect, cast.Combat) is not { } def) return sent;
        var first = def.First;
        int damage = (int)Math.Round(left * first.Stat("triggered_blood_moon_crystals_physical_damage_equal_to_x_permilliage_of_remaining_bleed_damage") / 1000, MidpointRounding.AwayFromZero);
        if (damage <= 0) return sent;
        var (more, area) = SpellSupports(cast);
        var from = MonsterCell(i, now);
        var (least, most) = FragmentRange(ModifiersOf(cast), first.Stat("skill_fragment_min_firing_distance"), first.Stat("skill_fragment_max_firing_distance"));
        int count = first.Projectiles;
        var group = new Crystals(new SpellCast(cast, def, more, area), first with { Hit = [new SpellDamage(Poe2DamageType.Physical, damage, damage)] }, []);
        for (int n = 0; n < count; n++)
        {
            double angle = (n + DebuffRandom.NextDouble()) * Math.Tau / count, far = AreaCells(least + DebuffRandom.NextDouble() * (most - least));
            group.Cells.Add(((int)Math.Round(from.X + far * Math.Cos(angle)), (int)Math.Round(from.Y + far * Math.Sin(angle))));
        }
        _crystals.Add(group);
        for (int over = _crystals.Sum(c => c.Cells.Count) - first.Stat("active_skill_global_maximum_fragments_limit", int.MaxValue); over > 0; over--)
            _crystals.First(c => c.Cells.Count > 0).Cells.RemoveAt(0);
        Schedule(now + first.Stat("base_skill_detonation_time") / 1000.0, t =>
        {
            _crystals.Remove(group);
            var burst = new List<byte[]>();
            double radius = SpellRadius(first.Radius, group.Cast);
            for (int k = 0; k < _monsters.Count; k++)
                if (MonsterAlive(k) && group.Cells.Where(c => InArea(k, c, radius, t)).Select(c => ((int X, int Y)?)c).FirstOrDefault() is { } cell)
                    burst.AddRange(SpellHit(group.Cast, group.Part, k, cell, t));
            return burst;
        });
        return sent;
    }
}
