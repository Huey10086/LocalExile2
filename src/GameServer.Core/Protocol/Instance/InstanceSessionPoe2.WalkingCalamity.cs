using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Walking Calamity (gems.json, the skill's text and its buff, build 27491293): Rage gained at the maximum is its Glory. For its
/// duration a bear regenerates Rage and gains fire damage, and meteors come down around it, WalkingCalamityMeteorPlayer:
/// one every walking_calamity_spawn_meteor_every_ms, more often by walking_calamity_meteor_frequency_+% for each enemy in the skill's
/// radius beyond the first (at most the cap), and every 15th is a large one (the second stat set), which does not aim at the same
/// enemy again for two seconds. In another form nothing of it works, but its time goes on; it gains no Glory while it lasts.
/// <para>Ours, as the client has neither (the meteor's action is of the plain class, vtable 0x1436addb0): that a meteor
/// aims at a random enemy in the radius, or a random place in it when there is none, and that it hits when its action is sent.
/// The large one leaves Ignited Ground for its own duration ("Ignited Ground duration is {0} seconds", its description file); inferred: as wide as its impact.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether a large meteor leaves Ignited Ground (<c>Game_POE2_CALAMITY_GROUND=0</c>: none).</summary>
    public static bool CalamityGround { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_CALAMITY_GROUND") != "0";

    private const string CalamityKey = "walking_calamity", CalamityEffect = "WalkingCalamityPlayer", CalamityMeteor = "WalkingCalamityMeteorPlayer";
    internal const string GloryPerExcessRage = "active_skill_generates_%_of_excess_rage_gained_as_glory";

    private sealed class Calamity
    {
        public required uint Skill;
        public required Poe2Gems.Gem Meteor;
        public double Until, Next, Every, Radius;
        public int Regeneration, FireGain, More, MoreMost, Beyond, LargeEvery;
        public double LargeApart;
        public int Fallen, Large;
        public readonly Dictionary<int, double> AimedAt = [];     // by monster, when a large meteor may aim at it again
    }

    private Calamity? _calamity;

    /// <summary>Until when Walking Calamity lasts, and the meteors that fell so far, all and the large ones.</summary>
    public (double Until, int Fallen, int Large) WalkingCalamity { get { lock (_lock) return _calamity is { } c ? (c.Until, c.Fallen, c.Large) : default; } }

    // Whether its effects work now: "suppressed if you leave Bear form".
    private Calamity? CalamityNow(double now) => _calamity is { } c && now < c.Until && _playerLife > 0
        && (_form == Poe2ShapeShiftForm.Bear || Shapeshifted && PassiveStatBag().GetValueOrDefault("walking_calamity_is_allowed_in_wolf_and_wyvern_form") != 0) ? c : null;

    // walking_calamity_cannot_gain_glory stops this skill's own Glory alone (0x1427c0afd: active skill 0x462), in any form;
    // eclipse_cannot_gain_glory that of Eclipse (0x563).
    private bool NoGloryFor(string effect, double now) => effect == CalamityEffect && _calamity is { } c && now < c.Until
        || effect == SandblastEffect && SandVortex || effect == ApocalypseEffect && now < _apocalypseUntil
        || effect == EclipseEffect && DarknessStat("eclipse_cannot_gain_glory") != 0;

    private int CalamityFire(double now) => CalamityNow(now)?.FireGain ?? 0;
    private int CalamityRage(double now) => CalamityNow(now)?.Regeneration ?? 0;

    private IEnumerable<byte[]> RaiseCalamity(SkillCastPoe2 cast)
    {
        Schedule(CastContact(cast), t =>
        {
            if (cast.Gem is not { } gem || _gemTable.Triggered(CalamityMeteor) is not { } meteor) return [];
            int Of(string stat) => gem.Effect.Stat(cast.Combat, 0, stat);
            var m = GemModifiers(cast.SkillId);
            double seconds = Of("base_skill_effect_duration") / 1000.0 * m.DurationMultiplier, every = Of("walking_calamity_spawn_meteor_every_ms") / 1000.0;
            var c = _calamity = new()
            {
                Skill = cast.SkillId, Meteor = meteor, Until = t + seconds, Every = every, Next = t + every, Radius = AreaCells(Of("active_skill_base_area_of_effect_radius")) * m.RadiusMultiplier,
                Regeneration = Of("walking_calamity_base_rage_regeneration_per_minute"), FireGain = Of("walking_calamity_non_skill_base_all_damage_%_to_gain_as_fire"),
                More = Of("walking_calamity_meteor_frequency_+%_per_enemy_in_walking_calamity_radius"), MoreMost = Of("walking_calamity_meteor_frequency_+%_cap"),
                Beyond = Of("walking_calamity_ignore_first_x_enemies_for_frequency_increase"), LargeEvery = Of("walking_calamity_large_meteor_every"),
                LargeApart = Of("walking_calamity_large_meteor_same_target_prevention_duration_ms") / 1000.0,
            };
            ForgetCombatStats();
            ScheduleAction(c.Until, _ => ForgetCombatStats());
            if (every > 0) Schedule(c.Next, u => MeteorsFall(c, u));
            return ApplyBuff(PlayerId, CalamityKey, seconds, t, cast.SkillId);
        }, cancellable: true);
        return [];
    }

    private List<byte[]> MeteorsFall(Calamity c, double now)
    {
        var sent = new List<byte[]>();
        if (_calamity != c || _playerLife <= 0) return sent;
        var from = Walk.Cell(now);
        for (; c.Next <= now && c.Next < c.Until; )
        {
            var near = Enumerable.Range(0, _monsters.Count).Where(i => MonsterAlive(i) && InArea(i, from, c.Radius, now)).ToList();
            c.Next += c.Every * 100 / (100 + Math.Min(c.MoreMost, c.More * Math.Max(0, near.Count - c.Beyond)));
            if (CalamityNow(now) is null || TriggeredUse(c.Skill, c.Meteor, now) is not { } use) continue;
            bool large = ++c.Fallen % Math.Max(1, c.LargeEvery) == 0 && use.Count > 1;
            if (large) near.RemoveAll(i => now < c.AimedAt.GetValueOrDefault(i));
            (int X, int Y) at;
            if (near.Count > 0)
            {
                int aim = near[_random.Next(near.Count)];
                at = MonsterCell(aim, now);
                if (large) c.AimedAt[aim] = now + c.LargeApart;
            }
            else
            {
                double turn = _random.NextDouble() * Math.Tau, far = Math.Sqrt(_random.NextDouble()) * c.Radius;
                at = (from.X + (int)Math.Round(far * Math.Cos(turn)), from.Y + (int)Math.Round(far * Math.Sin(turn)));
            }
            if (large) c.Large++;
            int set = large ? 1 : 0;
            sent.AddRange(ShowTriggered(c.Skill, c.Meteor, at));
            sent.AddRange(AttackArea(use, set, at, SetRadius(use, set), now));
            if (large && CalamityGround && use.Value(set, "base_skill_effect_duration") is > 0 and var burns)
                sent.AddRange(AddGround(new("IgnitedGround", 0, at, SetRadius(use, set), burns / 1000.0 * GroundDuration(use.Modifiers), Hostile: false, Dot: [], Key: $"calamity:{c.Skill}", Limit: int.MaxValue)
                    { Grows = GroundGrowth(use.Modifiers, 0, 0), Stand = (i, t) => StandInFire(use, set, i, t) }, now));
        }
        if (c.Next < c.Until) Schedule(c.Next, u => MeteorsFall(c, u));
        return sent;
    }
}
