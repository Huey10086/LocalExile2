using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Light stun, heavy stun and primed for stun on both sides (PORTING-POE2.md, wave 82; the rules are
/// <see cref="StunPoe2"/>'s).
/// <list type="bullet">
/// <item>Monsters hit by the player (or its minions): every hit builds up stun on the monster; a stunned monster drops its
/// swing in progress, stops walking and decides nothing until the stun ends (always on, as since wave 63).</item>
/// <item>With <see cref="StunMessages"/> (env Game_POE2_STUN=1) the client is told: for a monster, S→C 0x1fc with the
/// TakeHit or HeavyStun animation for the stun's duration, and for a heavy stun the stat is_heavy_stunned 1 (0 at its
/// end). And monster hits stun the player, by the client's own rules: the stun rides on the monster's action hit (0x1cd),
/// which the client plays itself (<see cref="StunPoe2.WithLightStun"/>: the directional flinch for
/// stun_base_duration_override_ms; <see cref="StunPoe2.WithHeavyStun"/>). A player is inherently immune to heavy stun
/// (<see cref="StunPoe2.PlayerHeavyStunnable"/>), so only light stuns land unless its stats lift the immunity or its
/// action holds a heavy stun window (Raise Shield, Kinetic Bash, Parry, Shield Charge, Resonating Shield, Runic
/// Reprieve: <see cref="StunPoe2.WindowOf"/>), which the client opens by itself when it plays the server's 0x1c8; the
/// server follows the same action. 0x1fc does nothing on the player (live 2026-11-30: the client logs that IntFour has
/// no animation 231 or 5).</item>
/// </list>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether stuns are sent to the client and the player can be stunned (env Game_POE2_STUN=1); the default
    /// of each session's <see cref="StunMessages"/>.</summary>
    public static bool StunMessagesDefault { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_STUN") == "1";

    /// <summary>This session's switch (<see cref="StunMessagesDefault"/>).</summary>
    public bool StunMessages { get; set; } = StunMessagesDefault;

    /// <summary>The light stun chance's rolls (its own stream, so that the damage rolls do not move).</summary>
    public Random StunRandom { get; set; }

    /// <summary>Whether the player can be heavy-stunned: null (the default) follows the client's rule from the player's
    /// stats (<see cref="StunPoe2.PlayerHeavyStunnable"/>: immune unless a stat lifts it); true or false overrides it.</summary>
    public bool? PlayerHeavyStunnableOverride { get; set; }

    private StunPoe2.Poise[] _monsterPoise = [];
    // What the full bars (heavy stun, freeze, electrocution) put on each target's threshold, one list a target as on the
    // client: every bar gains less while they last.
    private readonly Dictionary<int, TimedModifiersPoe2> _thresholdModifiers = [];
    private readonly TimedModifiersPoe2 _playerThresholdModifiers = new();

    private TimedModifiersPoe2 ThresholdModifiersOf(int i) =>
        _thresholdModifiers.TryGetValue(i, out var m) ? m : _thresholdModifiers[i] = new();
    private readonly StunPoe2.Poise _playerPoise = new()
    {
        DecayDelay = StunPoe2.PlayerDecayDelaySeconds, DecayShare = StunPoe2.PlayerDecaySharePerSecond,
    };
    // When the player was last stunned (Character.ot: each stun in the past 4 s raises its light stun threshold 50 %).
    private readonly List<double> _playerStunTimes = [];
    // The stun the hit being dealt put on the player, for that hit's action hit (0x1cd) to carry (CarryPlayerStun).
    private StunPoe2.Outcome _playerHitStun;
    // Objects shown heavy-stunned (is_heavy_stunned 1) and when to take it off.
    private readonly Dictionary<uint, double> _heavyStunShown = [];
    // The hit in progress is a melee hit (set by HitMonster around its damage).
    private bool _stunHitMelee;

    internal StunPoe2.Poise PoiseOf(int i)
    {
        if (_monsterPoise.Length != _monsters.Count)
        {
            var old = _monsterPoise;
            _monsterPoise = new StunPoe2.Poise[_monsters.Count];
            for (int k = 0; k < _monsterPoise.Length; k++) _monsterPoise[k] = k < old.Length ? old[k] : new();
        }
        return _monsterPoise[i];
    }

    // Maximum life (wave 82), or with the stun bar the client's poise threshold (wave 92, InstanceSessionPoe2.StunBar.cs),
    // times the monster's mods' stun threshold (wave 98).
    internal double MonsterStunThreshold(int i) =>
        (StunBar ? MonsterBarThreshold(i) * Poe2MonsterModEffects.OwnStunThreshold(s => MonsterModStat(i, s))   // the bar has the rarity in it
            : Math.Max(1, (int)_monsters[i].Object.Life) * MonsterStunThresholdFactor(i)) * OverwhelmingFactor(i, "stun", observationTime);

    // A light stun's chance is by the maximum life, not by the poise threshold (1.0: virtual_stun_threshold 0x1427dfb10 from
    // post_intermediary_maximum_life_for_thresholds, 0x1427df4d0), so without the rarity's poise.
    private double MonsterLightStunThreshold(int i, double now) => Math.Max(1, (int)_monsters[i].Object.Life)
        * Poe2MonsterModEffects.OwnStunThreshold(s => MonsterModStat(i, s)) * OverwhelmingFactor(i, "stun", now);

    /// <summary>Whether the i-th monster is stunned at <paramref name="now"/> (light or heavy).</summary>
    public bool MonsterStunned(int i, double now) { lock (_lock) return i < _monsterPoise.Length && _monsterPoise[i].Stunned(now); }

    /// <summary>Whether the i-th monster is heavy-stunned at <paramref name="now"/>.</summary>
    public bool MonsterHeavyStunned(int i, double now) { lock (_lock) return i < _monsterPoise.Length && _monsterPoise[i].HeavyStunned(now); }

    /// <summary>The i-th monster's heavy stun build-up as a share of its threshold (its maximum life).</summary>
    public double MonsterStunShare(int i) { lock (_lock) return i < _monsterPoise.Length ? _monsterPoise[i].Buildup / MonsterStunThreshold(i) : 0; }

    /// <summary>Whether the i-th monster is primed for stun (its build-up past its rarity's share).</summary>
    public bool MonsterPrimedForStun(int i)
    {
        lock (_lock) return i < _monsterPoise.Length && _monsterPoise[i].Primed(MonsterStunThreshold(i), _monsters[i].Object.Rarity);
    }

    /// <summary>Whether the player is stunned at <paramref name="now"/> (without <see cref="StunMessages"/> only by a hit while
    /// sprinting).</summary>
    public bool PlayerStunned(double now) { lock (_lock) return _playerPoise.Stunned(now); }

    /// <summary>Whether the player is heavy-stunned at <paramref name="now"/>.</summary>
    public bool PlayerHeavyStunned(double now) { lock (_lock) return _playerPoise.HeavyStunned(now); }

    /// <summary>The player's heavy stun build-up as a share of its threshold (its maximum life).</summary>
    public double PlayerStunShare { get { lock (_lock) return _playerPoise.Buildup / Math.Max(1, _maximumLife); } }

    // A stun, or (wave 92) a freeze from a monster's cold hit, holds the player. Without StunMessages only a hit while
    // sprinting stuns it (InstanceSessionPoe2.SprintFall.cs).
    private bool PlayerStunBlocks(double now) =>
        PlayerHeldAt(now) || _sekhemas is { } run && now < run.PetrifiedUntil;
    private bool PlayerHeldAt(double now) => _playerPoise.Stunned(now) || PlayerFrozen(now) || now < _playerImprisonedUntil || InScene(now);

    // A stun or a freeze holds the player's walk until `until`, its direction kept: InterruptActionsForDuration
    // (0x141e601a0) cancels the actions but leaves the stored direction (Actor +0x400), which the Actor tries again each
    // frame it has no action (0x141e516f8-0x141e5171b → 0x141e5e000), so the client walks on when the hold ends, the key
    // still held, without a new 0x63 (the sender 0x142122ea0 sends only a changed direction, 0x142122f32-0x142122f40).
    // Placing the estimate standing (before) left it behind by the rest of the walk until the next turn.
    // Of several holds that overlap the last one to end counts.
    private void HoldWalk(double now)
    {
        HoldRoll(now);
        Walk.PauseUntil(Math.Max(WalkHeldUntil, now));
    }
    // The hold itself is in what stunned or froze him already.
    private void HoldWalk(double until, double now) => HoldWalk(now);
    private void InterruptAttack(double now) => InterruptActions(now);
    private double WalkHeldUntil => Math.Max(Math.Max(Math.Max(_playerFrozenUntil, _playerImprisonedUntil), _sceneUntil), _playerPoise.StunnedUntil);

    // A stun's or a freeze's InterruptActionsForDuration (0x141e601a0; after upstream ecf4e717b): the action in progress goes with
    // its hits not landed and its casts and projectiles not released, and so do the walk into reach, the use waiting for it and a
    // channel, without what letting it go would do. What has left the player flies on. The button is still held (the client goes on
    // re-aiming it, live 2026-11-30, and sends no new press after the stun), so the hold stays and goes on when the stun ends
    // (HeldTick), not when the lost swing would have; ended here, a held cast stopped for good. That a channel cut this way spends no cooldown is ours.
    private void InterruptActions(double now)
    {
        CancelAttack(now);
        _approach = null;
        _queuedUse = null;   // InstanceSessionPoe2.ActionQueue.cs
        _attackFreeAt = Math.Min(_attackFreeAt, now);
        _clientActionEnds = Math.Min(_clientActionEnds, now);   // the hits of what flies on name the clone
        CutPlayerAction(now);
        LeaveStance(now, finish: false);
        if (_held?.SkillId is uint held && (_spellChannel?.SkillId == held || _spin?.SkillId == held || _plunge?.SkillId == held)) _cutChannel = held;
        CutFuelChannel(now);
        CutHeldChannel();   // the raised shield falls (InstanceSessionPoe2.HandSkills.cs)
        CutTimed(now);
        EndChannel(now);   // for its supports too: what goes on after it is another channel (InstanceSessionPoe2.SupportState.cs)
        (_spellChannel, _spellChannelStages, _spin, _plunge) = (null, 0, null, null);
        _boneSpikes.Clear();
        HoldWalk(now);
    }

    // The held channel that a stun or a freeze cut: its next repeat is a new use, with an action of its own (UseRegistered).
    private uint? _cutChannel;

    // The stat set of the attack hit in progress: crushing_blow ("causes a Heavy Stun on enemies that are Primed for Stun") and
    // cannot_heavy_stun (it builds none up). Boneshatter and Wing Blast have both, Staggering Palm and others the first.
    private bool _hitCrushes, _hitBuildsNoStun;
    // Its stun is an ally's that _hitBy does not name (a Living Lightning's bolt, the Reflection's strike).
    private bool _allysStun;
    private Minion? _bonebreaker;   // the minion whose hit in progress crushes too (InstanceSessionPoe2.MinionCommands.cs)

    // The hit's own more stun build-up, and whether it always stuns lightly (always_light_stun).
    private double _hitStunMore = 1;
    private bool _hitLightStuns;

    /// <summary>Whether the cold part of a hit leaves the heavy stun bar alone (env <c>Game_POE2_COLD_NO_STUN</c>, on unless "0"). Recorded on the official
    /// server, 28 Dec, 1.0.1: over 1,420 hits physical damage built up 1.5 times itself, fire and lightning once, cold nothing. The light stun's chance fits
    /// better with the cold in it (1,092 hits, 75 stuns), so it keeps the whole hit.</summary>
    public static bool ColdBuildsNoStun { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_COLD_NO_STUN") != "0";

    // A hit's stun on the i-th monster: a light stun interrupts it, a heavy one holds it; both stop its walk and drop the
    // swing in progress until the stun ends.
    private IEnumerable<byte[]> StunMonster(int i, int damage, int stunPercent, double now, double stunScale = 1, bool critical = false)
    {
        if (_dotDamage || i >= _monsters.Count || _monsterLife[i] <= 0 || IsAway(i) || BossBeaten(i) || CrowbellChanges(i)) yield break;
        foreach (var m in BreakPinned(i, PinOf(i, now), now)) yield return m;
        // The physical part of the hit alone stuns more: its share as the hit's parts have it, else by its elements, each alike.
        double ByElements(Poe2DamageType type) => Poe2MonsterModEffects.Types(_hitSourceSet ? _hitElements : _playerHitElements).Average(t => t == type ? 1.0 : 0);
        double physical = _hitPhysicalShare ?? ByElements(Poe2DamageType.Physical);
        // What of the stun damage is not cold's.
        double warm = ColdBuildsNoStun ? Math.Clamp(1 - (_hitColdShare ?? ByElements(Poe2DamageType.Cold)) / (1 + (StunPoe2.PlayerPhysicalMore - 1) * physical), 0, 1) : 1;
        if (warm < 1e-9) warm = 0;
        double stunDamage = StunPoe2.StunDamage(damage, stunPercent, physical, _stunHitMelee, byPlayer: true) * PlayerStunFactor(i, now) * _skillStunMore * MarkedImmobilisation(i, now) * (_hitBy is null ? _hitStunMore : 1);
        var supports = HitSkillModifiers(i);     // their "more" stun (stunScale is the same for a hit without them)
        stunDamage *= supports is null ? stunScale : SupportStunMore(supports) * RetaliatedStun(supports, now);
        if (supports?.Stat("support_rupture_aggravate_bleeding_on_hitting_heavy_stunned_enemy") is > 0 && PoiseOf(i).HeavyStunned(now)) AggravateBleeding(i);
        // The Pin support: the hit builds no heavy stun (virtual cannot_heavy_stun, 0x1427e2d10), its modifiers count for the pin.
        bool pinsInstead = supports?.Stat(PinInsteadOfStun) is > 0;
        double pinMore = damage <= 0 ? 0 : StunPoe2.StunDamage(damage, stunPercent, physical: true, _stunHitMelee, byPlayer: true) * PlayerStunFactor(i, now) * _skillStunMore * MarkedImmobilisation(i, now)
            * (supports is null ? stunScale : SupportStunMore(supports) * RetaliatedStun(supports, now)) / damage;
        var poise = PoiseOf(i);
        double threshold = MonsterStunThreshold(i);
        // The hit's heavy stun byte (wave 92): its stun damage as a share of the client's poise threshold (the client
        // applies the threshold modifiers itself, so not the mods' factor here).
        bool never = NeverImmobilises;
        bool builds = warm > 0 && !poise.HeavyStunned(now) && !pinsInstead && !never && !_hitBuildsNoStun;
        double barShare = _hitOpens ? 1 : stunDamage * warm / MonsterBarThreshold(i);
        double longer = _hitOfWeapon ? Math.Max(0, 1 + StrikingHandLocal("local_base_stun_duration_+%") / 100.0) : 1;   // "{0}% increased Stun Duration"
        double scale = (MonsterDazed(i, now) ? 1 + DazeStun(i) / 100.0 : 1) * (StunBar ? Poe2AilmentConstants.HeavyStunDamageScale : 1) / (ThresholdModifiersOf(i).Factor(now) * BossStunThreshold(i));
        var outcome = poise.Hit(stunDamage, threshold * ImmobilisesAt, _monsters[i].Object.Rarity, stunPercent, StunRandom.NextDouble, now,
            crushing: !pinsInstead && (_hitBy is { } minion ? minion == _bonebreaker : _hitCrushes || Keystone(CrushingBlow) || MarkedBy(i, AssassinsMark, now)),
            canLightStun: !_bosses.ContainsKey(i) && _monsters[i].Object.Rarity != MonsterRarity.Unique,
            buildupScale: scale * warm,
            canHeavyStun: (warm > 0 || _hitOpens) && !pinsInstead && !never && !_hitBuildsNoStun, lightThreshold: MonsterLightStunThreshold(i, now), fillsBar: supports is null || !OnlyBuildsStun(supports), fills: _hitOpens ? 1 : 0, alwaysLight: _hitLightStuns && _hitBy is null,
            heavySeconds: HeavyStunLength(i) * longer, lightSeconds: StunPoe2.LightStunSeconds * longer,
            lightScale: LightStunScale ? Poe2AilmentConstants.LightStunRatioScale : 1);
        if ((builds || outcome == StunPoe2.Outcome.Heavy) && !StampStun(i, poise, barShare, scale, outcome == StunPoe2.Outcome.Heavy, now) && builds)
            StampBuildup(i, HitBuildupPoe2.HeavyStun, barShare, now);
        _hitStunnedHeavily |= outcome == StunPoe2.Outcome.Heavy;
        if (outcome == StunPoe2.Outcome.Heavy && _hitBy is null)
        {
            SandOfTheDunes(i, now);
            foreach (var m in SkillsOnImmobilising(i, now)) yield return m;
        }
        foreach (var m in PinMonster(i, damage, pinMore, now, critical)) yield return m;
        if (outcome == StunPoe2.Outcome.None) yield break;
        _stunnedBy[i] = HitSource(i);
        if (supports is not null && !_allysStun) foreach (var m in GuardOnStun(i, outcome, supports, now)) yield return m;
        foreach (var m in HoldStunned(i, outcome, now)) yield return m;
    }

    // What a stun just begun does: the monster is held until it ends.
    internal IEnumerable<byte[]> HoldStunned(int i, StunPoe2.Outcome outcome, double now)
    {
        if (outcome == StunPoe2.Outcome.Heavy)
            ThresholdModifiersOf(i).Add(Poe2AilmentConstants.HeavyStunThresholdModifier, Poe2AilmentConstants.HeavyStunModifierSeconds, now);
        if (outcome == StunPoe2.Outcome.Heavy && FlammabilityShown) Schedule(PoiseOf(i).StunnedUntil, t => _monsterLife[i] > 0 && !PoiseOf(i).HeavyStunned(t) ? ShowJustHeavyStunned(i, t) : []);
        // "Enemies you Heavy Stun are permanently Crushed".
        if (outcome == StunPoe2.Outcome.Heavy && _hitBy is null && Poe2PassiveStats.Enabled && S(PassiveStatBag(), "enemies_you_heavy_stun_are_permanently_crushed") != 0)
            foreach (var m in CrushMonster(i, double.PositiveInfinity, now)) yield return m;
        if (outcome == StunPoe2.Outcome.Heavy) foreach (var m in OnImmobilised(i, now)) yield return m;
        if (outcome == StunPoe2.Outcome.Heavy) foreach (var m in LosesRocks(i)) yield return m;
        // Unlike a regular swing's, a boss's contacts and places are queued in his scheduler. The client drops the action (our client: a burrow a stun
        // met as it began never showed, and the server still moved him 67 cells). The facing below comes from it first.
        var cut = outcome == StunPoe2.Outcome.Heavy && _bosses.TryGetValue(i, out var boss) ? boss : null;
        double until = PoiseOf(i).StunnedUntil;
        if (i < _monsterStates.Length)
        {
            var s = _monsterStates[i];
            var facing = outcome == StunPoe2.Outcome.Heavy && StunCarries ? FacingOf(i, now) : null;
            if (cut is not null) (cut.Current, cut.HeavyStunAt) = (null, now);
            (s.Hit, s.Curse) = (null, null);
            // A heavy stun ends a boss's charge where he is (measured for the Miller's: before its run and during it).
            if (outcome == StunPoe2.Outcome.Heavy && s.ClipMove is { Move: Poe2TableCharge }) s.ClipMove = null;
            ChainCut(i, now);
            s.FreeAt = Math.Max(s.FreeAt, until);
            s.NextDecision = Math.Max(s.NextDecision, until);
            foreach (var m in StopsRunning(i, now)) yield return m;
            if (outcome == StunPoe2.Outcome.Light && StunKeepsWay)
            {
                // Its next attack order comes in the same frame and waits for the stun's end (recorded on the official server, 28 Dec, 1.0.1).
                if (OrdersThroughStun(i, s, now) is { } order) yield return order;
                s.Walk.Pause(now, until);
            }
            else if (s.Walk.Stop(now) is { } stop) yield return SendWalk(MonsterId(i), s.Walk, stop, now);
            if (facing is { } way && StunMessages) CarriedByStun(i, way, until - now, now);
        }
        if (!StunMessages || outcome == StunPoe2.Outcome.Light && StunsByHit(i, until - now, now)) yield break;
        foreach (var m in ShowStun(MonsterId(i), outcome, until - now, now, byHit: outcome == StunPoe2.Outcome.Heavy && FallsByHit(i, now))) yield return m;
    }

    /// <summary>Whether the player can be heavy-stunned at <paramref name="now"/> (<see cref="PlayerHeavyStunnableOverride"/>,
    /// else the client's rule, <see cref="StunPoe2.PlayerHeavyStunnable"/>: the player's stats and its action's heavy stun
    /// window and whether it rides the Rhoa; a monster's hit is never its own).</summary>
    public bool PlayerHeavyStunnable(double now)
    {
        lock (_lock) return PlayerHeavyStunnableLocked(now);
    }

    private bool PlayerHeavyStunnableLocked(double now, bool own = false) => PlayerHeavyStunnableOverride
        ?? StunPoe2.PlayerHeavyStunnable(own ? [.. _player.Stats ?? [], (StunPoe2.SelfHitsApplyHeavyStunKey, 1)] : _player.Stats ?? [],
            actionWindow: HeavyStunWindowOpen(now) || Refuting(now), mounted: _ridden is not null, ownHit: own);

    /// <summary>Whether the player's action holds its heavy stun window open at <paramref name="now"/> (Actor +0x2a1 bit
    /// 0x40 on the client, <see cref="StunPoe2.WindowOf"/>).</summary>
    public bool PlayerHeavyStunWindowOpen(double now) { lock (_lock) return HeavyStunWindowOpen(now); }

    // The player's action that sets the client's heavy stun window, from the 0x1c8 that started it: the skill, when the
    // window opens and when its own event closes it (the action's end, _attackFreeAt, closes it too).
    private (uint SkillId, double Open, double Close)? _heavyStunWindow;

    // An action with active_skill_does_not_decay_heavy_stun_during_action: its planned end (or where a later action, a
    // stun or a cancel cut it) and the delay after it (active_skill_heavy_stun_decay_after_action_delay_ms).
    private (double End, double Delay, bool Cut)? _decayHold;

    private bool HeavyStunWindowOpen(double now) =>
        _heavyStunWindow is { } w && now >= w.Open && now < Math.Min(w.Close, HoldsBlock(w.SkillId) ? double.PositiveInfinity : _attackFreeAt);

    // The held Raise Shield or parry: its action goes on until the button is let go (LowerBlock).
    private bool HoldsBlock(uint skillId) => _block is { } up && up.SkillId == skillId || _bait is { } bait && bait.SkillId == skillId;

    // Each 0x1c8 the server starts for the player (NotePlayerActions): on the client the new action replaces the one in
    // progress, whose window helper goes with it (its destructor 0x1419eaba0 clears +0x2a1 bit 0x40). An action of a
    // window skill opens its own; one that does not decay the heavy stun bar holds the decay until its end and the delay.
    private void NoteHeavyStunWindow(uint skillId, double now)
    {
        CutPlayerAction(now, skillId);
        SetPoiseDecay(now); _playerPoise.NoDecayUntil = DecayHeldUntil();
        var effect = GemOf(skillId)?.Gem.Effect ?? (HoldsBlock(skillId) ? (_block ?? _bait)!.Effect : skillId == Poe2StartingSkills.BlockingSkillId ? BlockingGem?.Effect : null);
        double start = _heldCast is { } cast && cast.SkillId == skillId ? Math.Max(now, cast.Start) : now;
        if (StunPoe2.WindowOf(effect?.ActiveSkill) is { } window)
            _heavyStunWindow = (skillId, start + window.OpenSeconds,
                window.CloseSeconds is double close ? start + close : double.PositiveInfinity);
        if (effect?.Sets is [var main, ..] && main.Flags.Contains(StunPoe2.NoDecayDuringActionFlag))
        {
            _playerPoise.Decay(Math.Max(1, _maximumLife), start);   // the decay up to the action, before the hold
            _decayHold = (Math.Max(start, _attackFreeAt), main.Stats.GetValueOrDefault(StunPoe2.DecayAfterActionDelayStat) / 1000.0, false);
        }
    }

    // The player's action ends at `now` (a new action, a stun's InterruptActionsForDuration): its window closes and a
    // decay hold counts its delay from here.
    private void CutPlayerAction(double now, uint by = 0)
    {
        if (_earth?.SkillId != by) _earth = null;     // its own 0x1c8 begins the channel
        EndPlayerAction(now);   // the action queue's current action (InstanceSessionPoe2.ActionQueue.cs)
        _heavyStunWindow = null;
        if (_decayHold is { Cut: false } hold) _decayHold = (Math.Min(Math.Min(hold.End, _attackFreeAt), now), hold.Delay, true);
    }

    // Until when the player's heavy stun build-up does not decay (the action's end, or a cancel's, plus the delay).
    // virtual_heavy_stun_poise_decay_percent_per_second: the increases on Character.ot's 50 % a second.
    private void SetPoiseDecay(double now) => _playerPoise.DecayShare = StunPoe2.PlayerDecaySharePerSecond
        * (Poe2PassiveStats.Enabled ? Math.Max(0, 1 + S(CombatStatsLocked(now), "heavy_stun_poise_decay_rate_+%") / 100.0) : 1);

    private double DecayHeldUntil() => Math.Max(_swarm > 0 || _swarmHolds ? double.PositiveInfinity : _swarmGoneAt, Math.Max(_refutation?.Until ?? double.NegativeInfinity, _decayHold is { } h ? (h.Cut ? h.End : _heavyStunWindow is { } w && HoldsBlock(w.SkillId) ? double.PositiveInfinity : Math.Min(h.End, _attackFreeAt)) + h.Delay
        : double.NegativeInfinity));

    // Chaos Inoculation makes the maximum life 1, not the life the thresholds go by.
    private int LifeForThresholds(Poe2CharacterStats.Sheet sheet) => sheet.LifeForThresholds == sheet.MaximumLife ? _maximumLife : sheet.LifeForThresholds;

    // The maximum life with the passives' and the worn gear's stun threshold stats (Poe2PassiveStats.StunThreshold).
    internal double PlayerStunThreshold(double now)
    {
        var stats = CombatStatsLocked(now);
        var sheet = CurrentSheet();
        // "Stun Threshold is based on {0}% of your Energy Shield instead of Life" (0x1427df4d0).
        int ofShield = S(stats, "stun_threshold_based_on_%_energy_shield_instead_of_life");
        return Poe2PassiveStats.StunThreshold(stats, Math.Max(1, ofShield > 0 ? _maximumEnergyShield * ofShield / 100.0 : LifeForThresholds(sheet)), sheet.Strength, sheet.Dexterity,
            Poe2PassiveStats.ThresholdPool(stats, _maximumEnergyShield, _maximumMana), PerformingStunThreshold(now) + (Rolling(now) && !_sprinting ? RollStunThreshold : 0)) * SteadfastMore("stun")
            * (Refuting(now) ? Math.Max(0.01, 1 + _refutation!.Value.Threshold / 100.0) : 1)
            * MountainThresholdMore(now)
            * (S(stats, "stun_threshold_is_doubled") != 0 || _block is not null && OffHandLocal("local_shield_double_stun_threshold_while_active_blocking") != 0 ? 2 : 1);   // 0x1427e07b0
    }

    /// <summary>Whether a light stun only halts a monster's walk, which goes on at its end (env <c>Game_POE2_STUN_KEEPS_WAY</c>, on unless "0": the walk
    /// is stopped, and the monster stands until its next decision). Recorded on the official server (2026-12-27, 1.0.1): of 190 monsters that flinched as they walked
    /// 164 walked on in the frame the flinch ended, 0.53 s after its begin and at most a cell from there.</summary>
    public static bool StunKeepsWay { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_STUN_KEEPS_WAY") != "0";

    /// <summary>The table's scales of the light stun chance (58 % on a monster, 44 % on a player) and the monsters' inherent light stun
    /// damage by level (env <c>Game_POE2_LIGHT_STUN_SCALE</c>, on unless "0"). The client never reads the scales, and the text players read
    /// (KeywordPopups rows 57 and 58) gives a hit of the whole life 100 %, but the official server uses them (recorded 2026-12-27, 1.0.1): of 1472
    /// hits on monsters 283 made one flinch, which fits a chance of 0.60 to 0.66 times the hit's share of the life with none under 15 %; over
    /// 30 % of the life 0.58 fits as well, and 1 is out of the question (e^-100). Her own 17 of 286 hits fit 1.02 to 1.08: 44 % with the
    /// monsters' more for physical (2) and melee (1.33) lies between 0.88 and 1.17, 100 % would be 2 to 2.7.</summary>
    public bool LightStunScale { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_LIGHT_STUN_SCALE") != "0";

    // A monster's inherent_light_stun_damage_+%_final (1.0 client, 0x142828f00: DefaultMonsterStats of its level, +0x38): by its name the
    // light stun's alone. The client leaves out one with disable_default_attacker_monster_stats, which the server does not know.
    private int InherentLightStun(int monster) => monster >= 0 && monster < _monsters.Count ? _monsters[monster].LevelStats?.LightStunDamage ?? 0 : 0;

    /// <summary>Whether a light stun ends a roll where it is, as a heavy one does (env <c>Game_POE2_STUN_ENDS_ROLL</c>, on unless "0": the roll goes on to its
    /// end). Recorded on the official server, 28 Dec, 1.0.1: the client changes from the roll's clip to the flinch in the frame of the hit, and the server's next
    /// cells of her are the one she stands on; before, the server rolled on, 31 to 43 cells past her.</summary>
    public bool StunEndsRoll { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_STUN_ENDS_ROLL") != "0";

    // A monster's hit of `damage` on the player (alive after it): its physical part stuns more (all of it when its parts are not
    // known), melee unless it is a projectile. The stun is
    // kept for the hit's action hit (CarryPlayerStun); here only the server's side of it.
    private IEnumerable<byte[]> StunPlayer(int monster, int damage, Poe2Monsters.Attack attack, double now, bool light = true)
    {
        if (!StunMessages || _playerLife <= 0) yield break;
        // Only an attacker's action hit tells the client of a stun, and the wearer's own hit from a unique (PainOfCosts) has none: its stun
        // would hold the player on the server alone. That it does not stun is ours.
        if (attack.Effect == OwnHitEffect && !_swarmHits) yield break;
        if (!_swarmHits && SwarmKeepsOn) yield break;
        if (PlayerAilmentImmune(PlayerAilmentPoe2.Stun, now)) yield break;   // a Stone Charm's effect (wave 95)
        double stunDamage = StunPoe2.StunDamage(damage, monster >= 0 && _playerHitParts.Count > 0 ? _playerHitKind.Stat("hit_damage_stun_multiplier_+%") : 0, _playerHitParts.Any(p => p.Amount > 0) ? ShareOfHit(Poe2DamageType.Physical) : 1.0,
            melee: attack.Projectile is null && !_swarmHits, byPlayer: _swarmHits) * (_swarmHits ? SwarmStunMore : 1);
        var keystones = PassiveStatBag();
        double threshold = PlayerStunThreshold(now);
        _playerStunTimes.RemoveAll(t => t <= now - StunPoe2.PlayerRecentStunSeconds);
        SetPoiseDecay(now); _playerPoise.NoDecayUntil = DecayHeldUntil();
        // Unwavering Stance: "Cannot be Light Stunned".
        bool unwavering = Poe2PassiveStats.Enabled && Poe2PassiveStats.Has(keystones, Poe2PassiveStats.UnwaveringStance)
            || HitStats && (S(CombatStatsLocked(now), "cannot_be_light_stunned") != 0
                || _hitDeflected && S(CombatStatsLocked(now), "cannot_be_light_stunned_by_deflected_hits") != 0
                || _spellChannel is not null && S(CombatStatsLocked(now), "cannot_be_light_stunned_while_channelling") != 0   // the same text on an item
                || S(CombatStatsLocked(now), "cannot_be_light_stunned_while_attacking") != 0 && AttackingNow(now))
            || NotLightStunned(now);
        if (Poe2PassiveStats.Enabled && _spellChannel is not null && Roll(S(keystones, "avoid_stun_%_while_channelling"))) yield break;
        var outcome = _playerPoise.Hit(stunDamage, threshold * HeavyThresholdInAction(now), MonsterRarity.Normal, 0, StunRandom.NextDouble, now,
            canLightStun: light && !unwavering && !Refuting(now), buildupScale: 1 / _playerThresholdModifiers.Factor(now),
            canHeavyStun: PlayerHeavyStunnableLocked(now, _swarmHits), heavySeconds: StunPoe2.PlayerHeavyStunSeconds / StunRecovery(now),
            lightSeconds: StunPoe2.PlayerLightStunSeconds / StunRecovery(now),
            lightThreshold: threshold * (1 + StunPoe2.PlayerLightThresholdMorePerStun * _playerStunTimes.Count),
            lightScale: LightStunScale ? Poe2AilmentConstants.LightStunRatioScalePlayer * (1 + InherentLightStun(monster) / 100.0) : 1);
        MonsterTrace?.Invoke(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"lab-stun {now:0.00} by {(monster >= 0 && monster < _monsters.Count ? $"{_monsters[monster].VarietyId} {_monsters[monster].Object.Rarity}{(_bosses.ContainsKey(monster) ? " boss" : "")}" : "nobody")} damage {damage} life {_maximumLife} stun {stunDamage:0} threshold {threshold:0} recent {_playerStunTimes.Count} {(light && !unwavering ? "can" : "cannot")} be: {outcome}"));
        if (outcome == StunPoe2.Outcome.None) yield break;
        _playerHitStun = outcome;
        if (outcome == StunPoe2.Outcome.Heavy)
        {
            foreach (var m in FallDown(FallOf(monster, now), counted: false, now)) yield return m;   // the way before the action and the sprint are over
            yield break;
        }
        _playerStunTimes.Add(now);
        _stunsTaken.Add(now);
        foreach (var m in ScaleLostToStun(now)) yield return m;
        // Both stuns go through the client's InterruptActionsForDuration (0x141e601a0): the queued actions are dropped and
        // the current one cancelled, and no action starts until the stun ends. The action's heavy stun window goes with it.
        var walked = WalkOf(now);
        if (StunEndsRoll) CutRoll(now);
        InterruptActions(now);
        CancelMounting(now);
        if (walked is { } unit) FollowIntoStun(unit, now);
    }

    // The player's heavy stun, by a hit's size (StunPlayer) or while sprinting (SprintFall): what goes with it, its way (`fall`, FallOf before
    // anything is over) and what the client is told beside the hit. `counted`: this hit's stun is among the stuns taken already.
    private IEnumerable<byte[]> FallDown(((double X, double Y) Facing, bool Forward)? fall, bool counted, double now)
    {
        if (!counted)
        {
            _playerStunTimes.Add(now);
            _stunsTaken.Add(now);
            foreach (var m in ScaleLostToStun(now)) yield return m;
        }
        _heavyStunnedAt = now;
        if (_supportBuffs.ContainsKey(FortifiedBuff)) _supportBuffs[FortifiedBuff] = _fortifiedLostAt = now;   // SupportBuffsTick takes it off
        _playerThresholdModifiers.Add(Poe2AilmentConstants.HeavyStunThresholdModifierPlayer, Poe2AilmentConstants.HeavyStunModifierSecondsPlayer, now);
        _bait = null;
        bool rode = _ridden is not null;
        var walked = rode ? WalkOf(now) : null;
        CutRoll(now);
        InterruptActions(now);
        CancelMounting(now);
        if (walked is { } unit) FollowIntoStun(unit, now);
        foreach (var m in EndRide(now)) yield return m;
        foreach (var m in EndRefutation(now)) yield return m;
        // A sprint is over with the fall, its key still held or not.
        _rollHeldSince = null;
        foreach (var m in EndSprint(now, lingers: true)) yield return m;    // the client plays the fall with the flag
        _sprintStunUntil = Math.Min(_sprintStunUntil, now);
        if (fall is { } falls && !rode) BeginFall(falls.Facing, falls.Forward, now);   // off the Rhoa she stays on her cell (StunFalls.cs)
        // is_heavy_stunned on the player for the stun (its stun bar and buff); off at its end (StunTick).
        if (!_heavyStunShown.ContainsKey(PlayerId))
            foreach (var m in InstanceCombatPoe2.PlayerStatsUpdate(PlayerId, [(StunPoe2.IsHeavyStunnedKey, 1)])) yield return m;
        _heavyStunShown[PlayerId] = _playerPoise.StunnedUntil;
    }

    // "{0}% increased Stun Recovery": "you recover more quickly from being Stunned" (KeywordPopups StunRecovery), both kinds of stun, whose time
    // is divided by it (the first game's rule, inferred; the client only shows stun_recovery_+%, 0x142707e30, with its share of each Frenzy Charge).
    private double StunRecovery(double now)
    {
        if (!Poe2PassiveStats.Enabled) return 1;
        var s = CombatStatsLocked(now);
        return Math.Max(0.01, 1 + (S(s, "base_stun_recovery_+%") + S(s, "stun_recovery_+%_per_frenzy_charge") * _charges.Count(ChargeTypePoe2.Frenzy, now)) / 100.0);
    }

    // The monster's action hit on the player (S→C 0x1cd) with the stun its damage just put on the player (StunPlayer): a
    // light stun as flag 0x400 and its milliseconds, a heavy one as the full heavy stun byte, after the player's
    // base_heavy_stun_duration_ms so that the client plays it for as long as the server holds it (the client reads the
    // stat from the target when the hit lands, 0x141e5842e, and takes 1000 ms without it).
    private IEnumerable<byte[]> CarryPlayerStun(byte[] hit)
    {
        var stun = _playerHitStun;
        _playerHitStun = StunPoe2.Outcome.None;
        hit = WithPush(hit, observationTime);
        switch (stun)
        {
            case StunPoe2.Outcome.Light:
                yield return StunPoe2.WithLightStun(hit, (ushort)Math.Round(StunPoe2.PlayerLightStunSeconds / StunRecovery(observationTime) * 1000));
                break;
            case StunPoe2.Outcome.Heavy:
                foreach (var m in InstanceCombatPoe2.PlayerStatsUpdate(PlayerId,
                    [(StunPoe2.BaseHeavyStunDurationKey, (int)Math.Round(StunPoe2.PlayerHeavyStunSeconds / StunRecovery(observationTime) * 1000))])) yield return m;
                // Hit while sprinting: what lifts the client's immunity.
                if (_allHitsStunShown)
                    foreach (var m in InstanceCombatPoe2.PlayerStatsUpdate(PlayerId, [(StunPoe2.AllHitsStunYouKey, 1)])) yield return m;
                // Now, not at the swing's contact: one the client's clip has passed already is kept until the clip's end
                // (0x1422279d0), when the player may not be stunnable any more, and it never falls.
                yield return InstanceSkillsPoe2.PlayedNow(StunPoe2.WithHeavyStun(hit));
                break;
            default:
                yield return hit;
                break;
        }
    }

    // A monster's hit on the player: the damage first (it decides the stun), then the action hit carrying the stun, then
    // the damage's messages, the order the client gets them in.
    private List<byte[]> HitOnPlayer(byte[] hit, IEnumerable<byte[]> damage)
    {
        var dealt = DamageCarryingStun(damage);
        // A hit the roll avoids is none at all: the client's own check leaves the player out of the skill's targets.
        // An evaded projectile flies on, and nothing tells it (EvadedUntold).
        return LastDefence == DefenceOutcome.Rolled || EvadedUntold && LastDefence == DefenceOutcome.Evaded && InstanceSkillsPoe2.OfDetachedClone(hit)
            ? dealt : [.. CarryPlayerStun(hit), .. dealt, .. JoinsFight(hit) is { } joins ? [joins] : Array.Empty<byte[]>()];
    }

    // When the last blow of a monster reached the player.
    private double _lastBlow = double.NegativeInfinity;

    // A monster's damage on the player, dealt now: its stun is kept for the hit's action hit (CarryPlayerStun). A hit that
    // landed (it set _lastBlow, whichever pool it took from) knocks a sprinting player down.
    private List<byte[]> DamageCarryingStun(IEnumerable<byte[]> damage)
    {
        _playerHitStun = StunPoe2.Outcome.None;
        _playerHitPush = null;
        double hitBefore = _lastBlow;
        var dealt = damage.ToList();
        if (dealt.Count > 0 && LastDefence == DefenceOutcome.Hit) dealt.AddRange(SprintFall(hitBefore, _lastBlow));
        return dealt;
    }

    /// <summary>Whether the clip of a heavy stun carries the monster here too, as it does on the client (env <c>Game_POE2_STUN_CARRIES</c>, on unless "0").</summary>
    public static bool StunCarries { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_STUN_CARRIES") != "0";

    // Which way the i-th monster faces: where it walks, where its clip has turned it, where its action aims, else at the player.
    // Alive, and not heavy stunned since then.
    internal bool StillStands(int i, double since) => MonsterAlive(i) && !(_bosses.TryGetValue(i, out var b) && b.HeavyStunAt >= since);

    private (double X, double Y)? FacingOf(int i, double now)
    {
        var s = _monsterStates[i];
        var at = MonsterCell(i, now);
        if (WalksTo(s) is { } walks) return walks;
        if (s.ClipMove is { } run) return (Math.Cos(run.Move.Facing), Math.Sin(run.Move.Facing));
        if (_bosses.TryGetValue(i, out var b) && b.Current is { } cast && Unit(cast.AimNow.X - at.X, cast.AimNow.Y - at.Y) is { } aims) return aims;
        var her = Walk.Cell(now);
        return Unit(her.X - at.X, her.Y - at.Y);
    }

    // Recorded on the official server (27 Dec 2026, 1.0.1; six of seven heavy stuns): the clip's own root moves the monster along its facing, most backwards: the Miller 8.0
    // cells (he faced away from the player, and came nearer), Beira 18.4, a guard 17.2, a banshee 12.2, an arbalest 7.1. The client falls backwards when hit from
    // the front, else forwards (StunPoe2.WithHeavyStun); the hit is taken to come from the player.
    private void CarriedByStun(int i, (double X, double Y) facing, double seconds, double now)
    {
        if (seconds <= 0 || _monsters[i].VarietyId is not { } variety) return;
        var (at, her) = (MonsterCell(i, now), Walk.Cell(now));
        bool front = (her.X - at.X) * facing.X + (her.Y - at.Y) * facing.Y >= 0;
        string? key = new[] { front ? "HeavyStunBack" : "HeavyStunForward", "HeavyStun" }.FirstOrDefault(k => AnimationClips.PlayedKey(variety, k) is not null);
        (int X, int Y) aim = ((int)Math.Round(at.X + facing.X * 100), (int)Math.Round(at.Y + facing.Y * 100));
        if (ClipMoveFor(i, key, at, aim, (int)Math.Round(seconds * 1000), NoActionSequence, false, always: true) is not { } made) return;
        _monsterStates[i].ClipMove = new()
        {
            Move = made.Move, Aim = aim, Sequence = NoActionSequence, From = at, Started = made.Move.Facing, Follows = false, Rate = made.Own, Last = now,
            Settles = false, Stun = true,
        };
        if (_bosses.TryGetValue(i, out var b)) b.MayDiffer = true;
    }

    /// <summary>Whether a monster's heavy stun lasts as long as its own heavy stun clip (env <c>Game_POE2_HEAVY_STUN_CLIP</c>, on unless "0": two seconds for all).</summary>
    public static bool HeavyStunByClip { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_HEAVY_STUN_CLIP") != "0";

    // Recorded on the official server (27 Dec 2026, 1.0.1), all seven that were seen: the Miller 2.60 s (clip 2.6), Beira 5.33 (5.333), the Rust King 5.17 (5.133), a banshee 2.63,
    // an arbalest 2.45 (2.433), at the clip's own speed. (With two seconds the client played Beira's in 4.0 s, a third too fast, and the server had her act in the middle of it.)
    // A kind without such a clip keeps the two seconds.
    private double HeavyStunLength(int i)
    {
        if (!HeavyStunByClip || _monsters[i].VarietyId is not { } variety || !Poe2AnimationClips.Enabled) return StunPoe2.HeavyStunSeconds;
        foreach (string key in new[] { "HeavyStun", "HeavyStunForward", "HeavyStunBack" })
            if (AnimationClips.PlayedKey(variety, key) is { } own && AnimationClips.PlayedClip(variety, own, 0, _monsters[i].Object.Model, 0) is { Clip.Length: > 0 } played)
                return played.Clip.Length / 1000.0;
        return StunPoe2.HeavyStunSeconds;
    }

    // The animation row a stun plays on a monster or minion: the client looks the row up in the Actor's own animations, drops what the
    // Actor does and, when it lacks the row, logs an error and shows nothing. So one without it gets the next it has: HeavyStun, TakeHit
    // (the order of the client's own stun, 0x141e60a18), and Idle, which is ours: it holds the Actor still for the time. A variety the
    // clips file does not have keeps the stun's own row.
    private ushort StunAnimation(uint id, bool heavy)
    {
        ushort own = heavy ? StunPoe2.HeavyStunAnimation : StunPoe2.TakeHitAnimation;
        string? variety = MonsterIndex(id) is int i ? _monsters[i].VarietyId : FindMinion(id)?.Monster.VarietyId;
        if (variety is null || AnimationClips.VarietyOf(variety) is not { } v) return own;
        bool Has(string key) => AnimationClips.PlayedKey(variety, key) is not null || v.Stances?.Values.Any(s => s.Contains(key)) == true;
        if (heavy && Has("HeavyStun")) return own;
        return Has("TakeHit") ? StunPoe2.TakeHitAnimation : Has("Idle") ? StunPoe2.IdleAnimation : own;
    }

    // The client's side of a monster's stun: the animation for its time, and is_heavy_stunned for a heavy one.
    private IEnumerable<byte[]> ShowStun(uint id, StunPoe2.Outcome outcome, double seconds, double now, bool byHit = false)
    {
        bool heavy = outcome == StunPoe2.Outcome.Heavy;
        if (!byHit) yield return StunPoe2.ActorAnimation(id, (float)seconds, StunAnimation(id, heavy),
            heavy ? StunPoe2.Interruption.HeavyStun : StunPoe2.Interruption.LightStun);
        if (!heavy) yield break;
        if (!_heavyStunShown.ContainsKey(id)) yield return InstanceCombatPoe2.StatsUpdate(id, [(StunPoe2.IsHeavyStunnedKey, 1)]);
        _heavyStunShown[id] = now + seconds;
    }

    // The heavy stuns that ended: is_heavy_stunned back to 0 (a dead monster keeps it; its bar is hidden).
    private IEnumerable<byte[]> StunTick(double now)
    {
        // A stun no action hit carried this frame (an evaded or unsent hit) is not shown, and must not ride on a later hit.
        _playerHitStun = StunPoe2.Outcome.None;
        if (_pausedAt is not null) yield break;
        // The electrocutions (wave 92) and the player's ailments (InstanceSessionPoe2.PlayerAilments.cs).
        foreach (var m in StunBarTick(now).Concat(PlayerAilmentTick(now))) yield return m;
        if (_heavyStunShown.Count == 0) yield break;
        foreach (var (id, until) in _heavyStunShown.ToList())
        {
            if (now < until) continue;
            _heavyStunShown.Remove(id);
            if (id == PlayerId)
                foreach (var m in InstanceCombatPoe2.PlayerStatsUpdate(id, [(StunPoe2.IsHeavyStunnedKey, 0)])) yield return m;
            else yield return InstanceCombatPoe2.StatsUpdate(id, [(StunPoe2.IsHeavyStunnedKey, 0)]);
        }
    }
}
