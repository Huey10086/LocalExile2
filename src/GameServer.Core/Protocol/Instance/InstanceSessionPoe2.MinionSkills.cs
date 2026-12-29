using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The minion skills beyond Unearth (PORTING-POE2.md, wave 64; <see cref="Poe2SkillKinds"/>): Raise Zombie raises a
/// zombie from a corpse; the Skeletal gems and Summon Infernal Hound are persistent (InstanceSessionPoe2.Buffs.cs holds
/// the Spirit they reserve): their minions stay, come back after minion_base_resummon_time_ms when they die, and a use of
/// the skill commands them at the monster nearest the aim; Raging Spirits summons short-lived spirits when the player
/// casts a fire spell; the offerings impale a skeleton for a buff; Detonate Dead explodes a corpse. A minion's level is
/// its gem's (MinionGemLevelScaling), its life, damage and attack its variety's, as Unearth's, with its own skill's
/// supports. The minion fights with the monster combat of InstanceSessionPoe2.Minions.cs (a ranged one from its
/// MaximumAttackDistance).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Makes a minion variety's monster at a level (the Gateway: Poe2Monsters.InArea over
    /// data/poe2/monster-varieties.json); without it the wave 64 minion skills summon nothing.</summary>
    public Func<string, byte, Poe2Monster?>? MinionOf { get; init; }

    /// <summary>How far from the aimed cell a corpse is taken by Raise Zombie and Detonate Dead, an offering's skeleton,
    /// and a command's monster (cells; ours).</summary>
    public const double CorpsePickCells = 15, CommandPickCells = 25;

    /// <summary>When a raise or explosion without a clip is released after the cast starts (seconds; ours, about the casts' contact).</summary>
    public const double SkillCastDelay = 0.4;

    /// <summary>How long a commanded minion keeps to its monster (seconds; ours).</summary>
    public const double CommandSeconds = 4;

    /// <summary>A minion skill's limit when its gem gives none (the Skeletal gems: one minion per gem unless
    /// skill_desired_initial_amount says more).</summary>
    public const int PersistentMinionLimit = 1;

    private readonly Dictionary<(string Variety, int Level), Poe2Monster> _skillTypes = [];

    // A gem skill's gem, level, combat values (supports applied) and kind; null for any other skill.
    internal (Poe2Gems.Gem Gem, int Level, Poe2Gems.Combat Combat, Poe2SkillKinds.Info Info)? SkillKind(uint skillId)
    {
        if (skillId == Poe2StartingSkills.WeaponGrantedSkillId) return WeaponSkillKind();
        if (ModSkillRow(skillId) is not null) return ModSkillKind(skillId);
        uint slot = InstanceGemsPoe2.SlotOf(skillId);
        if (slot >= InstanceGemsPoe2.GemSlotCount
            || !_gems.TryGetValue((byte)slot, out var g) || Poe2SkillKinds.Of(g.Gem.Effect.Id) is not { } info || g.Gem.Effect.Id == SwarmEffect && !RavenousSwarm) return null;
        if (g.Gem.Effect.Id is TamedBeastEffect or SpectreEffect) info = info with { Variety = TamedIn((byte)slot)?.Id };
        return (WithSupportQuality(g.Gem, (byte)slot), EquippedLevel(g.Gem, g.Level, (byte)slot), GemCombat(skillId) ?? new Poe2Gems.Combat(0, 0, []), info);
    }

    // The main hand's granted skill as its gem at the granted level (ItemInherentSkills row 33: a Rattling Sceptre's
    // Skeletal Warriors, GEPL row 3503, level 1). Only the persistent ones (minions, a sceptre's aura) and a wand's totem: the other grants keep their own ways.
    private (Poe2Gems.Gem Gem, int Level, Poe2Gems.Combat Combat, Poe2SkillKinds.Info Info)? WeaponSkillKind()
    {
        if (MainHand?.Grants is not { Levels: [var first, ..] } grants
            || Poe2SkillKinds.Of(grants.Id) is not { Kind: Poe2SkillKinds.Kind.PersistentMinion or Poe2SkillKinds.Kind.Persistent or Poe2SkillKinds.Kind.Totem } info) return null;
        foreach (var gem in _gemTable.Gems)
            if (gem.Effect.Id == grants.Id && gem.Levels.FirstOrDefault(l => l.EffectsPerLevelRow == (uint)first[1]) is { } level)
                return InstanceGemsPoe2.SupportedCombat(gem, level.GemLevel, SupportsOf(byte.MaxValue), SkillPlayerStats()) is { } combat
                    ? (gem, level.GemLevel, combat, info) : null;
        return null;
    }

    // The minion level of a gem's level (gems.json "minionLevel"), the player's without one.
    private int MinionLevelOf(Poe2Gems.Combat combat) => combat.MinionLevel is > 0 and <= 100 ? combat.MinionLevel : Math.Clamp(_level, 1, 100);

    // The types the socketed minion skills summon, at their gems' minion levels, and those a gem cut, upgraded or worn here can reach:
    // registered on entering with the area's. (One that is missing all the same goes before its first minion: SpawnMinion.)
    private IEnumerable<(ushort Row, byte Level)> SkillMinionTypes()
    {
        foreach (uint skillId in _gems.Keys.Select(s => InstanceGemsPoe2.GemSkillId(s)).Append(Poe2StartingSkills.WeaponGrantedSkillId).Concat(ModSkillPlaces.Select(ModSkillId)))
            if (SkillKind(skillId) is { Info.Variety: { } variety } kind && SkillMinionType(variety, kind.Combat) is { } type) yield return (type.Row, type.Level);
        foreach (var bolt in LivingLightningTypes()) yield return (bolt.Row, bolt.Level);
        foreach (var stone in StoneTypes()) yield return (stone.Row, stone.Level);
        if (HuskSkill() is { } husk && SkillMinionType(HuskVariety, husk.Combat) is { } raised) yield return (raised.Row, raised.Level);
        foreach (var demon in DemonShadeTypes()) yield return (demon.Row, demon.Level);
        foreach (var wolf in PounceWolfTypes()) yield return (wolf.Row, wolf.Level);
        // One sample gives a variety's row. The other levels are built only when a gem actually needs them.
        var rows = new Dictionary<string, ushort>();
        foreach (var (variety, level) in SkillMinionLevels().Distinct())
        {
            if (!rows.TryGetValue(variety, out ushort row))
            {
                if (MinionTypeAt(variety, level) is not { } sample) continue;
                rows[variety] = row = sample.Row;
            }
            yield return (row, (byte)level);
        }
    }

    // (The Squire's level is the player's: SkillMinionType.)
    private static string? SummonedVariety(Poe2Gems.Gem gem) => Poe2SkillKinds.Of(gem.Effect.Id) is { } info
        ? info.Variety == Poe2Squire.Variety ? null : info.Variety : gem.Effect.Id == GemCoveragePoe2.UnearthEffect ? Poe2Monsters.UnearthMinion : null;

    // The most levels a socketed gem's minions are registered above its own for.
    private const int MostGearLevels = 15;

    // The levels a cut or upgrade can reach too: on 1.0.1 a type registered later is not known to work (wave 51).
    private IEnumerable<(string Variety, int Level)> SkillMinionLevels()
    {
        foreach (var (slot, (gem, level)) in _gems)
            if (SummonedVariety(gem) is { } variety)
            {
                var original = gem.At(level)?.Combat;
                yield return (variety, MinionLevelOf(original ?? new Poe2Gems.Combat(0, 0, [])));
                if (GemCombat(InstanceGemsPoe2.GemSkillId(slot)) is { } raised) yield return (variety, MinionLevelOf(raised));
                if (EquippedLevel(gem, level, slot) is var eq && eq != level && gem.At(eq)?.Combat is { } worn)
                    yield return (variety, MinionLevelOf(worn));
            }

        if (_gemTable.UncutGems.Count == 0) yield break;
        // The levels other equipment can add to a socketed gem while in the area.
        foreach (var (gem, level) in _gems.Values)
            if (SummonedVariety(gem) is { } variety)
                foreach (var row in gem.Levels.Where(l => l.GemLevel > level && l.GemLevel <= level + MostGearLevels))
                    if (row.Combat is { } combat) yield return (variety, MinionLevelOf(combat));
        foreach (var gem in _gemTable.Gems)
        {
            if (gem.Kind is not (Poe2Gems.SkillKind or Poe2Gems.SpiritKind)
                || SummonedVariety(gem) is not { } variety) continue;
            foreach (var uncut in _gemTable.UncutGems)
                if ((uncut.Kind == gem.Kind || uncut.Kind == Poe2Gems.SkillKind)
                    && gem.At(Math.Max(1, uncut.Tier))?.Combat is { } combat)
                    yield return (variety, MinionLevelOf(combat));
        }
    }

    // The type to summon for a skill at its gem level's minion level, made when first needed (a gem cut or upgraded since
    // entering); null without its variety or that level: never another level in its place.
    private Poe2Monster? SkillMinionType(string variety, Poe2Gems.Combat combat) =>
        MinionTypeAt(variety, variety == Poe2Squire.Variety ? Poe2Squire.LevelAt(_level) : MinionLevelOf(combat));

    private Poe2Monster? MinionTypeAt(string variety, int level)
    {
        if (_skillTypes.TryGetValue((variety, level), out var type) || _missingTypes.Contains((variety, level))) return type;
        bool crawler = variety == Poe2Monsters.UnearthMinion;
        if (crawler ? _minionAt is null && _minionType is null : MinionOf is null) return null;
        var made = !crawler ? MinionOf!(variety, (byte)level) : _minionType?.Level == level ? _minionType : _minionAt?.Invoke((byte)level);
        if (made is not null && made.VarietyId == variety) return _skillTypes[(variety, level)] = made;
        _missingTypes.Add((variety, level));
        return null;
    }

    // What the data has no type for: asked for once, as a skill that waits for it is looked at twice a second.
    private readonly HashSet<(string Variety, int Level)> _missingTypes = [];

    // A minion skill whose type the data lacks: it is refused before it costs anything. An empty Tamed Beast or Spectre gem names no
    // variety and is not meant.
    private bool LacksType(Poe2SkillKinds.Info info, Poe2Gems.Combat combat) =>
        MinionOf is not null && info.Variety is { } variety && SkillMinionType(variety, combat) is null;

    /// <summary>The player's live minions of a skill (its id).</summary>
    public IReadOnlyList<uint> MinionsOf(uint skillId) { lock (_lock) return [.. _minions.Where(m => m.SkillId == skillId).Select(m => m.Id)]; }

    /// <summary>A live minion's variety, or null.</summary>
    public string? MinionVariety(uint id) { lock (_lock) return FindMinion(id)?.Monster.VarietyId; }
    internal MonsterObjectPoe2 MinionObject(uint id) { lock (_lock) return _minions.Single(m => m.Id == id).Monster.Object; }

    // A use of a wave 64 skill (C→S 0x1a5): handled here, or null for the other skills (which also note the use: its
    // elements for the curses, Raging Spirits' trigger, a warcry's empowered attacks).
    private IReadOnlyList<byte[]>? HandleSkillKinds(ReadOnlySpan<byte> message, double now)
    {
        if (InstanceSkillsPoe2.ReadUseSkill(message, out _) is not { } use || _playerLife <= 0) return null;
        if (_player.Skills?.Any(s => s.Id == use.SkillId) != true) return null;
        if (UseSkillKind(use, now) is { } answer) return answer;
        if (SkillKind(use.SkillId) is not null) return null;
        if (UseIsRefused(use.SkillId, now)) return null;
        var noted = NoteSkillUse(use.SkillId, now).ToList();
        return noted.Count == 0 ? null : MergeAnswer(noted, message, now);
    }

    // A buff switched on or off has no action when no clip of the player's plays it: the heralds, Blasphemy, Overwhelming Presence and
    // Scavenged Plating ask for SpellBuff..., SpellAreaOfEffect or ArcticArmour, which no player ACT has in any stance (build
    // 27491293). The client started them without a clip ("PeekCombo failed", lab 26 Dec 2026), and such an action has no end
    // (Poe2ActionStart): every later one is queued behind it, its hits land and she stands still (the same runs: Arcane Parry's
    // switch held up the next 75 actions, Rhoa Mount's 51). The client names these skills itself: "has neither a primary animation
    // row set nor overrides GetAnimation", among them Rhoa Mount, the Skeletal Snipers and Barrier Invocation.
    private bool CannotPlay(Poe2Gems.Effect effect) => PlayerClips.ClassCount > 0 && effect.Is("Persistent")
        && !PlayerClips.Has(ClassRow.ObjectType, effect.Id, MainHand?.Stance, OffHand?.Stance);

    // A use that its own path will refuse (its cost, its cooldown, an attack the hand cannot make): it never starts, so it breaks no
    // Stealth and takes nothing that waits for the next use: a warcry's or Temper Weapon's empowerment, Viper Strike's bursts, a bounty,
    // the wisps. The persistent skills' commands cost nothing. That a refused use keeps them is ours: no file of the client says it.
    private bool UseIsRefused(uint skillId, double now)
    {
        if (SkillKind(skillId)?.Info.Kind is Poe2SkillKinds.Kind.PersistentMinion or Poe2SkillKinds.Kind.Persistent or Poe2SkillKinds.Kind.RagingSpirits) return false;
        if (_thrownWeapons.Any(w => w.Skill == skillId)) return false;      // it calls its weapon back (RecallWeapon)
        if (IsAttackUse(skillId) && (AttackRefused(skillId, now)
            || AttackCoolsDown(skillId, now) && !(AttackCast(skillId, now) is { } cast && BypassesCooldown(cast, now)))) return true;
        return !SpendCost(skillId, out _, ask: true);
    }

    // The same for a use that came with no message (the next one of a hold); null when it is none of these skills.
    private IReadOnlyList<byte[]>? UseSkillKind(UseSkillPoe2 use, double now)
    {
        if (FormRefused(use.SkillId, now) || GloryRefused(use.SkillId) || ChargesRefused(use.SkillId, now) || DjinnRefuses(use.SkillId, now)) return [];
        if (SkillKind(use.SkillId) is { Info.Kind: Poe2SkillKinds.Kind.DetonateTraps } detonator && !CanDetonateTraps(detonator.Gem, now)) return [];   // it breaks no Stealth
        bool refused = UseIsRefused(use.SkillId, now);
        if (!refused)
        {
            NoteStealthUse(use.SkillId, now);
            NoteDamagingUse(use, now);
            NoteBountyUse(use.SkillId, now);
        }
        if (!refused && _vividWisps > 0 && IsAttackUse(use.SkillId) && !AttackCoolsDown(use.SkillId, now))
        {
            var stands = Walk.Cell(now);
            SendStags(use.TargetId is uint prey && TargetCell(prey, now) is { } hunted ? (hunted.X - stands.X, hunted.Y - stands.Y) : (use.X, use.Y), now);
        }
        if (CommandSquire(use, now) is { } commanded) return commanded;
        if (HandSkillOf(use.SkillId) is { } second) return UseHandSkill(second, use, now);
        if (GemOf(use.SkillId) is { Gem.Effect.Id: DevourEffect } devour) return UseDevour(devour.Gem, use, now);
        // A persistent skill without code here has no action either, where no clip plays it.
        if (SkillKind(use.SkillId) is not { } kind) return GemOf(use.SkillId) is { } unbuilt && CannotPlay(unbuilt.Gem.Effect) ? [] : null;
        // Temporal Rift that is on is used to step back; the panel's switch turns it off.
        if (kind.Gem.Effect.Id == RiftEffect && PersistentOn(RiftEffect)) return null;
        var (x, y) = Walk.Cell(now);
        var aim = AimOf(use, now);
        byte[] Echo() => StartPlayerAction(x, y, x + aim.X, y + aim.Y, use.SkillId, use.Flags, use.TargetId);
        var at = (x + aim.X, y + aim.Y);
        SkillCastPoe2? cooling = null;      // set below for the cast skills, which wait for their cooldown and spend it
        switch (kind.Info.Kind)
        {
            case Poe2SkillKinds.Kind.PersistentMinion:
                // Persistent: no cost; a use commands the skill's minions (PoE2's "on Command"). Its action takes time only with
                // an animation (CastSeconds): the tamed beast's.
                Begin();
                Command(use.SkillId, at, now);
                return CannotPlay(kind.Gem.Effect) ? [.. GainTailwind(use.SkillId, now)] : [Echo(), .. GainTailwind(use.SkillId, now)];
            // Without the gem's second skill (InstanceSessionPoe2.Glory.cs) the reservation plants the banner itself.
            case Poe2SkillKinds.Kind.Persistent when kind.Gem.Effect.Id == WarBannerEffect && HandSkillOf(HandRules[0]) is null:
                return BannerReady(HandRules[0]) ? [Echo(), .. PlantBanner(HandRules[0], use.SkillId, now)] : [];
            // An Invocation that is on is used to invoke; the panel's switch turns it on and off.
            case Poe2SkillKinds.Kind.Persistent when kind.Gem.Effect.Is("Meta") && kind.Gem.MetaStats.ContainsKey("generic_ongoing_triggerer_is_invocation_skill") && PersistentOn(kind.Gem.Effect.Id):
                var invoked = Invoke(use.SkillId, use.TargetId is uint named ? MonsterIndex(named) : null, aim, now).ToList();
                return invoked.Count == 0 || CannotPlay(kind.Gem.Effect) ? invoked : [Echo(), .. invoked];
            case Poe2SkillKinds.Kind.Persistent when use.SkillId == Poe2StartingSkills.WeaponGrantedSkillId || ModSkillRow(use.SkillId) is not null:
                return CannotPlay(kind.Gem.Effect) ? [] : [Echo()];     // an item's own, a sceptre's too, stays on while it is worn (OfItem)
            case Poe2SkillKinds.Kind.Persistent or Poe2SkillKinds.Kind.RagingSpirits:
                CancelAttack(now);
                var toggled = TogglePersistent((byte)(InstanceGemsPoe2.SlotOf(use.SkillId)), now);
                return CannotPlay(kind.Gem.Effect) ? [.. toggled] : [Echo(), .. toggled];
        }
        if (kind.Info.Kind == Poe2SkillKinds.Kind.Warcry && S(PassiveStatBag(), "cannot_use_warcries") != 0) return [];   // 0x1427840d8
        // The cast skills: a corpse or a skeleton first, then the mana (none spent when there is nothing to use). A use refused
        // for its mana, or for want of the corpse or the skeleton it needs, ends nothing; any other plays its cast, with something to use or not.
        // A cooldown of its own (a mark's, a support's), but for the kinds that keep theirs themselves.
        cooling = kind.Info.Kind is Poe2SkillKinds.Kind.Warcry or Poe2SkillKinds.Kind.ReloadAll or Poe2SkillKinds.Kind.EmpowerRepeats
            or Poe2SkillKinds.Kind.DetonateTraps or Poe2SkillKinds.Kind.ContingencyPlan ? null : AttackCast(use.SkillId, now);
        if (cooling is not null && !CooldownReady(cooling, now)) return [];
        (double Start, double Seconds) Begin()
        {
            CancelAttack(now);
            var begun = BeginCast(use.SkillId, CastSeconds(use.SkillId, kind.Combat), now);
            if (cooling is not null) StartUseCooldown(cooling with { Start = begun.Start, Seconds = begun.Seconds });
            return begun;
        }
        IReadOnlyList<byte[]> Nothing() { Begin(); return [Echo()]; }
        IReadOnlyList<byte[]> effect;
        var sacrificed = new List<byte[]>();      // Eldritch Empowerment, of a spell that is paid for
        switch (kind.Info.Kind)
        {
            case Poe2SkillKinds.Kind.CorpseMinion:
                // "Consume a Corpse or Power Charge": the corpse first is ours, no source says which.
                var corpse = PickCorpse(use.TargetId, at, now);
                if (corpse is null && (!kind.Gem.Effect.Is("SkillConsumesPowerChargesOnUse") || _charges.Count(ChargeTypePoe2.Power, now) == 0 && !ZombiesAreFree)) return [];   // nor does the client start it (0x141d99a60)
                if (LacksType(kind.Info, kind.Combat)) return Nothing();
                if (!SpendMana(use.SkillId, out var spentRaise)) return [];
                if (corpse is null && !ZombiesAreFree) spentRaise = [.. spentRaise, .. ConsumeCharges(ChargeTypePoe2.Power, 1, now, out _, GemModifiers(use.SkillId).Stat(KeepsCharges))];
                _skillRaises.Add(new(CastRelease(use.SkillId, Begin(), SkillCastDelay), corpse, use.SkillId, at));
                effect = spentRaise;
                break;
            case Poe2SkillKinds.Kind.Totem when IsMetaTotem(kind.Gem.Effect.Id):
                var placed = new List<byte[]>();
                if (!AttacksPoe2.WeaponAllows(kind.Gem, WieldedClass()) || !ReadyMetaTotem(use.SkillId, now, placed, out int power, out int endurance)) return [];
                var place = TotemCell(use.SkillId, (x, y), aim);
                var building = Begin();
                ushort action = UpcomingSequence(PlayerId);      // the one its start below takes
                Schedule(CastRelease(use.SkillId, building, building.Seconds), t => BuildMetaTotem(use.SkillId, place, power, endurance, action, t), cancellable: true);
                effect = placed;
                break;
            case Poe2SkillKinds.Kind.Totem:
                if (!AttacksPoe2.WeaponAllows(kind.Gem, TotemWeapon is { } hand ? AttackPoe2.WieldableOf(hand) : 0)) return [];
                if (LacksType(kind.Info, kind.Combat)) return Nothing();
                if (!SpendMana(use.SkillId, out var spentTotem)) return [];
                var spot = TotemCell(use.SkillId, (x, y), aim, kind.Info.Ballista);
                var placing = Begin();
                Schedule(CastRelease(use.SkillId, placing, placing.Seconds), t => PlaceTotems(use.SkillId, spot, t), cancellable: true);
                effect = spentTotem;
                break;
            case Poe2SkillKinds.Kind.DetonateDead:
                if (PickCorpse(use.TargetId, at, now) is not { } dead) return Nothing();
                if (!SpendMana(use.SkillId, out var spentDetonate)) return [];
                var detonate = Begin();
                double release = CastRelease(use.SkillId, detonate, SkillCastDelay);
                // The contact puts a detached action on the corpse, which bursts explosion_delay_ms later (0x141df10c0).
                _detonations.Add(new(release + kind.Combat.Stat("explosion_delay_ms", 400) / 1000.0, release, dead, use.SkillId, SacrificeShield(now, sacrificed)));
                effect = spentDetonate;
                break;
            case Poe2SkillKinds.Kind.Offering:
                if (PickSkeleton(at, now) is not { } skeleton) return [];
                if (!SpendMana(use.SkillId, out var spentOffering)) return [];
                Schedule(CastRelease(use.SkillId, Begin(), SkillCastDelay), t => (_minions.Contains(skeleton) ? skeleton : PickSkeleton(at, t)) is { } offered
                    ? Offer(use.SkillId, kind.Gem.Effect.Id, kind.Info, kind.Combat, offered, t) : [], cancellable: true);
                effect = spentOffering;
                break;
            case Poe2SkillKinds.Kind.Curse or Poe2SkillKinds.Kind.Mark:
                if (kind.Info.Kind == Poe2SkillKinds.Kind.Mark && (use.TargetId is not uint marks || MonsterIndex(marks) is null))
                {
                    Begin();            // the cast plays, and marks nothing
                    return [Echo()];
                }
                if (!SpendMana(use.SkillId, out var spentCurse)) return [];
                var cursing = Begin();
                double curses = CastRelease(use.SkillId, cursing, 0);
                if (kind.Info.Kind == Poe2SkillKinds.Kind.Mark) _markUsedAt = now;
                // Capture the action now, but only a released curse can echo, cascade or call spirits.
                // Both times are absolute: a copy waits only its own delay after the contact.
                var curseAction = UpcomingSequence(PlayerId);
                double spiritRelease = CastRelease(use.SkillId, cursing, SkillCastDelay);
                double[] curseReleases = [curses];
                int broken = 0;
                // The action pays once. A mark or an unsupported animation must not spend the
                // staff's pending empowerment. Each actual release has its own delayed curse.
                if (kind.Info.Kind == Poe2SkillKinds.Kind.Curse && cooling is { Triggered: false, Effect: { } hex }
                    && hex.Is("Spell") && hex.Is("Unleashable") && !NotUnleashed.Any(hex.Is)
                    && (Seals(use.SkillId) > 0 || ReadiedSpellRepeats(cursing.Start) > 0 || BagStat(ExtraSpellRepeat) > 0)
                    && SkillStatBag(use.SkillId).GetValueOrDefault("skill_not_used_yourself") == 0
                    && PlayerClips.Repeats(ClassRow.ObjectType, hex.Id, MainHand?.Stance, OffHand?.Stance, cursing.Seconds, 1, slowed: true).Timing is not null)
                {
                    var hexCast = cooling with { Start = cursing.Start, Seconds = cursing.Seconds, Sequence = curseAction };
                    broken = BreakSeals(use.SkillId, now);
                    curseReleases = SpellReleases(hexCast, hex.Id, curses, broken, UnleashedRepeats(hexCast), out double longer);
                    if (longer > 0)
                    {
                        _attackFreeAt += longer;
                        NoteActionTiming(use.SkillId, cursing.Start, cursing.Seconds + longer);
                    }
                }
                IEnumerable<byte[]> ReleaseCurse(double t)
                {
                    if (kind.Info.Kind == Poe2SkillKinds.Kind.Curse)
                        CurseUsed(use.SkillId, kind.Gem.Effect.Id, kind.Info, kind.Combat, at, curseAction, curseReleases.Length > 1 ? t : spiritRelease, t, broken);
                    return Curse(use.SkillId, kind.Gem.Effect.Id, kind.Info, kind.Combat, at, use.TargetId, t);
                }
                _held = new(use.SkillId, use.Flags, use.TargetId, aim);      // HeldCurse starts the next one
                var curseMessages = new List<byte[]>(spentCurse);
                foreach (double contact in curseReleases)
                    if (contact > now) Schedule(contact, ReleaseCurse, cancellable: true);
                    else curseMessages.AddRange(ReleaseCurse(now));
                effect = curseMessages;
                break;
            case Poe2SkillKinds.Kind.Tame:
                if (use.TargetId is not uint tamed || MonsterIndex(tamed) is not int beast || !CanTame(beast)) return Nothing();
                if (!SpendMana(use.SkillId, out var spentTame)) return [];
                Begin();
                effect = [.. spentTame, .. Engulf(beast, use.SkillId, kind.Info, kind.Combat, now)];
                break;
            case Poe2SkillKinds.Kind.BindSpectre:
                if (PickSpectre(use.TargetId, at, now) is not { } spirit) return [];
                if (!SpendMana(use.SkillId, out var spentBind)) return [];
                var binding = Begin();
                // Without a clip at the usual share of the cast (ours).
                Schedule(CastRelease(use.SkillId, binding, binding.Seconds * SpellReleasePoint), t => BindSpectre(use.SkillId, spirit, t), cancellable: true);
                effect = spentBind;
                break;
            case Poe2SkillKinds.Kind.Warcry:
                var cooldown = WarcryCooldown(use.SkillId, kind.Gem, kind.Combat);
                if (!WarcryReady(use.SkillId, kind.Gem, cooldown, now, out bool bypasses) || !SpendMana(use.SkillId, out var spentCry)) return [];
                var crying = Begin();
                double cries = CastRelease(use.SkillId, crying, 0);
                SpendUseAt(use.SkillId, crying.Start, cooldown.HasCooldown ? UseSpentAfter(kind.Gem.Effect, crying.Seconds, cries - crying.Start) : 0,
                    t => SpendWarcryUse(use.SkillId, cooldown, bypasses, t));
                if (cries > now) Schedule(cries, t => CryAndEchoes(use.SkillId, kind.Gem, kind.Info, kind.Combat, t, aim), cancellable: true);
                effect = [.. spentCry, .. cries > now ? [] : CryAndEchoes(use.SkillId, kind.Gem, kind.Info, kind.Combat, now, aim)];
                break;
            case Poe2SkillKinds.Kind.ReloadAll:
                // Instant: what the player does goes on.
                if (!CanReloadAll(use.SkillId, kind.Gem, now) || !SpendMana(use.SkillId, out var spentReload)) return [];
                effect = [.. spentReload, .. ReloadAll(use.SkillId, kind.Gem, kind.Combat, now)];
                break;
            case Poe2SkillKinds.Kind.EmpowerRepeats:
                if (!CanEmpowerRepeats(use.SkillId, kind.Gem, now) || !SpendMana(use.SkillId, out var spentBarrage)) return [];
                effect = [.. spentBarrage, .. EmpowerRepeats(use.SkillId, kind.Gem, kind.Info, kind.Combat, Begin(), now)];
                break;
            case Poe2SkillKinds.Kind.DetonateTraps:
                if (!CanDetonateTraps(kind.Gem, now) || !SpendMana(use.SkillId, out var spentTraps)) return [];
                DetonateTraps(use.SkillId, kind.Gem, kind.Combat, CastRelease(use.SkillId, Begin(), SkillCastDelay));
                effect = spentTraps;
                break;
            case Poe2SkillKinds.Kind.ContingencyPlan:
                if (!CanPlan(use.SkillId, kind.Gem, now) || !SpendMana(use.SkillId, out var spentPlan)) return [];
                Plan(use.SkillId, kind.Gem, kind.Info, kind.Combat, CastRelease(use.SkillId, Begin(), SkillCastDelay));
                effect = spentPlan;
                break;
            default: return null;
        }
        if (sacrificed.Count == 0 && kind.Gem.Effect.Is("Spell")) SacrificeShield(now, sacrificed);
        return [Echo(), .. effect, .. sacrificed, .. GainTailwind(use.SkillId, now)];   // from the next use on
    }

    // The rest of a noted use's answer: the session's own handling of the message, after the noted messages.
    private IReadOnlyList<byte[]> MergeAnswer(List<byte[]> noted, ReadOnlySpan<byte> message, double now)
    {
        _noteDone = true;
        try { noted.AddRange(HandleLocked(message, now)); }
        finally { _noteDone = false; }
        return noted;
    }

    // Set while the session handles a use already noted (MergeAnswer), so that it is not noted twice.
    private bool _noteDone;

    // Where a use aims, from the player's cell. With an object the client sends an absolute cell (a warcry names the player herself),
    // without one an offset. Its actions do not start when they aim more than 160 cells away (0x141c19db0).
    private (int X, int Y) AimOf(UseSkillPoe2 use, double now)
    {
        if (use.TargetId is not uint target) return (use.X, use.Y);
        if (target == PlayerId) return (0, 0);
        var (from, at) = (Walk.Cell(now), TargetCell(target, now) ?? (use.X, use.Y));
        return (at.X - from.X, at.Y - from.Y);
    }

    // A target object's cell: a monster (dead or alive) or a minion's corpse; null for anything else.
    private (int X, int Y)? TargetCell(uint id, double now)
    {
        if (MonsterSlot(id) is int i) return MonsterCell(i, now);
        foreach (var c in _minionCorpses) if (c.Id == id) return c.Cell;
        return FindMinion(id) is { } m ? MinionCell(m, now) : null;
    }

    // A corpse to use: the one clicked, else the nearest to the aimed cell within CorpsePickCells. A minion's body is none.
    internal sealed record Corpse(int Index, uint Id, (int X, int Y) Cell, int Life);

    private List<Corpse> AllCorpses(double now) => [.. Enumerable.Range(0, _monsters.Count).Where(UsableCorpse)
        .Select(i => new Corpse(i, MonsterId(i), CorpseCell(i, now), (int)_monsters[i].Object.Life)),
        .. LivingCorpses().Select(m => new Corpse(-1, m.Id, MinionCell(m, now), m.MaximumLife))];

    // Sacrifice: "your Undead Reviving Minions can be used in place of Corpses by your skills". A Reviving Minion is one that revives
    // when killed (KeywordPopups Reviving), and the reservation's buff grants permanent_undead_minions_are_usable_as_corpses_when_alive:
    // the living ones, which the use kills. Inferred: a corpse and a minion are chosen alike, by their distance.
    private const string SacrificeEffect = "SacrificePlayer";

    private IEnumerable<Minion> LivingCorpses() => !PersistentOn(SacrificeEffect) ? []
        : _minions.Where(m => m.Persistent && m.Life > 0 && GemOf(m.SkillId)?.Gem.Effect.Is("CreatesUndeadMinion") == true);

    private bool StillUsable(Corpse c) => c.Index >= 0 ? !_usedCorpses.Contains(c.Index) && _monsterLife[c.Index] <= 0
        : _minionCorpses.Any(m => m.Id == c.Id) || LivingCorpses().Any(m => m.Id == c.Id);

    private Corpse? PickCorpse(uint? target, (int X, int Y) at, double now)
    {
        var all = AllCorpses(now);
        if (target is uint id && all.Find(c => c.Id == id) is { } clicked) return clicked;
        return all.Where(c => Distance(c.Cell, at) <= CorpsePickCells).OrderBy(c => Distance(c.Cell, at)).FirstOrDefault();
    }

    // Takes a corpse away (used by a raise or an explosion): the object goes.
    // Every one is consumed: the game's data give the skills that raise and that explode one the same type
    // (TargetsDestructibleCorpses). `kept`: the percent the skill's supports leave it lying, in one roll with the player's.
    private List<byte[]> UseCorpse(Corpse c, double now, int kept = 0, double? goneAt = null)
    {
        var sent = CorpseConsumed(now);
        // "{0}% chance to not destroy Corpses when Consuming them".
        if (Roll((Poe2PassiveStats.Enabled ? S(PassiveStatBag(), "base_chance_to_not_consume_corpse_%") : 0) + kept)) return sent;
        if (c.Index >= 0) _usedCorpses.Add(c.Index);
        else
        {
            if (_minions.FindIndex(m => m.Id == c.Id) is >= 0 and var alive) sent.AddRange(Unsummon(alive, now));
            _minionCorpses.RemoveAll(m => m.Id == c.Id);
        }
        byte[] gone = RemoveWorldObject(c.Id);
        if (goneAt is double at) Schedule(at, _ => [gone]);
        else sent.Add(gone);
        return sent;
    }

    // Without a corpse: from a Power Charge, at the aimed cell.
    private sealed record SkillRaise(double At, Corpse? Corpse, uint SkillId, (int X, int Y) Cell);
    private sealed record Detonation(double At, double Release, Corpse Corpse, uint SkillId, double More);
    private readonly List<SkillRaise> _skillRaises = [];
    private readonly List<Detonation> _detonations = [];

    /// <summary>How long a burst corpse's object stays after the explosion, whose effect the client plays on it: removed at its
    /// contact, no fire was seen (live 2026-12-25). Seconds, ours.</summary>
    public const double BurstCorpseSeconds = 0.5;

    /// <summary>How far beside the empowered zombie its two plain ones rise (cells on each axis; ours).</summary>
    public const int ExtraZombieCells = 3;

    // An empowered zombie: more hit damage (0x1426bf17b), less damage taken (0x14277066a: 100 - x) and faster steps (0x142641bef).
    // The gem's quality, "increased effect of Empowerment on Raised Zombies", scales all three: inferred from its text, since the
    // client has no reader of it.
    private static void Empower(Minion zombie, Poe2Gems.Effect gem, Poe2Gems.Combat combat)
    {
        int Of(string stat) => (gem.Sets is [var main, ..] ? main.Stats.GetValueOrDefault(stat) : 0)
            + (combat.Sets?.FirstOrDefault(s => s.Set == 0)?.Stats.GetValueOrDefault(stat) ?? 0);
        double effect = 1 + Of("raise_zombie_empowerment_effect_+%") / 100.0;
        double Share(string stat) => Of(stat) * effect / 100;
        zombie.SupportDamageMore *= 1 + Share("power_charged_zombie_hit_damage_+%_final");
        zombie.SupportTakenMore *= Math.Max(0, 1 - Share("power_charged_zombie_damage_taken_-%_final"));
        zombie.WalkMore = 1 + Share("power_charged_zombie_movement_speed_+%_final");
    }

    /// <summary>What a minion's hits, the damage it takes and its walk are multiplied by, its supports' part included (tests).</summary>
    internal (double Hit, double Taken, double Walk) MinionFactors(uint id)
    {
        lock (_lock) return FindMinion(id) is { } m ? (m.SupportDamageMore, m.SupportTakenMore, m.WalkMore) : default;
    }

    // The raises and explosions due by now.
    private IEnumerable<byte[]> CorpseSkillsTick(double now)
    {
        for (int r = 0; r < _skillRaises.Count; r++)
        {
            var raise = _skillRaises[r];
            if (now < raise.At) continue;
            _skillRaises.RemoveAt(r--);
            if (SkillKind(raise.SkillId) is not { Info.Variety: { } variety } kind || SkillMinionType(variety, kind.Combat) is not { } type) continue;
            bool zombie = raise.SkillId != 0 && kind.Gem.Effect.Id == "RaiseZombiePlayer";
            double seconds = zombie && PassiveStat("raised_zombies_have_infinite_duration") > 0 ? double.PositiveInfinity
                : kind.Combat.DurationMs > 0 ? kind.Combat.DurationMs / 1000.0 : MinionSeconds;
            IEnumerable<byte[]> Rise((int X, int Y) cell, bool empowered = false) => SpawnMinion(type, cell, seconds, raise.SkillId,
                (kind.Combat.MinionLimit > 0 ? kind.Combat.MinionLimit : MinionLimit), now, z =>
                {
                    z.Elements = kind.Info.Elements;
                    z.Contagion = raise.Corpse is { Index: >= 0 and var dead } ? _contagiousCorpses.GetValueOrDefault(dead) : null;
                    if (empowered || zombie && PassiveStat("raised_zombies_are_always_empowered") > 0) Empower(z, kind.Gem.Effect, kind.Combat);
                });
            if (raise.Corpse is not { } used)
            {
                // "Zombies created from Power Charges are Empowered and also create two additional non-empowered Zombies." The
                // places are ours: the aimed cell (the player's when nothing can stand there) and both sides of it.
                var middle = _walkable is { } open && !open(raise.Cell.X, raise.Cell.Y) ? Walk.Cell(now) : raise.Cell;
                foreach (var m in Rise(middle, empowered: true)) yield return m;
                if (zombie) foreach (var m in ZombieHurts(now)) yield return m;
                foreach (int side in new[] { -ExtraZombieCells, ExtraZombieCells })
                {
                    (int X, int Y) beside = (middle.X + side, middle.Y - side);
                    foreach (var m in Rise(_walkable is { } free && !free(beside.X, beside.Y) ? middle : beside)) yield return m;
                }
                continue;
            }
            if (!StillUsable(used)) continue;
            if (!zombie || !ZombiesAreFree) foreach (var m in ConsumeCorpse(used, raise.SkillId, now)) yield return m;
            foreach (var m in Rise(used.Cell)) yield return m;
            if (zombie) foreach (var m in ZombieHurts(now)) yield return m;
        }
        for (int d = 0; d < _detonations.Count; d++)
        {
            var det = _detonations[d];
            if (now < det.At) continue;
            _detonations.RemoveAt(d--);
            if (SkillKind(det.SkillId) is not { } kind) continue;
            if (!StillUsable(det.Corpse)) continue;
            foreach (var m in ConsumeCorpse(det.Corpse, det.SkillId, now, now + BurstCorpseSeconds)) yield return m;
            // Detonate Dead: the level's fire damage plus corpse_explosion_monster_life_permillage_physical of the corpse's
            // maximum life (5 %), on the monsters in its radius.
            int extra = det.Corpse.Life * kind.Combat.Stat("corpse_explosion_monster_life_permillage_physical") / 1000;
            double radius = AreaCells(kind.Combat.Stat("active_skill_base_area_of_effect_radius", 26), GemModifiers(det.SkillId).RadiusMultiplier) + AreaSlack;
            int reach = kind.Gem.Effect.Stat(kind.Combat, 0, "spread_contagion_base_radius_when_using_corpse");
            var contagion = det.Corpse.Index >= 0 && reach > 0 ? _contagiousCorpses.GetValueOrDefault(det.Corpse.Index) : null;
            double spreads = AreaCells(reach) + AreaSlack;
            // Its type list has Detonator: gas, oil and bolts in the blast go off, whether or not it strikes an enemy.
            if (IsDetonator(kind.Gem)) foreach (var m in DetonateAround(det.Corpse.Cell, radius, now)) yield return m;
            for (int i = 0; i < _monsters.Count; i++)
            {
                if (_monsterLife[i] <= 0 || !InArea(i, det.Corpse.Cell, radius, now)) continue;
                Provoke(i);
                // The corpse's share stays as it is: that no increase of the player's applies to it is not read (ours).
                var rolled = KindRoll(det.SkillId, kind.Combat, Poe2DamageType.Fire, i, now);
                if (det.More != 1) rolled = [.. rolled.Select(r => (r.Type, (int)Math.Round(r.Amount * det.More, MidpointRounding.AwayFromZero)))];
                // Each part meets its own resistance, the corpse's share the armour.
                double damage = rolled.Sum(r => r.Amount) + extra;
                var parts = DamagePoe2.Of(DamageType.Physical, damage);
                if (CombatRules)
                {
                    parts = DamagePoe2.From(t => t == DamageType.Physical ? 0 : rolled.Where(r => TypeOf(r.Type) == t).Sum(r => r.Amount * MonsterTakenMore(i, ElementOf(r.Type), now, det.SkillId)))
                        + DamagePoe2.Of(DamageType.Physical, PhysicalHitTaken(i, rolled.Where(r => r.Type == Poe2DamageType.Physical).Sum(r => (double)r.Amount) + extra, now));
                    damage = parts.Total;
                }
                NoteHitSkill(i, det.SkillId);
                bool each = CombatRules;
                int before = _monsterLife[i];
                foreach (var m in HitWith(ElementsOf(rolled, kind.Info.Elements) | (extra > 0 ? Poe2SkillKinds.Element.Physical : 0), null,
                             () => WithParts(parts, () => DamageMonster(i, Math.Max(1, WholeHit(damage)), now, mitigated: each)))) yield return m;
                TraceKindHit(i, kind.Gem.Effect.Id, det.Corpse.Cell, extra > 0 ? [.. rolled, (Poe2DamageType.Physical, extra)] : rolled, before, now);
                if (InArea(i, det.Corpse.Cell, spreads, now)) foreach (var m in CorpseContagion(contagion, i, now)) yield return m;
            }
        }
    }

    // A command: the skill's minions go for the monster nearest the aimed cell (the nearest within CommandPickCells) for
    // CommandSeconds, deciding at once.
    private void Command(uint skillId, (int X, int Y) at, double now)
    {
        int best = -1;
        double bestD = CommandPickCells;
        for (int i = 0; i < _monsters.Count; i++)
        {
            if (!MonsterTargetable(i, now)) continue;
            double d = Distance(MonsterCell(i, now), at);
            if (d <= bestD) (best, bestD) = (i, d);
        }
        if (best < 0) return;
        foreach (var m in _minions.Where(m => m.SkillId == skillId))
            (m.Focus, m.FocusUntil, m.NextDecision) = (best, now + CommandSeconds, now);
    }

    // A totem fights with the player's main hand: its Default Attack's (or Punch's) record.
    private GrantedSkillPoe2? TotemWeapon => _player.Skills?.FirstOrDefault(s => s.Id == Poe2StartingSkills.PunchId);

    /// <summary>How far away a totem that is no ballista is placed (cells; the 1.0 client's ShockwaveTotem action,
    /// 0x141c2cbb0), before totem_placement_range_+%.</summary>
    public const int TotemPlacementCells = 55;

    /// <summary>The same for a ballista (the action's 0x501).</summary>
    public const int BallistaPlacementCells = 20;

    // Where a totem goes: the aimed cell, at most TotemPlacementCells away, else the last walkable one before it.
    private (int X, int Y) TotemCell(uint skillId, (int X, int Y) from, (int X, int Y) aim, bool ballista = false)
    {
        int range = (ballista ? BallistaPlacementCells : TotemPlacementCells) * (100 + TotemStat(GemModifiers(skillId), "totem_placement_range_+%")) / 100;
        double length = Math.Min(Math.Sqrt((double)aim.X * aim.X + (double)aim.Y * aim.Y), range);
        for (double d = length; d > 0; d--)
            if (Toward(from, aim, d) is var c && _walkable?.Invoke(c.X, c.Y) != false) return c;
        return from;
    }

    // A totem stat of the gem's supports and the player.
    // "{0}% increased Area of Effect for Skills used by Totems", in the one sum of the increased area.
    private double TotemArea(SkillModifiers m) => !Poe2PassiveStats.Enabled ? m.RadiusMultiplier
        : m.RadiusMultiplierWith(1, PassiveStatBag().GetValueOrDefault("totem_skill_area_of_effect_+%"));

    private int TotemStat(SkillModifiers m, string stat) => m.Stat(stat) + (SkillPlayerStats()?.GetValueOrDefault(stat) ?? 0);

    /// <summary>How long the 1.0 client's totem actions ask the placing animation to last, before its speed (seconds).</summary>
    public const double TotemPlacementBase = 0.8;

    // How long placing takes at the placement speed (InstanceGemsPoe2.TotemPlacementSpeed); an attack speed does not count.
    // The start 0x141c2c6f0 (vt+0x1b8) of every totem action class (ShockwaveTotem, GenericDeployTotem, MetaTotemBase,
    // MetaSpellTotem, MetaAncestralTotem) asks for 0.8 s / (1 + virtual_totem_placement_speed_+%) (0x141c2c975-0x141c2c9b7),
    // whatever the gem's CastTime is, and its contact (vt+0x248 = 0x141c2b670, 0x141c2bdf0) places the totem. The 0.5.5
    // client's was not read: the cast time, as before.
    private double TotemPlacementSeconds(uint skillId, Poe2Gems.Effect effect, Poe2Gems.Combat? combat) =>
        TotemPlacementBase * 100 / Math.Max(1, 100 + InstanceGemsPoe2.TotemPlacementSpeed(GemModifiers(skillId), SkillPlayerStats()));

    // The totem comes up: a minion that never moves, at most base_number_of_totems_allowed (1; the oldest goes) and the
    // supports' limit. Its skill takes the main hand's damage × its level's multiplier at the weapon's time over its attack
    // speed multiplier (Poe2Monsters.TotemSkill), with the gem's supports and the player's skill stats as on a gem attack's
    // record, in the scope of the slam's own types. Its time (0x14276b430): base_totem_duration × (1 + totem_duration_+% and
    // the skill effect duration's increases) × that one's "more". It targets within totem_range (0x14276bb30), which the
    // client (0x141c2b8d0) caps at the skill's own distance without totem_targets_ignoring_action_distance.
    // 0x14276bf1b; the 1 comes last, after Ancestral Bond's doubling (0x14276c43c in 0x14276c360).
    private int TotemLimit(SkillModifiers m, Poe2Gems.Combat combat, Poe2Gems.Gem gem, Poe2Gems.StatSet? set) =>
        m.Stat("number_of_totems_allowed_is_1") != 0 ? 1 : (Math.Max(1, combat.MinionLimit) + TotemsAdded + MoreTotems(gem, set)) * TotemLimitFactor;

    // "Place up to your Totem Limit when placing a Ballista Totem": as many as the limit (0x1427c6750), the others in a ring round the
    // first (ours: where each stands is not read). Each needs its own Spirit with Ancestral Bond, so there may be fewer.
    private IEnumerable<byte[]> PlaceTotems(uint skillId, (int X, int Y) cell, double now)
    {
        foreach (var m in PlaceOneTotem(skillId, cell, now)) yield return m;
        if (SkillKind(skillId) is not { } kind || !kind.Gem.Effect.Is("TotemsAreBallistae") || !Poe2PassiveStats.Enabled
            || S(PassiveStatBag(), "when_placing_a_ballista_totem_place_totems_equal_to_your_max_totem_count") == 0) yield break;
        int more = TotemLimit(GemModifiers(skillId), kind.Combat, kind.Gem, kind.Gem.Effect.Sets is [var main, ..] ? main : null) - 1;
        for (int k = 0; k < more; k++)
        {
            double angle = k * Math.Tau / more + Math.PI / 2;
            var beside = (cell.X + (int)Math.Round(TotemGapCells * Math.Cos(angle)), cell.Y + (int)Math.Round(TotemGapCells * Math.Sin(angle)));
            foreach (var m in PlaceOneTotem(skillId, _walkable?.Invoke(beside.Item1, beside.Item2) == false ? cell : beside, now)) yield return m;
        }
    }

    private const int TotemGapCells = 6;

    private IEnumerable<byte[]> PlaceOneTotem(uint skillId, (int X, int Y) cell, double now) =>
        SkillKind(skillId) is { Info.Ballista: true } ? PlaceBallista(skillId, cell, now) : PlaceTotem(skillId, cell, now);

    private IEnumerable<byte[]> PlaceTotem(uint skillId, (int X, int Y) cell, double now, int splintered = 0)
    {
        if (GemOf(skillId)?.Gem.Effect.Id == PrototypeEffect)
        {
            foreach (var msg in PlacePrototype(skillId, cell, now)) yield return msg;
            yield break;
        }
        if (_playerLife <= 0 || SkillKind(skillId) is not { Info.Variety: { } variety } kind
            || SkillMinionType(variety, kind.Combat) is not { Attack: { } own, Variety.Totem: { } totem } type) yield break;
        var bolt = IsEffigy(variety) ? EffigyCast(skillId, cell, now) : null;
        if (IsEffigy(variety) && bolt is null) yield break;
        var hand = TotemWeapon;
        var weapon = hand is null ? null : AttackPoe2.Of(hand);
        if (bolt is null && weapon is null) yield break;
        var m = GemOf(skillId) is { } gem ? SupportsPoe2.Modifiers(gem.Gem, SupportsOf(gem.Slot), SkillPlayerStats(), totem.Types) : new SkillModifiers();
        int skillSpeed = TotemStat(m, "totem_skill_skill_speed_+%");
        m.AttackSpeedIncrease += TotemStat(m, "totem_skill_attack_speed_+%") + skillSpeed;
        if (hand is not null) weapon = AttackPoe2.Of(hand with { Stats = InstanceGemsPoe2.SupportedStats(hand.Stats, m) }) ?? weapon;
        double scale = totem.DamageScale(type.Level);
        var attack = bolt is { } casts ? own with { MinimumDamage = 0, MaximumDamage = 0, AttackMs = (int)Math.Round(casts.Cast.Seconds * 1000) } : own with
        {
            MinimumDamage = (int)Math.Round(weapon!.MinimumDamage * scale, MidpointRounding.AwayFromZero),
            MaximumDamage = (int)Math.Round(weapon.MaximumDamage * scale, MidpointRounding.AwayFromZero),
            AttackMs = (int)Math.Round(weapon.AttackMs * 100.0 / (100 + totem.SpeedMultiplier) * m.ActionTimeMultiplier(attack: true)),
        };
        double radius = AreaCells(SkillModifiers.Radius(totem.Radius, TotemArea(m))) + AreaSlack, share = 1, deals = 1;
        if (splintered > 0)
        {
            double Left(string each) => Math.Max(0, 100 + splintered * m.Stat(each)) / 100.0;   // each time takes the same share off (0x141d7a11c)
            deals = Left("support_splinter_totem_damage_+%_final_each_splinter");
            // Of the hit, not of its whole ends: 15 % less of 3 was 3 again, and what increases the hit multiplied that.
            if (!TypesRoundedDown) attack = attack with { MinimumDamage = (int)Math.Round(attack.MinimumDamage * deals), MaximumDamage = (int)Math.Round(attack.MaximumDamage * deals) };
            share = Math.Sqrt(Left("support_splinter_totem_area_of_effect_+%_final_each_splinter"));
            radius = (radius - AreaSlack) * share + AreaSlack;
        }
        type = type with { Attack = attack, Object = type.Object with { Skills = [bolt is not null ? EffigyRecord(skillId, attack) : Poe2Monsters.MinionSkill(attack)] } };
        foreach (var msg in RaiseTotem(skillId, kind, type, m, cell, radius, radius, now, t => (t.PlacedRadius, t.PlacedShare, t.PlacedDeals) = (totem.Radius, share, TypesRoundedDown ? deals : 1), splintered)) yield return msg;
    }

    // A totem of the gem's stands there: for its time, with its life, within the limits. `reach`: how far its skill reaches, which
    // caps where it targets without totem_targets_ignoring_action_distance.
    private IEnumerable<byte[]> RaiseTotem(uint skillId, (Poe2Gems.Gem Gem, int Level, Poe2Gems.Combat Combat, Poe2SkillKinds.Info Info) kind, Poe2Monster type,
        SkillModifiers m, (int X, int Y) cell, double radius, double? reach, double now, Action<Minion>? setup = null, int splintered = 0)
    {
        uint life = (uint)Math.Round(type.Object.Life * (100 + m.Stat("support_totem_life_+%_final")) / 100.0, MidpointRounding.AwayFromZero);
        type = type with { Object = type.Object with { Life = life } };
        var set = kind.Gem.Effect.Sets is [var main, ..] ? main : null;
        int duration = set?.Stats.GetValueOrDefault("base_totem_duration") is > 0 and var ms ? ms : DefaultTotemMs;
        if (SupportMechanicsPoe2.Duration)
            duration = SupportMechanicsPoe2.ScaleMs(duration, Math.Max(0, 100 + TotemStat(m, "totem_duration_+%") + m.DurationIncrease) / 100.0 * m.DurationMore);
        double range = (set?.Stats.GetValueOrDefault("base_totem_range") ?? 0) * (100 + TotemStat(m, "totem_range_+%")) / 100.0;
        if (splintered == 0)
        {
            _totemAt = now;
            foreach (var msg in RageFor("gain_x_rage_when_you_summon_a_totem", now)) yield return msg;
        }
        if (range <= 0 || set?.Flags.Contains("totem_targets_ignoring_action_distance") != true) range = reach ?? range;
        int limit = TotemLimit(m, kind.Combat, kind.Gem, set);
        // The oldest totem makes room for the new one's Spirit when it is at its limit.
        if (splintered > 0) limit = 0;   // its splinters stand beside each other
        int leaving = limit == 0 ? 0 : Math.Max(0, _minions.Count(t => SharesLimit(t, skillId, totem: true)) + 1 - limit);
        if (TotemSpirit > 0 && SpiritReserved + (1 - leaving) * TotemSpirit > SpiritMaximum) yield break;
        foreach (var msg in SpawnMinion(type, cell, duration / 1000.0, skillId, limit, now, t =>
        {
            (t.TotemRadius, t.TotemRange, t.Supports, t.Splintered, t.Splinters) = (radius, range, m, splintered, m.Stat("support_splinter_totem_X_times") - splintered);
            setup?.Invoke(t);
        }, totem: true)) yield return msg;
    }

    // One sum (0x14276bf1b), each for the totems whose skill has the flag: ballistas, melee attacking ones, spell casting ones.
    private int MoreTotems(Poe2Gems.Gem gem, Poe2Gems.StatSet? set)
    {
        if (!Poe2PassiveStats.Enabled) return 0;
        var stats = PassiveStatBag();
        return (gem.Effect.Is("TotemsAreBallistae") ? S(stats, "additional_ballista_totems_allowed") : 0)
            + (set?.Flags.Contains("base_skill_summons_melee_attacking_totems") == true ? S(stats, "additional_melee_attacking_totems_allowed") : 0)
            + (set?.Flags.Contains("base_skill_summons_spell_casting_totems") == true ? S(stats, "additional_spell_casting_totems_allowed") : 0);
    }

    /// <summary>A totem's life time when its gem gives none (base_totem_duration's 12 s).</summary>
    public const int DefaultTotemMs = 12_000;

    /// <summary>How long a dead totem's object stays for its death to play (seconds; ours: it leaves no usable corpse,
    /// TotemBase.ot).</summary>
    public const double TotemBodySeconds = 2;

    // A totem's next slam, while an enemy is within its range (it reaches only those in its radius).
    private IEnumerable<byte[]> DecideTotem(Minion m, Poe2Monsters.Attack attack, (int X, int Y) at, double now)
    {
        bool effigy = IsEffigy(m.Monster.VarietyId);
        int best = Enumerable.Range(0, _monsters.Count).Where(i => MonsterTargetable(i, now) && (!effigy || EffigyAims(m.Monster.VarietyId, i, now) > 0) && Distance(at, MonsterCell(i, now)) <= m.TotemRange)
            .DefaultIfEmpty(-1).MinBy(i => i < 0 ? 0 : Distance(at, MonsterCell(i, now)));
        m.Target = best;
        if (best < 0) yield break;
        // Cannons, Ready!, "Totems only use Skills when you fire an Attack Projectile", one use for each shot (inferred), and
        // "Skills used by Totems have {0}% more Skill Speed".
        if (BagStat("totem_only_uses_skill_when_owner_attacks") != 0)
        {
            if (now < _firedAt || _firedAt <= m.AnsweredShot) yield break;
            m.AnsweredShot = _firedAt;
        }
        if (!PayTotemUse(m.SkillId, TotemUseCost(m.SkillId), out var paid)) yield break;
        foreach (var msg in paid) yield return msg;
        double seconds = attack.AttackMs / 1000.0 * TotemEscalation(m, now) / (1 - ActionSlow(m, now)) / Math.Max(0.01, 1 + BagStat("ascendency_tactician_totem_skill_speed_+%_final") / 100.0)
            / (HasOnslaught(m, now) ? 1 + OnslaughtSkillSpeed / 100.0 : 1);
        (m.Hit, m.HitTarget, m.FreeAt) = (now + seconds * ContactPoint, best, now + seconds);
        var c = MonsterCell(best, now);
        yield return InstanceSkillsPoe2.ActionStarted(m.Id, at.X, at.Y, c.X, c.Y, ActorSkillsPoe2.FirstSkillId, MonsterActionFlags,
            MonsterId(best), NextActionSequence(m.Id));
    }

    private IEnumerable<byte[]> TotemSlam(Minion m, Poe2Monsters.Attack attack, (int X, int Y) at, double now)
    {
        if (IsEffigy(m.Monster.VarietyId))
        {
            EffigyFires(m, at, now);
            yield break;
        }
        double reach = TotemReach(m, now);
        foreach (var msg in TotemHits(m, attack, i => InArea(i, at, reach, now), 1, now)) yield return msg;
        foreach (var msg in EruptJagged(m, attack, at, now)) yield return msg;
        OvergrownAftershock(m, attack, at, reach, now);
    }

    private IEnumerable<byte[]> TotemHits(Minion m, Poe2Monsters.Attack attack, Func<int, bool> within, double share, double now)
    {
        for (int i = 0; i < _monsters.Count; i++)
        {
            if (_monsterLife[i] <= 0 || !within(i)) continue;
            Provoke(i, m.Id);
            // "{0}% increased Totem Damage" (virtual_totem_damage_+%, 0x1426ae760).
            int damage = (int)Math.Round((_random.Next(attack.MinimumDamage, Math.Max(attack.MinimumDamage, attack.MaximumDamage) + 1) + PresenceAddedDamage(m, now)) * share * m.PlacedDeals * MinionIncrease("totem_damage_+%", AllyDamageIncrease(m, now)) * AllyDamageMore(m, now), MidpointRounding.AwayFromZero);
            int before = _monsterLife[i];
            foreach (var msg in HitWith(m.Elements, m, () => DamageMonsterWith(m.SkillId, i, Math.Max(1, damage), now, stun: TotemStunIncrease(now)))) yield return msg;
            TraceMinionHit(m, i, before, now);
            foreach (var msg in TotemHit(i, now)) yield return msg;
            foreach (var msg in FontLeech(m, i, before - _monsterLife[i], now)) yield return msg;
        }
    }

    // The persistent minions to summon (again): one entry per minion, due at At.
    private readonly List<(uint SkillId, double At, bool Revived)> _resummons = [];

    // 1.0's Reviving (KeywordPopups row 189): one timer for all of them. The first death starts it at ReviveSeconds, the
    // n-th since then adds ReviveSeconds / n to what is left, at most ReviveSeconds in all; when it ends every dead one
    // comes back. The dead ones: the skill and the maximum life of each.
    private readonly List<(uint SkillId, int Life)> _reviving = [];
    private double _reviveAt;
    private int _reviveDeaths;

    // A minion died (its time, the monsters, an offering): a persistent one of a skill still active comes back with the
    // Reviving timer; a skill with a minion_base_resummon_time_ms of its own (no gem of the client's has it) after that.
    private void MinionDied(Minion m, double now)
    {
        MinionExplodes(m, now);
        if (!m.Persistent || !_activePersistent.Values.Any(a => a.SkillId == m.SkillId)) return;
        if (SkillKind(m.SkillId)?.Combat.Stat("minion_base_resummon_time_ms") is int own and > 0)
        {
            _resummons.Add((m.SkillId, now + own / 1000.0 / ReviveFaster(m), true));
            return;
        }
        ReviveLater(m.SkillId, m.MaximumLife, now, m);
        LeaveGrimRemnant(m, now);
    }

    // One more waits for the Reviving timer.
    private void ReviveLater(uint skillId, int life, double now, Minion? died = null)
    {
        if (_reviving.Count == 0) (_reviveAt, _reviveDeaths) = (now, 0);
        _reviveAt = now + Math.Min(ReviveSeconds / ReviveFaster(died), Math.Max(0, _reviveAt - now) + ReviveSeconds / ReviveFaster(died) / ++_reviveDeaths);
        _reviving.Add((skillId, life));
    }

    // "Minions Revive {0}% faster" (virtual_minion_resummon_speed_+%, 0x1427b2e60), as it is when one dies; Sacrifice makes it slower.
    // Lifelong Friend's part counts while all of them are companions (the client compares the two numbers there).
    private double ReviveFaster(Minion? died) => (Poe2PassiveStats.Enabled ? Math.Max(0.01, 1 + (PassiveStatBag().GetValueOrDefault("minion_resummon_speed_+%")
        + (died is not null && _minions.All(m => m.Companion || m.TotemRadius > 0) ? CompanionStat(died, "minion_resummon_speed_+%_if_all_active_minions_are_companions") : 0)) / 100.0) : 1)
        * Math.Max(0.01, 1 + (StatsWhileOn(SacrificeEffect)?.GetValueOrDefault("harvester_minion_resummon_speed_+%_final") ?? 0) / 100.0);

    /// <summary>The Reviving timer's length (seconds; KeywordPopups "Reviving").</summary>
    public const double ReviveSeconds = 8;

    /// <summary>How many minions a persistent minion skill puts out before the player chooses: DesiredMinions, or a whole pack.</summary>
    public static int MinionCount(Poe2Gems.Combat combat) => PackSize(combat) is > 0 and var pack ? pack : DesiredMinions(combat);

    /// <summary>What the skill's switch in the client's panel starts with (MinionsWanted): skill_desired_amount_override, else
    /// skill_desired_initial_amount (Skeletal Warrior 2), else 1. A pack is one.</summary>
    public static int DesiredMinions(Poe2Gems.Combat combat) =>
        Math.Max(1, combat.Stat("skill_desired_amount_override", combat.Stat("skill_desired_initial_amount", PersistentMinionLimit)));

    // The resummons due by now (the player alive): each minion beside the player; the one just added alone at `place`.
    private IEnumerable<byte[]> ResummonTick(double now, (int X, int Y)? place = null)
    {
        if (_playerLife <= 0) yield break;
        if (place is null && _reviving.Count > 0 && now >= _reviveAt)
        {
            _resummons.AddRange(_reviving.Select(dead => (dead.SkillId, now, true)));
            _reviving.Clear();
            // "Your Energy Shield Recharge starts when your Minions are Revived by the timer".
            if (PassiveStat("energy_shield_recharge_start_when_minions_reform") > 0) StartRecharge(now);
        }
        for (int r = place is null ? 0 : _resummons.Count - 1; r < _resummons.Count; r++)
        {
            var (skillId, at, revived) = _resummons[r];
            if (now < at) continue;
            _resummons.RemoveAt(r--);
            if (SkillKind(skillId) is not { Info.Variety: { } variety } kind || SkillMinionType(variety, kind.Combat) is not { } type) continue;
            var rolled = TamedRolled(skillId);
            if (rolled is not null) type = type with
            {
                Object = type.Object with
                {
                    Rarity = rolled.Rarity, Mods = rolled.Mods,
                    Skills = Poe2MonsterRarity.WithSkillModifiers(type.Object.Skills, rolled),
                },
            };
            if (kind.Gem.Effect.Id == Poe2SkillKinds.ManifestWeapon) type = Poe2CompanionMoves.OfItsWeapon(type with { Object = type.Object with { Held = ManifestedWeapon(kind.Gem) } });
            bool magus = kind.Gem.Effect.Id is Poe2SkillKinds.DemonMagus or Poe2SkillKinds.KeeperOfTheFlame;
            if (magus) type = type with { Object = type.Object with { Skills = [.. MagusSpells(skillId).Select(id => _socketedSkills[id])] } };
            if (variety == Poe2Squire.Variety) type = SquireType(type);
            if (_activePersistent.Values.FirstOrDefault(a => a.SkillId == skillId) is not { } active) continue;
            int count = active.Minions;
            if (_minions.Count(m => m.SkillId == skillId) >= count) continue;
            foreach (var m in SpawnMinion(type, place ?? BesidePlayer(now, type.Variety), double.PositiveInfinity, skillId, count, now,
                         p => (p.Magus, p.Taught, p.Persistent, p.Tamed, p.Elements, p.RevivedAt, p.Companion, p.Untargetable) = (magus, magus ? [.. type.Object.Skills ?? []] : [], true, rolled, rolled is null ? kind.Info.Elements : HitElements(type), revived ? now : double.NegativeInfinity,
                             kind.Gem.Effect.Is(CreatesCompanion), kind.Gem.Effect.Is("MinionsAreUndamagable")), ownTypes: rolled is not null || kind.Gem.Effect.Is(CreatesCompanion) && kind.Gem.Effect.Id != Poe2SkillKinds.ManifestWeapon || kind.Gem.Effect.Id == SpectreEffect || Poe2SkillKinds.IsSkeleton(variety))) yield return m;
            if (revived) foreach (var m in GrowRevived(skillId, now).Concat(ArchonOnRevive(skillId, now)).Concat(OnMinionRevived(now)).Concat(MinionRevived(now))) yield return m;
        }
    }

    // Where a minion of a type appears: the nearest cell round the player, from a random side on, in which its body stands in
    // neither the player's nor a living minion's (Poe2Bodies.Blocks, the client's own rule: nearer, the two are drawn inside each
    // other, live 2026-12-25) and that is walkable. That it is the nearest one is ours. The player's own cell without one.
    private (int X, int Y) BesidePlayer(double now, Poe2Monsters.Variety? variety = null, double? from = null)
    {
        var p = Walk.Cell(now);
        int size = BodyOf(variety).Size, first = size + Poe2ClientReach.Player.Size;
        var bodies = _minions.Where(m => m.Life > 0).Select(m => (Cell: MinionCell(m, now), BodyOf(m.Monster.Variety).Size))
            .Select(m => new Poe2Pathfinder.Body(m.Cell.X, m.Cell.Y, m.Size)).Append(new(p.X, p.Y, Poe2ClientReach.Player.Size)).ToList();
        double side = from ?? _random.NextDouble() * Math.PI * 2;
        for (int r = first; r <= first + PlacementRings; r++)
            for (int k = 0; k < PlacementSides; k++)
            {
                double a = side + Math.PI * 2 * k / PlacementSides;
                (int X, int Y) c = ((int)Math.Round(p.X + Math.Cos(a) * r), (int)Math.Round(p.Y + Math.Sin(a) * r));
                if (_walkable?.Invoke(c.X, c.Y) != false && (_walkable is null || ShotLineClear(p, c)) && !bodies.Any(b => Poe2Bodies.Blocks(c, size, b))) return c;
            }
        return p;
    }

    /// <summary>How many cells farther than its body needs a minion's place beside the player is looked for, and on how many sides (ours).</summary>
    public const int PlacementRings = 24, PlacementSides = 24;

    // A minion's hit on a monster: its elements, its offering's damage and the monster's curses (InstanceSessionPoe2.Curses.cs).
    // On a boss that is away it is none, whatever area it stands in.
    private IEnumerable<byte[]> MinionDamagesMonster(Minion m, int i, int damage, double now) =>
        ResolveMinionDamage(m, i, damage, now, 0);

    private IEnumerable<byte[]> ResolveMinionDamage(Minion m, int i, int damage, double now, int projectileIncrease)
    {
        if (BossTakesNone(i, now)) return [];
        int before = _monsterLife[i];
        bool lived = MonsterAlive(i), marked = m.Companion && MonsterMarked(i, now);   // before the hit, which can use the mark up
        bool culls = lived && KitFlag(m, "grant_owner_a_frenzy_charge_when_culling_an_enemy") && InCullRange(i);
        List<byte[]> sent = MinionHitsMonster(m, i, damage, now, projectileIncrease);
        if (culls) sent.AddRange(CompanionCulls(m, i, now));
        if (m.Companion && lived) sent.AddRange(AfterCompanionHit(m, i, damage, marked, now));
        sent.AddRange(MinionMaddens(m, i, before - _monsterLife[i], now));
        return sent;
    }

    // Runs a hit with its source (a minion, or the player when null) and elements known to DamageMonster's adjustment,
    // eagerly (DamageMonster is an iterator).
    private List<byte[]> HitWith(Poe2SkillKinds.Element elements, Minion? by, Func<IEnumerable<byte[]>> hit)
    {
        // The physical share of the hit it comes from is not this one's: null until this hit gives its own (WithChaosShare).
        var (oldElements, oldBy, oldSet, oldPhysical, oldCold) = (_hitElements, _hitBy, _hitSourceSet, _hitPhysicalShare, _hitColdShare);
        (_hitElements, _hitBy, _hitSourceSet, _hitPhysicalShare, _hitColdShare) = (elements, by, true, null, null);
        try { return hit().ToList(); }
        finally { (_hitElements, _hitBy, _hitSourceSet, _hitPhysicalShare, _hitColdShare) = (oldElements, oldBy, oldSet, oldPhysical, oldCold); }
    }

    private Poe2SkillKinds.Element _hitElements = Poe2SkillKinds.Element.Physical;
    private Minion? _hitBy;
    private bool _hitSourceSet;

    // A Skeletal Cleric "heals other minions and revives fallen Skeletons": within its reach a fallen Skeleton first (every
    // ReviveCooldownSeconds), else the most hurt minion without its heal; with neither it follows the player. The order is ours.
    private IEnumerable<byte[]> DecideHealer(Minion m, Poe2Monsters.Attack attack, (int X, int Y) at, (int X, int Y) player, double now)
    {
        if (m.Monster.Kit?.Tends is { } tends)
        {
            double reach = Math.Min(attack.Reach, MinionRangedReach);
            if (tends.ReviveSkillId is uint revive && now >= m.ReviveAt && FallenSkeleton(at, reach) is { } fallen)
            {
                m.ReviveAt = now + tends.ReviveCooldownSeconds;
                foreach (var msg in Tend(m, attack, revive, fallen.Id, at, fallen.Cell, tends.ReviveCastSeconds, tends.ReviveAnimation, now)) yield return msg;
                yield break;
            }
            var hurt = _minions.Where(o => o != m && o.Life > 0 && o.Life < o.MaximumLife && o.DiesAt is null && !o.Untargetable && now >= o.HealUntil)
                .OrderBy(o => (double)o.Life / o.MaximumLife).FirstOrDefault();
            if (hurt is not null)
            {
                var c = MinionCell(hurt, now);
                if (Distance(at, c) > reach) foreach (var msg in WalkMinion(m, at, c, MinionRangedReach / 2.0, now)) yield return msg;
                else foreach (var msg in Tend(m, attack, tends.HealSkillId, hurt.Id, at, c, attack.AttackMs / 1000.0,
                             m.Monster.Variety is { } v ? AnimationKeyOf(m.Monster, v.AttackEffect) : null, now)) yield return msg;
                yield break;
            }
        }
        foreach (var msg in FollowPlayer(m, at, player, now)) yield return msg;
    }

    // A minion without a target: from past the leash until within FollowCells.
    private IEnumerable<byte[]> FollowPlayer(Minion m, (int X, int Y) at, (int X, int Y) player, double now)
    {
        // While she moves it goes for where she will be, and has caught up when it is near that (InstanceSessionPoe2.ChaseLegs.cs).
        var goal = PlayerAhead(player, now);
        // An idle follower on the other side of a wall can be inside even the stopping radius.
        // Use the actual owner for that short detour, then resume normal spacing as soon as clear.
        bool far = Distance(at, player) > LeashCells(m);
        if (!far && CanReturnToOwner(m) && _walkable is { } ground && ground(player.X, player.Y) &&
            !GridPath.Clear(ground, at, player))
        {
            m.Following = true;
            foreach (var msg in WalkMinion(m, at, player, 0, now, separated: true)) yield return msg;
            yield break;
        }
        if (far) m.Following = true;
        if (!m.Following || Distance(at, goal) <= FollowCells(m))
        {
            m.Blocked = null;
            m.Following = false;
            if (m.Walk.Walking && m.Walk.Stop(now) is { } stop) yield return SendWalk(m.Id, m.Walk, stop, now);
            yield break;
        }
        foreach (var msg in WalkMinion(m, at, goal, FollowCells(m) - 1, now)) yield return msg;
    }

    // The nearest fallen Skeleton in reach that still waits to come back.
    private (uint Id, (int X, int Y) Cell, uint SkillId)? FallenSkeleton((int X, int Y) at, double reach)
    {
        var near = _minionCorpses.Where(c => c.SkillId != 0 && _reviving.Any(dead => dead.SkillId == c.SkillId) && Distance(at, c.Cell) <= reach
                && !_tended.ContainsValue((c.Id, true))).OrderBy(c => Distance(at, c.Cell)).Take(1).ToList();
        return near.Count == 0 ? null : (near[0].Id, near[0].Cell, near[0].SkillId);
    }

    // One of its two skills starts: it takes effect at its clip's contact, else half-way.
    private IEnumerable<byte[]> Tend(Minion m, Poe2Monsters.Attack attack, uint skillId, uint target, (int X, int Y) at, (int X, int Y) to,
        double seconds, string? animation, double now)
    {
        if (m.Walk.Stop(now) is { } stop) yield return SendWalk(m.Id, m.Walk, stop, now);
        ushort sequence = NextActionSequence(m.Id);
        double contact = seconds * ContactPoint;
        if (ClockedAction(m.Monster, animation, at, to, (int)Math.Round(seconds * 1000), melee: false, sequence) is { } clocked)
            (contact, seconds) = (clocked.Contact, clocked.Duration);
        (m.Hit, m.HitTarget, m.Target, m.FreeAt) = (now + contact, -1, -1, now + seconds);
        m.Focus = -1;
        _tended[m.Id] = (target, m.Monster.Kit?.Tends?.ReviveSkillId == skillId);
        yield return InstanceSkillsPoe2.ActionStarted(m.Id, at.X, at.Y, to.X, to.Y, skillId, MonsterActionFlags, target, sequence);
    }

    // What each Cleric's running action is for: a minion to heal, or a corpse to revive.
    private readonly Dictionary<uint, (uint Id, bool Revive)> _tended = [];

    private IEnumerable<byte[]> MinionHeal(Minion m, double now)
    {
        if (!_tended.Remove(m.Id, out var action) || m.Monster.Kit?.Tends is not { } tends) yield break;
        uint id = action.Id;
        if (!action.Revive)
        {
            if (FindMinion(id) is not { Life: > 0 } hurt) yield break;
            (hurt.HealPerSecond, hurt.HealUntil, hurt.HealedTo) = (tends.LifePerMinute / 60.0, now + tends.Seconds, now);
            foreach (var msg in ShowBuff(hurt.Id, "skeleton_cleric_heal", tends.Seconds, now, values: [tends.LifePerMinute])) yield return msg;
            yield break;
        }
        foreach (var msg in RaiseFallenSkeleton(m, id, now)) yield return msg;
    }

    // Only a dead, reserved skeleton can take the place of one pending revival. Recheck at contact
    // in case another action used the corpse, the timer fired or the owner's reservation changed.
    private IEnumerable<byte[]> RaiseFallenSkeleton(Minion m, uint id, double now)
    {
        int k = _minionCorpses.FindIndex(c => c.Id == id);
        if (k < 0) yield break;
        var fallen = _minionCorpses[k];
        if (_playerLife <= 0 || !fallen.Reviving || fallen.SkillId == 0 ||
            _activePersistent.Values.FirstOrDefault(a => a.SkillId == fallen.SkillId) is not { } active ||
            _minions.Count(other => other.SkillId == fallen.SkillId) >= active.Minions ||
            SkillKind(fallen.SkillId)?.Info.Variety is not { } variety || !Poe2SkillKinds.IsSkeleton(variety)) yield break;
        int waiting = _reviving.FindIndex(dead => dead.SkillId == fallen.SkillId);
        if (waiting < 0) yield break;
        _reviving.RemoveAt(waiting);
        // It rises where it fell, before the Reviving timer brings the others; what that timer has left stays (ours).
        _minionCorpses.RemoveAt(k);
        yield return RemoveWorldObject(id);
        _resummons.Add((fallen.SkillId, now, true));
        foreach (var msg in ResummonTick(now, fallen.Cell)) yield return msg;
        // "Revived Skeletons immunity duration" (the Cleric gem's quality): no damage (inferred: the stat has no longer text).
        if (m.Healer && _minions.LastOrDefault(r => r.SkillId == fallen.SkillId && r.RevivedAt == now) is { } risen)
            risen.ImmuneUntil = now + MinionGemStat(m.SkillId, "skeletal_cleric_revived_skeletons_immune_for_X_ms") / 1000.0;
    }

    // The Clerics' heals, a second at a time and to their end.
    private IEnumerable<byte[]> HealTick(double now)
    {
        foreach (var m in _minions.Where(m => m.HealPerSecond > 0).ToList())
        {
            double to = Math.Min(now, m.HealUntil);
            if (to - m.HealedTo < 1 && now < m.HealUntil) continue;
            double amount = m.HealPerSecond * Math.Max(0, to - m.HealedTo);
            m.HealedTo = to;
            if (now >= m.HealUntil) m.HealPerSecond = 0;
            if (HealAlly(m, amount) is { } healed) yield return healed;
        }
    }

    // The Infernal Hound burns the monsters near it: infernal_familiar_minion_burns_for_%_max_life (20) of its maximum
    // life per second, within infernal_familiar_minion_burn_radius (25 units), in HoundBurnSeconds ticks; its supports'
    // damage counts for the burn too ("Minions from Supported Skills deal X% more Damage", of any kind).
    private IEnumerable<byte[]> HoundTick(double now)
    {
        if (now < _nextHoundBurn) yield break;
        _nextHoundBurn = now + HoundBurnSeconds;
        foreach (var hound in _minions.ToList())
        {
            if (SkillKind(hound.SkillId) is not { Gem.Effect.Id: "SummonInfernalHoundPlayer" } kind) continue;
            double radius = AreaCells(kind.Combat.Stat("infernal_familiar_minion_burn_radius", 25)) * MinionReach(hound) + AreaSlack;
            int damage = (int)Math.Max(1, Math.Round(hound.MaximumLife * kind.Combat.Stat("infernal_familiar_minion_burns_for_%_max_life", 20) / 100.0 * HoundBurnSeconds * hound.SupportDamageMore));
            var at = MinionCell(hound, now);
            for (int i = 0; i < _monsters.Count; i++)
            {
                if (_monsterLife[i] <= 0 || !InArea(i, at, radius, now)) continue;
                foreach (var m in HitWith(Poe2SkillKinds.Element.Fire, hound, () => DamageMonster(i, damage, now, hit: false))) yield return m;
            }
        }
    }

    public const double HoundBurnSeconds = 0.5;
    private double _nextHoundBurn;

    // Raging Spirits (persistent): a fire spell's action summons up to skill_raging_spirits_max_per_action (2) spirits
    // (SpiritsOnHit, SpiritsOnRelease) beside the player, for base_skill_effect_duration (5 s), at most base_number_of_raging_spirits_allowed (10);
    // the monsters do not engage them.
    private IEnumerable<byte[]> SummonRagingSpirits(ushort action, int spirits, double now) => SummonRagingSpiritsBy(PlayerId, action, spirits, now);

    private IEnumerable<byte[]> SummonRagingSpiritsBy(uint actor, ushort sequence, int spirits, double now)
    {
        var action = (actor, sequence);
        var active = _activePersistent.Values.FirstOrDefault(a => a.Info.Kind == Poe2SkillKinds.Kind.RagingSpirits);
        if (active is null || SkillKind(active.SkillId) is not { } kind || SkillMinionType(Poe2SkillKinds.RagingSpirit, kind.Combat) is not { } type) yield break;
        int already = _spiritsOfAction.GetValueOrDefault(action);
        int count = Math.Min(spirits, kind.Combat.Stat("skill_raging_spirits_max_per_action", 2) - already);
        if (count <= 0) yield break;
        if (_spiritsOfAction.Count > 32) _spiritsOfAction.Clear();
        _spiritsOfAction[action] = already + count;
        double seconds = kind.Combat.DurationMs > 0 ? kind.Combat.DurationMs / 1000.0 : 5;
        int limit = (kind.Combat.MinionLimit > 0 ? kind.Combat.MinionLimit : 10);
        for (int k = 0; k < count; k++)
        {
            foreach (var m in SpawnMinion(type, BesidePlayer(now, type.Variety), seconds, active.SkillId, limit, now,
                         s => (s.Untargetable, s.OwnTypes, s.Elements, s.FreeAt) = (true, true, Poe2SkillKinds.Element.Physical | Poe2SkillKinds.Element.Fire, now))) yield return m;
        }
    }

    // How many spirits an action (by its actor and sequence) has summoned.
    private readonly Dictionary<(uint Actor, ushort Sequence), int> _spiritsOfAction = [];

    // The gem's texts: "Projectiles from Fire Spells summon a Spirit on hit", "Fire Area Spells summon a Spirit per 1.5 metres of
    // radius" (skill_raging_spirit_per_x_radius 15).
    // The spells the player and its Meta Minions (MagusCast) use: a totem is no minion (KeywordPopups Totem), and "Triggering a Skill does not
    // count as using it" (KeywordPopups Trigger; an Invocation triggers its spells as well).
    private IEnumerable<byte[]> SpiritsOnHit(SpellCast c, double now) => IsFireSpell(c) && !c.Cast.ByTotem && !NotUsed(c) ? SummonRagingSpiritsBy(c.Cast.Caster ?? PlayerId, c.Cast.Sequence, 1, now) : [];

    private static bool NotUsed(SpellCast c) => c.Cast.Caster is null && c.Cast.Triggered;

    private IEnumerable<byte[]> SpiritsOnRelease(SpellCast c, double now)
    {
        if (!IsFireSpell(c) || NotUsed(c) || c.Def.Kind == SpellKind.Projectile || !c.Def.Types.Contains("Area")) return [];
        return SpiritsOfArea(c.Cast.Caster ?? PlayerId, c.Cast.Sequence, (c.Def.Main?.Radius is int r and > 0 ? r : c.Def.First.Radius) * c.Area, now);
    }

    // For an area of so many units of radius that a fire spell's action covers.
    private IEnumerable<byte[]> SpiritsOfArea(uint actor, ushort action, double units, double now)
    {
        int per = _activePersistent.Values.FirstOrDefault(a => a.Info.Kind == Poe2SkillKinds.Kind.RagingSpirits) is { } active
            ? SkillKind(active.SkillId)?.Gem.Effect.Sets?[0].Stats.GetValueOrDefault("skill_raging_spirit_per_x_radius") ?? 0 : 0;
        return per <= 0 ? [] : SummonRagingSpiritsBy(actor, action, (int)(units / per), now);
    }

    // A companion's is the gem in its own; what a meta gem of the player's triggers is not used, and brings none.
    private bool IsFireSpell(SpellCast c) => c.Cast.Caster is null ? IsFireSpell(c.SkillId) : SocketedGemOf(c.SkillId) is { } own && IsFireSpell(own.Gem);
    private bool IsFireSpell(uint skillId) => GemOfSkill(skillId) is { } gem && IsFireSpell(gem);
    private bool IsFireSpell(Poe2Gems.Gem gem) => _gemTable?.Tags(gem) is { } tags
        && tags.Contains(Poe2SkillKinds.FireTag) && tags.Contains(Poe2SkillKinds.SpellTag) && !tags.Contains(Poe2SkillKinds.MinionTag);

    // An offering: the skeleton nearest the aim (within CorpsePickCells) is impaled (it dies and, persistent, comes back
    // later); its buff lasts base_skill_effect_duration. Bone Offering: the minions take bone_offering_damage_taken_+%_final
    // (−15 %) of a hit, and the first over bone_offering_hit_threshold_%_of_maximum_life (5 %) is absorbed whole and ends that minion's
    // shield, whose reduction stays for bone_offering_after_shield_loss_buff_duration_ms (ours: the threshold is measured on what
    // is left of the hit after its reduction and resistances) and explodes: InstanceSessionPoe2.OfferingSpikes.cs; Pain Offering: the minions within its radius deal pain_offering_damage_+% (+20 %) more and act
    // pain_offering_attack_and_cast_speed_+% (+20 %) faster; Soul Offering: the player's spells deal
    // power_offering_buff_spell_damage_+% (+20 %) increased damage (CombatStatsLocked). As many of a kind
    // stand as OfferingLimit says; one more takes the oldest away. Its spike: InstanceSessionPoe2.OfferingSpikes.cs.
    internal sealed record Offering(string EffectId, string? Buff, (int X, int Y) Centre, double Radius, double Until,
        double TakenMore, double DamageMore, double SpeedMore, int SpellIncrease)
    {
        // Bone Offering: the hit its shield absorbs, how long the reduction stays then, and when each minion lost its shield.
        public int Threshold { get; init; }
        public double Lingers { get; init; }
        public Dictionary<uint, double> Lost { get; } = [];
        // Guatelitzi's Ablation: since when it stands, its Power Charges and what it gives when it dies.
        public double Since { get; init; }
        public int ChargeMs { get; init; }
        public int PerMinute { get; init; }
        public int Charged { get; set; }
        public bool Gone { get; set; }
        // Kulemak's Dominion: the player's area spells land round it too, with this much more damage (SpellCopies.cs).
        public bool Cascades { get; init; }
        public int CascadeDamage { get; init; }
        // The skeleton on the spike, and the client's action that shows it (InstanceSessionPoe2.OfferingSpikes.cs).
        public Minion? Impaled { get; set; }
        public uint SkillId { get; init; }
        public ushort Sequence { get; set; }
    }

    private readonly List<Offering> _offerings = [];

    // Sacrificial Lamb: the nearest minion of a supported skill within its 60 cells of the aim comes first (the client's 0x1421ba300).
    private Minion? PickSkeleton((int X, int Y) at, double now) =>
        _minions.Where(m => m.Supports?.Stat("support_sacrificial_lamb") is not (null or 0) && Poe2SkillKinds.IsSkeleton(m.Monster.VarietyId)
                && Distance(MinionCell(m, now), at) <= m.Supports.Stat("support_sacrificial_lamb_base_radius"))
            .OrderBy(m => Distance(MinionCell(m, now), at)).FirstOrDefault()
        ?? _minions.Where(m => Poe2SkillKinds.IsSkeleton(m.Monster.VarietyId) && Distance(MinionCell(m, now), at) <= CorpsePickCells)
            .OrderBy(m => Distance(MinionCell(m, now), at)).FirstOrDefault()
        ?? _minions.Where(m => Poe2SkillKinds.IsSkeleton(m.Monster.VarietyId)).OrderBy(m => Distance(MinionCell(m, now), at)).FirstOrDefault();

    private IEnumerable<byte[]> Offer(uint skillId, string effectId, Poe2SkillKinds.Info info, Poe2Gems.Combat c, Minion skeleton, double now)
    {
        var m = GemModifiers(skillId);
        var centre = MinionCell(skeleton, now);
        // Danse Macabre: "target an additional skeletal Minion / Support Effects are only applied if an additional skeletal Minion is
        // targeted". The client allows one offering more (0x142763487), so each of the two becomes one.
        var second = m.Stat("skill_offering_targets_an_additional_skeleton") == 0 ? null
            : _minions.Where(x => x != skeleton && Poe2SkillKinds.IsSkeleton(x.Monster.VarietyId)).OrderBy(x => Distance(MinionCell(x, now), centre)).FirstOrDefault();
        double effect = 1 + (m.Stat("offering_spells_effect_+%") + PassiveStat("offering_spells_effect_+%") + (second is null ? 0 : m.Stat("offering_spells_effect_+%_if_consumed_additional_skeleton"))) / 100.0;
        double Share(string stat) => c.Stat(stat) * effect / 100;
        double seconds = c.Stat("base_skill_effect_duration", 6000) / 1000.0;   // the modifiers are in it
        double radius = c.Stats.ContainsKey("active_skill_base_area_of_effect_radius")
            ? AreaCells(c.Stat("active_skill_base_area_of_effect_radius"), m.RadiusMultiplier) + AreaSlack : double.PositiveInfinity;
        var standing = _offerings.Where(o => o.EffectId == effectId && now < o.Until).ToList();
        foreach (var old in standing.Take(standing.Count + (second is null ? 1 : 2) - OfferingLimit(skillId)))
        {
            if (_minions.Find(x => x.Spike == old) is { } spiked)
                foreach (var gone in Unsummon(_minions.IndexOf(spiked), now)) yield return gone;
            OfferingDied(old, now);
            _offerings.Remove(old);
        }
        foreach (var offered in second is null ? new[] { skeleton } : [skeleton, second])
        {
            var at = MinionCell(offered, now);
            var spike = SpikeType(effectId, c);
            foreach (var gone in Unsummon(_minions.IndexOf(offered), now, impaled: spike is not null)) yield return gone;
            _offerings.Add(new Offering(effectId, info.Buff, at, radius, now + seconds, 1 + Share("bone_offering_damage_taken_+%_final"), 1 + Share("pain_offering_damage_+%"),
                1 + Share("pain_offering_attack_and_cast_speed_+%"), (int)(c.Stat("power_offering_buff_spell_damage_+%") * effect + 1e-6))
            {
                Threshold = c.Stat("bone_offering_hit_threshold_%_of_maximum_life"), Lingers = c.Stat("bone_offering_after_shield_loss_buff_duration_ms") / 1000.0,
                Since = now, ChargeMs = m.Stat(OfferingCharge), PerMinute = m.Stat(OfferingBack),
                Cascades = m.Stat("cascadeable_spells_occur_from_offering") != 0, CascadeDamage = m.Stat("cascadeable_offering_support_offering_casted_spell_damage_+%_final"),
                SkillId = skillId,
            });
            if (spike is not null) foreach (var placed in PlaceSpike(_offerings[^1], spike, offered, seconds, now)) yield return placed;
        }
        foreach (var healed in OnOffering(now)) yield return healed;
        if (_offerings[^1].SpellIncrease != 0) ForgetCombatStats();
        // The buff shown: on the player for Soul Offering, on each minion in its area for the others.
        if (_offerings[^1].SpellIncrease != 0) foreach (var shown in ShowBuff(PlayerId, info.Buff, seconds, now)) yield return shown;
        else
            foreach (var minion in _minions.Where(x => OfferingsOn(x, now).Any(o => o.EffectId == effectId)).ToList())
                foreach (var shown in ShowBuff(minion.Id, info.Buff, seconds, now)) yield return shown;
    }

    // How many offerings of one kind stand at once (the client's 0x1427633e0): the gem's own number and Overabundance's one more, twice as
    // many with Overabundance III, and one more with Danse Macabre.
    private int OfferingLimit(uint skillId)
    {
        var stats = SkillStatBag(skillId);
        int own = OfferingsAllowed.Sum(stat => stats.GetValueOrDefault(stat));
        return Math.Max(1, own + stats.GetValueOrDefault("base_limit_+")) * (stats.GetValueOrDefault("skill_has_double_limit") != 0 ? 2 : 1)
            + (stats.GetValueOrDefault("skill_offering_targets_an_additional_skeleton") != 0 ? 1 : 0);
    }

    private static readonly string[] OfferingsAllowed =
        ["base_number_of_bone_offerings_allowed", "base_number_of_pain_offerings_allowed", "base_number_of_power_offerings_allowed"];

    // Two offerings of one skill are one buff: the newest one's (its shield is whole again).
    private IEnumerable<Offering> OfferingsOn(Minion m, double now) =>
        Enumerable.Reverse(_offerings).Where(o => now < o.Until && (double.IsPositiveInfinity(o.Radius) || Distance(MinionCell(m, now), o.Centre) <= o.Radius)).DistinctBy(o => o.EffectId);

    // The offerings' damage and speed are increases ("+%", not "final"), so they add up with the player's own minion stats
    // (gear, passives), which a totem does not take.
    private double MinionDamageMore(Minion m, double now) => MinionDamageMoreOn(m, -1, now);

    // On the i-th monster (-1: whatever it hits).
    private double MinionDamageMoreOn(Minion m, int i, double now) =>
        MinionBeforeGains(m, i, now) * (1 + AllyChaosPercent(m, now) / 100.0);

    private double MinionBeforeGains(Minion m, int i, double now, int projectileIncrease = 0) => m.SupportDamageMore * PerSocketedSkill(m) * MinionSupportMore(m, now) * CompanionDamageMore(m) * PackleaderMore(m, now) * (1 + MinionRage(m, now) * m.RageEffect / 100)
        * (IsSquire(m) ? SquireMore(m, now) : MinionIncreaseWithShot(m, i, now, projectileIncrease)) * AllyDamageMore(m, now) * CommandMore(m) * UndeadMore(m) * (m.TotemRadius <= 0 ? 1 + BagStat(CovenantMinionDamage) / 100.0 : 1) * (IsUndead(m) ? 1 + PassiveStat("undead_minion_damage_+%_final_from_archon_of_undeath") / 100.0 : 1);

    // The increases alone: the Squire's are in his attack's own sum (SquireDamage).
    private double MinionDamageIncreaseOn(Minion m, int i, double now) => MinionIncreaseWithShot(m, i, now, 0);

    private double MinionIncreaseWithShot(Minion m, int i, double now, int projectileIncrease) => MinionIncrease(m.TotemRadius > 0 ? "totem_damage_+%" : "minion_damage_+%",
            projectileIncrease / 100.0 + OfferingsOn(m, now).Sum(o => o.DamageMore - 1) + (CompanionDamageIncrease(m, i, now) + (m.Companion ? 0 : PerAttribute(m, "minion_1%_damage_+%_per_X_player_strength", sheet => sheet.Strength))) / 100.0
            + (m.TotemRadius <= 0 && _playerMana < _maximumMana ? PassiveStatBag().GetValueOrDefault(MissingManaMinionDamage) / 100.0 : 0)
            + AllyDamageIncrease(m, now) + MinionMomentIncrease(m, now) / 100
            + (m.StrengthAPercent > 0 ? CurrentSheet().Strength / m.StrengthAPercent / 100.0 : 0));

    // What its variety's own modifier makes of its attacks (a Raging Spirit's 40 % more), and its plain attack's row beside it.
    private double VarietyAttackSpeed(Minion m, int row = -1) => m.TotemRadius > 0 || CastsSpells(m) ? 1 : Math.Max(0.01, 1 + MonsterSpeeds.Attack(m.Monster.VarietyId, row) / 100.0);

    private double MinionSpeedMore(Minion m, double now) => Math.Max(0.01, VarietyAttackSpeed(m) * (1 - ActionSlow(m, now)) * (HitSupports(m) is { } own ? CastsSpells(m) ? own.CastSpeedMore : own.AttackSpeedMore : 1) *
        MinionIncrease(m.TotemRadius > 0 ? null : "minion_attack_and_cast_speed_+%", OfferingsOn(m, now).Sum(o => o.SpeedMore - 1) + PresenceSpeed(m, now) + HolyRareStat(m, now, "attack_and_cast_speed_+%") / 100.0 + SoulsOf(m, now) / 100.0 + (m.TotemRadius > 0 ? 0 : Puppet(PuppetSkillSpeed, now) / 100) + (HasOnslaught(m, now) ? OnslaughtSkillSpeed / 100.0 : 0) + UndyingSpeed(m, now) / 100.0 + MinionRage(m, now) * m.RageSpeed
            + (HitSupports(m) is { } faster ? (CastsSpells(m) ? faster.CastSpeedIncrease : faster.AttackSpeedIncrease) / 100.0 : 0)
            + (m.TotemRadius <= 0 && Poe2PassiveStats.Enabled && !CastsSpells(m) ? (MinionStat(m, "minion_attack_speed_+%") + CompanionStat(m, "companion_attack_speed_+%") + SquireAttackSpeed(m)
                + PerAttribute(m, "active_skill_minion_1%_attack_speed_+%_per_X_player_dexterity", sheet => sheet.Dexterity)
                + PassiveStatBag().GetValueOrDefault("minion_attack_speed_+%_per_five_rage") * (PlayerStateLocked("effective_rage_for_per_rage_effects", now) / 5)) / 100.0
                : m.TotemRadius <= 0 && Poe2PassiveStats.Enabled ? MinionStat(m, "minion_cast_speed_+%") / 100.0 : 0)));

    private double MinionIncrease(string? stat, double others = 0) => Math.Max(0, 1 + others
        + (stat is not null && Poe2PassiveStats.Enabled ? (PassiveStatBag().GetValueOrDefault(stat) + FromAmulet(stat)
            // virtual_totem_damage_+%.
            + (stat == "totem_damage_+%" && _rage > 0 ? S(PassiveStatBag(), "totem_damage_+%_per_rage") * RagePoe2.Effective(RageStat, _rage) : 0)) / 100.0 : 0));
    private double MinionTakenMore(Minion m, double now) => m.OnlyCommanded ? 0 : OfferingsOn(m, now).Aggregate((HolyLinked(m, now) ? _holyTaken : 1) * m.SupportTakenMore * SquireTaken(m) * (m.DiesAt is null ? Math.Max(0, 1 - 2 * SoulsOf(m, now) / 100.0) : 1),
        (a, o) => o.Lost.TryGetValue(m.Id, out double at) && now >= at + o.Lingers ? a : a * o.TakenMore);

    // What Bone Offering's shield leaves of a hit on the minion.
    private int BoneShield(Minion m, int damage, double now, List<byte[]> sent)
    {
        if (OfferingsOn(m, now).FirstOrDefault(o => o.Threshold > 0 && !o.Lost.ContainsKey(m.Id)) is not { } o
            || damage * 100.0 <= (double)m.MaximumLife * o.Threshold) return damage;
        o.Lost[m.Id] = now;
        sent.AddRange(HideBuff(m.Id, o.Buff, now));
        sent.AddRange(ShowBuff(m.Id, "bone_offering_after_shield_loss", o.Lingers, now));
        sent.AddRange(ShieldExplodes(o, MinionCell(m, now), now));
        return 0;
    }

    /// <summary>Soul Offering's increased damage of the player's spells while it lasts, in percent.</summary>
    public int OfferedSpellDamage(double now) { lock (_lock) return _offerings.Where(o => now < o.Until).DistinctBy(o => o.EffectId).Sum(o => o.SpellIncrease); }
}
