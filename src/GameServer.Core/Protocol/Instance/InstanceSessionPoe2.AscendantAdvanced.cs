using GameServer.Core.World;
using Cell = (int X, int Y);

namespace GameServer.Core.Protocol.Instance;

public sealed partial class InstanceSessionPoe2
{
    // Keep ownership separate from the skill bar. A triggered effect never becomes a button.
    private readonly Dictionary<string, AscendantGrant> _granted = [];
    private AscendantGrant? Grant(string key) => _granted.GetValueOrDefault(key);
    private bool Owns(AscendantGrant grant) => ReferenceEquals(Grant(grant.Gem.Effect.Id), grant);
    private bool IsGrantedCast(uint skill) => _ascendantGrants.ContainsKey(skill);
    private static bool AdvancedManual(string key) => key is
        "DemonFormPlayer" or "LeechBearerPlayer" or "UnboundAvatarPlayer" or "RitualSacrificePlayer" or
        "ArchonOfChayulaPlayer" or "AssassinsMarkPlayer" or "BloodstalkerPlayer" or "DominatePlayer" or
        "MomentOfVulnerabilityPlayer" or "ApocalypsePlayer" or "MetaHollowFormPlayer" or "SupportingFirePlayer";
    private static bool AdvancedAutomatic(string key) => key is
        "PyromanticPactPlayer" or "VirtuousBarrierPlayer" or "IntoTheBreachPlayer" or
        "ElementalExpressionTriggeredPlayer" or "HollowFocusPlayer" or "HollowResonancePlayer" or
        "BloodBoilPlayer" or "HeraldOfChayulaPlayer" or "AmazonTriggerElementalSurgePlayer" or
        "VividStampedePlayer" or "PrimalBountyPlayer" or "ScapegoatPlayer" or "IntoTheShadowsPlayer" or
        "ReleaseDartsPlayer" or "HonourboundBladeEmpowermentPlayer" or "AlignFatePlayer" or
        "MetaCastFireSpellOnHitPlayer" or "MetaMirageDeadeyePlayer" or "MetaDeadeyeMarksPlayer";

    private static bool AdvancedDataReady(AscendantGrant grant) => grant.Gem.Effect.Id switch
    {
        "BloodstalkerPlayer" => Part(grant, "BloodstalkerProjectilePlayer") != null,
        "ArchonOfChayulaPlayer" => Part(grant, "ArchonOfChayulaTornadoPlayer") != null,
        "HonourboundBladeEmpowermentPlayer" => Part(grant, "HonourboundBladeShockwavePlayer") != null,
        "MetaMirageDeadeyePlayer" => Part(grant, "MirageDeadeyeSpawnPlayer") != null,
        "ScapegoatPlayer" => Part(grant, "CreateShadeScapegoatPlayer") != null,
        "ApocalypsePlayer" => Part(grant, "ApocalypseFirePlayer") != null &&
            Part(grant, "ApocalypseColdPlayer") != null && Part(grant, "ApocalypseLightningPlayer") != null,
        _ => true
    };

    private sealed class AscendantState
    {
        public double Next, Until, Fraction;
        public int Count, Target = -1;
        public readonly Dictionary<int, int> Stacks = [];
        public readonly Dictionary<int, double> Timers = [];
        public readonly List<(Cell At, double Until, int Type)> Objects = [];
    }
    private readonly Dictionary<string, AscendantState> _ascendantState = [];
    private int _ascendantEpoch;
    private bool _releasingReservoir;
    private AscendantState State(AscendantGrant grant)
    {
        string key = grant.Gem.Effect.Id;
        if (!_ascendantState.TryGetValue(key, out var state)) _ascendantState[key] = state = new();
        return state;
    }

