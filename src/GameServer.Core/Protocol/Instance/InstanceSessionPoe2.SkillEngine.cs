using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The skill engine (K0, <c>skills/K0-engine.md</c>): a registry of skill behaviours keyed by ActiveSkills Id, filled by
/// each category in its own file through a partial method, the dispatch of a use to its behaviour (cost, cooldown,
/// action time, the 0x1c8 echo, held repeats, re-aims and releases), and the shared helpers the behaviours build on: a
/// scheduler, hits on monsters, area and line queries, projectiles, buffs and debuffs, damage over time and objects.
/// A skill without a behaviour keeps the older paths (weapon swings, Chaos Bolt, Unearth, Rolling Slam).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // ---- The registry ------------------------------------------------------------------------------------------------

    /// <summary>Every category's behaviours, built once. Each category implements its partial method in its own file
    /// (an unimplemented one is a no-op): K1 <c>InstanceSessionPoe2.Spells.cs</c>, K2 <c>.Attacks.cs</c>, K3
    /// <c>.Minions.Skills.cs</c> (minions, curses, offerings, buffs, persistent, auras, heralds, warcries, marks), K4
    /// <c>.Supports.cs</c>.</summary>
    public static SkillRegistryPoe2 Skills { get; } = BuildSkills();

    static SkillRegistryPoe2 BuildSkills()
    {
        var registry = new SkillRegistryPoe2();
        RegisterSpellSkills(registry);
        RegisterMinionSkills(registry);
        RegisterAttackSkills(registry);
        RegisterSpiritSkills(registry);
        RegisterSupportSkills(registry);
        RegisterBlockingSkills(registry);
        RegisterRunicTempering(registry);
        RegisterPinnacleOfPower(registry);
        RegisterWardSkills(registry);
        RegisterAmuletSkills(registry);
        RegisterAscendancySkills(registry);
        registry.Add("BloodstalkerPlayer", new SkillBehaviourPoe2((s, cast) => s.CastBloodstalker(cast)) { Held = false });
        foreach (var blink in BlinkGems) registry.Add(blink, new SkillBehaviourPoe2((s, cast) => s.CastBlink(cast)) { Held = false });
        RegisterBaseSkills(registry);
        RegisterWeaponSpells(registry);
        registry.Add("reflection", new SkillBehaviourPoe2((s, cast) => s.CastReflection(cast)) { Held = false });
        return registry;
    }

    static partial void RegisterSpellSkills(SkillRegistryPoe2 registry);    // K1
    static partial void RegisterMinionSkills(SkillRegistryPoe2 registry);   // Unearth
    static partial void RegisterAttackSkills(SkillRegistryPoe2 registry);   // K2
    static partial void RegisterSpiritSkills(SkillRegistryPoe2 registry);   // K3
    static partial void RegisterSupportSkills(SkillRegistryPoe2 registry);  // K4

    // Per-session behaviours that win over the registry's (tests, live experiments).
    private readonly Dictionary<string, SkillBehaviourPoe2> _skillOverrides = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SupportBehaviourPoe2> _supportOverrides = new(StringComparer.Ordinal);

    /// <summary>Gives this session a behaviour for a key, in place of the registry's (tests, live experiments).</summary>
    public void OverrideSkill(string key, SkillBehaviourPoe2 behaviour) { lock (_lock) _skillOverrides[key] = behaviour; }

    /// <summary>The same for a support's GrantedEffects Id.</summary>
    public void OverrideSupport(string effectId, SupportBehaviourPoe2 behaviour) { lock (_lock) _supportOverrides[effectId] = behaviour; }

    /// <summary>The buff definitions 0x1eb needs (data/poe2/buffs.json); <see cref="Poe2Buffs.Empty"/> sends no buff
    /// message (the buffs are still kept and timed on the server).</summary>
    public Poe2Buffs Buffs { get; set; } = Poe2Buffs.Empty;

    // The keys a skill id is known by: its ActiveSkills Id first, then its GrantedEffects Id. A socketed gem's come
    // from gems.json; the weapon's own skill from the main hand's ItemInherentSkills (its GrantedEffects Id).
    private IEnumerable<string> SkillKeys(uint skillId)
    {
        if (GemOf(skillId) is { } g)
        {
            foreach (var key in SkillDispatchPoe2.KeysOf(g.Gem)) yield return key;
        }
        else if (skillId == Poe2StartingSkills.WeaponGrantedSkillId && MainHand?.Grants is { } grants)
        {
            yield return grants.Id;
            if (_gemTable.ClientTables.ActiveSkillFor(grants.Id) is { } active) yield return active;
        }
    }

    internal (Poe2Gems.Gem Gem, int Level, byte Slot)? GemOf(uint skillId) => FindGemOf(skillId);

    private (Poe2Gems.Gem Gem, int Level, byte Slot)? FindGemOf(uint skillId)
    {
        // A grant has the gem's effect and level but no skill-slot supports.
        if (skillId == Poe2StartingSkills.WeaponGrantedSkillId && ReflectionGem is { } gem)
            return (gem, ReflectionLevel, byte.MaxValue);
        if (skillId == Poe2StartingSkills.WeaponGrantedSkillId && ThrowGem is { } thrown)
            return (thrown, ThrowLevel, byte.MaxValue - 3);
        if (skillId == Poe2StartingSkills.WeaponGrantedSkillId)      // the base's own skill, at the level it has now
            return MainHand?.Grants is { Levels: [var first, ..] } grants && BaseSkillGem(grants.Id) is { } based ? (based, first[0], byte.MaxValue) : null;
        if (skillId == Poe2StartingSkills.BlockingSkillId)
            return BlockingGem is { } blocking ? (blocking, BlockingSkillLevel, byte.MaxValue - 1) : null;
        // The hands' own attack, at the level its record is granted with and without supports: a melee one, a bow's Bow Shot, a crossbow's Crossbow Shot,
        // or a trap tool's throw, which the item table does not have.
        if (DefaultStrike(skillId) is { } strike) return (strike, Poe2StartingSkills.PlainLevel(strike, _level).GemLevel, byte.MaxValue - 2);
        if (IsItemSkill(skillId)) return ItemSkillOf(skillId);
        if (ModSkillRow(skillId) is not null) return ModSkillGem(skillId);
        if (skillId == Poe2StartingSkills.WeaponAttackId && WeaponAttackGem is { } trap && trap.Is("ThrowsTrap"))
            return (trap, Poe2StartingSkills.PlainLevel(trap, _level).GemLevel, byte.MaxValue - 2);
        if (skillId == Poe2StartingSkills.WeaponAttackId)
            return WeaponAttackGem is { } own && (WieldedClass() is Poe2Items.BowWieldable or Poe2Items.CrossbowWieldable || own.Is("Grenade")) && MainHand?.Attack is not null
                ? (own, Poe2StartingSkills.PlainLevel(own, _level).GemLevel, byte.MaxValue - 2) : null;
        if (HandSkillOf(skillId) is { } hand) return (hand.Effect, hand.Level, hand.Slot);
        if (SocketedGemOf(skillId) is { } socketed) return socketed;
        uint slot = InstanceGemsPoe2.SlotOf(skillId);
        return slot < InstanceGemsPoe2.GemSlotCount && _gems.TryGetValue((byte)slot, out var g)
            ? (WithSupportQuality(g.Gem, (byte)slot), EquippedLevel(g.Gem, g.Level, (byte)slot), (byte)slot) : null;
    }

    // The behaviour of a skill id and the key it was found under, or null (the older paths handle it).
    private (string Key, SkillBehaviourPoe2 Behaviour)? BehaviourOf(uint skillId)
    {
        foreach (var key in SkillKeys(skillId))
        {
            if (_skillOverrides.TryGetValue(key, out var own)) return (key, own);
            if (Skills.Find(key) is { } found) return (key, found);
        }
        // Any other spell gem whose damage the spells' model can place, so a gem not named in Poe2SpellKeys plays too.
        if (GemOf(skillId) is not { } g) return null;
        if (GeneralRoute(g.Gem, g.Level) is { } general) return (g.Gem.Effect.Id, general == SkillRoutePoe2.GeneralChannel ? GeneralChannel : GeneralSpell);
        return g.Slot < byte.MaxValue - 3 && ActsOnly(g.Gem, g.Level) ? (g.Gem.Effect.Id, g.Gem.Is("Instant") ? InstantAction : ActionOnly) : null;
    }

    // A gem that is no attack, and that no code of the server plays (a buff, a movement, a link): its action, cost, cooldown and conditions, and
    // nothing else. Without this its record, which carries the hand's stats, was played as a hit with the weapon.
    // Inferred: that one of type Instant runs beside the action in progress.
    private static readonly SkillBehaviourPoe2 ActionOnly = new((_, _) => []) { Held = false }, InstantAction = new((_, _) => []) { Held = false, Instant = true };

    private readonly Dictionary<(string Effect, int Level), bool> _actsOnly = [];

    private bool ActsOnly(Poe2Gems.Gem gem, int level) => _actsOnly.TryGetValue((gem.Effect.Id, level), out bool known) ? known
        : _actsOnly[(gem.Effect.Id, level)] = HasActionOnly(gem, level);

    /// <summary>Whether nothing but the action of a skill gem is played. One without the types that are asked here keeps the weapon's hit.</summary>
    internal static bool HasActionOnly(Poe2Gems.Gem gem, int level) => gem.Kind == Poe2Gems.SkillKind && gem.SkillTypes is { Count: > 0 }
        && !GemCoveragePoe2.NotCastTypes.Any(gem.Is) && !gem.Is("ThrowsTrap") && !gem.Is("CrossbowAmmoSkill") && !gem.Effect.Minion && gem.Effect.MinionType == Poe2Gems.NoMinionType
        && Poe2SkillKinds.Of(gem.Effect.Id) is null && !GemCoveragePoe2.PlaysAsSpell(gem, level) && AttacksPoe2.ShapeOf(gem, gem.At(level)?.Combat) is null
        && Skills.Find(gem.Effect.Id) is null && (gem.Effect.ActiveSkill is not { } active || Skills.Find(active) is null);

    private static readonly SkillBehaviourPoe2 GeneralSpell = new((s, cast) => s.SpellUse(cast));
    private static readonly SkillBehaviourPoe2 GeneralChannel =
        new((s, cast) => s.SpellUse(cast)) { Echo = false, WhileMoving = true, Release = (s, cast) => s.SpellChannelEnd(cast) };

    private readonly Dictionary<(string Effect, int Level), SkillRoutePoe2?> _generalRoutes = [];

    // SkillDispatchPoe2.GeneralOf, once per effect and level.
    private SkillRoutePoe2? GeneralRoute(Poe2Gems.Gem gem, int level) =>
        _generalRoutes.TryGetValue((gem.Effect.Id, level), out var known) ? known
            : _generalRoutes[(gem.Effect.Id, level)] = SkillDispatchPoe2.GeneralOf(gem, level);

    private SupportBehaviourPoe2? SupportBehaviourOf(string effectId) =>
        _supportOverrides.TryGetValue(effectId, out var own) ? own : Skills.FindSupport(effectId);

    // ---- Dispatch ----------------------------------------------------------------------------------------------------

    /// <summary>The time a use's action takes, in seconds: a spell's cast time (base_spell_cast_time_ms of its main set,
    /// else GrantedEffects CastTime), an attack's weapon time over its record's attack speed (the level's
    /// AttackSpeedMultiplier and the supports', <see cref="AttacksPoe2.AttackSeconds"/>), the gem's added time in it;
    /// 0.5 s without either (ours).</summary>
    internal static double ActionSeconds(Poe2Gems.Effect? effect, Poe2Gems.Combat? combat, AttackPoe2? weapon)
    {
        int cast = BaseCastMs(effect, combat);
        // One that is neither an attack nor a spell takes its own time (0x141d86980, OwnUseTime).
        bool attack = effect?.Is("Attack") == true || (effect?.Is("Spell") != true && weapon is not null && !(OwnUseTime && cast > 0));
        // An attack: the main hand's time as the client asks for it (Poe2AttackTime; the off hand's choice is the
        // session's, PlayerAttackClock).
        if (attack && weapon is { } w) return AttacksPoe2.AttackSeconds(w.AttackMs, combat);
        // K4: the supports' attack / cast speed (Poe2Gems.Combat.ActionTimeMultiplier, 1 without supports).
        return (cast > 0 ? cast / 1000.0 : weapon is { } any ? any.AttackMs / 1000.0 : 0.5) * (combat?.ActionTimeMultiplier ?? 1)
            + (cast > 0 ? (combat?.AddedCastMs ?? 0) / 1000.0 : 0);
    }

    /// <summary>A spell's base cast time in ms before any speed: base_spell_cast_time_ms of its main set when set, else
    /// GrantedEffects CastTime (0 without either). The skill record sends it as virtual_base_spell_cast_time_ms
    /// (<see cref="InstanceGemsPoe2.CastTimeStats"/>), from which the client times the cast's animation.</summary>
    internal static int BaseCastMs(Poe2Gems.Effect? effect, Poe2Gems.Combat? combat) =>
        combat?.Sets?.FirstOrDefault(s => s.Set == 0)?.Stats.GetValueOrDefault("base_spell_cast_time_ms") is > 0 and var c ? c
        : effect?.Sets is [var main, ..] && main.Stats.GetValueOrDefault("base_spell_cast_time_ms") > 0 ? main.Stats["base_spell_cast_time_ms"]
        : effect?.CastMs ?? 0;

    // The cast of a use: the gem's data with the supports applied, where it goes and when its action runs.
    private SkillCastPoe2 CastOf(GrantedSkillPoe2 skill, string key, ushort flags, uint? target, (int X, int Y) aim, double now,
        bool repeat, SkillBehaviourPoe2? behaviour, (int X, int Y)? origin = null)
    {
        var gem = GemOf(skill.Id);
        var supports = gem is { } g ? SupportsOf(g.Slot) : [];
        var combat = gem is { } h ? AtActionSpeed(InstanceGemsPoe2.SupportedCombat(h.Gem, h.Level, supports, SkillPlayerStats())) : null;   // K4: compatible supports, speed; the player's skill stats
        var from = origin ?? Walk.Look(now);
        int? monster = target is uint t ? MonsterIndex(t) : null;
        if (monster is int m) { var c = MonsterCell(m, now); aim = (c.X - from.X, c.Y - from.Y); }
        var weapon = AttackPoe2.Of(skill);
        var cast = new SkillCastPoe2(skill.Id, key, skill, gem?.Gem, gem?.Level ?? 1, gem?.Gem.Effect, combat, supports, weapon,
            flags, target, monster, from, aim, now, origin is null ? Math.Max(now, _attackFreeAt) : now, 0, repeat) { Sequence = UpcomingSequence(PlayerId) };
        cast = cast with { Seconds = behaviour?.Seconds?.Invoke(cast) ?? ActionSeconds(cast.Effect, cast.Combat, cast.Weapon) };
        // Neither an attack nor a spell: its own time by the skill speed, which its quality raises too.
        if (key == TemperEffect && cast.Effect is { CastMs: > 0 } temper)
            cast = cast with { Seconds = temper.CastMs / 1000.0 / Math.Max(0.01, 1 + (SkillPlayerStats()?.GetValueOrDefault("skill_speed_+%") ?? 0) / 100.0) };
        // Spark's infused set has a cast time of its own.
        if (gem?.Gem.Effect.Id == "SparkPlayer" && SpellDefOf(cast) is { } spark && WouldInfuse(spark, skill.Id, InfusionPoe2.Cold)
            && spark.Parts.FirstOrDefault(p => p.Id == "SparkColdInfusedPlayer")?.Stat("base_spell_cast_time_ms") is > 0 and var ms)
            cast = cast with { Seconds = cast.Seconds * ms / spark.CastTimeMs };
        if (OffenceDamage(cast, now) is { } typed) cast = cast with { TypedDamage = typed };
        foreach (var (support, level) in supports)
            if (SupportBehaviourOf(support.Effect.Id)?.Cast is { } change) cast = change(cast, support, level);
        ApplySupportModifiers(ref cast);   // the player's own area, projectiles and duration too, so also without a support
        return cast;
    }

    /// <summary>Whether every skill with a behaviour of its own asks for the weapons its gem names, as the others do: Blade Plunge began with a wand
    /// (Game_POE2_WEAPON_ALWAYS_ASKED).</summary>
    public static bool WeaponAlwaysAsked { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_WEAPON_ALWAYS_ASKED") != "0";

    // A use (0x1a5) of a skill with a behaviour: null when it has none (the older paths answer it). Refused (nothing
    // sent, no cost): a cooldown not ready, too little mana. Else the action in progress ends, the cost is paid, the
    // cooldown starts, the action's time is set, a held behaviour keeps the hold, and the echo (0x1c8) and the
    // behaviour's messages go out.
    private IReadOnlyList<byte[]>? UseRegistered(uint skillId, ushort flags, uint? target, (int X, int Y) aim, double now, bool repeat = false)
    {
        if (_player.Skills?.FirstOrDefault(s => s.Id == skillId) is not { } skill || BehaviourOf(skillId) is not { } found) return null;
        var (key, behaviour) = found;
        if (!repeat && RecallWeapon(skillId, now) is { } recalled) return recalled;
        if (IsOneAction(key) && (AttackPoe2.Of(skill) is null || AttackRefused(skillId, now)))
        {
            if (!repeat) return [];
            _held = null;
            return ReleaseRegistered(now);
        }
        if ((WeaponAlwaysAsked && !repeat || ReferenceEquals(behaviour, ActionOnly) || ReferenceEquals(behaviour, InstantAction)) && GemOf(skillId) is { } bare && !AttacksPoe2.WeaponAllows(bare.Gem, WieldedClass())
            && !(bare.Gem.Effect.Is("ShieldSkill") && AttacksPoe2.WeaponAllows(bare.Gem, OffHand?.Wieldable ?? 0))) return [];     // Raise Shield and Parry name what the other hand holds
        // Profane Ritual: its corpse is the action's target, so that the client marks the same one.
        Corpse? marked = null;
        if (key == RitualEffect)
        {
            var own = Walk.Cell(now);
            marked = RitualCorpse(target, (own.X + aim.X, own.Y + aim.Y), now);
            if (marked is not null) (target, aim) = (marked.Id, (marked.Cell.X - own.X, marked.Cell.Y - own.Y));
        }
        if (key == SacrificeRitualEffect)
        {
            marked = RareCorpse(target, now);
            if (marked is null && !SacrificesHimself) return [];
            target = marked?.Id;
            if (marked is not null && Walk.Cell(now) is var here) aim = (marked.Cell.X - here.X, marked.Cell.Y - here.Y);
        }
        // A channel that a stun or a freeze cut begins again (InterruptActions): the client's action is gone.
        bool goesOn = repeat && !HeldChannelCut(key, skillId) && _cutChannel != skillId;
        var cast = CastOf(skill, key, flags, target, aim, now, goesOn, behaviour);
        if (key == TempestEffect && _tempest is not null) return [];   // its cooldown stands still while the storm lasts
        if (key == RitualEffect && marked is null)
        {
            CancelAttack(now);
            BeginCast(skillId, cast.Seconds, now);
            return [StartPlayerAction(cast.From.X, cast.From.Y, cast.AimCell.X, cast.AimCell.Y, skillId, flags, null)];
        }
        // A channelled spell (Incinerate, Flameblast) checks its cooldown on the first use only and starts it when the
        // button is let go (SpellChannelEnd): checked on every held repeat, Flameblast's 10 s cooldown stopped its stages
        // from building after the first one.
        using var source = measure?.Enter(measure.Emit("cast_attempt", now, PlayerId, target,
            new { key, gem_level = cast.Gem is null ? (int?)null : cast.Level, supports = cast.Supports.Select(s => new { id = s.Gem.Effect.Id, s.Level }).ToArray(),
                cast.DamageMore, cast.Seconds, repeat }, skillId, action: true));
        if (MonkBuffRefused(key, cast, now) || !goesOn && BubbleRefused(skillId)) return [];
        bool channel = Poe2SpellKeys.Channels.Contains(key) || ReferenceEquals(found.Behaviour, GeneralChannel) || key == RunicTemperingSkill;
        bool bypasses = BypassesCooldown(cast, now);
        if (key == UnleashEffect && UnleashWaits(now)) return [];
        bool staffOnly = key == UnleashEffect && !behaviour.Instant && !repeat && StaffEmpowerOnly(skillId);
        if (!((channel || behaviour.OneChannel) && goesOn) && (GloryRefused(skillId) || UnboundRefused(skillId)
            || (staffOnly ? MissingCharges(skillId, now) : ChargesRefused(skillId, now)) || !bypasses && !CooldownReady(cast, now))) return [];
        bool startsFuel = StartsFuelChannel(skillId);   // Incinerate (InstanceSessionPoe2.Fuel.cs)
        if ((!repeat || startsFuel) && LacksFuel(skillId))
        {
            if (!repeat) return [];
            _held = null;
            return ReleaseRegistered(now);
        }
        if (!SpendMana(skillId, out var spent))
        {
            if (repeat) _held = null;
            return repeat && IsOneAction(key) ? ReleaseRegistered(now) : [];
        }
        var sacrificed = new List<byte[]>();
        cast = SacrificeShield(cast, now, sacrificed);
        if (_flasksConsumed.TryGetValue(skillId, out var flasks))
        {
            cast = cast with { FlaskCharges = flasks };
            if (cast.TypedDamage is not null && OffenceDamage(cast, now) is { } gained) cast = cast with { TypedDamage = gained };
        }
        if (EmpoweredByTempest(cast) is var empowered && !ReferenceEquals(empowered, cast))
            cast = empowered.TypedDamage is not null && OffenceDamage(empowered, now) is { } more ? empowered with { TypedDamage = more } : empowered;
        int counted = _usesCounted;
        // From the next use on; an attack's path has counted it already, and a channel is one use.
        IEnumerable<byte[]> Counted() => goesOn && (channel || behaviour.OneChannel) || _usesCounted != counted ? [] : GainTailwind(skillId, now);
        if (behaviour.Instant || IsInstant(skillId))   // beside the action in progress
        {
            cast = cast with { Start = now, Seconds = 0 };
            StartCooldown(cast);
            var instant = sacrificed;
            cast = SpendTribute(cast, now, instant);
            var taken = ConsumeSkillCharges(cast, now);     // before the behaviour, as below
            return [.. instant, StartPlayerAction(cast.From.X, cast.From.Y, cast.AimCell.X, cast.AimCell.Y, skillId, flags, cast.Monster is not null ? target : null), .. spent, .. behaviour.Use(this, cast), .. taken, .. Counted()];
        }
        CancelAttack(now);
        _approach = null;
        _cutChannel = null;
        if (!goesOn) BeginUse(now, skillId);
        cast = cast with { Start = Math.Max(now, _attackFreeAt), Seconds = cast.Seconds / ChargedSpeed(skillId) };
        // A held channel's repeat (Cyclone's, a raised shield's) sends no 0x1c8: it goes on in the action the client has, unless a stun cut it.
        if (goesOn && !behaviour.Echo && (!channel || _spellChannel?.SkillId == skillId)) cast = cast with { Sequence = _clientSequence };
        if (!channel) StartUseCooldown(cast);
        _attackFreeAt = cast.Start + cast.Seconds;
        if (!goesOn || !IsOneAction(key)) NoteActionTiming(skillId, cast.Start, cast.Seconds);
        _held = behaviour.Held ? new HeldUse(skillId, flags, cast.Monster is not null ? target : null, cast.Aim) : null;
        _heldCast = cast;
        if (!repeat || startsFuel) BeginFuelBurn(skillId, cast.Start);
        BeginRunningCost(skillId, cast.Start);
        var sent = sacrificed;
        cast = SpendTribute(cast, now, sent);
        var charges = ConsumeSkillCharges(cast, now);   // wave 83: before the behaviour, which reads ConsumedCharges
        if (behaviour.Echo && !staffOnly)
        {
            var at = cast.AimCell;
            // Herself too when the client says so: AddBuffToTarget (Eclipse) does not start without a target that lives (0x141d99db0).
            bool aimed = cast.Monster is not null || marked is not null || target == PlayerId;
            sent.Add(StartPlayerAction(cast.From.X, cast.From.Y, at.X, at.Y, skillId, aimed ? flags : GroundFlags(flags), aimed ? target : null));
            NoteClientAction(skillId, _attackFreeAt);   // before the hits this tick may still send (ScheduledTick)
        }
        sent.AddRange(behaviour.Use(this, cast));
        if (staffOnly && _unleash is { Repeats: > 0 } ready)
            sent.Add(InstanceShopPoe2.ChatLine($"Unleash ready. The next eligible spell repeats {ready.Repeats} more times."));
        sent.AddRange(spent);
        sent.AddRange(charges);
        sent.AddRange(Counted());
        return sent;
    }

    // The last cast of the held skill (its re-aims and release get it with the new aim).
    private SkillCastPoe2? _heldCast;

    /// <summary>The action the held skill's last cast belongs to (tests).</summary>
    internal ushort? HeldSequence { get { lock (_lock) return _heldCast?.Sequence; } }

    // Whether a held skill with a behaviour goes on while the player walks.
    private bool HeldWhileMoving(uint skillId) =>
        BehaviourOf(skillId) is { } b && (b.Behaviour.WhileMoving ?? GemOf(skillId)?.Gem.Effect.Is("UsableWhileMoving") ?? false);

    // The next action of a held skill with a behaviour, once the last one has ended; null: not such a skill.
    private IReadOnlyList<byte[]>? HeldRegistered(HeldUse held, double now)
    {
        if (BehaviourOf(held.SkillId) is null) return null;
        if (now < _attackFreeAt) return [];
        // A target that died: the hold goes on at the ground where it fell.
        // One away for an intermission is no target either until it is back.
        bool away = held.Target is uint boss && MonsterIndex(boss) is int b && BossUntargetable(b, now);
        uint? target = held.Target is uint t && MonsterIndex(t) is not null && !away ? t : null;
        var aim = held.Aim;
        if (held.Target is uint gone && target is null)
        {
            var player = Walk.Cell(now);
            if (MonsterSlot(gone) is int i) { var fell = MonsterCell(i, now); aim = (fell.X - player.X, fell.Y - player.Y); }
        }
        var sent = UseRegistered(held.SkillId, held.Flags, target, aim, now, repeat: true) ?? [];
        if (away && _held is { } goesOn && goesOn.SkillId == held.SkillId) _held = goesOn with { Target = held.Target };
        return sent;
    }

    // A re-aim (0x1a8) of the held skill with a behaviour: the hold's aim, and the behaviour's ReAim. Null: not such a skill.
    private IReadOnlyList<byte[]>? ReAimRegistered(uint skillId, (int X, int Y) aim, double now)
    {
        if (BehaviourOf(skillId) is not { } found) return null;
        if (_held is { } held && held.SkillId == skillId) _held = held with { Target = null, Aim = aim };
        if (found.Behaviour.ReAim is { } reAim && _heldCast is { } cast && cast.SkillId == skillId)
        {
            _heldCast = cast with { Aim = aim, From = Walk.Cell(now), Now = now, Target = null, Monster = null };
            return [.. reAim(this, _heldCast)];
        }
        return [];
    }

    // The button let go (0x1ac): the hold ends, and the held skill's behaviour gets its Release.
    private IReadOnlyList<byte[]> ReleaseRegistered(double now)
    {
        var cast = _heldCast;
        _heldCast = null;
        if (InStance(now)) return LeaveStance(now, finish: true);
        LetGoTimed(now);
        if (cast is not null && BehaviourOf(cast.SkillId)?.Behaviour.Release is { } release)
            return [.. release(this, cast with { Now = now, From = Walk.Cell(now) }), .. EndFuelBurn(now)];
        return [.. EndBeats(now), .. EndFuelBurn(now)];
    }

    // ---- Cooldowns and stored uses: InstanceSessionPoe2.Cooldowns.cs (wave 83) ------------------------------------------

    // ---- The scheduler -----------------------------------------------------------------------------------------------

    // Player: scheduled while the player's own work ran (a use, a cast's release, a projectile's flight: _playerWork,
    // InstanceSessionPoe2.FrameSync.cs), so the frames wake for it at its time (PlayerDueAt).
    private sealed record Scheduled(double At, long Order, Func<double, IEnumerable<byte[]>> Run, bool Cancellable, CombatMeasurementPoe2.Link? Trace,
        bool Player = false);

    private readonly List<Scheduled> _scheduled = [];
    private long _scheduleOrder;

    /// <summary>Runs <paramref name="run"/> at the first tick at or after <paramref name="at"/> (seconds, the session's
    /// clock), in time order then the order scheduled, with <paramref name="at"/> as its time; its messages go out with
    /// that tick. <paramref name="cancellable"/>: dropped by
    /// the next use or by a dodge (a cast not released yet; a released projectile's flight must not be).</summary>
    internal void Schedule(double at, Func<double, IEnumerable<byte[]>> run, bool cancellable = false) =>
        _scheduled.Add(new(at, _scheduleOrder++, run, cancellable, measure?.Current, _playerWork));

    /// <summary>The same for an action without messages.</summary>
    internal void ScheduleAction(double at, Action<double> run, bool cancellable = false) =>
        Schedule(at, t => { run(t); return Array.Empty<byte[]>(); }, cancellable);

    // The cancellable entries not run yet go (CancelAttack with dropCasts).
    private void CancelScheduled(double now)
    {
        _scheduled.RemoveAll(s => s.Cancellable && s.At > now);
        if (_load?.At > now) _load = null;
        EndClipMove(now);
        _useToSpend = null;
        _charging = null;
        _rampage = null;
        _chariotCut = _chariot is not null;
    }

    // How long something that began now has lasted at a time (the game's clock stands still in a pause).
    private static Func<double, double> LastedFrom(double now) => at => at - now;
    // The entries due by now, in time then schedule order. Each runs with its own time (the event's, not the tick's: a
    // strike 10 ms after a release is worked out where things were then), so what it schedules that is due by now runs
    // in this tick too; its messages go out now.
    // playerOnly: only the player's entries (DueTick); the others wait for the frame's tick, as before.
    // Nothing runs while the client is paused, though the Gateway ticks on: the game time stands still (InstanceSessionPoe2.Pause.cs).
    private IEnumerable<byte[]> ScheduledTick(double now, bool playerOnly = false)
    {
        if (_pausedAt is not null) yield break;
        SpellOrbLeashes(now);
        FlameblastOrbTick(now);
        for (int guard = 0; guard < 256; guard++)
        {
            var next = _scheduled.Where(s => s.At <= now && (s.Player || !playerOnly)).OrderBy(s => s.At).ThenBy(s => s.Order).FirstOrDefault();
            if (next is null) yield break;
            _scheduled.Remove(next);
            using var source = measure?.Enter(next.Trace);
            // What it schedules belongs to the same side (a release's flights, a flight's hits).
            bool outer = _playerWork;
            _playerWork = next.Player;
            try
            {
                foreach (var m in next.Run(next.At)) yield return m;
            }
            finally { _playerWork = outer; }
        }
    }

    // ---- Hits --------------------------------------------------------------------------------------------------------

    /// <summary>Grid cells per unit of an area radius stat (active_skill_base_area_of_effect_radius and the like, and a
    /// hit's radius in gems.json): one. The client compares the radius with whole cells as it is, dx² + dy² ≤ (radius + the
    /// target's targeting size)² (27643583: the getter 0x141c22980, the tests 0x14170b160, 0x141d56d60, 0x141eb5ab0), and
    /// multiplies it by 250/23 only to draw it. The official server does the same: Lightning Arrow's beams, radius 32, reach 32
    /// cells and the target's size. The client shows a radius of 10 as one metre, so a metre in its texts is taken as 10 cells.
    /// The distances that are not areas (bell_distance_limit_for_recall 0x141dc5ba1, arc_chain_distance 0x141faa52e,
    /// vivid_stag_spacing 0x141ff60b6) are cells too. <see cref="UnitsPerCell"/> stays for world units (positions, projectile
    /// speeds, the weapons' attack distance).</summary>
    public const double CellsPerAreaUnit = 1;

    /// <summary>An area radius stat's value in grid cells (<see cref="CellsPerAreaUnit"/>).</summary>
    public static double AreaCells(double units) => units * CellsPerAreaUnit;

    /// <summary>The same with the area's factor, cut to a whole unit as the client cuts each of a skill's radii: the first, the
    /// secondary and the tertiary one (<see cref="SkillModifiers.Radius"/>).</summary>
    public static double AreaCells(double units, double factor) => AreaCells(SkillModifiers.Radius(units, factor));

    /// <summary>The 0x1cd flags for a cast's hits: a spell's as Chaos Bolt's (0x4090, live), an attack's as a melee
    /// swing's (0x4201). The element bits are a guess (InstanceSkillsPoe2.SpellChaosHitFlags).</summary>
    internal static ushort HitFlags(SkillCastPoe2 cast) =>
        cast.Is("Spell") || (!cast.Is("Attack") && cast.Weapon is null) ? InstanceSkillsPoe2.SpellChaosHitFlags : InstanceSkillsPoe2.MeleeHitFlags;

    /// <summary>A damage roll in [min, max] (the session's random).</summary>
    internal int Roll((int Min, int Max) range) => _random.Next(range.Min, Math.Max(range.Min, range.Max) + 1);

    /// <summary>
    /// A hit of <paramref name="cast"/> on the i-th monster: the supports' damage changes, the action hit (0x1cd: the
    /// client's flinch and hit effects; with the attacker's current action when <paramref name="withAction"/>, as a melee
    /// swing that is still playing), the damage (0x1cf, at 0 the death, experience, drop and flask charges), the supports'
    /// after-hit messages; the monster turns on the player. Nothing when it is already dead. <paramref name="byType"/>:
    /// the damage has met the supports' and the monster's defences by type already (a spell's, SpellHit).
    /// </summary>
    internal List<byte[]> HitMonster(SkillCastPoe2 cast, int monster, int damage, double now, bool withAction = false,
        ushort? flags = null, bool projectile = false, bool calculated = false, bool byType = false, (int X, int Y)? origin = null, short? knockback = null)
    {
        var sent = new List<byte[]>();
        if (monster < 0 || monster >= _monsters.Count || _monsterLife[monster] <= 0 || BossTakesNone(monster, now)) return sent;
        using var source = measure?.Enter(measure.Emit("hit", now, PlayerId, MonsterId(monster),
            new { input = damage, cast.Key, weapon = MainHand?.Id }, cast.SkillId));
        foreach (var id in cast.SupportIds)
            if (SupportBehaviourOf(id)?.Damage is { } change) damage = change(cast, monster, damage);
        int supported = damage;
        // Wave 101, Game_POE2_PASSIVE_DAMAGE; not on a damage the client's calculators made (`calculated`: a spell part's,
        // OffenceSpellDamage; a cast's TypedDamage is left out by PassiveDamage itself): the increases are in it.
        if (!calculated) damage = PassiveDamage(cast, damage, monster);
        // A spell the registry does not play by its parts (SpellHit rolls its own).
        if (!byType && OffenceCalc && cast.Is("Spell") && damage > 0)
            damage = (int)Math.Round(damage * SpellCriticalFactor(cast, PlayerOffenceLocked(cast, now), monster, now), MidpointRounding.AwayFromZero);
        int afterPassives = damage;
        BeforeSkillHit(cast, monster, byType, ref damage);
        if (!byType)
        {
            damage = (int)Math.Round(damage * SpiritHitMore(monster, now)[MainType(cast)], MidpointRounding.AwayFromZero);
            GainAffinity(DamagePoe2.From(e => e == MainType(cast) ? damage : 0), now);
        }
        if (!byType && OffenceCalc && cast.Is("Spell") && damage > 0)
            EnergyOnSpellCritical(cast.SkillId, damage * MonsterTakenMore(monster, _playerHitElements, now, cast.SkillId), monster, now);   // as AdjustHit takes it
        if (MonsterPinned(monster, now)) knockback = null;   // "preventing them moving, being moved or evading"
        int before = _monsterLife[monster];
        measure?.Emit("modifiers", now, PlayerId, MonsterId(monster), new { afterSupportBehaviours = supported, afterPassives, afterConditional = damage }, cast.SkillId);
        NoteHitSkill(monster, cast.SkillId);   // wave 95: its kill's and stun's charges
        if (_gasClouds.Count + _minionGas.Count + _spellGas.Count + _oil.Count + _oiled.Count + _spears.Count + _explosiveSpears.Count + _lodged.Count + _trapBombs.Count + _plannedGrenades.Count > 0 && IsDetonator(GemOf(cast.SkillId)?.Gem)) Schedule(now, t => DetonateAround(MonsterCell(monster, t), 0, t));
        if (_spearheads.ContainsKey(monster) || _bombs.Exists(b => b.Monster == monster)) Schedule(now, t => DetonateSpearheads(GemOf(cast.SkillId)?.Gem, monster, t));
        Provoke(monster);
        var from = origin ?? Walk.Look(now);
        var to = MonsterCell(monster, now);
        byte angle = InstanceSkillsPoe2.HitAngle(to.X - from.X, to.Y - from.Y);
        sent.Add(TrackHit(projectile && ProjectileHitAction
            ? PlayerProjectileHit(cast.SkillId, MonsterId(monster), flags ?? HitFlags(cast), angle, now, knockback, cast.Sequence)
            : InstanceSkillsPoe2.ActionHit(cast.By ?? PlayerId, MonsterId(monster), flags ?? HitFlags(cast), angle,
                cast.By is { } by ? _actionSequences.TryGetValue(by, out ushort n) ? ActionSequence(n) : NoActionSequence : withAction ? _clientSequence : null, knockback: knockback),
            monster, now));
        if (knockback is short push)
        {
            PushMonster(monster, angle, push, now);
            KnockedBack(monster, cast.SkillId, now);
        }
        if (cast.ByTotem) _hitStunIncrease = TotemStunIncrease(now);
        sent.AddRange(DamageMonster(monster, Math.Max(0, damage), now, mitigated: byType));
        if (cast.ByTotem)
        {
            _hitStunIncrease = 0;
            sent.AddRange(TotemHit(monster, now));
        }
        foreach (var id in cast.SupportIds)
            if (SupportBehaviourOf(id)?.Hit is { } after) sent.AddRange(after(this, cast, monster, damage, now));
        NoteHitKind(cast, monster, projectile, now);
        AfterSkillHit(cast, monster, damage, now, sent);
        sent.AddRange(SpiritAfterHit(monster, before, now));
        return sent;
    }

    /// <summary>Whether a projectile's hit (0x1cd) names the cast's detached clone, the action that owns the client's
    /// projectiles (<see cref="InstanceSkillsPoe2.ProjectileHit"/>); on by default, Game_POE2_PROJECTILE_HIT_ACTION=0
    /// sends it with no action as before.</summary>
    public bool ProjectileHitAction { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_PROJECTILE_HIT_ACTION") != "0";

    /// <summary>Whether a player projectile's hit names the cast itself while it is still the client's current action
    /// (<see cref="PlayerProjectileHit"/>); on by default, Game_POE2_PROJECTILE_HIT_CAST=0 names the detached clone
    /// always, as before.</summary>
    public bool ProjectileHitCast { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_PROJECTILE_HIT_CAST") != "0";

    // The player's action the client was last sent (0x1c8 with sequence 0xffff: the client's current action, Actor
    // +0x238): its skill, and when it ends (its action time; a direction move that drops it ends it at once).
    private uint? _clientActionSkill;
    private double _clientActionEnds;

    // A 0x1c8 of the player's has gone (or is going) out ahead of what follows.
    private void NoteClientAction(uint skillId, double ends) => (_clientActionSkill, _clientActionEnds) = (skillId, ends);

    /// <summary>
    /// The action hit (0x1cd) of a player projectile of <paramref name="skillId"/> due at <paramref name="now"/>: bound to
    /// the cast itself (kind 0x11, sequence 0xffff, no detach index) while a cast of that skill is the client's current
    /// action, else to the cast's first detached clone (kind 0x31, <see cref="InstanceSkillsPoe2.ProjectileHit"/>).
    /// Why: the hit's handler (0x141e56ae0) and ProcessDamagePackageInternal (0x141e59bab) look an indexed hit up in the
    /// detached list +0x270 only, and an unindexed one in the current action +0x238 / +0x240 only, by sequence. The clone
    /// is made in the client's animation pass of the contact frame, after that frame's messages, and is in +0x270 only
    /// until it finishes (Finish 0x141987e30; the Actor's update 0x141e52624 calls vtable +0x110 = 0x141e5a7c0, which
    /// erases it at 0x141e5a8db). Live (logs/combat-client-20261201b.log, Spark) the clone was found
    /// only from the contact to 110-160 ms after it: 141 of 803 hits; the release's own hits came before the clone and
    /// the farther ones after it, with no action, so without the skill's stats (0x141e56c00: a zeroed pair instead of
    /// 0x141980eb0's; Spark's damage_hit_effect_index 1009 among them) and no hit effect. The cast was the current
    /// action at 786 of those 803 hits. The clone and the cast carry the same action id (+0x120), skill (+0xf8) and
    /// sequence (copy constructor 0x14197a7b0), so the skill's stats (0x141980eb0), the action's hit calls (every
    /// projectile action's vtable +0x450 is 0x14010c9b0, a no-op; +0x458 the base 0x141a4c6e0 in 97 of 100) and its hit
    /// events (0x141e5ebd0: the Actor's table +0x450 by action id) are the same either way. A queued hit (kind bit 0
    /// clear, 0x141e56ccb) is no way out: when its action reaches its hit point (0x14197d780) or ends (0x141e5a7c0), the
    /// queue's pass (0x141e56e20 → 0x141e57020) plays only entries with bit 0 set; an unconfirmed one goes to the Actor's
    /// vtable +0x320 (0x14010c9b0, a no-op) or stays, until a confirming message (Actor case 0x14215a7d4 → 0x141e567d0),
    /// which looks the action up as the hit itself would.
    /// </summary>
    internal byte[] PlayerProjectileHit(uint skillId, uint target, ushort flags, byte angle, double now, short? knockback = null, ushort? use = null) =>
        ProjectileHitCast && _clientActionSkill == skillId && now < _clientActionEnds
            ? HitPlacesPoe2.Placed(InstanceSkillsPoe2.ActionHit(PlayerId, target, flags, angle, _clientSequence, knockback: knockback), use ?? _clientSequence, PlayerId, _hitClone)
            : ShotHit(PlayerId, target, flags, angle, knockback, use ?? _clientSequence);

    // The clone that owns the projectile whose hit is being dealt; null: not known (a fork's, a hit without a projectile).
    private byte? _hitClone;

    private byte[] ShotHit(uint attacker, uint target, ushort flags, byte angle, short? knockback, ushort sequence) =>
        HitPlacesPoe2.Placed(InstanceSkillsPoe2.ProjectileHit(attacker, target, flags, angle, knockback, sequence, HitPlacesPoe2.Enabled ? _hitClone : null), sequence, attacker, _hitClone);

    // Hooks for one generic pass over a cast's supports (K4's InstanceSessionPoe2.Supports.cs may implement them; an
    // unimplemented one is a no-op): the cast before it runs (more projectiles, damage, radius, action time), a hit's
    // damage before it lands (conditional more, culling), what follows a hit (leech, life on cull), and a use's
    // cooldown (Hourglass's added cooldown, cooldown recovery: SkillCooldownPoe2.Of since wave 83).
    partial void ApplySupportModifiers(ref SkillCastPoe2 cast);
    partial void BeforeSkillHit(SkillCastPoe2 cast, int monster, bool byType, ref int damage);
    partial void AfterSkillHit(SkillCastPoe2 cast, int monster, int damage, double now, List<byte[]> sent);

    /// <summary>Damage without a hit (damage over time, a degen): 0x1cf only, and the death at 0.</summary>
    internal IEnumerable<byte[]> DamageMonsterQuietly(int monster, int damage, double now)
    {
        if (monster < 0 || monster >= _monsters.Count || _monsterLife[monster] <= 0) return [];
        _beyondSight = true;
        try { return DamageMonster(monster, Math.Max(0, damage), now, hit: false).ToList(); }
        finally { _beyondSight = false; }
    }

    /// <summary>Whether the i-th monster is alive.</summary>
    internal bool MonsterAlive(int i) => i >= 0 && i < _monsters.Count && _monsterLife[i] > 0;

    // How far past an area's edge the i-th monster's cell may be and still be in it.
    private double AreaBody(int i) => AreaSlackOn ? AreaSlack : MonsterBody(i).TargetingSize;

    /// <summary>The live monsters within <paramref name="radius"/> cells and their targeting size of <paramref name="centre"/> at
    /// <paramref name="now"/>, nearest first.</summary>
    internal List<int> MonstersInRadius((double X, double Y) centre, double radius, double now)
    {
        return [.. Enumerable.Range(0, _monsters.Count).Where(MonsterAlive)
            .Select(i => (i, d: Dist(MonsterPosition(i, now), centre))).Where(x => x.d <= radius + AreaBody(x.i)).OrderBy(x => x.d).Select(x => x.i)];
    }

    /// <summary>The live monsters within <paramref name="range"/> cells of <paramref name="from"/> and within
    /// <paramref name="halfAngle"/> degrees of <paramref name="direction"/> (a cone; each with its targeting size, as
    /// <see cref="InWedge"/>), nearest first.</summary>
    internal List<int> MonstersInCone((double X, double Y) from, (double X, double Y) direction, double range, double halfAngle, double now)
    {
        var (sin, cos) = Math.SinCos(halfAngle * Math.PI / 180);
        double length = Math.Sqrt(direction.X * direction.X + direction.Y * direction.Y);
        var result = new List<(int I, double D)>();
        for (int i = 0; i < _monsters.Count; i++)
        {
            if (!MonsterAlive(i)) continue;
            var p = MonsterPosition(i, now);
            double dx = p.X - from.X, dy = p.Y - from.Y, d = Math.Sqrt(dx * dx + dy * dy);
            double size = AreaBody(i);
            if (d > range + size) continue;
            if (AreaSlackOn && d > size && length > 0 && (dx * direction.X + dy * direction.Y) / (d * length) < cos) continue;
            if (!AreaSlackOn && length > 0 && Math.Abs(dx * direction.Y - dy * direction.X) / length * cos - (dx * direction.X + dy * direction.Y) / length * sin > size) continue;
            ReachedNow(true, i, from.X, from.Y, range, now);
            result.Add((i, d));
        }
        return [.. result.OrderBy(x => x.D).Select(x => x.I)];
    }

    /// <summary>The live monsters within <paramref name="width"/> cells of the segment <paramref name="from"/> →
    /// <paramref name="to"/>, in order along it.</summary>
    internal List<int> MonstersOnSegment((double X, double Y) from, (double X, double Y) to, double width, double now)
    {
        double sx = to.X - from.X, sy = to.Y - from.Y, l2 = sx * sx + sy * sy;
        var result = new List<(int I, double T)>();
        for (int i = 0; i < _monsters.Count; i++)
        {
            if (!MonsterAlive(i)) continue;
            var p = MonsterPosition(i, now);
            double t = l2 == 0 ? 0 : Math.Clamp(((p.X - from.X) * sx + (p.Y - from.Y) * sy) / l2, 0, 1);
            double cx = from.X + sx * t - p.X, cy = from.Y + sy * t - p.Y;
            if (cx * cx + cy * cy <= width * width) result.Add((i, t));
        }
        return [.. result.OrderBy(x => x.T).Select(x => x.I)];
    }

    private static double Dist((double X, double Y) a, (double X, double Y) b) =>
        Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    /// <summary>An area hit of <paramref name="cast"/> at <paramref name="at"/>: every live monster within the radius of
    /// the centre then takes a roll of <paramref name="damage"/>. Returns nothing now; the hits go out with the tick.</summary>
    internal void AreaHit(SkillCastPoe2 cast, double at, (double X, double Y) centre, double radius, (int Min, int Max) damage,
        bool cancellable = false, Func<int, double, IEnumerable<byte[]>>? onHit = null) =>
        Schedule(at, t => AreaHitNow(cast, centre, radius, damage, t, onHit), cancellable);

    private IEnumerable<byte[]> AreaHitNow(SkillCastPoe2 cast, (double X, double Y) centre, double radius, (int Min, int Max) damage,
        double now, Func<int, double, IEnumerable<byte[]>>? onHit)
    {
        foreach (int i in MonstersInRadius(centre, radius, now))
        {
            foreach (var m in HitMonster(cast, i, Roll(damage), now)) yield return m;
            if (onHit is not null) foreach (var m in onHit(i, now)) yield return m;
        }
        // An area hit also breaks the breakable containers in it, as a slam's does (wave 68).
        foreach (var m in BreakChestsIn(((int)Math.Round(centre.X), (int)Math.Round(centre.Y)), radius)) yield return m;
    }

    // ---- Projectiles -------------------------------------------------------------------------------------------------

    /// <summary>
    /// A projectile the server flies (the client draws its own from the action): from <see cref="From"/> along
    /// <see cref="Direction"/> (need not be unit) at <see cref="Speed"/> cells/s for <see cref="Range"/> cells, leaving at
    /// <see cref="Release"/>. It strikes the first live monster within <see cref="Width"/> cells of its path where that
    /// monster is when it gets there; <see cref="Pierce"/> more it passes through, then <see cref="Chains"/> times it
    /// jumps to the nearest other live monster within <see cref="ChainRange"/>. Each strike rolls
    /// <see cref="Damage"/> and runs <see cref="OnHit"/> (extra messages, e.g. an explosion's <c>AreaHit</c>);
    /// <see cref="OnEnd"/> runs where it stops (out of range or after its last strike: Frostbolt's burst, Spark's
    /// expiry).
    /// </summary>
    internal sealed record ProjectilePoe2(SkillCastPoe2 Cast, (double X, double Y) From, (double X, double Y) Direction,
        double Release, (int Min, int Max) Damage, double Speed = ProjectileCellsPerSecond, double Range = Poe2StartingSkills.SpellProjectileRange,
        double Width = ProjectileWidth, int Pierce = 0, int Chains = 0, double ChainRange = 30, bool PierceAll = false,
        Func<int, double, IEnumerable<byte[]>>? OnHit = null, Func<(double X, double Y), double, IEnumerable<byte[]>>? OnEnd = null);

    /// <summary>Launches a projectile (<see cref="ProjectilePoe2"/>): its flight is worked out at its release.</summary>
    internal void LaunchProjectile(ProjectilePoe2 p) => ScheduleAction(p.Release, t =>
    {
        using var shot = measure?.Enter(measure.Emit("release", t, PlayerId, p.Cast.Target, new { p.Speed, p.Range, p.Pierce, p.Chains }, p.Cast.SkillId));
        FlyProjectile(p, p.Release, [], p.Pierce, p.Chains);
    });

    /// <summary><paramref name="count"/> projectiles of a cast spread evenly over <paramref name="spreadDegrees"/>
    /// around the aim (one goes straight at it), as Spark's and a bow's volley.</summary>
    internal void LaunchSpread(ProjectilePoe2 template, int count, double spreadDegrees)
    {
        double baseAngle = Math.Atan2(template.Direction.Y, template.Direction.X);
        for (int k = 0; k < count; k++)
        {
            double offset = count <= 1 ? 0 : (k / (double)(count - 1) - 0.5) * spreadDegrees * Math.PI / 180;
            LaunchProjectile(template with { Direction = (Math.Cos(baseAngle + offset), Math.Sin(baseAngle + offset)) });
        }
    }

    // The flight from `from` at `start`: the first monster in its way not already struck; its strike is scheduled for
    // when the projectile gets there, then the pierce or chain goes on from that point.
    private void FlyProjectile(ProjectilePoe2 p, double start, HashSet<int> struck, int pierce, int chains, (double X, double Y)? at = null,
        (double X, double Y)? direction = null, double? range = null)
    {
        var from = at ?? p.From;
        var dir = direction ?? p.Direction;
        double length = Math.Sqrt(dir.X * dir.X + dir.Y * dir.Y);
        if (length == 0) return;
        double ux = dir.X / length, uy = dir.Y / length, reach = range ?? p.Range;
        for (double along = 0; along <= reach; along += FlightStep)
        {
            double t = start + along / p.Speed, bx = from.X + ux * along, by = from.Y + uy * along;
            for (int i = 0; i < _monsters.Count; i++)
            {
                if (!MeetsShots(i) || struck.Contains(i)) continue;
                var m = MonsterPosition(i, t);
                if ((m.X - bx) * (m.X - bx) + (m.Y - by) * (m.Y - by) > p.Width * p.Width) continue;
                struck.Add(i);
                Provoke(i);
                var point = (bx, by);
                double left = reach - along;
                Schedule(t, now =>
                {
                    var sent = new List<byte[]>();
                    sent.AddRange(HitMonster(p.Cast, i, Roll(p.Damage), now));
                    if (p.OnHit is not null) sent.AddRange(p.OnHit(i, now));
                    if (p.PierceAll || pierce > 0) FlyProjectile(p, now, struck, pierce - 1, chains, point, (ux, uy), left);
                    else if (chains > 0 && NearestOther(point, p.ChainRange, struck, now) is int next)
                    {
                        var to = MonsterPosition(next, now);
                        FlyProjectile(p, now, struck, 0, chains - 1, point, (to.X - point.Item1, to.Y - point.Item2), p.ChainRange + p.Width);
                    }
                    else if (p.OnEnd is not null) sent.AddRange(p.OnEnd(point, now));
                    return sent;
                });
                return;
            }
        }
        if (p.OnEnd is { } end)
            Schedule(start + reach / p.Speed, now => end((from.X + ux * reach, from.Y + uy * reach), now));
    }

    private int? NearestOther((double X, double Y) from, double range, HashSet<int> struck, double now)
    {
        int? best = null;
        double bestD = double.MaxValue;
        for (int i = 0; i < _monsters.Count; i++)
        {
            if (!MeetsShots(i) || struck.Contains(i)) continue;
            double d = Dist(MonsterPosition(i, now), from);
            if (d <= range && d < bestD) (best, bestD) = (i, d);
        }
        return best;
    }

    // ---- Buffs and debuffs -------------------------------------------------------------------------------------------

    // A buff on an object: its instance (what 0x1ec removes), its definition row, when it ends, its stacks, and whether
    // the client was told (0x1eb sent): only then does a removal or a refresh send 0x1ec.
    internal sealed class BuffState
    {
        public ushort Instance;
        public int Row;
        public double Ends;
        public int Stacks = 1;
        public bool Sent;
        public uint Source;                     // who put it there; 0: the player
        public IReadOnlyList<int>? Values;      // as the client has them: a chill's slow, an exposure's share
    }

    internal readonly Dictionary<(uint Object, int Row), BuffState> _buffs = [];

    /// <summary>Every buff in the instance with the seconds it has left (the tests').</summary>
    internal IEnumerable<(string Buff, double Seconds)> BuffTimes(double now) =>
        [.. _buffs.Select(b => (Buffs.FindRow(b.Key.Row)?.Id ?? "", b.Value.Ends - now))];
    private ushort _nextBuffInstance = 1;
    private bool _buffInstancesReused;

    // The next buff's number on an object, never 0. The numbers start again after 65535: from then on not one of a buff the
    // object still has, as the client finds the buff to remove by the number alone (0x141dc3430).
    private ushort NextBuffInstance(uint objectId)
    {
        ushort next;
        do
        {
            next = _nextBuffInstance++;
            if (_nextBuffInstance == 0) (_nextBuffInstance, _buffInstancesReused) = (1, true);
        }
        while (_buffInstancesReused && (_buffs.Any(b => b.Key.Object == objectId && b.Value.Sent && b.Value.Instance == next)
            || objectId == PlayerId && (_seals.Values.Any(s => s.Instance == next) || _movedShown.Values.Any(b => b.Instance == next))));
        return next;
    }

    // The buffs without a row in Buffs, kept by the server only: a negative number each, never two the same (a hash of the
    // name could be, and one buff would then replace the other).
    internal readonly Dictionary<string, int> _unknownBuffs = new(StringComparer.Ordinal);
    private int UnknownBuffRow(string buffId)
    {
        if (!_unknownBuffs.TryGetValue(buffId, out int row)) _unknownBuffs[buffId] = row = -1 - _unknownBuffs.Count;
        return row;
    }

    /// <summary>The buff messages that were not sent because the client's implementation object for the row would read
    /// more of 0x1eb's trailing list than the server has for it (tests, logs).</summary>
    public int BuffsWithheld { get; private set; }

    /// <summary>
    /// Puts the buff (BuffDefinitions Id, data/poe2/buffs.json) on an object (the player, a monster: <c>MonsterId(i)</c>,
    /// a minion) for <paramref name="seconds"/> (infinity: until removed), from <paramref name="skillId"/>'s use. A buff
    /// already there is refreshed (its time and stacks; one message removing and adding it again). The server keeps it
    /// (<see cref="HasBuff"/>) and ends it on time (0x1ec). <paramref name="values"/>: the row's u32 values (its
    /// <see cref="Poe2Buffs.Buff.Values"/> many, e.g. chilled's slow); missing ones are sent as 0.
    /// <paramref name="data"/>: the trailing list for the row's implementation object (Contagion's). Nothing is sent
    /// (the buff is still kept) without the row in <see cref="Buffs"/> (the client would misread an unknown row's
    /// fields), or when the row's implementation reads more of the list than <paramref name="data"/> holds
    /// (<see cref="Poe2Buffs.Buff.Sendable"/>: the client dies on it, the Contagion crash).
    /// <paramref name="inPlace"/>: a buff already there keeps its instance and is not removed: for an instance it has, the client
    /// takes the new stacks, values and list (0x1420cc40d, 0x1420b9770) and tells the buff's object, whose effect goes on.
    /// <paramref name="sourceless"/>: the message names no source instead of the player.
    /// </summary>
    internal IEnumerable<byte[]> ApplyBuff(uint objectId, string buffId, double seconds, double now, uint skillId = 0,
        int stacks = 1, IReadOnlyList<int>? values = null, uint sourceId = 0, IReadOnlyList<uint>? data = null, ushort action = 0, bool real = false,
        bool inPlace = false, bool sourceless = false)
    {
        var def = Buffs.Find(buffId);
        int row = def?.Row ?? UnknownBuffRow(buffId);
        // The client is told the time without the rate of the player's own; one that keeps its end itself gives the real time (BuffSeconds).
        double rate = objectId == PlayerId ? PlayerBuffRate(def) : 1;
        if (real) seconds *= rate;
        bool ailment = AilmentSources && AilmentBuffs.Contains(buffId);
        var sent = new List<byte[]>();
        if (_buffs.TryGetValue((objectId, row), out var old))
        {
            if (old.Sent && !inPlace) sent.Add(InstanceBuffsPoe2.RemoveBuff(objectId, old.Instance));
            _buffs.Remove((objectId, row));
        }
        if (ailment) (sourceId, skillId) = (sourceId != 0 ? sourceId : objectId == PlayerId ? _ailmentFrom ?? old?.Source ?? 0 : 0, 0);
        var state = new BuffState { Source = sourceId, Instance = inPlace && old is { Sent: true } ? old.Instance : NextBuffInstance(objectId), Row = row, Ends = now + seconds / rate, Stacks = stacks, Values = values };
        _buffs[(objectId, row)] = state;
        data ??= BuffListOf(buffId, now);
        if (buffId == HinderBuff && values is { Count: 1 }) values = [values[0], 1];   // its second value is is_hindered
        if (def is not null && (UntriedBuffWithheld(buffId) || !def.Sendable(data?.Count ?? 0))) BuffsWithheld++;
        else if (def is not null)
        {
            int[] carried = [.. Enumerable.Range(0, def.Values).Select(k => values is not null && k < values.Count ? values[k] : 0)];
            sent.Add(InstanceBuffsPoe2.AddBuff(objectId, state.Instance, (ushort)def.Row, sourceless || sourceId == NobodysBuff ? 0 : sourceId == 0 ? PlayerId : sourceId, 0,
                seconds: double.IsFinite(seconds) ? (float)seconds : null, stacks: stacks != 1 ? (ushort)stacks : null,
                skillId: skillId != 0 ? skillId : null, values: carried, extra: def.Extra ? (ushort)0 : null, data: data, action: action));
            state.Sent = true;
        }
        measure?.Emit("buff", now, sourceId == 0 ? null : sourceId, objectId, new { buffId, instance = state.Instance, old_instance = old?.Instance,
            stacks, ends = double.IsFinite(state.Ends) ? (double?)state.Ends : null, values = values?.ToArray() }, skillId == 0 ? null : skillId);
        // The end: at the buff's own time, unless refreshed or removed since.
        IEnumerable<byte[]> Expire(double t)
        {
            if (!_buffs.TryGetValue((objectId, row), out var s) || !ReferenceEquals(s, state)) return [];
            if (MonsterSlot(objectId) is int away && IsAway(away)) { _afterReturn.Add((away, Expire)); return []; }     // its time stands still (InstanceSessionPoe2.Sight.cs)
            if (t < s.Ends) { Schedule(s.Ends, Expire); return []; }
            return RemoveBuffNow(objectId, row);
        }
        if (double.IsFinite(seconds)) Schedule(state.Ends, Expire);
        return sent;
    }

    // How fast a buff's time passes on the player, by the client's own rule (0x14230ba36: one sum, at least a quarter), which counts its
    // shown time down by it: the message has the time without it.
    private double PlayerBuffRate(Poe2Buffs.Buff? def)
    {
        if (def is null || !Poe2PassiveStats.Enabled) return 1;
        int faster = def.Category is 1 or 7 or 13 or 16 ? S(CombatStatsLocked(observationTime), "buff_time_passed_+%_only_buff_category") : 0;
        if (def.Id == ArchonRecovery) faster += S(CombatStatsLocked(observationTime), "archon_delay_expires_x%_faster");
        return faster == 0 ? 1 : Math.Max(0.25, 1 + faster / 100.0);
    }

    /// <summary>How long one of the player's buffs really stays that is given for these seconds: what a rule that keeps the end itself counts
    /// with. <see cref="ApplyBuff"/> takes it with <c>real: true</c>.</summary>
    private double BuffSeconds(string buffId, double seconds) => seconds / PlayerBuffRate(Buffs.Find(buffId));

    /// <summary>New implementation data for a buff without an end that the client already has: 0x1eb with its instance
    /// (27491293: 0x1420cc150 finds it, 0x1420b9770 copies the message's list to the buff's +0xa0 and the implementation's
    /// update runs). Nothing when the buff is not there or was withheld.</summary>
    private IEnumerable<byte[]> UpdateBuffData(uint objectId, string buffId, uint skillId, IReadOnlyList<uint> data)
    {
        if (Buffs.Find(buffId) is not { } def || !_buffs.TryGetValue((objectId, def.Row), out var state) || !state.Sent
            || !def.Sendable(data.Count)) return [];
        return [InstanceBuffsPoe2.AddBuff(objectId, state.Instance, (ushort)def.Row, PlayerId, 0,
            stacks: state.Stacks != 1 ? (ushort)state.Stacks : null, skillId: skillId != 0 ? skillId : null,
            values: new int[def.Values], extra: def.Extra ? (ushort)0 : null, data: data)];
    }

    /// <summary>Takes the buff off the object (0x1ec when its 0x1eb was sent); nothing when it is not there.</summary>
    internal IEnumerable<byte[]> RemoveBuff(uint objectId, string buffId)
    {
        int row = Buffs.Find(buffId)?.Row ?? UnknownBuffRow(buffId);
        return RemoveBuffNow(objectId, row);
    }

    private IEnumerable<byte[]> RemoveBuffNow(uint objectId, int row)
    {
        if (!_buffs.Remove((objectId, row), out var s)) return [];
        measure?.Emit("buff_end", observationTime, null, objectId, new { row, instance = s.Instance });
        return s.Sent ? [InstanceBuffsPoe2.RemoveBuff(objectId, s.Instance)] : [];
    }

    /// <summary>The object leaves the world (0x2fa): its buffs are dropped without a message (the client has dropped
    /// them with the object, and a removal for it would name an object it no longer has).</summary>
    private void ForgetBuffs(uint objectId)
    {
        foreach (var key in _buffs.Keys.Where(k => k.Object == objectId).ToList()) _buffs.Remove(key);
    }

    /// <summary>S→C 0x2fa for an object the session made, its buffs forgotten (<see cref="ForgetBuffs"/>).</summary>
    private byte[] RemoveWorldObject(uint objectId)
    {
        ForgetBuffs(objectId);
        if (MonsterSlot(objectId) is int monster) _monsterGone.Add(monster);
        return InstanceProtocolPoe2.RemoveObject(objectId);
    }

    /// <summary>The 0x1eb messages the server sent and has not removed yet, by object (tests: the add / remove
    /// bookkeeping).</summary>
    public IReadOnlyList<(uint Object, ushort Instance)> BuffInstancesShown
    {
        get { lock (_lock) return [.. _buffs.Where(b => b.Value.Sent).Select(b => (b.Key.Object, b.Value.Instance)), .. _movedShown.Values.Select(b => (PlayerId, b.Instance))]; }
    }

    /// <summary>Whether the object has the buff (the server's record) at <paramref name="now"/>.</summary>
    internal bool HasBuff(uint objectId, string buffId, double now)
    {
        if (buffId == UnusableUntilMovedBuff) return objectId == PlayerId && _movedShown.Count > 0;
        int row = Buffs.Find(buffId)?.Row ?? UnknownBuffRow(buffId);
        return _buffs.TryGetValue((objectId, row), out var s) && s.Ends > now;
    }

    /// <summary>The buffs the server keeps on an object (definition Ids it knows, else the row as a number).</summary>
    public IReadOnlyList<string> BuffsOn(uint objectId)
    {
        lock (_lock)
            return [.. _buffs.Where(b => b.Key.Object == objectId).Select(b => Buffs.FindRow(b.Key.Row)?.Id ?? b.Key.Row.ToString())];
    }

    // ---- Damage over time --------------------------------------------------------------------------------------------

    /// <summary>The tick of damage over time (seconds; ours: PoE shows it continuously).</summary>
    public const double DotTickSeconds = 0.25;

    /// <summary>Damage over time on the i-th monster: <paramref name="perSecond"/> for <paramref name="seconds"/>, a
    /// 0x1cf every <see cref="DotTickSeconds"/> (whole points, the remainder carried), stopping at its death.</summary>
    internal void DamageOverTime(int monster, double perSecond, double seconds, double now)
    {
        if (Poe2PassiveStats.Enabled && Poe2PassiveStats.Has(PassiveStatBag(), Poe2PassiveStats.WitheringDisintegration)) return;
        using var dot = measure?.Enter(measure.Emit("dot_apply", now, null, MonsterId(monster), new { perSecond, seconds }));
        double carried = 0, end = now + seconds;
        void Next(double from)
        {
            double at = Math.Min(end, from + DotTickSeconds);
            Schedule(at, t =>
            {
                if (!MonsterAlive(monster)) return [];
                if (IsAway(monster))     // the rest when it is back (InstanceSessionPoe2.Sight.cs)
                {
                    _afterReturn.Add((monster, back => { end = back + end - from; Next(back); return []; }));
                    return [];
                }
                carried += perSecond * (at - from) * AlsoTaken(monster, t, WitheredTaken(monster, t));
                int whole = (int)carried;
                carried -= whole;
                bool last = at == end;
                if (!last) Next(t);
                measure?.Emit("dot_tick", t, null, MonsterId(monster), new { whole, carried, end = last });
                return whole > 0 ? DamageMonsterQuietly(monster, whole, t) : [];
            });
        }
        if (perSecond > 0 && seconds > 0) Next(now);
    }

    // ---- Objects -----------------------------------------------------------------------------------------------------

    /// <summary>A new entity id for an object the server makes (a ground effect, a totem, a projectile object): from the
    /// same counter as the dropped items and minions.</summary>
    internal uint NewObjectId() => _nextItemId++;

    // The objects that go when the monster that made them dies.
    private readonly List<(int Monster, uint Id)> _ownObjects = [];

    internal byte[] SpawnOwnObject(int monster, string typePath, byte[] blob, double now, double seconds)
    {
        _ownObjects.RemoveAll(o => _removals.All(r => r.Id != o.Id));
        var made = SpawnObject(typePath, blob, now, seconds);
        _ownObjects.Add((monster, made.Id));
        return made.Create;
    }

    private void OwnObjectsEnd(int monster, double now)
    {
        foreach (var (_, id) in _ownObjects.Where(o => o.Monster == monster))
            for (int r = 0; r < _removals.Count; r++) if (_removals[r].Id == id && _removals[r].At > now) _removals[r] = (now, id);
        _ownObjects.RemoveAll(o => o.Monster == monster);
    }

    // What a boss's fight leaves standing in his arena (the Devourer's holes and bodies): it outlives him, and goes when his fight starts over.
    private readonly List<(int Monster, uint Id, ServerObjectPoe2 Object)> _bossProps = [];

    internal (uint Id, byte[] Create) StandProp(int monster, ServerObjectPoe2 prop, double now)
    {
        var made = SpawnObject(prop.TypePath, prop.Blob(), now);
        _bossProps.Add((monster, made.Id, prop));
        return made;
    }

    /// <summary>A standing object's shared state changes: its .ot's on_state_* events run on the client.</summary>
    internal IEnumerable<byte[]> PropState(uint id, string state, int value) => PropBecomes(id, o => o with { SharedStates = o.WithState(state, value).SharedStates });

    /// <summary>Several of its states in one update.</summary>
    internal IEnumerable<byte[]> PropStates(uint id, params (string Name, int Value)[] states) =>
        PropBecomes(id, o => o with { SharedStates = states.Aggregate(o, (p, s) => p.WithState(s.Name, s.Value)).SharedStates });

    /// <summary>A standing object goes over into its .ot's on_transition and is removed after so many seconds.</summary>
    internal IEnumerable<byte[]> PropFades(uint id, double now, double seconds)
    {
        var sent = PropBecomes(id, o => o with { TransitionState = 2 });
        _bossProps.RemoveAll(p => p.Id == id);
        _removals.Add((now + seconds, id));
        return sent;
    }

    internal byte[]? PropGone(uint id)
    {
        OpenUnder(id);
        return _bossProps.RemoveAll(p => p.Id == id) > 0 ? RemoveWorldObject(id) : null;
    }

    /// <summary>Closes the ground under a model (its .ao, place and turn) in this session's own grids; null where there is no Hull or no grid.</summary>
    public Func<string, (int X, int Y), float, World.Poe2DoorGround?>? ClosesGround { get; init; }

    // What stands on closed ground of its own, in the order it was closed.
    private readonly List<(uint Id, Func<World.Poe2DoorGround?> Close, World.Poe2DoorGround Ground)> _propGrounds = [];

    /// <summary>A standing object's TriggerableBlockage goes on: its model's Hull closes the ground, for the client by the message and here in the
    /// grids; without the Hull neither does. Who stands on it goes to the nearest open cell (its .ot: shunt_objects_away; how the official
    /// server moves her was not recorded).</summary>
    internal IEnumerable<byte[]> PropBlocks(uint id, string model, double now)
    {
        if (_bossProps.FindIndex(p => p.Id == id) is not (>= 0 and var k)) return [];
        var prop = _bossProps[k].Object;
        World.Poe2DoorGround? Close() => ClosesGround?.Invoke(model, (prop.GridX, prop.GridY), prop.Rotation);
        if (Close() is not { } ground) return [];
        _propGrounds.Add((id, Close, ground));
        return ReturnToOpenGround(now) is { } out_ ? [ChestObjectPoe2.BlockageMessage(id, true), out_] : [ChestObjectPoe2.BlockageMessage(id, true)];
    }

    // Two of them can share cells: all open, the last closed first, and those that stay close again.
    private bool OpenUnder(uint id)
    {
        if (!_propGrounds.Any(g => g.Id == id)) return false;
        for (int k = _propGrounds.Count - 1; k >= 0; k--) _propGrounds[k].Ground.Open();
        _propGrounds.RemoveAll(g => g.Id == id);
        for (int k = 0; k < _propGrounds.Count; k++)
            if (_propGrounds[k].Close() is { } again) _propGrounds[k] = _propGrounds[k] with { Ground = again };
        return true;
    }

    /// <summary>The object's blockage goes off again.</summary>
    internal byte[]? PropOpens(uint id) => OpenUnder(id) ? ChestObjectPoe2.BlockageMessage(id, false) : null;

    private List<byte[]> PropBecomes(uint id, Func<ServerObjectPoe2, ServerObjectPoe2> change)
    {
        int k = _bossProps.FindIndex(p => p.Id == id);
        if (k < 0) return [];
        var (monster, _, before) = _bossProps[k];
        var after = change(before);
        _bossProps[k] = (monster, id, after);
        return [.. InPlaceUpdates(id, before, after)];
    }

    private IEnumerable<byte[]> BossPropsGone(int monster)
    {
        foreach (var p in _bossProps.Where(p => p.Monster == monster)) OpenUnder(p.Id);
        var gone = _bossProps.Where(p => p.Monster == monster).Select(p => RemoveWorldObject(p.Id)).ToList();
        _bossProps.RemoveAll(p => p.Monster == monster);
        return gone;
    }

    /// <summary>Creates an object of <paramref name="typePath"/> (its metadata path) with its creation blob, and removes it
    /// (0x2fa) after <paramref name="seconds"/> when that is finite. Returns its id and the create message (0x2f7).</summary>
    internal (uint Id, byte[] Create) SpawnObject(string typePath, byte[] blob, double now, double seconds = double.PositiveInfinity)
    {
        uint id = NewObjectId();
        if (double.IsFinite(seconds)) _removals.Add((now + seconds, id));
        return (id, InstanceProtocolPoe2.CreateObject(id, InstanceEntities.ObjectTypeHash(typePath), blob));
    }
}
