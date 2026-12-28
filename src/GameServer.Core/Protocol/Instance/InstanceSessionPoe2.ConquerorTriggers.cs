using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The skills that the Conquerors' modifiers trigger ("Trigger Ice Fragments when you Hit a Frozen enemy" and the like). The modifier names
/// its gem (Poe2ModSkills), the gem its damage, area, cooldown and uses; the skill is like the support's of the same name, whose code plays
/// it here too. Like every skill that an item sets off it is closed until a real client has seen it (ItemSkillsUnseen).
/// <para>Inferred: the level is the item's (as every skill of an item has), a triggered skill of an item sets off none of these, the discharge from a
/// consumed ignite deals fire damage alone ("of Types matching the Consumed Ailments"; its own type is Fire), the pustule grows where the
/// poisoned enemy stands, and a charge is spent only when the skill is off its cooldown.</para>
/// Not here: Bone Shrapnel and Buried Blade, whose modifiers no item can roll.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const int CurtainCall = 20, IceOnFrozen = 21, FleshOnKill = 22, BladeOnStun = 23, DischargeOnIgnite = 24, PustuleOnPoison = 25, GrowthOnDrench = 26,
        EngulfOnChaos = 27, BeamFromPower = 28, CraterFromEndurance = 29, StoneOnSlam = 30;

    private const string CurtainCallEffect = "CurtainCallPlayer";

    // Fidelio's "Trigger Curtain Call when your Marks Activate" (ActiveSkills: "a burst of smoke which Blinds nearby audience members, grants
    // you Stealth, and leaves a Shade where you stood"). Its gem has no duration: the Shade stands as long as any, the Stealth until broken.
    private IEnumerable<byte[]> HoldYourApplause(double now)
    {
        var sent = new List<byte[]>();
        var at = Walk.Cell(now);
        if (ItemSkill(CurtainCall) is not { } own || TriggerItemSkill(CurtainCall, -1, now, sent) is not { } cast || own.Gem.At(own.Level)?.Combat is not { } combat) return sent;
        double reach = AreaCells(own.Gem.Effect.Stat(combat, 0, "active_skill_base_area_of_effect_radius")) * ModifiersOf(cast).RadiusMultiplier;
        for (int i = 0; i < _monsters.Count; i++)
            if (MonsterAlive(i) && InArea(i, at, reach, now)) sent.AddRange(BlindMonster(i, now, cast.SkillId));
        sent.AddRange(CreateShade(cast.SkillId, at, now));
        sent.AddRange(EnterStealth(now, graceSeconds: own.Gem.Effect.Stat(combat, 0, "skill_stealth_grace_period_override_ms") / 1000.0, skillId: cast.SkillId));
        return sent;
    }

    // The boots' "Grants Skill: Decompose" is Corpsewade's skill, which sets itself off.
    private const string ConquerorsDecompose = "dummy_display_conquerors_decompose";

    // The k-th skill set off at a place, when it has a use left.
    private TriggeredSkill? ItemBlast(int k, int i, (int X, int Y) at, double now, List<byte[]> sent) =>
        ItemSkill(k) is { } own && TriggerItemSkill(k, i, now, sent, at) is not null ? Ready(ItemSkillId(k), own.Gem, at, now) : null;

    private SpellCast? ItemSpell(int k, int i, (int X, int Y) at, double now, List<byte[]> sent) =>
        ItemSkill(k) is { } own && TriggerItemSkill(k, i, now, sent, at) is not null ? TriggeredSpell(ItemSkillId(k), own.Gem, at, now) : null;

    private static int ItemPieces(TriggeredSkill s) => s.Stat("base_number_of_projectiles") + s.Modifiers.AdditionalProjectiles;

    // A hit of the player's on the i-th monster, frozen before it or not.
    private IEnumerable<byte[]> ConquerorsOnHit(int i, int before, uint skillId, bool frozen, double now)
    {
        var sent = new List<byte[]>();
        if (before <= 0 || IsItemSkill(skillId)) return sent;
        var at = MonsterCell(i, now);
        if (frozen && ItemBlast(IceOnFrozen, i, at, now, sent) is { } ice) ScatterFragments(ice, at, ItemPieces(ice), now);
        if (_charges.Count(ChargeTypePoe2.Power, now) > 0 && ItemBlast(BeamFromPower, i, at, now, sent) is { } beam)
        {
            sent.AddRange(ConsumeCharges(ChargeTypePoe2.Power, 1, now, out _));
            BeamsFall(beam, i, now);
        }
        if (MonsterAlive(i) && ItemSkill(EngulfOnChaos) is not null && GemOf(skillId)?.Gem.Is("Chaos") == true) sent.AddRange(Engulf(ItemSkillId(EngulfOnChaos), i, now));
        return sent;
    }

    // The first beam on the enemy hit, the others on the nearest within the secondary radius, each a while after the one before.
    private void BeamsFall(TriggeredSkill beam, int first, double now)
    {
        var from = MonsterCell(first, now);
        double reach = AreaCells(beam.Stat("active_skill_base_secondary_area_of_effect_radius")) * beam.Modifiers.RadiusMultiplier,
            fall = beam.Stat("wolf_lunar_blessing_beam_attack_delay_ms") / 1000.0, between = beam.Stat("wolf_lunar_blessing_beam_attack_delay_between_beams_ms") / 1000.0;
        int[] targets = [first, .. Enumerable.Range(0, _monsters.Count).Where(k => k != first && MonsterAlive(k) && InArea(k, from, reach, now))
            .OrderBy(k => Distance(MonsterCell(k, now), from)).Take(beam.Stat("wolf_lunar_blessing_beam_attack_extra_beams_to_trigger"))];
        for (int n = 0; n < targets.Length; n++)
        {
            int target = targets[n], order = n;
            Schedule(now + n * between, t =>
            {
                if (order > 0 && !MonsterAlive(target)) return [];
                var cell = MonsterCell(target, t);
                Schedule(t + fall, then => TriggeredArea(beam, cell, then));
                return [];
            });
        }
    }

    // The player stunned the i-th monster heavily.
    private IEnumerable<byte[]> ConquerorsOnHeavyStun(int i, double now)
    {
        var sent = new List<byte[]>();
        var at = MonsterCell(i, now);
        if (!IsItemSkill(_lastHitSkill.GetValueOrDefault(i)) && ItemBlast(BladeOnStun, i, at, now, sent) is { } blade) Schedule(now, t => TriggeredArea(blade, at, t));
        return sent;
    }

    // An ignite was consumed.
    private IEnumerable<byte[]> ConquerorsOnConsumedIgnite(int i, double now)
    {
        var sent = new List<byte[]>();
        var at = MonsterCell(i, now);
        if (ItemSpell(DischargeOnIgnite, i, at, now, sent) is not { } spell) return sent;
        var main = spell.Def.First;
        main = main with { Hit = [.. main.Hit.Where(h => h.Type == Poe2DamageType.Fire)] };
        Schedule(now, t => SpellHitArea(spell, main, at, SpellRadius(main.Radius, spell), t));
        return sent;
    }

    // The player's hit poisoned the i-th monster.
    private IEnumerable<byte[]> ConquerorsOnPoison(int i, uint skillId, double now)
    {
        var sent = new List<byte[]>();
        var at = MonsterCell(i, now);
        if (_hitBy is not null || IsItemSkill(skillId) || ItemBlast(PustuleOnPoison, i, at, now, sent) is not { Use: { } use }) return sent;
        bool grown = _inBloom || Overgrows(at, now);
        _pustules.Add(new(use, at, now) { Id = PlaceSkillObject(PustuleObject, at, now, owner: PlayerId), Overgrown = grown });
        if (grown) sent.AddRange(PlantOvergrew(use.SkillId, at, now));
        return sent;
    }

    // The player drenched the i-th monster, which was not.
    private IEnumerable<byte[]> ConquerorsOnDrench(int i, double now)
    {
        var sent = new List<byte[]>();
        var at = MonsterCell(i, now);
        if (ItemSpell(GrowthOnDrench, i, at, now, sent) is { } spell) PlantFlower(spell, at, now, _itemSequence);
        return sent;
    }

    // A slam of the player's landed.
    private void ConquerorsOnSlam(AttackUse slam, (int X, int Y) at, double now)
    {
        if (IsItemSkill(slam.SkillId)) return;
        if (ItemSkill(StoneOnSlam) is { } stone && stone.Gem.At(stone.Level)?.Combat is { } hatches)
            Schedule(now, t =>
            {
                var sent = new List<byte[]>();
                if (TriggerItemSkill(StoneOnSlam, -1, t, sent, at) is { } cast)
                    sent.AddRange(HatchStones(ItemSkillId(StoneOnSlam), stone.Gem, hatches, ModifiersOf(cast).DurationMultiplier, at, t));
                return sent;
            });
        if (ItemSkill(CraterFromEndurance) is null) return;
        Schedule(now, t =>
        {
            var sent = new List<byte[]>();
            if (_charges.Count(ChargeTypePoe2.Endurance, t) == 0 || ItemBlast(CraterFromEndurance, -1, at, t, sent) is not { Use: { } crater }) return sent;
            sent.AddRange(ConsumeCharges(ChargeTypePoe2.Endurance, 1, t, out _));
            OpenFissures(crater, at, _itemSequence, t);
            return sent;
        });
    }
}
