using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// How the Squire fights: his basic attack with the weapon in his hands (else his fists), the melee attacks, warcries and marks
/// socketed in his gem, and the three Commands (Rapid Reposition, Bolstered Bulwark, Fervent Cry).
/// <para>His damage is the client's attack calculation over his weapon, his items' stats and the skill's own; the player's increases for
/// minions and companions join his items' in one sum. The supports in his gem support the skills beside them, as in any meta gem.</para>
/// <para>Ours, as his AI file is not in the client: of the socketed skills that are ready and reach an enemy he uses the one he has not
/// used for longest, and his basic attack when there is none; a mark only on an enemy without that mark; a warcry when none of his
/// attacks is empowered. His skills cost nothing (his object type's <c>no_cost</c>). His own three skills he uses only by a Command.</para>
/// <para>Not built: Bolstered Bulwark's wall (as the player's Shield Wall, it only hits), the attacks of a sequence that strike with both
/// weapons while the others do not (Perforate, Haemorrhage, Shadow Assault: they swing in turn), channelled
/// skills but the two of InstanceSessionPoe2.SquireHolds.cs,
/// a projectile that a part of a melee skill lets go, and the skills with a condition of use but Hammer of the Gods. His warcries: InstanceSessionPoe2.SquireCries.cs.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    internal enum SquireUse { Attack, Leap, Warcry, Mark }

    // One of his skills. Low and High: the weapon's damage by type as the skill takes it, without the supports; Weapon: its time and range.
    internal sealed record SquireSkill(uint Id, GrantedSkillPoe2 Record, SquireUse Use, Poe2Gems.Gem? Gem, Poe2Gems.Combat? Combat, SkillModifiers? Modifiers,
        AttackPoe2 Weapon, DamagePoe2 Low, DamagePoe2 High, int Critical)
    {
        public bool Socketed { get; init; }
        public string? Command { get; init; }   // the effect of the player's gem that commands it
        public SquireSkill? Follows { get; init; }   // what a warcry of his or Earthrend triggers
        public int Set { get; init; }                // the stat set that hits
        public bool OffHand { get; init; }           // struck with the off hand's weapon
        public SquireSkill? Other { get; init; }     // the same with his other hand's weapon, when both hands can use it

        // "While Dual Wielding, both weapons hit" (InstanceSessionPoe2.DualWield.cs).
        public bool Both => Other is not null && (Gem?.Effect.Sets ?? []).Any(s => s.Flags.Contains(BothWeapons));

        public int Stat(string id) => Gem is null ? 0 : Gem.Effect.Stat(Combat, 0, id);
        public bool Single => Gem is null || Gem.Is("MeleeSingleTarget") || Gem.Is("Strike");
    }

    /// <summary>His skills' ids on his Actor: the basic attack, his own three in the order the Commands count them
    /// (command_minion_skill_index_offset 0, 1, 2), then one for each skill gem in his sockets.</summary>
    public const uint SquireAttackId = ActorSkillsPoe2.FirstSkillId, SquireOwnId = SquireAttackId + 1, SquireSocketId = SquireOwnId + 3;

    internal static readonly (string Command, string Effect)[] SquireCommands =
    [
        ("CommandSquireLeapSlamPlayer", "LeapSlamSquire"), ("CommandSquireShieldWallPlayer", "ShieldWallSquire"), ("CommandSquireWarcryPlayer", "WarcrySquire"),
    ];

    /// <summary>His leap ends the client as he is made: its ActiveSkills row (leap_slam_squire) names a script the game does not have,
    /// Metadata/Skills/leap_slam_squire/leap_slam_squire.geal, the only one missing of the 151 that rows name (build 27643583; seen live on
    /// 2026-12-29). The client is told of the player's Leap Slam in its place, the same action (0x9779) without a script, with
    /// is_commandable_skill in its record, by which the Commands count his skills (0x141c7daa0); what it does stays his own leap's.
    /// Game_POE2_UNTRIED sends his own by its name.</summary>
    internal const string SquireLeapEffect = "LeapSlamSquire";

    private const string LeapInItsPlace = "LeapSlamPlayer";

    /// <summary>The stat is_commandable_skill.</summary>
    internal const uint CommandableSkill = 0x45cc;

    private SquireSkill AsTheClientHas(SquireSkill skill, string effect, int level)
    {
        if (effect != SquireLeapEffect || !RefusesClientEnders || Untried.Contains(effect)) return skill;
        var like = _gemTable.Gems.First(g => g.Effect.Id == LeapInItsPlace);
        var row = like.At(level) ?? like.Levels[0];
        return skill with
        {
            Record = skill.Record with
            {
                EffectsPerLevelRow = row.EffectsPerLevelRow, StatSetsPerLevelRow = row.StatSetRows[0],
                SkillStats = [.. (skill.Record.SkillStats ?? []).Where(s => s.Key != CommandableSkill), (CommandableSkill, 1)],
            },
        };
    }

    private SquireSkill? _squireUses;       // what he does now, or did last: its supports and stats are his hits'
    private DamagePoe2? _squireParts;       // the hit being dealt, by type
    private int _squireStun;                // its stun build-up, percent more
    private readonly Dictionary<uint, double> _squireUsedAt = [];

    // ---- his skills ----

    // A weapon of his with its own values, as the player's EffectiveWeapon.
    private Poe2Items.ItemType? SquireHand(byte row)
    {
        if (SquireWears(row) is not { } type || SquireNow() is not { } squire || !squire.Meets(_squireGear[row].Items[0].Item, type, _modTable)) return null;
        if (type.Weapon is not { } v || Poe2ItemProperties.Weapon(_squireGear[row].Items[0].Item, type, _modTable, Poe2Uniques.Current, _itemTypesByHash) is not { } w) return type;
        return type with
        {
            Weapon = v with
            {
                MinimumDamage = w.TotalMinimum, MaximumDamage = w.TotalMaximum, AttackMs = w.AttackMs, Range = w.Range, Critical = w.Critical,
                DamageByType = w.TotalMinimum != w.PhysicalMinimum || w.TotalMaximum != w.PhysicalMaximum ? w : null,
            },
        };
    }

    private IReadOnlyList<SquireSkill> SquireSkills(Squire squire) => squire.Skills ??= MakeSquireSkills(squire);

    private List<SquireSkill> MakeSquireSkills(Squire squire)
    {
        if (SquireSlot() is not byte slot) return [];
        var (gem, own) = _gems[slot];
        int level = EquippedLevel(gem, own, slot);
        var (weapon, off) = (SquireHand(Poe2Squire.WeaponRow), SquireHand(Poe2Squire.OffhandRow));
        IReadOnlyList<(uint Key, int Value)> stats = weapon?.Weapon is not null
            ? Poe2StartingSkills.MainHandStats(ClassRow, weapon, off)
            : [.. Poe2StartingSkills.WeaponStats(Poe2StartingSkills.UnarmedMinimumDamage, Poe2Squire.FistMaximum, Poe2StartingSkills.UnarmedAttackMs, Poe2StartingSkills.UnarmedAttackDistance),
                (Poe2StartingSkills.MainHandTotalBaseAttackDurationMs, Poe2StartingSkills.UnarmedAttackMs)];
        var hand = new InstanceGemsPoe2.Hand(stats, 0);
        // Which of his Actor's hand records the client checks a skill against: with 0 it takes him for unarmed, whatever he holds, and starts
        // no attack that needs a weapon (seen in the real client's memory, 2026-12-29). His fists are the unarmed ones, as the player's.
        byte armed = weapon?.Weapon is null ? (byte)0 : Poe2StartingSkills.WeaponSetSource(0), held = off is null ? armed : Poe2StartingSkills.WeaponSetSource(0);
        int critical = weapon?.Weapon?.Critical ?? Poe2Squire.FistCritical;
        var skills = new List<SquireSkill>();

        var (effects, sets) = weapon?.Attack is { } attack ? (attack.EffectsPerLevelRow, attack.StatSetsPerLevelRow)
            : (Poe2StartingSkills.PunchEffectsPerLevelRow, Poe2StartingSkills.PunchStatSetsPerLevelRow);
        var basic = _gemTable.Gems.FirstOrDefault(g => g.Levels.Any(l => l.EffectsPerLevelRow == effects));
        var record = new GrantedSkillPoe2(SquireAttackId, effects, sets, Stats: stats, Source: armed);
        var (least, most) = InstanceGemsPoe2.DamageRange(stats);
        var plain = new SquireSkill(SquireAttackId, record, SquireUse.Attack, basic, basic?.Levels.First(l => l.EffectsPerLevelRow == effects).Combat, null,
            AttackPoe2.Of(record)!, least, most, critical);
        // With a weapon in each hand his basic attack swings either (the player's rule, InHand).
        var second = weapon?.Weapon is not null && off?.Weapon is not null ? off : null;
        var otherStats = second is null ? null : Poe2StartingSkills.MainHandStats(ClassRow, second);
        skills.Add(otherStats is null ? plain : plain with { Other = InOffHand(plain, otherStats) });

        for (int k = 0; k < SquireCommands.Length; k++)
            if (_gemTable.Triggered(SquireCommands[k].Effect) is { } his && Made(his, level, [], SquireOwnId + (uint)k) is { } skill)
                skills.Add(AsTheClientHas(skill, SquireCommands[k].Effect, level) with { Command = SquireCommands[k].Command });

        var sockets = SupportsOf(slot).ToList();
        var supports = sockets.Where(s => s.Gem.Kind == Poe2Gems.SupportKind).ToList();
        uint next = SquireSocketId;
        foreach (var (socketed, at) in sockets.Where(s => s.Gem.Kind != Poe2Gems.SupportKind))
        {
            uint id = next++;
            if (SquireCanUse(socketed, weapon, off) && Made(socketed, EquippedLevel(socketed, at, supports), supports, id) is { } skill)
                skills.Add(skill with { Socketed = true, Follows = SquireTriggered(socketed.Effect.Id) is { } then && _gemTable.Triggered(then) is { } follows
                    ? Made(follows, EquippedLevel(socketed, at, supports), supports, id) : null });
        }
        return skills;

        SquireSkill? Made(Poe2Gems.Gem g, int at, IReadOnlyList<(Poe2Gems.Gem Gem, int Level)> with, uint id)
        {
            if (InstanceGemsPoe2.Skill(g, at, slot, hand, with, playerStats: squire.Gear) is not { } r || g.At(at)?.Combat is not { } combat) return null;
            var use = g.Is("Warcry") ? SquireUse.Warcry : g.Is("Mark") ? SquireUse.Mark : AttacksPoe2.ShapeOf(g, combat) == AttackShapePoe2.Leap ? SquireUse.Leap : SquireUse.Attack;
            var taken = InstanceGemsPoe2.OwnHand(g, combat, hand)!.Stats ?? [];
            var (low, high) = InstanceGemsPoe2.DamageRange(taken);
            int crit = combat.Sets?.FirstOrDefault()?.Critical ?? 0;
            var skill = new SquireSkill(id, r with { Id = id, Source = held }, use, g, combat, SupportsPoe2.Modifiers(g, SupportsPoe2.Compatible(g, with)),
                AttackPoe2.Of(new(id, 0, 0, Stats: taken))!, low, high, crit > 0 || use == SquireUse.Warcry ? crit : critical);
            if (otherStats is null || use is not (SquireUse.Attack or SquireUse.Leap) || !AttacksPoe2.WeaponAllows(g, second!.Wieldable ?? 0)) return skill;
            var other = InOffHand(skill, InstanceGemsPoe2.OwnHand(g, combat, new(otherStats, 0))!.Stats ?? []);
            if (crit > 0) other = other with { Critical = crit };
            return AttacksPoe2.WeaponAllows(g, weapon!.Wieldable ?? 0) ? skill with { Other = other } : other;
        }

        SquireSkill InOffHand(SquireSkill k, IReadOnlyList<(uint Key, int Value)> with)
        {
            var (low, high) = InstanceGemsPoe2.DamageRange(with);
            return k with { OffHand = true, Weapon = AttackPoe2.Of(new(k.Id, 0, 0, Stats: with))!, Low = low, High = high, Critical = second!.Weapon!.Critical };
        }
    }

    // "Can only use Melee Attacks, Warcries and Marks", with the weapon each needs; and of those what is built here.
    private bool SquireCanUse(Poe2Gems.Gem gem, Poe2Items.ItemType? weapon, Poe2Items.ItemType? off)
    {
        if (gem.Is("Mark")) return Poe2SkillKinds.Of(gem.Effect.Id)?.Kind == Poe2SkillKinds.Kind.Mark;
        if (gem.Is("Warcry")) return SquireWarcries.Contains(gem.Effect.Id);
        if (gem.Is("Channel") && !SquireHolds(gem.Effect.Id)) return false;
        if (!gem.Is("Melee") || AttacksPoe2.ShapeOf(gem, gem.Levels[0].Combat) is not (AttackShapePoe2.Strike or AttackShapePoe2.Slam or AttackShapePoe2.Leap)) return false;
        // Combo and charges he has none of; Glory he gets by his own heavy stuns alone.
        if (gem.Is("HasUsageCondition") && GloryStats(gem.Effect, gem.Levels[0].Combat)?.ContainsKey(GloryPerHeavyStun) != true) return false;
        return AttacksPoe2.WeaponAllows(gem, weapon?.Weapon is null ? 0 : weapon.Wieldable ?? 0)
            || weapon?.Weapon is not null && off is { Weapon: not null, Wieldable: int second } && AttacksPoe2.WeaponAllows(gem, second) || gem.Is("ShieldSkill") && off?.Wieldable is int shield && AttacksPoe2.WeaponAllows(gem, shield);
    }

    private SquireSkill? SquireUsing(Minion m) => IsSquire(m) ? _squireUses : null;

    // A stat of his items and of the skill he uses.
    private int SquireStat(Minion m, string stat) => !IsSquire(m) || SquireNow() is not { } squire ? 0 : squire.Of(stat) + (_squireUses?.Stat(stat) ?? 0);

    // The supports of the skill he uses, null without any.
    private SkillModifiers? SquireSupports(Minion m) => SquireUsing(m)?.Modifiers is { Applied.Count: > 0 } s ? s : null;

    // His items' attack speed joins the player's for its minions; it is no speed of a warcry or a mark.
    private int SquireAttackSpeed(Minion m) => IsSquire(m) && _squireUses?.Use is not (SquireUse.Warcry or SquireUse.Mark) ? SquireStat(m, "attack_speed_+%") : 0;

    /// <summary>"Squire deals 20% more Damage for each different Skill they have used in the past 8 seconds". The client multiplies the
    /// stat with number_of_different_skills_used_in_the_last_8_seconds (0x1426bdbbf). That the skill in use counts is ours.</summary>
    public const double SquireSkillSeconds = 8;

    private double SquireMore(Minion m, double now) => 1 + MinionGemStat(m.SkillId, "dynamic_minion_skills_used_in_8_seconds_damage_+%_final") / 100.0
        * _squireUsedAt.Values.Count(at => now - at <= SquireSkillSeconds);

    // ---- the client: his Actor's skills and what he is seen wearing ----

    private MonsterHeld SquireLook()
    {
        var items = new List<HeldItem>();
        foreach (var (row, like) in new[]
                 {
                     (Poe2Squire.WeaponRow, Poe2Equipment.Weapon1Row), (Poe2Squire.OffhandRow, Poe2Equipment.Offhand1Row), (Poe2Squire.BodyArmourRow, Poe2Equipment.BodyArmourRow),
                     (Poe2Squire.HelmRow, Poe2Equipment.HelmRow), (Poe2Squire.GlovesRow, Poe2Equipment.GlovesRow), (Poe2Squire.BootsRow, Poe2Equipment.BootsRow),
                 })
            if (SquireWears(row) is { } type)
            {
                var seen = Poe2Equipment.Visible(type, like);
                items.Add(new(seen.Slot, seen.Type, _squireGear[row].Items[0].Item.VisualIdentity is not 0 and var art ? art : seen.VisualIdentity, seen.Stance, 0));
            }
        return new(items, SquireWears(Poe2Squire.WeaponRow)?.Wieldable);
    }

    private (Poe2Monsters.Attack Attack, IReadOnlyList<GrantedSkillPoe2> Records) SquireArms(Squire squire)
    {
        var skills = SquireSkills(squire);
        var w = skills[0].Weapon;
        return (new(w.MinimumDamage, w.MaximumDamage, w.AttackMs, w.Range, skills[0].Record.EffectsPerLevelRow, skills[0].Record.StatSetsPerLevelRow), [.. skills.Select(s => s.Record)]);
    }

    // While he is out: his attack, his Actor's skills and his look follow what he wears and what is socketed.
    private List<byte[]> SquireRearms(Minion m, Squire squire)
    {
        var (attack, records) = SquireArms(squire);
        var look = SquireLook();
        var sent = new List<byte[]>();
        var had = m.Monster.Object.Skills ?? [];
        List<GrantedSkillPoe2> changed = [.. records.Where(r => had.FirstOrDefault(h => h.Id == r.Id) is not { } old || !SameRecord(old, r))];
        List<uint> gone = [.. had.Select(h => h.Id).Where(id => records.All(r => r.Id != id))];
        var before = m.Monster.Object.Held ?? new MonsterHeld([]);
        m.Monster = m.Monster with { Attack = attack, Object = m.Monster.Object with { Skills = records, Held = look } };
        if (m.Monster.Object.ComponentIndex("Actor") is >= 0 and var actor && changed.Count + gone.Count > 0)
            sent.Add(InstanceGemsPoe2.ActorSkills(m.Id, changed, gone, (byte)actor));
        if (!before.Items.SequenceEqual(look.Items) && m.Monster.Object.ComponentIndex("Inventories") is >= 0 and var worn)
        {
            sent.Add(InstanceEquipmentPoe2.Worn(m.Id, [.. before.Items.Where(b => look.Items.All(i => i.Slot != b.Slot)).Select(b => VisibleItem.Empty(b.Slot)),
                .. look.Items.Select(i => new VisibleItem(i.Slot, i.Art, i.Stance, i.Type))], [.. records.Select(r => r.Id)], (byte)worn));
            sent.Add(InstanceSkillsPoe2.WeaponRecords(m.Id, look.MainType, look.OffType));
        }
        return sent;
    }

    // ---- what he does ----

    private bool SquireReady(Minion m, SquireSkill k, double now) => now >= m.MovesReady.GetValueOrDefault(k.Id, double.NegativeInfinity)
        && (SquireGloryNeeded(k) is not (> 0 and var needed) || _squireGlory.GetValueOrDefault(k.Id) >= needed);

    // ---- Glory: each skill's own, from the enemies he heavily stuns (the player's rule, GainGemGlory) ----

    private readonly Dictionary<uint, double> _squireGlory = [];

    private static int SquireGloryNeeded(SquireSkill k) =>
        k.Gem is { } gem && GloryStats(gem.Effect, k.Combat) is { } stats ? GloryRequired(stats, k.Modifiers ?? NoSupports) : 0;

    private void SquireStunned(int i)
    {
        if (SquireNow() is not { } squire) return;
        foreach (var k in SquireSkills(squire))
            if (SquireGloryNeeded(k) is > 0 and var needed && GloryStats(k.Gem!.Effect, k.Combat)!.GetValueOrDefault(GloryPerHeavyStun) is > 0 and var share)
                _squireGlory[k.Id] = Math.Min(needed, _squireGlory.GetValueOrDefault(k.Id)
                    + share / 100.0 * Poe2SkillKinds.Power(_monsters[i].Object.Rarity) * (100 + squire.Of("glory_generation_+%")) / 100.0);
    }

    // In place of the plain swing of DecideMinion; null: he walks up to his enemy or follows the player.
    private List<byte[]>? SquireActs(Minion m, int target, (int X, int Y) at, double now)
    {
        if (target < 0 || m.Monster.Attack is not { } attack || SquireNow() is not { } squire) return null;
        var c = MonsterCell(target, now);
        double d = Distance(at, c), reach = SwingReach(m, attack);
        bool clear = ShotLineClear(at, c);
        bool Usable(SquireSkill k) => k.Use switch
        {
            SquireUse.Leap => clear && d <= AttacksPoe2.LeapCells,
            SquireUse.Warcry => SquireNeedsCry(squire) && d <= SquireRadius(m, k),
            SquireUse.Mark => clear && d <= Poe2StartingSkills.SpellProjectileRange && !DebuffsOn(target, now).Any(x => x.EffectId == k.Gem!.Effect.Id),
            _ => d <= (k.Stat(SlamFallTime) > 0 ? HammerFallsWithin : reach),
        };
        var skill = SquireSkills(squire).Where(k => k.Socketed && SquireReady(m, k, now) && Usable(k)).OrderBy(k => _squireUsedAt.GetValueOrDefault(k.Id, double.NegativeInfinity)).FirstOrDefault()
            ?? (d <= reach ? SquireSkills(squire)[0] : null);
        return skill is null ? null : SquireDoes(m, skill, target, c, at, now);
    }

    private double SquireRadius(Minion m, SquireSkill k) => AreaCells(k.Stat("active_skill_base_area_of_effect_radius")) * MinionReach(m);

    private List<byte[]> SquireDoes(Minion m, SquireSkill k, int target, (int X, int Y) aim, (int X, int Y) at, double now, bool command = false)
    {
        var sent = new List<byte[]>();
        // The hand the client times this action with; a skill that strikes with one weapon strikes with that one.
        if (k.Other is { } other && !Poe2AttackTime.UsesMainHand(Poe2AttackTime.HandTag.None, true, true, UpcomingSequence(m.Id))) k = other with { Other = k };
        _squireUses = k;
        _squireUsedAt[k.Id] = now;
        if (SquireGloryNeeded(k) is > 0 and var glory) _squireGlory[k.Id] = Math.Max(0, _squireGlory.GetValueOrDefault(k.Id) - glory);
        if (SkillCooldownPoe2.Of(k.Combat, k.Modifiers, command ? CommandRecovery(m) : MinionStat(m, "minion_cooldown_recovery_+%")) is { HasCooldown: true, Rate: > 0 } cooldown)
            m.MovesReady[k.Id] = now + cooldown.BaseSeconds / cooldown.Rate;
        if (m.Walk.Stop(now) is { } stop) sent.Add(SendWalk(m.Id, m.Walk, stop, now));
        bool attack = k.Use is SquireUse.Attack or SquireUse.Leap;
        double more = command ? CommandSpeed(m, now) : MinionSpeedMore(m, now);
        if (k.Gem?.Effect.Flag(0, "attack_speed_cannot_be_modified") == true) more = 1;
        if (attack && SquireDualWields) more *= 1 + k.Stat("active_skill_attack_speed_+%_final_while_dual_wielding") / 100.0;
        double seconds = Math.Max(0.05, (attack ? AttacksPoe2.AttackSeconds(k.Weapon.AttackMs, k.Combat) : (k.Gem?.Effect.CastMs ?? 1000) / 1000.0) / more);
        // His clips are Character.act's, so the contact is that of the player's own class for the skill (inferred); else half-way (ours).
        double[]? contacts = k.Gem is null || !Poe2AnimationClips.Enabled ? null
            : PlayerClips.Contact(ClassRow.ObjectType, k.Gem.Effect.Id, SquireWears(Poe2Squire.WeaponRow)?.Stance, SquireWears(Poe2Squire.OffhandRow)?.Stance, seconds).Timing?.Contacts;
        var held = SquireHold(k, seconds);
        if (held is not null) contacts = held.Contacts is { } at2 ? [.. at2.Select(c => held.LetGo + c)] : [held.LetGo + held.End / 2];
        (m.Hit, m.HitTarget, m.FreeAt, m.Commanded) = (null, target, now + (held is null ? seconds : held.LetGo + held.End), command);
        CountCast(m);
        ushort sequence = UpcomingSequence(m.Id);
        sent.Add(InstanceSkillsPoe2.ActionStarted(m.Id, at.X, at.Y, aim.X, aim.Y, k.Id, MonsterActionFlags, target >= 0 ? MonsterId(target) : null, NextActionSequence(m.Id)));
        if (held is not null) Later(held.LetGo, _ => [InstanceSkillsPoe2.FinishChannel(m.Id, sequence)]);
        var empowered = SquireEmpowered(k) ? _squireCry : null;
        if (empowered is not null) (_squireEmpowered, _squireShockwavesLeft, _squireWaveLeft) = (_squireEmpowered - 1, empowered.Shockwaves, empowered.Waves);

        double Contact(int n, int of) => contacts is { } c && n < c.Length ? c[n] : seconds * (n + 1) / (of + 1);
        if (!attack)
        {
            Later(Contact(0, 1), t => k.Use == SquireUse.Warcry ? SquireCries(m, k, t)
                : target >= 0 && MonsterAlive(target) && k.Gem is { } mark && Poe2SkillKinds.Of(mark.Effect.Id) is { } info && k.Combat is { } combat
                    ? [.. Curse(m.SkillId, mark.Effect.Id, info, combat, MonsterCell(target, t), MonsterId(target), t)] : []);
            return sent;
        }
        var land = k.Use == SquireUse.Leap ? AttacksPoe2.MoveEnd(at, (aim.X - at.X, aim.Y - at.Y), AttacksPoe2.LeapCells, _walkable) : at;
        // A hit that needs a condition (Boneshatter's shockwave) is left out.
        var hits = (k.Combat?.Hits ?? []).Where(h => (h.Flags & (Poe2Gems.HitFlags.Hidden | Poe2Gems.HitFlags.Projectile)) == 0).ToList();
        if (hits.Count == 0) hits.Add(new Poe2Gems.Hit(0, 0));
        if (k.Gem?.Effect.Id == BuriedBladesPoe2.Fissures)
        {
            SquireFissure(m, k, hits[0], target, aim, at, empowered, command, Contact(0, 1), Later);
            return sent;
        }
        if (held is not null)
        {
            SquireLetsGo(m, k, held, hits[0], target, aim, at, empowered, command, contacts![0], Later);
            return sent;
        }
        // What falls from the sky lands where it is aimed, so long after the contact (AddFall).
        double fall = k.Stat(SlamFallTime) / 1000.0;
        (int X, int Y)? fallsAt = fall > 0 ? Toward(at, (aim.X - at.X, aim.Y - at.Y), HammerFallsWithin) : null;
        for (int n = 0; n < hits.Count; n++)
        {
            var (hit, first) = (hits[n], n == 0);
            Later(Contact(n, hits.Count) + fall, t =>
            {
                if (first && k.Use == SquireUse.Leap) m.Walk.Place(land, t);
                // Seismic Cry: a further Aftershock, "the same damage as the initial impact, in the same area".
                if (first && empowered is { Aftershocks: > 0 and var more })
                {
                    var centre = fallsAt ?? SquireCentre(m, k, aim, t);
                    double delay = (k.Stat("aftershock_delay_ms") is > 0 and var own ? own : AftershockDelayMs) / 1000.0;
                    for (int a = 1; a <= more; a++)
                        Later(t - now + a * delay, at => Hands(empowered, at, centre, 1 + empowered.AftershockMore / 100.0));
                }
                return Hands(empowered, t, fallsAt);

                List<byte[]> Hands(SquireEmpowers? by, double at, (int X, int Y)? centre = null, double more = 1)
                {
                    var struck = SquireStrikes(m, k, hit, target, aim, by, command, at, centre, more);
                    if (!k.Both) return struck;
                    _squireUses = k.Other;   // its critical hits are its own; Later sets it back
                    return [.. struck, .. SquireStrikes(m, k.Other!, hit, target, aim, by, command, at, centre, more)];
                }
            });
        }
        return sent;

        void Later(double contact, Func<double, List<byte[]>> does) => Schedule(now + contact, t =>
        {
            if (m.Life <= 0 || !_minions.Contains(m)) return [];
            var before = _squireUses;
            _squireUses = k;
            try { return does(t); }
            finally { _squireUses = before; }
        });
    }

    // One hit of an attack: a strike's on its enemy and round it, a slam's in front of him, a leap's where he lands.
    // `centre`: everything round that place instead; `scale`: the share of the damage.
    private List<byte[]> SquireStrikes(Minion m, SquireSkill k, Poe2Gems.Hit hit, int target, (int X, int Y) aim, SquireEmpowers? empowered, bool command, double now,
        (int X, int Y)? centre = null, double scale = 1, IReadOnlyDictionary<string, int>? added = null, double? cells = null, Func<int, bool>? which = null)
    {
        var at = MinionCell(m, now);
        double reach = SwingReach(m, m.Monster.Attack!), radius = cells ?? (hit.Radius > 0 ? AreaCells(hit.Radius) * MinionReach(m) + AreaSlack : 0);
        List<int> struck;
        if (which is not null) struck = [.. Enumerable.Range(0, _monsters.Count).Where(i => MonsterAlive(i) && which(i))];
        else if (centre is null && k.Single && k.Use != SquireUse.Leap)
        {
            if (target < 0 || !MonsterAlive(target) || Distance(at, MonsterCell(target, now)) > reach + MinionHitLeeway) return [];
            var c = MonsterCell(target, now);
            struck = [target, .. radius <= 0 ? [] : Enumerable.Range(0, _monsters.Count).Where(i => i != target && MonsterAlive(i) && InArea(i, c, radius, now))];
        }
        else
        {
            var middle = centre ?? SquireCentre(m, k, aim, now);
            struck = [.. Enumerable.Range(0, _monsters.Count).Where(i => MonsterAlive(i) && InArea(i, middle, Math.Max(radius, StrikeRadius + StrikeSlack), now))];
        }
        var sent = new List<byte[]>();
        var before = (m.Commanded, _squireParts, _squireStun, _hitStunnedHeavily);
        (m.Commanded, _squireStun) = (command, hit.Stun);
        try
        {
            foreach (int i in struck)
            {
                if (!MonsterAlive(i)) continue;
                var c = MonsterCell(i, now);
                Provoke(i, m.Id);
                sent.Add(TrackHit(InstanceSkillsPoe2.ActionHit(m.Id, MonsterId(i), InstanceSkillsPoe2.MeleeHitFlags, InstanceSkillsPoe2.HitAngle(c.X - at.X, c.Y - at.Y)), i, now));
                var (low, high) = SquireDamage(m, k, hit, (int)Math.Round((MinionDamageIncreaseOn(m, i, now) - 1) * 100), empowered, added);
                double share = _random.NextDouble();   // one roll for all types (ours)
                var dealt = DamagePoe2.From(t => (low[t] + (high[t] - low[t]) * share) * scale);
                if (dealt.Total <= 0) continue;
                (_squireParts, _hitStunnedHeavily) = (dealt, false);
                sent.AddRange(MinionHitsMonster(m, i, Math.Max(1, (int)Math.Round(dealt.Total, MidpointRounding.AwayFromZero)), now));
                if (_hitStunnedHeavily) SquireStunned(i);
                if (empowered is not null) sent.AddRange(SquireEmpoweredHit(m, empowered, i, now));
            }
        }
        finally { (m.Commanded, _squireParts, _squireStun, _hitStunnedHeavily) = before; }
        return sent;
    }

    // The middle of a slam: in front of him by his weapon's reach; of a leap: where he landed.
    private (int X, int Y) SquireCentre(Minion m, SquireSkill k, (int X, int Y) aim, double now) => SquireCentre(k, aim, MinionCell(m, now));

    private static (int X, int Y) SquireCentre(SquireSkill k, (int X, int Y) aim, (int X, int Y) at) =>
        k.Use == SquireUse.Leap ? at : Toward(at, (aim.X - at.X, aim.Y - at.Y), (k.Weapon.Range + Math.Max(0, k.Combat?.AddedReach ?? 0)) / UnitsPerCell);

    private bool SquireDualWields => SquireHand(Poe2Squire.WeaponRow)?.Weapon is not null && SquireHand(Poe2Squire.OffhandRow)?.Weapon is not null;

    // The hit's range by type as the client's calculators make it of his weapon, his items and the skill. The off hand's is the main
    // hand's calculation with the names of the hands changed about, as the player's (InstanceSessionPoe2.DualWield.cs).
    private (DamagePoe2 Low, DamagePoe2 High) SquireDamage(Minion m, SquireSkill k, Poe2Gems.Hit hit, int increase, SquireEmpowers? empowered,
        IReadOnlyDictionary<string, int>? added = null)
    {
        if (SquireNow() is not { } squire) return default;
        var t = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (id, v) in squire.Gear) t[k.OffHand ? OtherHand(id) : id] = v;
        void Add(string id, int v) => t[id] = t.GetValueOrDefault(id) + v;
        (t["level"], t["strength"], t["dexterity"], t["intelligence"]) = (squire.Level, squire.Strength, squire.Dexterity, squire.Intelligence);
        Add("damage_+%", increase);
        if (empowered is { Fire: > 0 }) Add("non_skill_base_all_damage_%_to_gain_as_fire", empowered.Fire);
        if (empowered is { Chaos: > 0 }) Add("non_skill_base_all_damage_%_to_gain_as_chaos", empowered.Chaos);
        foreach (var (id, v) in added ?? new Dictionary<string, int>()) Add(id, v);
        t["maximum_life"] = m.MaximumLife;
        t["virtual_on_full_life"] = m.Life >= m.MaximumLife ? 1 : 0;
        t["virtual_on_low_life"] = m.Life <= m.MaximumLife * LowLifeFraction ? 1 : 0;
        var (inMain, off) = (SquireHand(Poe2Squire.WeaponRow), SquireHand(Poe2Squire.OffhandRow));
        if (k.OffHand) (inMain, off) = (off, inMain);
        int main = inMain is { Weapon: not null, Wieldable: int held } ? held : 0;
        t["has_main_hand_weapon_stats"] = 1;
        t["has_main_hand_weapon"] = main != 0 ? 1 : 0;
        t["main_hand_weapon_type"] = t["main_hand_wieldable_type"] = main;
        t["off_hand_wieldable_type"] = off?.Wieldable ?? 0;
        t["object_is_dual_wielding"] = t["attack_is_dual_wielding"] = main != 0 && off?.Weapon is not null ? 1 : 0;
        foreach (var type in DamagePoe2.Types)
        {
            string name = type.ToString().ToLowerInvariant();
            t[$"main_hand_weapon_minimum_{name}_damage"] = (int)Math.Round(k.Low[type]);
            t[$"main_hand_weapon_maximum_{name}_damage"] = (int)Math.Round(k.High[type]);
        }
        if (k.Gem is { } gem)
        {
            var sets = gem.Effect.Sets ?? [];
            var names = sets.Where((_, n) => n == 0 || n == k.Set).SelectMany(s => s.Stats.Keys).Concat((k.Combat?.Sets ?? []).Where(s => s.Set == 0 || s.Set == k.Set).SelectMany(s => s.Stats.Keys)).ToHashSet(StringComparer.Ordinal);
            foreach (string id in names) Add(id, gem.Effect.Stat(k.Combat, k.Set, id));
            if (hit.Multiplier != 0) t["active_skill_attack_damage_+permyriad_final_from_gem"] = hit.Multiplier;
            Poe2SkillFlags.Apply(t, gem.Effect.Types, sets.Take(1).SelectMany(s => s.Flags), main);
        }
        if (WordOf(inMain) is { } word) Add("damage_+%", t.GetValueOrDefault(word + "_damage_+%"));   // as ConditionalAttackIncrease
        AddShieldDamage(t, k.OffHand ? default : SquireShieldDefences());
        var stats = new Poe2OffenceStats(n => t.GetValueOrDefault(n));
        (int Min, int Max) Of(DamageType type) => stats.Damage("main_hand", type.ToString().ToLowerInvariant());
        return (DamagePoe2.From(type => Of(type).Min), DamagePoe2.From(type => Math.Max(Of(type).Min, Of(type).Max)));
    }

    // The armour and evasion of the shield he holds.
    private (int Armour, int Evasion) SquireShieldDefences() =>
        SquireHand(Poe2Squire.OffhandRow) is { Weapon: null } type && _squireGear[Poe2Squire.OffhandRow].Items[0].Item is var item
            && Poe2ItemProperties.Defences(item, type, _modTable, Poe2Uniques.Current, _itemTypesByHash) is var (armour, evasion, _) ? (armour, evasion) : default;

    // ---- the Commands ----

    // A use of one of the three gems the nodes grant: the player's action, and at its contact he does it. Null for another skill.
    private IReadOnlyList<byte[]>? CommandSquire(UseSkillPoe2 use, double now)
    {
        if (!Poe2Squire.Enabled || GemOf(use.SkillId)?.Gem.Effect is not { } effect || SquireCommands.All(c => c.Command != effect.Id)) return null;
        if (Commanded(now) is null || !SpendMana(use.SkillId, out var spent)) return [];
        var (x, y) = Walk.Cell(now);
        (int X, int Y) aim = use.TargetId is uint named && TargetCell(named, now) is { } cell ? (cell.X - x, cell.Y - y) : (use.X, use.Y);
        CancelAttack(now);
        var action = BeginCast(use.SkillId, effect.CastMs / 1000.0 / (1 + Puppet(PuppetCommandSpeed, now) / 100), now);
        double contact = PlayerContacts(effect.Id, use.SkillId, action.Seconds) is [var first, ..] ? first : action.Seconds;
        Schedule(action.Start + contact, t =>
        {
            if (Commanded(t) is not { } he) return [];
            RevivesOnCommand(use.SkillId, t);
            var sent = new List<byte[]>();
            sent.AddRange(CuresOnCommand(t));
            sent.AddRange(GainPuppets(PassiveStat(PuppetOnCommand), t));
            sent.AddRange(ArchonOnCommand(t));
            int target = use.TargetId is uint id && MonsterIndex(id) is int i ? i : -1;
            (int X, int Y) to = target >= 0 ? MonsterCell(target, t) : (x + aim.X, y + aim.Y);
            sent.AddRange(SquireDoes(he.Minion, he.Skill, target, to, MinionCell(he.Minion, t), t, command: true));
            return sent;
        }, cancellable: true);
        return [StartPlayerAction(x, y, x + aim.X, y + aim.Y, use.SkillId, use.Flags, use.TargetId), .. spent];

        (Minion Minion, SquireSkill Skill)? Commanded(double t)
        {
            if (SquireNow() is not { } squire || _minions.Find(m => IsSquire(m) && m.Life > 0) is not { } m || MinionFrozen(m, t)) return null;
            return SquireSkills(squire).FirstOrDefault(k => k.Command == effect.Id) is { } skill && SquireReady(m, skill, t) ? (m, skill) : null;
        }
    }
}
