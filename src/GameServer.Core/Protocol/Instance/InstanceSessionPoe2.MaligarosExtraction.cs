using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Maligaro's Extraction (build 27491293), the skill of the arm that Maligaro's Perfection gives: "extend your arm and rip the
/// Impales from targets in front of you … Releasing the Skill fires the shards". Read from the client's action (0x141f74390):
/// <list type="bullet">
/// <item>Each use time it picks up to blade_vortex_number_of_extractions_per_use_time of the impaled targets within its radius at
/// random, the living before the corpses (0x141f74880, 0x141f75300: buff impaled_debuff), each 0 to 0.2 seconds later, until
/// number_of_allowed_maligaros_perfection_stacks. A living one is hit, which extracts; from a corpse it takes as many.</item>
/// <item>Let go, the blades leave in random order within 0.2 seconds, spread over 36 degrees round the aim (0x141f75a10,
/// maligaros_perfection.geal). One that has not reached the arm yet, at 300 a second, is lost.</item>
/// <item>A blade deals more for each additional Impale it was made from, and more of what those were: spectral, electrified, or
/// out of a poisoned target.</item>
/// </list>
/// Inferred: the 300 are cells, as the file's cone_distance is; a hit with each of two weapons makes a blade each.
/// Open for the lab: what the client expects to be told of each blade.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    internal const string ExtractionEffect = "MaligarosPerfectionPlayer";
    private const double ExtractionDelay = 0.2, BladesFireSeconds = 0.2, BladeArmingSpeed = 300, BladeConeDegrees = 18;

    /// <summary>What the Impales a blade was made from give it.</summary>
    internal sealed record ImpaleBlade(bool Poisons, int PoisonMore, bool Electrocutes)
    {
        public bool Flag(string flag) => flag switch
        {
            "global_poison_on_hit" => Poisons, "base_lightning_damage_can_electrocute" => Electrocutes, _ => false,
        };
    }

    private sealed class ExtractionChannel(uint skill, double start)
    {
        public uint Skill => skill;
        public double Start => start;
        public int Extracted;
        public readonly List<(ImpaleExtraction Of, double Armed)> Blades = [];
    }

    private ExtractionChannel? _extraction;

    /// <summary>The blades that Maligaro's Extraction holds now.</summary>
    public int ExtractedBlades { get { lock (_lock) return _extraction?.Blades.Count ?? 0; } }

    private static void RegisterExtraction(SkillRegistryPoe2 registry) => registry.Add(ExtractionEffect,
        new((s, cast) => s.Extract(cast)) { Echo = false, WhileMoving = true, Release = (s, cast) => s.FireBlades(cast) });

    // One action in the client for the whole channel (as Cyclone's), and a pulse at the end of each use time.
    private IEnumerable<byte[]> Extract(SkillCastPoe2 cast)
    {
        var sent = new List<byte[]>();
        if (!cast.Repeat || _extraction is null)
        {
            _extraction = new(cast.SkillId, cast.Start);
            var aim = cast.AimCell;
            sent.Add(StartPlayerAction(cast.From.X, cast.From.Y, aim.X, aim.Y, cast.SkillId, cast.Flags, cast.Monster is null ? null : cast.Target));
        }
        else if (_playerAction is { } action && action.SkillId == cast.SkillId && _paceOpen)
            _playerAction = action with { End = cast.Start + cast.Seconds };
        var channel = _extraction;
        Schedule(cast.Start + cast.Seconds, t => Extracting(channel) ? ExtractionPulse(channel, t) : []);
        return sent;
    }

    // Not left to CancelAttack, which each further use time of the channel runs too.
    private bool Extracting(ExtractionChannel channel) => ReferenceEquals(channel, _extraction) && _held?.SkillId == channel.Skill;

    private List<byte[]> ExtractionPulse(ExtractionChannel channel, double now)
    {
        if (GemOf(channel.Skill) is not { } g || TriggeredUse(channel.Skill, g.Gem, now) is not { } use) return [];
        int left = use.Value(0, "number_of_allowed_maligaros_perfection_stacks") - channel.Extracted;
        double radius = AreaCells(use.Value(0, "active_skill_base_area_of_effect_radius")) * use.Modifiers.RadiusMultiplier;
        var at = Walk.Cell(now);
        var impaled = Enumerable.Range(0, _monsters.Count).Where(i => MonsterImpalesLocked(i, now) > 0 && Distance(CorpseCell(i, now), at) <= radius + MonsterBody(i).TargetingSize
            && (MonsterTargetable(i, now) || !MonsterAlive(i) && UsableCorpse(i))).ToList();
        // Evenly at random, the living before the corpses. The client counts what each was taken within a second (0x141f75300), but its
        // weight (0x141f74d50) is lerp(W, 1, count / largest count) cut to a whole number and to at most 1: 1 for every target. W is the
        // skill's parameter 0x6c8787ef, not read; below 1 the first pulse would have no target at all.
        var picked = impaled.OrderBy(i => MonsterAlive(i) ? 0 : 1).ThenBy(_ => _random.Next())
            .Take(Math.Min(left, use.Value(0, "blade_vortex_number_of_extractions_per_use_time") + use.Modifiers.Stat("blade_vortex_number_of_extractions_per_use_time")));
        foreach (int i in picked)
        {
            channel.Extracted++;
            Schedule(now + _random.NextDouble() * ExtractionDelay, t => Extracting(channel) ? ExtractFrom(channel, use, i, t) : []);
        }
        return [];
    }

    private int MonsterImpalesLocked(int i, double now) => _impales.TryGetValue(i, out var on) ? on.Count(x => now < x.Until) : 0;

    private List<byte[]> ExtractFrom(ExtractionChannel channel, AttackUse use, int i, double now)
    {
        var sent = new List<byte[]>();
        var at = Walk.Cell(now);
        _extractions.Clear();
        if (MonsterAlive(i))
        {
            var (low, high) = use.Damage(0);
            sent.AddRange(HitMonster(i, low, high, 0, at, false, now, use, 0));
        }
        else
        {
            var stat = ImpaleStats(channel.Skill, now);
            TakeImpales(i, 1 + Math.Max(0, stat("extract_up_to_X_additional_impale_stacks_on_hit")), channel.Skill, now, sent);
        }
        double armed = now + Distance(CorpseCell(i, now), at) / BladeArmingSpeed;
        channel.Blades.AddRange(_extractions.Select(e => (e, armed)));
        _extractions.Clear();
        return sent;
    }

    // The button let go.
    private IEnumerable<byte[]> FireBlades(SkillCastPoe2 cast)
    {
        if (_extraction is not { } channel) return [];
        double now = cast.Now;
        _extraction = null;
        var sent = new List<byte[]>();
        if (_paceOpen) EndPace(now);
        sent.Add(InstanceSkillsPoe2.FinishChannel(PlayerId, _clientSequence));
        if (GemOf(channel.Skill) is not { } g) return sent;
        var blades = channel.Blades.OrderBy(_ => _random.Next()).ToList();
        for (int k = 0; k < blades.Count; k++)
        {
            var (of, armed) = blades[k];
            double at = now + k * BladesFireSeconds / blades.Count;
            if (at < armed) continue;
            double turn = Math.Truncate(-BladeConeDegrees + 2 * BladeConeDegrees * (k + 1) / blades.Count) * Math.PI / 180;
            ScheduleAction(at, t => FireBlade(channel.Skill, g.Gem, of, cast.AimCell, turn, t));
        }
        return sent;
    }

    // What a blade has of the Impale it was made from, here and in Blade Vortex: both have it in their second stat set.
    private static AttackUse OfImpale(AttackUse u, ImpaleExtraction of) => u with
    {
        ChaosGain = u.ChaosGain + (of.Spectral ? u.Value(1, "blade_vortex_spectral_blades_gain_damage_%_as_chaos") : 0),
        LightningGain = of.Electrified ? u.Value(1, "blade_vortex_electified_blades_gain_damage_%_as_lightning") : 0,
        Blade = new(of.Poisoned, of.Poisoned ? u.Value(1, "blade_vortex_poisoned_blades_have_poison_effect_+%_final") : 0, of.Electrified),
    };

    private void FireBlade(uint skill, Poe2Gems.Gem gem, ImpaleExtraction of, (int X, int Y) aim, double turn, double now)
    {
        const int Shard = 1;
        if (_playerLife <= 0 || TriggeredUse(skill, gem, now, with: u => OfImpale(u, of)) is not { } plain) return;
        double more = 1 + (of.Count - 1) * plain.Value(Shard, "blade_vortex_damage_+%_final_per_additional_impale_extracted") / 100.0;
        var use = more == 1 ? plain : Weaker(plain, more) with { More = plain.More * more };
        var from = Walk.Cell(now);
        double angle = Math.Atan2(aim.Y - from.Y, aim.X - from.X) + turn;
        var (min, max) = use.Damage(Shard);
        var continuation = AttackContinuation(use, new Poe2Gems.Hit(0, 0, 1, 0, 0), now);
        _skillProjectiles.Add(new SkillProjectile
        {
            X = from.X, Y = from.Y, Ux = Math.Cos(angle), Uy = Math.Sin(angle), Release = now, Length = use.Flight((0, 0)).Length, FromPlayer = false, Use = use, Set = Shard,
            Minimum = min, Maximum = max, CollisionRadius = Poe2Spells.ProjectileRows.GetValueOrDefault(ExtractionEffect)?.CollisionRadius ?? Poe2Spells.BaseProjectileCollisionRadius,
            CellsPerSecond = AttackProjectileSpeed(ExtractionEffect) * SpeedFactor(use.Modifiers), Continuation = continuation, Hits = continuation?.Hits ?? new(),
        });
    }
}
