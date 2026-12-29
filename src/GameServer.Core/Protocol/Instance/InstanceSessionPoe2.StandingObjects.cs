using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Combo, and what a melee attack puts down for the player's own hits: Frozen Locus' Ice Crystal and the Tempest Bell (1.0,
/// build 27491293).
/// <list type="bullet">
/// <item>Combo: "Skills gain Combo when you Strike Enemies, and lose all Combo if they do not gain any Combo for 6 seconds …
/// and will be lost if you Swap Weapons" (the keyword's text, GameConstants BaseComboStacksDecayDelayMs). Tempest Bell's is
/// the stacks of the buff tempest_bell_combo_tracker (its class's update 0x141b0d930 reads the buff's count). The client
/// has not been sent it since it ended the real client: its class reads two numbers of the buff's list, [0] the Combo of
/// a full bell (0x141b0daed), [1] unknown (only compared with its last value), and none are given. One for each
/// strike that lands, however many it hits, and that a use takes all of it: inferred.</item>
/// <item>The crystal has frost_wall_maximum_life and takes the hits' damage; destroyed, it deals the explosion's set. One
/// whose time is up goes without an explosion: inferred from "if the Crystal is destroyed".</item>
/// <item>The bell hits with its slam set, then each hit on it is a shockwave of its third set, at most one per
/// bell_shockwave_cooldown_ms and bell_hit_limit in all. Its own type says that the player's projectiles do not collide
/// with it (tempest_bell_base.ot). That a hit within the cooldown does not count: inferred.</item>
/// <item>Hollow Focus: while it is on, a bell every base_cooldown_modifiable_repeat_interval_ms somewhere within its secondary
/// radius, for 21 s; past the limit "the oldest effect will disappear" (the keyword's text). The player's hits, a shockwave too,
/// destroy it: the shockwave is its second set, which heavy-stuns only what is primed (crushing_blow, cannot_heavy_stun). One
/// farther off than bell_distance_limit_for_recall goes. Its type lets the player's projectiles through. Inferred: the first
/// comes one interval after the skill is switched on, and bell_shockwave_cooldown_ms is each bell's own.</item>
/// </list>
/// A skill that consumes Freeze shatters a crystal at once, with ice_crystal_shatter_detonation_damage_+%_final and _area_of_effect_+%_final
/// (KeywordPopups IceCrystals). Hollow Focus' bells: InstanceSessionPoe2.SpectralBells.cs. What the hits do to the bell and the
/// crystal besides: InstanceSessionPoe2.MonkObjects.cs; a crystal's end: BreakCrystal in InstanceSessionPoe2.CrossbowShots.cs.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string NeedsCombo = "active_skill_required_number_of_combo_stacks", BellHits = "bell_hit_limit", CrystalLife = "frost_wall_maximum_life";

    /// <summary>GameConstants BaseComboStacksDecayDelayMs.</summary>
    public const double ComboSeconds = 6;

    /// <summary>object_size of the bell's and the crystal's .ot: how far from its middle a hit reaches it.</summary>
    public const double BellSize = 8, CrystalSize = 4;

    internal readonly Dictionary<uint, (int Count, double Until)> _combo = [];
    private (uint Skill, ushort? Sequence, double At) _comboFrom;

    /// <summary>The Combo a skill has.</summary>
    public int Combo(uint skillId, double now) => _combo.TryGetValue(skillId, out var c) && now < c.Until ? c.Count : 0;

    // The skill's own and Combo Finisher's, added (virtual_skill_required_number_of_combo_stacks, 0x1427c0910), then a support's that
    // makes the requirement harder to meet (0x1423db0ae).
    private int ComboNeeded(uint skillId) => HitDebuffs && GemOf(skillId) is { } g && GemModifiers(skillId) is var m
        ? Math.Max(0, (g.Gem.Effect.Sets is [var set, ..] ? set.Stats.GetValueOrDefault(NeedsCombo) : 0) + m.Stat("support_combo_finisher_required_number_of_combo_stacks")) * (100 + m.Stat(Harder)) / 100 : 0;

    // A strike of the player landed: every other skill with a Combo gains one.
    private IEnumerable<byte[]> GainCombo(AttackUse use, double at, double now)
    {
        if (!HitDebuffs || !use.Gem.Is("Strike") && BagStat("can_gain_combo_from_any_attack_hit") == 0 || Finality(now) || _comboFrom == (use.SkillId, use.Sequence, at)) yield break;
        _comboFrom = (use.SkillId, use.Sequence, at);
        bool staff = StaffCharging.Weapons.Contains(WieldedClass()) && use.Gem.Effect.Is("Attack");
        foreach (uint id in (_player.Skills ?? []).Select(s => s.Id).Distinct().Where(id => id != use.SkillId).ToList())
        {
            if (ComboMost(id) is not (> 0 and var most) || BellsStandInTheWay(id)) continue;
            // combo_only_stacks_from_hits_with_weapon_restriction (Tempest Bell, Mantra of Destruction): not from an unarmed strike.
            if (GemOf(id) is { } waits && waits.Gem.Effect.Flag(0, "combo_only_stacks_from_hits_with_weapon_restriction") && !staff) continue;
            var supports = GemModifiers(id);
            int gain = 1 + (ComboChance(use.Modifiers.Stat("additional_combo_gain_chance_%") + PassiveStatBag().GetValueOrDefault("additional_combo_gain_chance_%"), use.Sequence, PlayerId) ? 1 : 0) + BagStat("additional_combo_gain_on_hit"), count = Math.Min(most, Combo(id, now) + gain);
            double seconds = ComboDecayMs(supports, PassiveStatBag()) / 1000.0;
            _combo[id] = (count, now + seconds);
            if (ComboTracker(id) is { } tracker) foreach (var m in ApplyBuff(PlayerId, tracker, seconds, now, id, stacks: count)) yield return m;
        }
    }

    // Martial Master: "Gain Combo from all Attack Hits", so from what an attack sets off too (a bell's shockwave, Charged Staff's wave, a
    // Herald's explosion) and from projectiles. Inferred: one for each area, as a strike gives one for all it hits, and one for a use's projectiles.
    private IEnumerable<byte[]> ComboOfAnyHit(AttackUse? use, double at, double now) =>
        use is { Actor: null } && _hitBy is null && use.Gem.Effect.Is("Attack") && BagStat("can_gain_combo_from_any_attack_hit") != 0 ? GainCombo(use, at, now) : [];

    internal string? ComboTracker(uint skillId) => GemOf(skillId)?.Gem.Effect.Id switch
    {
        "TempestBellPlayer" => "tempest_bell_combo_tracker", "MantraOfDestructionPlayer" => "mantra_of_destruction_tracker", _ => null,
    };

    // A use that needs its Combo takes it all (AttackRefused waits for it).
    private int LoseCombo(uint skillId)
    {
        int had = _combo.TryGetValue(skillId, out var combo) ? combo.Count : 0;
        if (_combo.Remove(skillId) && ComboTracker(skillId) is { } tracker) _stormMessages.AddRange(RemoveBuff(PlayerId, tracker));
        return had;
    }

    // ---- the objects ----

    internal sealed class StandingObject(AttackUse use, (int X, int Y) cell, double until, bool bell, double left)
    {
        public AttackUse Use { get; } = use;
        public (int X, int Y) Cell { get; } = cell;
        public double Until { get; set; } = until;
        public bool Bell { get; } = bell;
        public double Size => Anvil ? AnvilSize : Bell ? BellSize : CrystalSize;
        public bool Anvil { get; init; }      // the Molten Forge's (InstanceSessionPoe2.WarriorSlams.cs)
        public TimedModifiersPoe2 Flammability { get; } = new();
        public double IgnitedUntil;
        // An Ice Crystal of Glacial Bolt's walls (InstanceSessionPoe2.CrossbowShots.cs).
        public bool Wall { get; init; }
        public double Placed { get; init; }
        public bool Spectral { get; init; }   // Hollow Focus' bell
        public double Left = left;   // the crystal's life, or the shockwaves the bell still gives
        public double Ready;
        public double Full { get; } = left;
        public double Splinters;   // the life lost that no fragment has come of (Splintering Ice)
        public BellAilments Ailments { get; } = new();
        public uint Id { get; init; }   // the client's object; 0: none was sent (Game_POE2_SKILL_OBJECTS=0)
    }

    internal readonly List<StandingObject> _standing = [];

    /// <summary>The Ice Crystals and bells that stand: their cell, when they go, and the life or the hits left.</summary>
    public IReadOnlyList<((int X, int Y) Cell, double Until, bool Bell, double Left)> StandingObjects
    {
        get { lock (_lock) return [.. _standing.Select(o => (o.Cell, o.Until, o.Bell, o.Left))]; }
    }

    private static bool PutsDown(Poe2Gems.Gem gem) => gem.Effect.Id is "FrozenLocusPlayer" or "TempestBellPlayer";

    // Frozen Locus' use strikes nobody (base_deal_no_damage; its one hit in the table is the explosion's).
    private bool OnlyPutsDown(AttackUse use) => HitDebuffs && use.Gem.Effect.Id == "FrozenLocusPlayer";

    // The hits the use itself deals: the bell's impact without its shockwave.
    private IReadOnlyList<Poe2Gems.Hit> OwnHits(AttackUse use, IReadOnlyList<Poe2Gems.Hit> hits) =>
        HitDebuffs && use.Gem.Effect.Id == "TempestBellPlayer" ? [hits[0]] : hits;

    private const string TempestBell = "TempestBellPlayer";
    // 0x141c91660: how far in front of the player the slam lands, whatever the aim's distance, and how near a wall may bring it.
    private const double BellCells = 18.4, BellRoom = 8, PlayerObjectSize = 4;

    // Where the bell's slam lands: BellCells the way the player faces, up to the wall there. A place nearer than the player's size and
    // BellRoom is not taken (0x141c91710): the client turns by a tenth of a half circle to either side until the way is open (0x141c91f80).
    private (int X, int Y) BellCell((int X, int Y) from, (int X, int Y) aim)
    {
        double facing = aim == (0, 0) ? 0 : Math.Atan2(aim.Y, aim.X);
        (int X, int Y) Way(double turn) => ((int)Math.Round(BellCells * Math.Cos(facing + turn)), (int)Math.Round(BellCells * Math.Sin(facing + turn)));
        var straight = Way(0);
        var end = PlayerMoveEnd(from, straight, BellCells + 1);
        if (Distance(from, end) >= PlayerObjectSize + BellRoom) return end;
        for (double turn = 0; turn <= Math.PI; turn += Math.PI / 10)
            foreach (double way in new[] { turn, -turn })
                if (Way(way) is var (x, y) && PlayerMoveEnd(from, (x, y), BellCells + 1) == (from.X + x, from.Y + y)) return (from.X + x, from.Y + y);
        return end;
    }

    private void PutDown(AttackUse use, (int X, int Y) cell, double now)
    {
        if (!HitDebuffs || !PutsDown(use.Gem)) return;
        bool bell = use.Gem.Effect.Id == "TempestBellPlayer";
        int allowed = use.Value(0, bell ? "base_number_of_tempest_bells_allowed" : "base_number_of_frozen_locus_allowed")
            + (bell ? BagStat("bell_limit_+") : 0);   // one sum (0x1427fabb0)
        if (allowed <= 0) return;
        var older = _standing.Where(o => o.Bell == bell && !o.Spectral && !o.Anvil && !o.Wall).ToList();
        foreach (var o in older.Take(older.Count - allowed + 1)) RemoveStanding(o);
        double seconds = use.Value(0, "base_skill_effect_duration") / 1000.0 * use.Modifiers.DurationMultiplier;
        _standing.Add(new(use, cell, now + seconds, bell, bell ? Uses(use, use.Value(0, BellHits) + use.Modifiers.Stat(BellHits)) : IceCrystalLife(use, 0, now))
            { Placed = now, Id = PlaceSkillObject(bell ? BellObject : CrystalObject, cell, now, owner: PlayerId) });
        if (bell) FollowBell(_standing[^1]);
        else _stormMessages.AddRange(CreepingChill(_standing[^1], now));
        TellActiveBells();
    }

    // The client draws a bell's shockwaves itself, from the hits on it (HitBell), once an action of its skill follows the bell:
    // 0x1417bd3b0 of TempestBell, 0x1416ec2e0 of SpectralBells. Each bell's action has a sequence of its own.
    private void FollowBell(StandingObject bell)
    {
        if (bell.Id != 0)
            _stormMessages.Add(InstanceSkillsPoe2.DetachedAction(PlayerId, bell.Spectral ? SpectralBellsAction : BellAction, bell.Use.SkillId, NextActionSequence(PlayerId),
                InstanceSkillsPoe2.FirstDetachedClone, InstanceSkillsPoe2.BellData(bell.Id, (int)bell.Left)));
    }

    // The hit as the client gets it; its own cooldown (0x141db5920) keeps the shockwaves apart.
    private IEnumerable<byte[]> HitBell(StandingObject bell, AttackUse? by, int set, (double X, double Y)? from)
    {
        if (bell.Id == 0) return [];
        var at = from ?? (bell.Cell.X, bell.Cell.Y);
        short? push = by is null || from is null ? null : KnockbackPercent(s => by.Value(set, s), by.Has(set, "global_knockback"), by.Modifiers, bell.Cell, at, by.KnockbackMore, never: by.Has(set, CannotKnockback));
        return [InstanceSkillsPoe2.ActionHit(PlayerId, bell.Id, InstanceSkillsPoe2.MeleeHitFlags,
            InstanceSkillsPoe2.HitAngle(bell.Cell.X - (int)Math.Round(at.X), bell.Cell.Y - (int)Math.Round(at.Y)), by?.Sequence, knockback: push)];
    }

    // How often an object can be hit (bell, tornado, lightning rod: 0x14275dcd0, 0x14275de50, 0x14275df10): Durability adds its uses
    // to a limit that is there.
    private static int Uses(AttackUse use, int limit) => limit == 0 ? 0 : limit + use.Modifiers.Stat("support_number_of_additional_uses_before_expiry");

    // An Ice Crystal's life as the client's 0x14281e450 has it, with the player's increases (CrystalLifeIncrease).
    private double IceCrystalLife(AttackUse use, int set, double now) => (int)(use.Value(set, CrystalLife) * Math.Max(0, 1 + CrystalLifeIncrease(now) / 100.0) * (1 + use.Modifiers.Stat("support_glacier_ice_crystal_maximum_life_+%_final") / 100.0)
        * (1 + use.Modifiers.Stat("support_icicle_ice_crystal_maximum_life_+%_final") / 100.0) + 0.5);

    private void RemoveStanding(StandingObject o)
    {
        ClearBell(o);
        if (_standing.Remove(o) && o.Id != 0) _stormMessages.Add(RemoveWorldObject(o.Id));
        TellActiveBells();
    }

    // One that breaks plays its type's Death clip first. The bell's type cannot die (set_cannot_die): its state "recalled" does it.
    private void ShatterStanding(StandingObject o, double now)
    {
        if (!_standing.Remove(o)) return;
        ClearBell(o);
        TellActiveBells();
        if (o.Id == 0) return;
        string type = o.Anvil ? AnvilObject : BellObject;
        bool recalled = o.Anvil || o.Bell && !o.Spectral;
        _stormMessages.Add(recalled ? InstanceProgressionPoe2.ComponentUpdate(o.Id, (byte)SkillObjectPoe2.ComponentIndex(type, "StateMachine"),
            new SkillObjectPoe2(type, 0, 0) { States = new Dictionary<string, int> { ["recalled"] = 1 } }.StateMachineData()) : InstanceCombatPoe2.LifeUpdate(o.Id, 0));
        _removals.Add((now + (o.Anvil ? AnvilShatterSeconds : recalled ? BellShatterSeconds : CrystalShatterSeconds), o.Id));
    }

    /// <summary>The bell or crystal a use names as its target: what the client's click on one sends.</summary>
    private (int X, int Y)? StandingCell(uint id) => _standing.FirstOrDefault(o => o.Id != 0 && o.Id == id)?.Cell ?? _thrownWeapons.FirstOrDefault(w => w.Id != 0 && w.Id == id)?.Cell;

    /// <summary>The types the client is given (MiscObjects TempestBell, OrbOfIceSegment), and how long their Death clips are
    /// (bellShatter_01, explode).</summary>
    public const string BellObject = "Metadata/Effects/Spells/monk_bell/tempest_bell", CrystalObject = "Metadata/MiscellaneousObjects/FrostWall/OrbOfIce";
    /// <summary>ActionTypes' HASH16 of TempestBell and SpectralBells.</summary>
    public const ushort BellAction = 60883, SpectralBellsAction = 44240;
    public const double BellShatterSeconds = 0.15, CrystalShatterSeconds = 1;

    private const string HollowFocusEffect = "HollowFocusPlayer", SpectralBellObject = "Metadata/Effects/Spells/monk_spectral_bells/spectral_bell";
    private double _nextBell = double.NaN;

    // From one of its bells to the next.
    private double BellSeconds(AttackUse use) => use.Value(0, "base_cooldown_modifiable_repeat_interval_ms") / 1000.0
        / Math.Max(0.01, 1 + (PlayerCooldownRecovery() + use.Modifiers.Stat("base_cooldown_speed_+%")) / 100.0);

    private void HollowFocusTick(double now)
    {
        if (!HitDebuffs || !PersistentOn(HollowFocusEffect) || HeraldUse(HollowFocusEffect, now) is not { } use)
        {
            _nextBell = double.NaN;
            foreach (var o in _standing.Where(o => o.Spectral).ToList()) RemoveStanding(o);
            return;
        }
        double every = BellSeconds(use);
        var player = Walk.Cell(now);
        double recall = AreaCells(use.Value(0, "bell_distance_limit_for_recall"));
        foreach (var o in _standing.Where(o => o.Spectral && Distance(o.Cell, player) > recall).ToList()) RemoveStanding(o);
        if (every <= 0) return;
        if (double.IsNaN(_nextBell)) _nextBell = now + every;
        if (now < _nextBell) return;
        _nextBell = now + every;
        double radius = AreaCells(use.Value(0, "active_skill_base_secondary_area_of_effect_radius"), use.Modifiers.RadiusMultiplier);
        var cell = player;
        for (int n = 0; n < 20; n++)
        {
            double angle = DebuffRandom.NextDouble() * 2 * Math.PI, far = radius * Math.Sqrt(DebuffRandom.NextDouble());
            var at = ((int)(player.X + far * Math.Cos(angle)), (int)(player.Y + far * Math.Sin(angle)));
            if (_playerWalkable?.Invoke(at.Item1, at.Item2) == false) continue;
            cell = at;
            break;
        }
        var bells = _standing.Where(o => o.Spectral).ToList();
        foreach (var o in bells.Take(bells.Count - Math.Max(1, use.Value(0, "spectral_bells_maximum_active_bells")) + 1)) RemoveStanding(o);
        double seconds = use.Value(0, "base_secondary_skill_effect_duration") / 1000.0 * use.Modifiers.DurationMultiplier;
        _standing.Add(new(use, cell, now + seconds, true, use.Value(0, BellHits))
            { Spectral = true, Id = PlaceSkillObject(SpectralBellObject, cell, now, owner: PlayerId) });
        FollowBell(_standing[^1]);
    }

    // A spell's area hit rings the bells as an attack's does ("Your Hits", "can be Hit by your skills"); it puts no ailment on them yet.
    private IEnumerable<byte[]> SpellHitsBells((int X, int Y) centre, double radius, double now)
    {
        var sent = new List<byte[]>();
        foreach (var o in _standing.Where(o => o.Bell && Distance(o.Cell, centre) <= radius + o.Size).ToList())
            if (_standing.Contains(o)) sent.AddRange(StrikeStanding(o, 0, 0, now));
        return sent;
    }

    private void StandingTick(double now)
    {
        HollowFocusTick(now);
        ComboRecordsTick();
        _iceClock = now;
        FrostWallTick(now);
        DropWall(o => now >= o.Until);
        _stormMessages.AddRange(MonstersBreakWall(now));
        RecallAnvils(now);
        foreach (var o in _standing.Where(o => now >= o.Until).ToList()) RemoveStanding(o);
        _stormMessages.AddRange(MonstersBreakIce(now));
        // A bell farther away than its bell_distance_limit_for_recall goes, as Hollow Focus' do (no text says it; its type has the state "recalled").
        var player = Walk.Cell(now);
        foreach (var o in _standing.Where(o => o.Bell && !o.Spectral && Distance(o.Cell, player) > AreaCells(o.Use.Value(2, "bell_distance_limit_for_recall"))).ToList()) ShatterStanding(o, now);
    }

    // A hit of the player's that covers an area (`line`: along it) reaches the objects in it.
    private IEnumerable<byte[]> HitStanding(AttackUse? use, int set, int minimum, int maximum, (double X, double Y) from, Func<(int X, int Y), double, bool> covers, bool projectile, double now)
    {
        foreach (var m in DetonatePlannedTraps(use?.Gem, covers, now)) yield return m;
        if (use?.Gem.Is("Slam") == true) foreach (var m in ShatterWall(covers, now, "slam", use.Sequence)) yield return m;
        if (maximum <= 0) yield break;
        if (!projectile) foreach (var m in HitThrown(use, covers, now)) yield return m;
        foreach (var m in HitIceWall(covers, () => Roll((minimum, Math.Max(minimum, maximum))), now, ShattersIce(use),
            cell => AttackPushesIce(use, 0, cell, Walk.Cell(now)))) yield return m;
        if (_standing.Count == 0) yield break;
        foreach (var o in _standing.ToList())
        {
            if (!_standing.Contains(o) || use is null && !o.Spectral || (o.Bell || o.Anvil) && (projectile || use?.Has(0, "cannot_damage_bell_or_anvil") == true) || !covers(o.Cell, o.Size)) continue;
            foreach (var m in o.Anvil ? StrikeAnvil(o, use!, set, minimum, maximum, now) : StrikeStandingBy(o, minimum, maximum, now, use, set, from)) yield return m;
        }
    }

    private IEnumerable<byte[]> StrikeStanding(StandingObject o, int minimum, int maximum, double now) => StrikeStandingBy(o, minimum, maximum, now, null, 0, default);

    // `by`: the attack whose hit it is, from where.
    private IEnumerable<byte[]> StrikeStandingBy(StandingObject o, int minimum, int maximum, double now, AttackUse? by, int set, (double X, double Y) from)
    {
        if (o.Bell)
        {
            int Shockwave = o.Spectral ? 1 : 2;
            if (by is not null && !o.Spectral) AilBell(o, by, set, minimum, maximum, now);
            var hit = HitBell(o, by, set, by is null ? null : from);
            if (now < o.Ready) return hit;
            o.Ready = now + o.Use.Value(Shockwave, "bell_shockwave_cooldown_ms") / 1000.0;
            // "Hits with this weapon do not count towards the number of Hits Bells take to destroy".
            if (StrikingHandLocal("local_weapon_hits_do_not_decrement_bell_hit_count_and_cannot_kill_bells") == 0 && --o.Left <= 0) ShatterStanding(o, now);
            // The damage of the player as he is now, as a herald's.
            var use = o.Spectral && HeraldUse(HollowFocusEffect, now) is { } fresh ? fresh : o.Use;
            if (o.Spectral && by is not null) hit = hit.Concat(AfterSpectralBell(o, by, set, now));
            if (o.Spectral) return hit.Concat(AttackArea(use, Shockwave, o.Cell, SetRadius(o.Use, Shockwave), now));
            var (wave, radius) = BellWave(o, (int)(o.Full - o.Left), by is null ? 0 : BellKnock(o, by, set, from), now);
            return hit.Concat(AttackArea(wave, Shockwave, o.Cell, radius, now));
        }
        if (by is not null && ShattersCrystals(by, set)) return BreakCrystal(o, true, now);
        double lost = Math.Min(o.Left, DebuffRandom.Next(minimum, Math.Max(minimum, maximum) + 1));
        o.Left -= lost;
        var sent = SplinterIce(o, lost, now).ToList();
        if (o.Left > 0) return sent;
        sent.AddRange(BreakCrystal(o, false, now));
        return sent;
    }
}
