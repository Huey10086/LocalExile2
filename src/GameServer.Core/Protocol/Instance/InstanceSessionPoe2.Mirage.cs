using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Mirage Deadeye (ActiveSkills mirage_deadeye, build 27491293): "While active, firing a Projectile Attack will Trigger a
/// Mirage that uses Socketed Projectile Attacks for a short duration, then vanishes." The spawn (MirageDeadeyeSpawnPlayer)
/// has a cooldown of 10 s and a duration of 4 s and 50 ms a gem level from 4.05 s; the gem's supports that fit those
/// change them, the others support the socketed attack, whose damage is 50 % less
/// (SupportMirageDeadeyePlayer support_lingering_mirage_damage_+%_final).
/// Projected Mirage (MetaMirageArcherPlayer) is the same with a dodge roll as its trigger: 5.05 s and 50 ms more a level, 30 % less
/// damage. Both spawns are in one cooldown group (66), so they share the 10 s. A mirage uses the attacks of the types
/// RangedAttack and MirageArcherCanUse (the supports' AllowedActiveSkillTypes), and with crossbow ammunition its shot (inferred: without
/// a clip or a reload, as no data gives the mirage one).
/// Ours: the mirage stands where the player fired (its type has no AI: NoAi.ais) and shoots at the nearest monster in
/// range; it is shown as a copy of the player, as Reflection's is (its own look, RangerFourMirage, is not on the server).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string MirageEffect = "MetaMirageDeadeyePlayer";
    private const double MirageCooldownSeconds = 10;

    // A gem's mirage: the duration at level 0 and what its attacks deal.
    private sealed record MirageRule(string Effect, double Seconds, double DamageMore);

    private static readonly MirageRule DeadeyeMirage = new(MirageEffect, 4.0, 0.5), ProjectedMirage = new("MetaMirageArcherPlayer", 5.0, 0.7);

    // The supports' ExcludedActiveSkillTypes.
    private static readonly string[] NotForMirages = ["HasUsageCondition", "Melee", "Meta", "Triggered", "Persistent"];

    // MonsterVarieties RangerFourMirage MinAgroRange = MaxAgroRange.
    private const double MirageAggroCells = 105;

    private static readonly string[] MirageSpawnTypes = ["OngoingSkill", "Persistent", "Buff", "Duration", "AttackInPlace", "Cooldown", "UsedByProxy"];

    internal sealed class MirageCopy(uint id, (int X, int Y) cell, double until, double next, GrantedSkillPoe2 skill, Poe2Gems.Gem gem, Poe2Gems.Combat combat, SkillModifiers modifiers, double damageMore)
    {
        public uint Id { get; } = id;
        public (int X, int Y) Cell { get; } = cell;
        public double Until = until, Next = next;
        public GrantedSkillPoe2 Skill { get; } = skill;
        public Poe2Gems.Gem Gem { get; } = gem;
        public Poe2Gems.Combat Combat { get; } = combat;
        public SkillModifiers Modifiers { get; } = modifiers;
        public double DamageMore { get; } = damageMore;
        public int Shots;
        public SkillCooldownsPoe2 Cooldowns { get; } = new();
    }

    internal MirageCopy? _mirage;
    private double _mirageReadyAt;

    /// <summary>The Deadeye's mirage: where it stands, when it goes, how often it has shot.</summary>
    public (uint Id, (int X, int Y) Cell, double Until, int Shots)? Mirage
    {
        get { lock (_lock) return _mirage is { } m ? (m.Id, m.Cell, m.Until, m.Shots) : null; }
    }

    // The player fired an attack.
    private IEnumerable<byte[]> TriggerMirage(AttackUse fired, double now) => fired.Gem.Effect.Is("Projectile") ? SpawnMirage(DeadeyeMirage, now) : [];

    private IEnumerable<byte[]> SpawnMirage(MirageRule rule, double now)
    {
        if (_mirage is not null || now < _mirageReadyAt || !PersistentOn(rule.Effect)
            || SocketedSkill(rule.Effect) is not uint meta || GemOf(meta) is not { } gem || SupportsOf(gem.Slot) is not { } sockets) return [];
        var inside = sockets.Where(s => s.Gem.Kind != Poe2Gems.SupportKind && s.Gem.Effect.Is("MirageArcherCanUse"))   // ammunition: by the gem, for every shot has the type
            .Select(s => (Gem: ShotGem(s.Gem, s.Level), s.Level)).Where(s => s.Gem.Effect.Is("RangedAttack")
            && !NotForMirages.Any(s.Gem.Effect.Is)).ToList();
        if (inside.Count == 0) return [];
        var (attack, level) = inside[0];
        List<(Poe2Gems.Gem Gem, int Level)> supports = [.. sockets.Where(s => s.Gem.Kind == Poe2Gems.SupportKind)];
        // The spawn is a skill of its own (ActiveSkills create_mirage_deadeye): the supports that fit its types.
        var spawn = SupportsPoe2.Modifiers(gem.Gem with { SkillData = null, Effect = gem.Gem.Effect with { Types = MirageSpawnTypes } }, supports);
        int equipped = EquippedLevel(attack, level, supports);
        if (InstanceGemsPoe2.SupportedCombat(attack, equipped, supports, SkillPlayerStats()) is not { } combat
            || InstanceGemsPoe2.Skill(attack, equipped, gem.Slot, HandOf(_player.Skills), supports, playerStats: SkillPlayerStats(), playerRecoveryPercent: PlayerCooldownRecovery()) is not { } record) return [];
        // A crossbow's shot needs what the player's own has: without skill_is_crossbow_skill the client's action does not find its art.
        if (attack.Effect.Is("CrossbowSkill"))
            record = record with { SkillStats = [.. record.SkillStats ?? [], .. ShotStats(attack, equipped).Where(s => record.SkillStats?.Any(r => r.Key == s.Key) != true)] };
        _mirageReadyAt = now + MirageCooldownSeconds / (Math.Max(0.01, 1 + (spawn.CooldownRecoveryIncrease + PlayerCooldownRecovery()) / 100.0) * spawn.CooldownRecoveryMore);
        var cell = Walk.Cell(now);
        uint id = _nextItemId++;
        _mirage = new(id, cell, now + (rule.Seconds + 0.05 * gem.Level) * spawn.DurationMultiplier, now + MinionRiseSeconds, record, attack, combat, SupportsPoe2.Modifiers(attack, supports, SkillPlayerStats()), rule.DamageMore);
        var actor = _player with
        {
            Name = "Mirage", GridX = cell.X, GridY = cell.Y, Skills = [record], QuestFlags = null, LeagueQuestFlags = null, Life = Math.Max(1u, _player.Life),
        };
        return [InstanceProtocolPoe2.CreateObject(id, InstanceEntities.ObjectTypeHash(_objectType), actor.Blob()),
            WeaponRecordsOf(id)];
    }

    // An ammunition gem's shot; any other gem as it is.
    private Poe2Gems.Gem ShotGem(Poe2Gems.Gem gem, int level) =>
        gem.Effect.Is("CrossbowAmmoSkill") && gem.At(level)?.Combat?.Shot is { } shot && BoltGem(shot.Id, gem) is { } bolt ? bolt : gem;

    // What hits with a skill: the bolt's gem for an ammunition gem, whose own skill only loads; any other gem itself.
    private Poe2Gems.Gem? HittingGem(uint skillId) => GemOf(skillId) is { } g ? ShotGem(g.Gem, g.Level) : null;

    private IEnumerable<byte[]> MirageTick(double now)
    {
        if (_mirage is not { } mirage) return [];
        // Its attack is a RangedAttack (SpawnMirage), whatever the weapon: a spear's own strike is no projectile, its throw is.
        if (now >= mirage.Until || _playerLife <= 0 || AttackPoe2.Of(mirage.Skill) is not { } weapon)
        {
            _mirage = null;
            return [RemoveWorldObject(mirage.Id)];
        }
        if (now < mirage.Next) return [];
        int best = -1;
        double nearest = MirageAggroCells;
        for (int i = 0; i < _monsters.Count; i++)
            if (MonsterTargetable(i, now) && Distance(mirage.Cell, MonsterCell(i, now)) is var d && d <= nearest
                && (ShotOpen() is not { } open || GridPath.Clear(open, mirage.Cell, MonsterCell(i, now)))) (best, nearest) = (i, d);
        if (best < 0) return [];
        // A grenade's uses are the mirage's own.
        bool grenade = mirage.Gem.Effect.Is("Grenade");
        if (grenade && !mirage.Cooldowns.TrySpend(mirage.Skill.Id, SkillCooldownPoe2.Of(mirage.Combat, mirage.Modifiers, PlayerCooldownRecovery()), now)) return [];
        var use = Weaker(WithPlayerDamage(new AttackUse(mirage.Skill.Id, mirage.Gem, mirage.Combat, weapon, mirage.Modifiers, false), now), mirage.DamageMore);
        ushort sequence = NextActionSequence(mirage.Id);   // its own actions, its own rolls
        use = use with { Sequence = sequence, Actor = mirage.Id };
        double seconds = PlayerAttackClock(mirage.Skill.Id, weapon, mirage.Combat, sequence).Seconds;
        mirage.Next = now + seconds;
        mirage.Shots++;
        var at = MonsterCell(best, now);
        double contact = mirage.Gem.Effect.Id == ChargedShot ? now + seconds : HitTime(PlayerContacts(mirage.Gem.Effect.Id, mirage.Skill.Id, seconds, PlayerAttackClock(mirage.Skill.Id, weapon, mirage.Combat, sequence).ByHand),
            0, 1, now, seconds, mirage.Gem.Effect.Id);
        if (grenade) GroundShot(use, mirage.Gem, mirage.Combat.Hits, weapon, mirage.Cell, (at.X - mirage.Cell.X, at.Y - mirage.Cell.Y), contact, seconds);
        else mirage.Next = now + ShootFrom(mirage.Id, mirage.Cell, use, mirage.Gem, mirage.Combat, at, now, contact, seconds);
        return [Naming(MonsterId(best), InstanceSkillsPoe2.ActionStarted(mirage.Id, mirage.Cell.X, mirage.Cell.Y, at.X, at.Y, mirage.Skill.Id, 0x400, MonsterId(best), sequence))];
    }

    // The shot of an actor that uses the player's attack in his place (a mirage, a visage, an ancestral warrior), from its cell, in an attack
    // of `seconds`. How long it takes: longer than that for bolts that leave one after another.
    private double ShootFrom(uint actor, (int X, int Y) from, AttackUse use, Poe2Gems.Gem gem, Poe2Gems.Combat combat, (int X, int Y) at, double now, double contact, double seconds)
    {
        var aim = (X: at.X - from.X, Y: at.Y - from.Y);
        var hit = combat.Hits is [var first, ..] ? first : new Poe2Gems.Hit(0, 0);
        if (CrossbowRainPoe2.FromTheSky(gem.Effect.Id))
        {
            FireAtSky(use, Math.Max(1, hit.Projectiles), at, contact);
            return seconds;
        }
        var (min, max) = use.Damage(use.SetOfHit(0), hit.Multiplier);
        int count = ShotCount(use, Math.Max(1, hit.Projectiles), actor);
        var turns = BoltsInTurn(use, count, now, seconds, contact);
        var pellets = turns is null ? BoltBurst(use, aim, count) : null;
        IReadOnlyList<(double X, double Y)> volley = turns is not null ? [.. Enumerable.Repeat(AttacksPoe2.Volley(aim, 1)[0], count)]
            : pellets ?? AttacksPoe2.Volley(aim, count);
        var (length, lands) = use.Flight(aim);
        // It stands still and aims at the start: its volley's release, as the player's, is known at once.
        VolleyGeometry? Geometry() => ProjectileGeometry ? AttackVolleyGeometry(gem.Effect, seconds, use.Modifiers) : null;
        var together = Geometry();
        var hits = new VolleyHitsPoe2();
        for (int k = 0; k < volley.Count; k++)
        {
            var (ux, uy) = volley[k];
            if (turns is not null) hits = new();   // each throw of a series is a volley of its own
            var continuation = AttackContinuation(use, hit, now)?.Join(hits);
            var shot = new SkillProjectile
            {
                X = from.X, Y = from.Y, Ux = ux, Uy = uy, Release = turns?.Leaves[k] ?? contact, Length = length, Lands = lands, FromPlayer = false,
                Use = use, Set = use.SetOfHit(0), Follows = true, Radius = use.RadiusIsFollowUps ? 0 : AreaCells(hit.Radius), PierceLeft = hit.Pierce, ChainsLeft = hit.Chains,
                Minimum = min, Maximum = max, Stun = hit.Stun, CollisionRadius = Poe2Spells.ProjectileRows.GetValueOrDefault(gem.Effect.Id)?.CollisionRadius ?? Poe2Spells.BaseProjectileCollisionRadius,
                CellsPerSecond = AttackProjectileSpeed(gem.Effect.Id) * SpeedFactor(use.Modifiers), Continuation = continuation, Hits = continuation?.Hits ?? hits.For(use.Has(use.SetOfHit(0), VolleyHitsPoe2.ShotgunFlag)),
                Pellets = pellets?.Count ?? 0, VolleyIndex = turns is null ? k : 0, VolleyCount = turns is null ? volley.Count : 1, UseFrom = from, AimCell = at,
            };
            if ((turns is null || k == 0 ? together : Geometry()) is { } geometry && AttackRelease(geometry, shot, from, at) is { } leg)
                (shot.X, shot.Y, shot.Ux, shot.Uy) = leg;
            _skillProjectiles.Add(shot);
            // Lab only: it is written now and leaves later, so "late" is below zero.
            TraceShot(use.Id(0), shot.X, shot.Y, shot.Ux, shot.Uy, shot.CellsPerSecond, now - shot.Release, actor);
        }
        return turns?.Seconds ?? seconds;
    }

    // The use with a share of its damage, in every set.
    private static AttackUse Weaker(AttackUse use, double more) => use with
    {
        Typed = use.Typed is { } typed ? (set, multiplier) => typed(set, multiplier) is { } d
            ? new TypedAttackDamage(DamagePoe2.From(e => d.Minimum[e] * more), DamagePoe2.From(e => d.Maximum[e] * more)) : null : null,
        Other = use.Other is { } other ? Weaker(other, more) : null,
        Walled = use.Walled is { } walled ? wall => Weaker(walled(wall), more) : null,
    };
}