    private AscendantState? Existing(string key) => _ascendantState.GetValueOrDefault(key);
    private void ResetAdvancedRoom()
    {
        _ascendantEpoch++;
        foreach (var (key, state) in _ascendantState)
        {
            state.Objects.Clear();
            state.Timers.Clear();
            if (key != "VirtuousBarrierPlayer") state.Stacks.Clear();
            state.Target = -1;
        }
        _previousStagPosition = null;
        _shadeLife = _primalShots = 0;
        _stealthUntil = _shadeUntil = 0;
        _lastRolling = false;
    }
    private IEnumerable<int> AscendantTargets(Cell at, double radius, double now)
    {
        for (int i = 0; i < _monsters.Count; i++)
            if (MonsterAliveInWorld(i) && !BossUntargetable(i, now) && Distance(at, MonsterCell(i, now)) <= radius)
                yield return i;
    }
    private static int NodeStat(Poe2Passives.Node? node, string id, int fallback = 0) =>
        node?.Stats.FirstOrDefault(stat => stat.Id == id) is { Id: not null } s ? s.Value : fallback;
    private int GrantValue(AscendantGrant grant, string key, int fallback = 0) =>
        grant.Stat(key, NodeStat(_passiveNodes.Find(grant.Node), key, fallback));
    private static double SecondsOf(AscendantGrant grant, double fallback = 0) =>
        grant.Stat("base_skill_effect_duration", (int)(fallback * 1000)) / 1000d;
    private bool CanUseAdvanced(AscendantGrant grant, double now)
    {
        var state = State(grant);
        return grant.Gem.Effect.Id switch
        {
            "SupportingFirePlayer" => state.Next <= now,
            "LeechBearerPlayer" => state.Count > 0 && now >= state.Until,
            "UnboundAvatarPlayer" => state.Count >= grant.Stat("ailment_bearer_required_stacks_to_use") && now >= state.Until,
            "ApocalypsePlayer" or "ArchonOfChayulaPlayer" => grant.Combat.AscendantParts?.Count > 0 &&
                state.Count >= grant.Stat("active_skill_requires_X_glory") && now >= state.Until,
            "MetaHollowFormPlayer" => LinkedSkill(grant, now) != null,
            "BloodstalkerPlayer" => AscendantTargets(Walk.Cell(now), grant.Stat("active_skill_base_area_of_effect_radius"), now).Any(),
            _ => true
        };
    }

    // Child hits use the same mitigation, phase limits, trial, death and loot pipeline. They
    // cannot recursively trigger another child. Never send a projectile with an unknown id.
    private SkillCastPoe2 GrantedCast(AscendantGrant grant, Cell at, double now, AttackPoe2? weapon = null) =>
        new(grant.Id, grant.Gem.Effect.Id, new(grant.Id, 0, 0), grant.Gem, grant.Level, grant.Gem.Effect,
            grant.Combat, [], weapon, 0, null, null, at, (0, 0), now, now, 0);
    private bool StartTriggered(AscendantGrant grant, double now, List<byte[]> sent)
    {
        var cast = GrantedCast(grant, Walk.Cell(now), now);
        if (!CooldownReady(cast, now) || !SpendMana(grant.Id, out var cost)) return false;
        sent.AddRange(cost);
        sent.AddRange(StartCooldown(cast));
        return true;
    }
    private void Pulse(AscendantGrant grant, Cell at, double radius, DamageType type, int damage,
        double now, List<byte[]> sent, int skip = -1, int max = int.MaxValue)
    {
        if (damage <= 0) return;
        var cast = GrantedCast(grant, at, now);
        foreach (int i in AscendantTargets(at, radius, now).Where(j => j != skip).Take(max).ToArray())
            sent.AddRange(HitMonster(cast, i, damage, now, typedHit: DamagePoe2.Of(type, damage)));
    }
    private void Later(AscendantGrant grant, double when, Action<double, List<byte[]>> action)
    {
        int epoch = _ascendantEpoch;
        Schedule(when, at =>
        {
            if (_ascendantEpoch != epoch || !Owns(grant) || _playerLife <= 0 || LeavingTo is not null) return [];
            var sent = new List<byte[]>();
            action(at, sent);
            return sent;
        });
    }

