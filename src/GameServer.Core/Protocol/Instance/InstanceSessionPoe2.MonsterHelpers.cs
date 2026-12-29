using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The invisible helpers of rare monsters' modifiers (<see cref="Poe2ModHelper"/>; PORTING-POE2.md, "The helper of a rare monster's modifier").
/// A helper is an object of its own that nothing in the client ties to the rare: the server creates it where the rare is, moves it there
/// before each use, and removes it. It is in no list of monsters: it has no AI, takes no hit and is nobody's target.
/// <para>Ours, as the monsters' AI files are not in the client: it comes when the rare fights the player within its aggro range, first
/// acts one cooldown later, and then after each cooldown. It goes when the rare or the player dies, or the player is out of that range;
/// with the area it needs nothing: a session is one entry, and sends nothing once the player leaves.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>From a beacon's beam to its blast (seconds): the beam art's own "contact" (charges_ritual/fire_beam.ao). Inferred: the
    /// client's TriggerBeam code reads no such time.</summary>
    public const double BeaconBeamSeconds = 0.954;

    private sealed class ModHelper
    {
        public required uint Id;
        public required int Rare;
        public required Poe2ModHelper Kind;
        public (int X, int Y) At;
        public bool Gone;
        public MonsterObjectPoe2? Look;     // of one that announces what it does
        public double ReadyAt;      // of one that waits for a hit
    }

    // By the rare's index. A monster without helpers is never in it.
    private readonly Dictionary<int, ModHelper[]> _modHelpers = [];

    /// <summary>How many helpers are in the world (tests).</summary>
    public int ModHelperCount { get { lock (_lock) return _modHelpers.Values.Sum(h => h.Length); } }

    // At each decision of a rare that has noticed the player.
    private IEnumerable<byte[]> ModHelpersFollow(int i, double toPlayer, double now)
    {
        if (!Poe2ModHelper.Enabled || _monsters[i].Helpers.Count == 0) return [];
        bool fights = _playerLife > 0 && toPlayer <= (_monsters[i].Variety?.MaxAgroRange ?? 0);
        if (fights == _modHelpers.ContainsKey(i)) return [];
        return fights ? ModHelpersCome(i, now) : ModHelpersGo(i);
    }

    private List<byte[]> ModHelpersCome(int i, double now)
    {
        var at = MonsterCell(i, now);
        var sent = new List<byte[]>();
        var helpers = new List<ModHelper>();
        foreach (var kind in _monsters[i].Helpers)
        {
            var type = kind.Monster;
            var h = new ModHelper { Id = NewObjectId(), Rare = i, Kind = kind, At = at };
            helpers.Add(h);
            if (_registeredTypes.Add((type.Row, type.Level))) sent.Add(InstanceProtocolPoe2.MonsterTypes([(type.Row, type.Level)]));
            var obj = type.Object with { GridX = at.X, GridY = at.Y, Team = _monsters[i].Object.Team };
            // The client draws the ring on the helper's owner (ManaSiphonerDaemon.ot: owner.AddEffectPack): without one none was seen (2026-12-27).
            if (kind.Ring is not null) obj = obj.WithState("donut", 1) with { Owner = MonsterId(i) };
            if (MonsterWarnings && kind.Pulses is { GrowSeconds: > 0 } && obj.State("epk") is not null) h.Look = obj = obj with { Owner = MonsterId(i) };
            sent.Add(InstanceProtocolPoe2.CreateObject(h.Id, InstanceEntities.ObjectTypeHash(type.TypePath), obj.Blob()));
            sent.Add(InstanceSkillsPoe2.WeaponRecords(h.Id, obj.MainHandType, obj.OffHandType));
            if (kind.Clones is null) Schedule(now + kind.CooldownSeconds, t => HelperFires(h, t));
            if (kind.Orbs is not null) Schedule(now + HelperStep, t => HelperKeepsUp(h, t));
        }
        _modHelpers[i] = [.. helpers];
        foreach (var h in helpers) if (h.Kind.Ring is not null) sent.AddRange(RingHolds(now));
        return sent;
    }

    // The rare died or lost the player: nothing of what it had begun goes on.
    private List<byte[]> ModHelpersGo(int i)
    {
        if (!_modHelpers.Remove(i, out var helpers)) return [];
        var sent = new List<byte[]>(helpers.Length);
        foreach (var h in helpers)
        {
            h.Gone = true;
            sent.Add(InstanceProtocolPoe2.RemoveObject(h.Id));
        }
        if (_siphon is not null) sent.AddRange(RingHolds(observationTime));
        return sent;
    }

    // The player died: all of them.
    private List<byte[]> ModHelpersGo() => _modHelpers.Count == 0 ? [] : [.. _modHelpers.Keys.ToList().SelectMany(ModHelpersGo)];

    private List<byte[]> HelperFires(ModHelper h, double now)
    {
        if (h.Gone || !MonsterAlive(h.Rare)) return [];
        Schedule(now + h.Kind.CooldownSeconds, t => HelperFires(h, t));
        if (h.Kind.Ring is not null) return RingFollows(h, now);
        if (h.Kind.Pulses is { } pulse) return HelperPulses(h, pulse, now);
        if (h.Kind.Orbs is { } orbs) return HelperOrbs(h, orbs, now);
        if (h.Kind.Fires is not { } b) return HelperBursts(h, h.Kind.Bursts!, now);
        var at = MonsterCell(h.Rare, now);
        var player = Walk.Cell(now);
        var sent = new List<byte[]>();
        if (at != h.At) sent.Add(InstanceMovementPoe2.Teleport(h.Id, at.X, at.Y));
        h.At = at;
        ushort sequence = NextActionSequence(h.Id);
        double contact = ClockedSwing(h.Kind.Monster, b.TriggerKey, at, player, b.CastMs, false, sequence)?.ContactSeconds ?? b.CastMs / 1000.0 * ContactPoint;
        var run = new GeometryTriggerRun(b.Trigger, at, player, (player.X - at.X, player.Y - at.Y), _random);
        for (int w = 0; w < b.Trigger.Waves; w++)
            foreach (var point in run.Wave(w, q => StraightWay(run.Origin, q)))
                Schedule(now + contact + b.Trigger.WaveSeconds(w) + b.Trigger.DelayMs / 1000.0, t => b switch
                {
                    { Plant: { } plant } => HelperPlants(h, plant, point, t),
                    { Strike: { BeamId: { } beam } } => BeaconBeam(h, beam, point, t),
                    _ => HelperBlast(h, point, t),
                });
        sent.Add(InstanceSkillsPoe2.ActionStarted(h.Id, at.X, at.Y, player.X, player.Y, b.TriggerId, MonsterActionFlags, null, sequence));
        return sent;
    }

    // Ours, as for the monsters that have the skill themselves: only when a corpse lies so near the player that its explosion reaches him, and at the nearest.
    private List<byte[]> HelperBursts(ModHelper h, MonsterMove move, double now)
    {
        var at = MonsterCell(h.Rare, now);
        if (CorpseNear(Walk.Cell(now), at, move.MaxCells, move.Corpses!, now) is not int corpse) return [];
        var sent = new List<byte[]>();
        if (at != h.At) sent.Add(InstanceMovementPoe2.Teleport(h.Id, at.X, at.Y));
        h.At = at;
        ushort sequence = NextActionSequence(h.Id);
        var aim = CorpseCell(corpse, now);
        double contact = ClockedSwing(h.Kind.Monster, move.Animation, at, aim, (int)Math.Round(move.ActionSeconds * 1000), false, sequence)?.ContactSeconds ?? move.DelaySeconds;
        Schedule(now + contact, t =>
        {
            if (!h.Gone) CorpsesExplode(h.Rare, move.Corpses!, aim, move.Damage, t, move.HitEffect, h);
            return [];
        });
        sent.Add(InstanceSkillsPoe2.ActionStarted(h.Id, at.X, at.Y, aim.X, aim.Y, move.SkillId, MonsterActionFlags, null, sequence));
        return sent;
    }

    // Each monster under an immunity and the rare it is from.
    private readonly Dictionary<int, int> _immuneFrom = [];

    /// <summary>Whether the i-th monster takes no damage: the buff is on it and the rare it is from lives.</summary>
    internal bool MonsterImmune(int i, double now) => _immuneFrom.Count > 0 && _immuneFrom.TryGetValue(i, out int rare) && MonsterAlive(rare)
        && HasBuff(MonsterId(i), Poe2ModHelper.ImmuneBuff, now);

    private List<byte[]> HelperPulses(ModHelper h, Poe2ModHelper.PulsePart pulse, double now)
    {
        var at = MonsterCell(h.Rare, now);
        var sent = new List<byte[]>();
        if (at != h.At) sent.Add(InstanceMovementPoe2.Teleport(h.Id, at.X, at.Y));
        h.At = at;
        ushort sequence = NextActionSequence(h.Id);
        double contact = ClockedSwing(h.Kind.Monster, pulse.Key, at, at, pulse.CastMs, false, sequence)?.ContactSeconds ?? pulse.CastMs / 1000.0 * ContactPoint;
        if (h.Look is { } look)
        {
            var on = look.WithState("epk", 1);
            sent.Add(InstanceProgressionPoe2.ComponentUpdate(h.Id, (byte)on.ComponentIndex("StateMachine"), on.StateMachineData()));
            Schedule(now + contact, _ => h.Gone ? [] : [EndWarning(h.Id, look)]);
        }
        if (pulse.GrowSeconds > 0) HelperWave(h, pulse, at, now + contact);
        else Schedule(now + contact + pulse.DelaySeconds, t =>
        {
            if (h.Gone || !MonsterAlive(h.Rare)) return [];
            var given = new List<byte[]>();
            uint owner = MonsterId(h.Rare);
            var team = _monsters[h.Rare].Object.Team;
            for (int j = 0; j < _monsters.Count; j++)
            {
                if (!MonsterAlive(j) || IsAway(j) || _monsters[j].Object.Team != team || _daemons.Contains(j) || MonsterModStat(j, Poe2ModHelper.PulseOwnerStat) != 0
                    || Distance(MonsterCell(j, t), at) > pulse.RadiusCells) continue;
                _immuneFrom[j] = h.Rare;
                given.AddRange(ApplyBuff(MonsterId(j), Poe2ModHelper.ImmuneBuff, pulse.ImmuneSeconds, t, sourceId: owner));
                if (pulse.RegenPercentPerMinute > 0) given.AddRange(MonsterRegains(j, pulse.RegenPercentPerMinute, pulse.RegenSeconds, owner, t));
            }
            return given;
        });
        sent.Add(InstanceSkillsPoe2.ActionStarted(h.Id, at.X, at.Y, at.X, at.Y, pulse.SkillId, MonsterActionFlags, null, sequence));
        return sent;
    }

    // A wave from where the helper stood: each ally but the rare itself, and the player, once, when it has come that far.
    private void HelperWave(ModHelper h, Poe2ModHelper.PulsePart pulse, (int X, int Y) at, double start)
    {
        Schedule(start, t => h.Gone ? [] : [.. pulse.Triggers.Select(id => InstanceSkillsPoe2.TriggeredAction(h.Id, id, NextActionSequence(h.Id), at.X, at.Y, TriggeredPartFlags))]);
        var taken = new HashSet<int>();
        bool player = false;
        int steps = (int)Math.Ceiling(pulse.GrowSeconds / Poe2ModHelper.WaveStepSeconds);
        for (int k = 1; k <= steps; k++)
        {
            double into = Math.Min(pulse.GrowSeconds, k * Poe2ModHelper.WaveStepSeconds), reach = pulse.RadiusCells * into / pulse.GrowSeconds;
            Schedule(start + into, t =>
            {
                if (h.Gone || !MonsterAlive(h.Rare)) return [];
                var given = new List<byte[]>();
                uint owner = MonsterId(h.Rare);
                var team = _monsters[h.Rare].Object.Team;
                for (int j = 0; j < _monsters.Count; j++)
                {
                    if (j == h.Rare || taken.Contains(j) || !MonsterAlive(j) || IsAway(j) || _monsters[j].Object.Team != team || _daemons.Contains(j)
                        || Distance(MonsterCell(j, t), at) > reach) continue;
                    taken.Add(j);
                    var (percent, seconds) = pulse.UniqueRegen is { } unique && _monsters[j].Object.Rarity == MonsterRarity.Unique ? unique
                        : (pulse.RegenPercentPerMinute, pulse.RegenSeconds);
                    given.AddRange(MonsterRegains(j, percent, seconds, owner, t));
                }
                if (!player && _playerLife > 0 && Distance(Walk.Cell(t), at) <= reach)
                {
                    player = true;
                    given.AddRange(ApplyBuff(PlayerId, Poe2ModHelper.RecoveryDebuff, pulse.PlayerDebuffSeconds, t, sourceId: owner));
                    ForgetCombatStats();
                }
                return given;
            });
        }
    }

    // The player's life_and_energy_shield_recovery_rate_+% from a helper's Healing Nova. A monster without a helper casts it himself with the
    // same buff, and NovaModifiers counts that one.
    private int RecoveryDebuffed(double now) => Poe2ModHelper.Enabled && _spores == 0 && HasBuff(PlayerId, Poe2ModHelper.RecoveryDebuff, now) ? Poe2ModHelper.RecoveryDebuffPercent : 0;

    // The regeneration buff and what it gives, twice a second, while it is on. The buff is one, and put on again it is the last one's (ApplyBuff):
    // so is its rate (ours: what the game does with two of different strength is not known). The steps are one row for a monster, however often.
    private const double RegainStep = 0.5;
    private readonly Dictionary<int, int> _regains = [];      // percent a minute, while a step is due
    private List<byte[]> MonsterRegains(int i, int percentPerMinute, double seconds, uint owner, double now)
    {
        bool running = _regains.ContainsKey(i);
        _regains[i] = percentPerMinute;
        List<byte[]> sent = [.. ApplyBuff(MonsterId(i), Poe2ModHelper.RegenBuff, seconds, now, sourceId: owner)];
        IEnumerable<byte[]> Step(double t)
        {
            if (!MonsterAlive(i) || _neverRecovers.Contains(i) || !HasBuff(MonsterId(i), Poe2ModHelper.RegenBuff, t))
            {
                _regains.Remove(i);
                return [];
            }
            Schedule(t + RegainStep, Step);
            // The same restrictions as MonsterRegenTick, including debuffs applied after the pulse.
            int most = SpellMaximumLife(i), was = _monsterLife[i];
            double gained = most * (double)_regains[i] / 100 / 60 * RegainStep * RegenerationFactor(i, t) * StolenRecoveryRate(i, t);
            _monsterLife[i] = Math.Max(was, Math.Min(StolenRecoveryLimit(i, most, t), was + (int)Math.Round(gained)));
            return _monsterLife[i] == was ? [] : [InstanceCombatPoe2.LifeUpdate(MonsterId(i), _monsterLife[i])];
        }
        if (!running) Schedule(now + RegainStep / 2, Step);
        return sent;
    }

    // The rare is dead: the client takes the buff away itself (RemoveOnOwnerDeath); ours goes with it.
    private List<byte[]> ImmunityEnds(int rare)
    {
        if (_immuneFrom.Count == 0) return [];
        var sent = new List<byte[]>();
        foreach (int j in _immuneFrom.Where(p => p.Value == rare).Select(p => p.Key).ToList())
        {
            _immuneFrom.Remove(j);
            sent.AddRange(RemoveBuff(MonsterId(j), Poe2ModHelper.ImmuneBuff));
        }
        return sent;
    }

    private List<byte[]> BeaconBeam(ModHelper h, uint beam, (int X, int Y) point, double now)
    {
        if (h.Gone) return [];
        Schedule(now + BeaconBeamSeconds, t => HelperBlast(h, point, t));
        return [InstanceSkillsPoe2.TriggeredAction(h.Id, beam, NextActionSequence(h.Id), point.X, point.Y, TriggeredPartFlags)];
    }

    private List<byte[]> HelperBlast(ModHelper h, (int X, int Y) point, double now)
    {
        if (h.Gone) return [];
        if (h.Kind.Fires?.Strike is not { } b) return [];
        if (b.Shape.Place(h.At, point) is { } cast)
        {
            bool done = false;
            foreach (var (seconds, band) in Poe2GeometryAttack.Steps(cast, 1))
                Schedule(now + seconds, t =>
                {
                    var p = Walk.Cell(t);
                    if (done || h.Gone || _playerLife <= 0 || !Poe2GeometryAttack.Contains(cast, p, Poe2ClientReach.Player.TargetingSize, band)) return [];
                    done = true;
                    byte angle = InstanceSkillsPoe2.HitAngle(p.X - point.X, p.Y - point.Y);
                    return HitOnPlayer(InstanceSkillsPoe2.ActionHit(h.Id, PlayerId, MonsterShotHitFlags, angle, sequence: null),
                        DamagePlayer(KitAttack(h.Rare, b.Damage, effect: b.Blast), t, h.Rare, avoidable: false));
                });
        }
        return [InstanceSkillsPoe2.TriggeredAction(h.Id, b.BlastId, NextActionSequence(h.Id), point.X, point.Y, TriggeredPartFlags)];
    }

    // The object grows where the trigger set it, and becomes its monster when its clip ends (ours, as the Brambleghast's: Bosses/BossesAct1.cs).
    private List<byte[]> HelperPlants(ModHelper h, Poe2ModHelper.PlantPart plant, (int X, int Y) point, double now)
    {
        if (h.Gone || plant.Object.Objects[0].ClipMs is not { } length || KitSpawnedObject(plant.Object, point, now) is not { } create) return [];
        Schedule(now + length / 1000.0, t => h.Gone ? [] : PlantStands(plant.Variety, point, t));
        return [create];
    }

    // A hit on a rare with a Lightning Mirage: a clone where the rare stands (ours). It is no target and takes no damage
    // (LightningClone.ot), goes to the player, casts once and is gone.
    private IEnumerable<byte[]> MirageOfHit(int i, double now)
    {
        if (!Poe2ModHelper.Enabled || !_modHelpers.TryGetValue(i, out var helpers) || !MonsterAlive(i)) yield break;
        foreach (var h in helpers)
        {
            if (h.Kind.Clones is not { } clones || now < h.ReadyAt) continue;
            int k = -1;
            for (int n = 0; n < _monsters.Count && k < 0; n++)
                if (_dormant[n] && _monsters[n].Kit is { Moves: [{ EndsIt: true } only] } && only.Effect == clones.Skill) k = n;
            if (k < 0) continue;
            h.ReadyAt = now + clones.CooldownSeconds;
            _summoned.Add(k);
            _noRewards.Add(k);
            foreach (var m in WakeDormant(k, StandingCell(k, MonsterCell(i, now), now), now, emerge: false)) yield return m;
            _daemons.Add(k);
            double until = _mirages[k] = now + clones.Seconds;
            Schedule(until, t => _mirages.GetValueOrDefault(k) == until ? MirageGoes(k, t) : []);
        }
    }

    // The ring goes with its rare.
    private List<byte[]> RingFollows(ModHelper h, double now)
    {
        var at = MonsterCell(h.Rare, now);
        var sent = new List<byte[]>();
        if (at != h.At) sent.Add(InstanceMovementPoe2.Teleport(h.Id, at.X, at.Y));
        h.At = at;
        sent.AddRange(RingHolds(now));
        return sent;
    }

    // The ring the player stands in, or null.
    private Poe2ModHelper.RingPart? _siphon;
    private double _siphonFraction;

    // Puts the debuff on as the player comes into a ring and takes it off as he leaves the last. Ours: two rings do not
    // add up, the strongest counts.
    private List<byte[]> RingHolds(double now)
    {
        var at = Walk.Cell(now);
        var ring = _playerLife <= 0 ? null : _modHelpers.Values.SelectMany(x => x)
            .Where(h => !h.Gone && h.Kind.Ring is { } r && Distance(at, h.At) is var d && d >= r.InnerCells && d <= r.OuterCells)
            .Select(h => h.Kind.Ring!).MaxBy(r => r.DamagePerSecond);
        if (ring == _siphon) return [];
        var sent = new List<byte[]>();
        if (_siphon is not null)
        {
            _playerDots.RemoveAll(d => d.Kind == Poe2ModHelper.RingPart.Buff);
            sent.AddRange(RemoveBuff(PlayerId, Poe2ModHelper.RingPart.Buff));
        }
        (_siphon, _siphonFraction) = (ring, 0);
        if (ring is not null) sent.AddRange(AddPlayerDot(Poe2ModHelper.RingPart.Buff, ring.DamagePerSecond, RingSeconds, stacks: false, Poe2ModHelper.RingPart.Buff, now));
        return sent;
    }

    // As long as the player can stay in it: the ring itself takes it off.
    private const double RingSeconds = 3600;

    // The mana the ring takes since the last tick.
    private IEnumerable<byte[]> SiphonMana(double seconds)
    {
        _manaFraction = 0;
        _siphonFraction += _maximumMana * _siphon!.ManaPercentPerMinute / 100 / 60 * seconds;
        int less = Math.Min(_playerMana, (int)_siphonFraction);
        _siphonFraction -= (int)_siphonFraction;
        if (less <= 0) return [];
        _playerMana -= less;
        return [InstanceCombatPoe2.LifeUpdate(PlayerId, _playerMana, InstanceCombatPoe2.ManaPool)];
    }

    // The clones in the world, with when each ends.
    private readonly Dictionary<int, double> _mirages = [];

    private IEnumerable<byte[]> MirageGoes(int k, double now) => _mirages.Remove(k) ? ReleaseDaemon(k, now) : [];

    // One kept back, or one that is dead and goes again; none when all are alive.
    private List<byte[]> PlantStands(string variety, (int X, int Y) point, double now)
    {
        int free = -1;
        for (int k = 0; k < _monsters.Count && free < 0; k++)
            if (_monsterLife[k] <= 0 && (_dormant[k] || _summoned.Contains(k)) && string.Equals(_monsters[k].VarietyId, variety, StringComparison.OrdinalIgnoreCase)) free = k;
        if (free < 0) return [];
        var sent = new List<byte[]>();
        if (!_dormant[free])
        {
            ForgetMonster(free);
            _dormant[free] = true;
            sent.Add(InstanceProtocolPoe2.RemoveObject(MonsterId(free)));
        }
        _summoned.Add(free);
        _noRewards.Add(free);       // its type's set_monster_no_drops_or_experience
        sent.AddRange(WakeDormant(free, StandingCell(free, point, now), now));
        return sent;
    }
}