    private IEnumerable<byte[]> CastAdvanced(AscendantGrant grant, SkillCastPoe2 cast, double now)
    {
        var sent = new List<byte[]>();
        var state = State(grant);
        switch (grant.Gem.Effect.Id)
        {
            case "DemonFormPlayer":
                if (state.Until > now) EndDemon(now);
                else
                {
                    state.Until = double.PositiveInfinity;
                    state.Next = now + 1;
                    state.Count = 0;
                    state.Fraction = 0;
                    _skillCooldowns.Clear(grant.Id);
                }
                break;
            case "LeechBearerPlayer":
                int blood = state.Count;
                state.Count = 0;
                state.Until = now + 4;
                for (int step = 1; step <= 4; step++)
                    Later(grant, now + step, (t, list) =>
                    {
                        // The release is damage over time. Do not let its local pulse refill itself.
                        _releasingReservoir = true;
                        try { Pulse(grant, Walk.Cell(t), 30, DamageType.Physical, blood, t, list); }
                        finally { _releasingReservoir = false; }
                    });
                break;
            case "UnboundAvatarPlayer":
            case "ArchonOfChayulaPlayer":
            case "ApocalypsePlayer":
                if (Grant("HonourboundBladeEmpowermentPlayer") is { } blade)
                    Valour(blade, state.Count / 10 * GrantValue(blade, "gain_X_valour_per_10_glory_consumed"));
                state.Count = 0;
                state.Until = now + SecondsOf(grant, 10);
                state.Next = now;
                break;
            case "RitualSacrificePlayer": Sacrifice(grant, cast, state, now, sent); break;
            case "MetaHollowFormPlayer": UseHollowForm(grant, cast, now, sent); break;
            default: CastTactical(grant, state, cast, now, sent); break;
        }
        return sent;
    }

    private IEnumerable<byte[]> TickAdvanced(double now)
    {
        if (_granted.Count == 0 || _pausedAt is not null || LeavingTo is not null) return [];
        var sent = new List<byte[]>();
        foreach (var g in _granted.Values.ToArray())
        {
            if (!Owns(g)) continue;
            string key = g.Gem.Effect.Id;
            if (!AdvancedAutomatic(key) && !AdvancedManual(key)) continue;
            var s = State(g);
            switch (key)
            {
                case "DemonFormPlayer":
                    if (s.Until > now) TickDemon(g, s, now, sent);
                    break;
                case "VirtuousBarrierPlayer":
                    if (Step(s, now, g.Stat("base_active_skill_buff_stack_gain_frequency_ms") / 1000d))
                    {
                        int limit = GrantValue(g, "base_maximum_number_of_gemling_barrier_stacks", 3);
                        int[] available = [.. Enumerable.Range(0, 3).Where(i => s.Stacks.GetValueOrDefault(i) < limit)];
                        if (available.Length > 0)
                        {
                            int i = available[_random.Next(available.Length)];
                            s.Stacks[i] = s.Stacks.GetValueOrDefault(i) + 1;
                            if (i == 0) sent.AddRange(RefreshMoteLife());
                        }
                    }
                    break;
                case "IntoTheBreachPlayer": TickBreach(g, s, now, sent); break;
                case "BloodBoilPlayer": TickBoils(g, s, now); break;
                case "HollowFocusPlayer": TickBells(g, s, now); break;
                case "VividStampedePlayer": TickWisp(g, s, now); break;
                case "AlignFatePlayer":
                case "MetaDeadeyeMarksPlayer": TickLinked(g, s, now, sent); break;
                default: TickTactical(g, s, now, sent); break;
            }
        }
        return sent;
    }
    private static bool Step(AscendantState state, double now, double interval)
    {
        if (interval <= 0) return false;
        if (state.Next == 0) state.Next = now + interval;
        if (now < state.Next) return false;
        state.Next = now + interval;
        return true;
    }
}
