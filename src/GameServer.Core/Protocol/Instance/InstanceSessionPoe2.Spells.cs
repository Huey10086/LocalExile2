using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The player's spells (K1, PORTING-POE2.md wave 62), on K0's skill engine: every spell below is registered by its
/// GrantedEffects Id (which a socketed gem and a weapon's own skill both answer to) and played from its gem level's
/// values (<see cref="Poe2Spells.Resolve(Poe2Gems.Effect, Poe2Gems.Combat?)"/>). The engine pays the mana, checks the
/// cooldown, echoes 0x1c8 and repeats a held use; the spell is released at <see cref="SpellRelease"/> of its cast time
/// (Chaos Bolt's contact, wave 26) and then, by its <see cref="SpellKind"/>: projectiles fly and strike or pierce
/// along their line (walls stop them) and explosions burst where they stop; areas, novas and chains hit at once or
/// after their delay; ground effects, storms and orbs hit for their duration; damage over time ticks (one of a kind per
/// monster, the stronger kept); held channels repeat. A hit is 0x1cd with the damage types in its flags
/// (<see cref="SpellHitFlags"/>) then 0x1cf, through the engine's <c>HitMonster</c> (supports' hooks, the death).
/// Elemental ailments are in InstanceSessionPoe2.SpellAilments.cs. The client draws the spells itself from the 0x1c8.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>The spells K1 plays (<see cref="Poe2SpellKeys.All"/>).</summary>
    public static IReadOnlyList<string> SpellKeys => Poe2SpellKeys.All;

    static partial void RegisterSpellSkills(SkillRegistryPoe2 registry)
    {
        foreach (string key in SpellKeys)
            registry.Add(key, Poe2SpellKeys.Channels.Contains(key)
                ? new SkillBehaviourPoe2((s, cast) => s.SpellUse(cast)) { Echo = false, WhileMoving = true, Release = (s, cast) => s.SpellChannelEnd(cast) }
                : new SkillBehaviourPoe2((s, cast) => s.SpellUse(cast)));
        registry.Add(TempestEffect, new SkillBehaviourPoe2((s, cast) => s.TempestUse(cast)));
        registry.Add(FieldEffect, new SkillBehaviourPoe2((s, cast) => s.FieldUse(cast)));
        foreach (string key in LifePacts) registry.Add(key, new SkillBehaviourPoe2((s, cast) => s.LifePactUse(cast)));
    }

    /// <summary>Cells per radius unit of the skill stats (<see cref="CellsPerAreaUnit"/>).</summary>
    public const double CellsPerRadiusUnit = CellsPerAreaUnit;

    /// <summary>Cells added to a spell's radius (<see cref="AreaSlackOn"/>): none.</summary>
    public static double SpellSlack => AreaSlackOn ? 1.5 : 0;

    /// <summary>The share of the cast at which a spell is released (Chaos Bolt's contact, wave 26).</summary>
    public const double SpellRelease = SpellReleasePoint;

    /// <summary>Total spread (degrees) of several projectiles of one cast when <see cref="ProjectileGeometry"/> is off
    /// (ours; with it on, the client's fan, <see cref="Poe2Projectiles.Fan"/>); Spark's sparks get
    /// <see cref="SparkSpreadDegrees"/>.</summary>
    public const double SpellSpreadDegrees = 30, SparkSpreadDegrees = 70;

    /// <summary>How far (cells) a chain jumps without the skill's own arc_chain_distance (ours).</summary>
    public const double DefaultChainCells = 30;

    // ---- the spell of a use ----

    // The spells by (GrantedEffects Id, GEPL row).
    private readonly Dictionary<(string Effect, uint Row), SpellDef?> _spellDefs = [];

    // A cast as the spells keep it: the engine's cast, the spell, its damage factor (without the supports' damage,
    // SpellSupports) and its radius factor.
    internal sealed record SpellCast(SkillCastPoe2 Cast, SpellDef Def, double More, double Area)
    {
        public FlyingBolt? Bolt { get; init; }
        public uint SkillId => Cast.SkillId;
        public int? Target => Cast.Monster;
        public (int X, int Y) Aim => Cast.Aim;
        // The target monster's cell when the action started (AimAtStart): set at the use when the action starts then,
        // else when its start comes (a cast queued behind the action in progress).
        public StartCell AtStart { get; init; } = new();
        // The infusions the cast consumed; null before it leaves the hand.
        public IReadOnlySet<InfusionPoe2>? Infused { get; init; }
        // How far the player moves during it, for Momentum.
        public UseWay? Way { get; init; }
        // What it grows is Overgrown from the start (InstanceSessionPoe2.Coatings.cs).
        public bool Overgrown { get; init; }
        // Another skill (Unleash) or an Ancestral Boost empowers it.
        public bool Empowered { get; init; }
        // An Eye of Winter's use (InstanceSessionPoe2.CasterSkills.cs).
        public WinterEye? Eye { get; init; }
        // The radius of its explosions in cells, where the use changes it (Bonestorm's charges).
        public double? Blast { get; init; }
        // Its projectiles' speed beside the skill's (Ixchel's Torment).
        public double Faster { get; init; } = 1;
        // Where it leaves from instead of the player ("with enemy location as origin").
        public (int X, int Y)? Origin { get; init; }
        // Which release of the player's own cast it is (0, then its repeats); null for a copy, a trigger or another's cast.
        public int? Release { get; init; }
        public uint RepeatsLeft { get; init; }
        public bool With(InfusionPoe2 type) => Infused?.Contains(type) == true;
    }

    /// <summary>A cell taken when an action starts (<see cref="AimAtStart"/>).</summary>
    internal sealed class StartCell
    {
        public (int X, int Y)? Cell;
    }

    /// <summary>
    /// Whether a release aims at its target monster's cell when the action started, as the client's action does
    /// (env <c>Game_POE2_AIM_AT_START</c>; on unless "0", which aims at the monster's cell at the release, commit
    /// dd61069). Decoded statically on Steam build 26744644: the projectile fire 0x141b19bd0 aims at the action's
    /// target cell <c>+0x150</c> (read at 0x141b19f72, never the target object); that cell is the 0x1c8's
    /// (0x141988600 from 0x14215969b) and is moved to the target object's live cell only (1) when the Actor starts the
    /// action (0x141e5cdc4: the object's Positioned <c>+0x444</c>, unless the object is going, <c>+0x8c</c> bit 0) and
    /// (2) on an <c>update_target_location</c> animation event (hash 0xc4a5, 0x141985e84 in the base event handler
    /// 0x141985520 that every action's 0x141a48fd0 chains to), which no player timeline (.atl, 788 files) and one
    /// monster .ao (ProwlingShade) carry. The target getter 0x141971330 that reads the object live has one caller
    /// (0x14143cd50); the turn-to-target 0x14197d4a0 and the <c>start_target_update</c> windows (event kinds
    /// 0x16 / 0x17, 0x14197fa50) turn the caster to the object but leave <c>+0x150</c>. So a projectile cast at a
    /// walking monster leaves towards where the monster was when the cast began.
    /// </summary>
    public static bool AimAtStart { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_AIM_AT_START") != "0";

    /// <summary>This session's <see cref="AimAtStart"/> (tests turn it off for one session).</summary>
    public bool AimsAtStart { get; set; } = AimAtStart;

    // The target monster's cell when the cast's action starts, kept in `cell`: now when it starts at the use, else
    // scheduled for its start.
    private void TakeStartCell(int? monster, double start, double now, (int X, int Y) atUse, StartCell cell)
    {
        if (!AimsAtStart || monster is not int m || m < 0 || m >= _monsters.Count) return;
        if (start <= now) { cell.Cell = atUse; return; }
        ScheduleAction(start, t => cell.Cell = MonsterCell(m, t), cancellable: true);
    }

    // The spell of a cast: the gem's effect and level, or for a weapon's own skill the gem table's entry of that effect
    // at the GEPL row the weapon grants.
    private SpellDef? SpellDefOf(SkillCastPoe2 cast)
    {
        var effect = cast.Effect;
        var combat = cast.Combat;
        if (effect is null)
        {
            if (_gemTable.Gems.FirstOrDefault(g => g.Effect.Id == cast.Key) is not { } gem) return null;
            effect = gem.Effect;
            combat = (gem.Levels.FirstOrDefault(l => l.EffectsPerLevelRow == cast.Skill.EffectsPerLevelRow) ?? gem.Levels.FirstOrDefault())?.Combat;
        }
        var key = (effect.Id, cast.Skill.EffectsPerLevelRow);
        if (!_spellDefs.TryGetValue(key, out var def)) _spellDefs[key] = def = Poe2Spells.Resolve(effect, combat);
        return def is { Kind: not SpellKind.None } && def.Main is not null ? def : null;
    }

    /// <summary>The spell a skill id would play (tests, logs): what its next use resolves to, or null.</summary>
    public SpellDef? SpellOf(uint skillId)
    {
        lock (_lock)
        {
            if (_player.Skills?.FirstOrDefault(s => s.Id == skillId) is not { } skill || BehaviourOf(skillId) is not { } found) return null;
            return SpellDefOf(CastOf(skill, found.Key, 0, null, (1, 0), 0, false, found.Behaviour));
        }
    }

    // The cast's damage factor without the supports' damage, which SpellHit and SpellDotMore apply by type, and its radius
    // factor.
    private static (double More, double Area) SpellSupports(SkillCastPoe2 cast)
    {
        int area = InstanceGemsPoe2.SupportValues(cast.Supports).Sum(s => s.AreaIncrease);
        return (cast.MoreBeforeSupports ?? cast.DamageMore, cast.AreaMore * Math.Sqrt(Math.Max(0, 100 + area) / 100.0));
    }

    // ---- the use ----

    // The engine has accepted a use (mana, cooldown, the action's time): the release is queued (cancellable: a new use
    // before it drops the cast, as the client does; a walk does not). A channel's first use sends the action itself and
    // its repeats none; Flameblast builds a stage per repeat and bursts on release.
    private IEnumerable<byte[]> SpellUse(SkillCastPoe2 cast)
    {
        if (SpellDefOf(cast) is not { } def) return [];
        def = SupportMechanicsPoe2.WithDuration(def, cast.DurationMore);   // the supports' skill effect duration
        var (more, area) = SpellSupports(cast);
        bool boosted = false;
        if (!cast.Repeat && TakeSpellBoost(cast.SkillId, ModifiersOf(cast).AreaIncrease, cast.Now) is var boost && boost != (1, 1)) (boosted, more, area) = (true, more * boost.More, area * boost.Area);
        // A projectile aimed at the player's own cell goes where the client's action start sends it (StartAim).
        if (def.Kind == SpellKind.Projectile && StartAim(cast, def.First.Has("projectiles_rain")) is { } moved)
            cast = cast with { Aim = (moved.X - cast.From.X, moved.Y - cast.From.Y) };
        var c = FromStance(AncestralSpell(new SpellCast(cast, def, more * DrainedMore(cast.SkillId), area) { Way = WayOf(cast.SkillId), Overgrown = GrowsOvergrown(cast.SkillId), Empowered = boosted }, alreadyBoosted: boosted));
        // Lightning Warp can go to a ball at the aimed cell as well (SpellWarpAt), which no enemy is picked before.
        int? picked = cast.Monster is null && !(def.Kind == SpellKind.Travel && BallAt(cast.AimCell, cast.Now) is not null) ? SpellPickAtStart(c) : null;
        if (picked is int enemy) c = c with { Cast = c.Cast with { Monster = enemy } };
        TakeStartCell(c.Target, cast.Start, cast.Now, picked is int at0 ? MonsterCell(at0, cast.Now) : cast.AimCell, c.AtStart);
        var sent = new List<byte[]>(GainWildshards(cast.SkillId, ModifiersOf(cast), cast.Now));
        // With every cast: the client's player object is a new one in each area. It is read at the client's contact event, near the release.
        if (def.Kind == SpellKind.Contagion) sent.AddRange(InstanceContagionPoe2.NoClientPick(PlayerId));
        if (IsChannel(def))
        {
            if (!cast.Repeat || _spellChannel?.SkillId != cast.SkillId)
            {
                (_spellChannel, _spellChannelStages) = (c, 0);
                if (cast.Start <= cast.Now) FlameblastStarts(c, cast.Now);
                else ScheduleAction(cast.Start, t => { if (_spellChannel?.Cast.Sequence == cast.Sequence) FlameblastStarts(c, t); }, cancellable: true);
                _boneSpikes.Clear();
                var at = cast.AimCell;
                sent.Add(StartPlayerAction(cast.From.X, cast.From.Y, at.X, at.Y, cast.SkillId,
                    cast.Monster is not null ? cast.Flags : GroundFlags(cast.Flags),
                    cast.Monster is not null ? cast.Target : null));
            }
            if (IsVolcano(def)) return sent;   // its stages come with the time (VolcanoErupts)
            if (def.First.Stat("flameblast_maximum_stages") is int stages and > 0)
            {
                if (cast.Repeat) _spellChannelStages = Math.Min(stages, _spellChannelStages + 1);
                return sent;
            }
        }
        SpellBackflip(def.EffectId, def.First.Stat(BackflipDistanceStat), cast.Aim, cast.Start, cast.Seconds);
        string effect = cast.Effect?.Id ?? def.EffectId;
        double release = cast.Start + PlayerContact(effect, cast.SkillId, cast.Seconds, SpellRelease);
        if (IsChannel(def))
        {
            Schedule(release, t => { if (!IsBonestorm(def)) return SpellReleaseAt(c, t); AddBoneSpikes(c, t); return []; }, cancellable: true);
            return sent;
        }
        // Unleash: the seals broken repeat it (InstanceSessionPoe2.Seals.cs).
        int broken = BreakSeals(cast.SkillId, cast.Now);
        int readied = UnleashedRepeats(cast);
        if (readied > 0) c = c with { Empowered = true };
        double[] releases = SpellReleases(cast, effect, release, broken, def.First.Stat(OwnRepeats) + readied, out double longer);
        // Expand: more area for each, added to the other increases.
        if (broken * ModifiersOf(cast).Stat("skill_area_of_effect_+%_per_broken_seal") is > 0 and var wider)
        {
            int increased = Math.Max(-99, ModifiersOf(cast).AreaIncrease);
            c = c with { Area = c.Area * Math.Sqrt((100 + increased + wider) / (100.0 + increased)) };
        }
        if (longer > 0)
        {
            _attackFreeAt += longer;
            NoteActionTiming(cast.SkillId, cast.Start, cast.Seconds + longer);
        }
        var repeated = releases.Length > 1 ? c with { More = c.More * (1 + ModifiersOf(cast).Stat("support_spell_rapid_fire_repeat_use_damage_+%_final") / 100.0) } : c;
        for (int n = 0; n < releases.Length; n++)
        {
            var one = (n == 0 ? c : repeated) with { Release = n, RepeatsLeft = (uint)(releases.Length - 1 - n) };
            bool first = n == 0;
            Schedule(releases[n], t => first ? [.. SuspendInTime(one, t), .. EmbersOnCast(one, t), .. SpellReleaseAt(one, t)] : SpellReleaseAt(one, t), cancellable: true);
        }
        return sent;
    }

    // The held channel and Flameblast's stages built so far.
    private SpellCast? _spellChannel;

    // A spell held down: the listed ones, and any channelled gem the general rule plays (SkillDispatchPoe2.GeneralOf).
    private static bool IsChannel(SpellDef def) =>
        Poe2SpellKeys.Channels.Contains(def.EffectId) || def.Kind == SpellKind.Channel && !Poe2SpellKeys.All.Contains(def.EffectId);

    private int _spellChannelStages;
    private double _spellChannelInfusedUntil;

    // Candlemaker's Incinerate: "Gains 1 Stage every 0.25 seconds while Channelling", 8 at most.
    private int FlameStages(SpellCast c, double now) =>
        c.Def.First.Stat("incinerate_gain_stage_every_x_ms") is > 0 and var every && _spellChannel is { } channel
            ? Math.Clamp((int)((now - channel.Cast.Start) * 1000 / every + 1e-6), 0, c.Def.First.Stat("incinerate_maximum_stages")) : 0;

    // The button let go: the channel ends; Flameblast releases its energy round the player (radius 20 + 6 a stage units,
    // +75 % damage a stage: charged_blast_spell_damage_+%_final_per_stack).
    private IEnumerable<byte[]> SpellChannelEnd(SkillCastPoe2 cast)
    {
        var channel = _spellChannel;
        int stages = _spellChannelStages;
        (_spellChannel, _spellChannelStages) = (null, 0);
        var orb = _channelOrb?.Centre;
        LetOrbGoOn(cast.Now);
        if (channel is not null) StartCooldown(channel.Cast);   // a channel's cooldown starts when it ends (UseRegistered)
        if (channel is not null && IsVolcano(channel.Def)) return VolcanoErupts(channel, cast);
        if (channel is not null && IsBonestorm(channel.Def)) return BonestormVolley(channel, cast);
        if (channel is null || channel.Def.First.Stat("flameblast_maximum_stages") <= 0) return [];
        double radius = (20 + stages * channel.Def.First.Stat("vaal_flameblast_radius_+_per_stage", 6)) * CellsPerRadiusUnit * channel.Area + SpellSlack;
        double more = channel.More * (1 + stages * channel.Def.First.Stat("charged_blast_spell_damage_+%_final_per_stack") / 100.0);
        var centre = Walk.Cell(cast.Now);
        if (NovaAtTarget(channel)) centre = SpellClamp(centre, ReleaseAim(cast, centre, cast.Now, channel.AtStart.Cell), SpellActionRange(channel.Def));
        return SpellHitArea(channel with { More = more }, channel.Def.Main!, orb ?? centre, radius, cast.Now);
    }

    // ---- what a spell does when it leaves ----

    // `mimic`: the cell of the Sand Mimic that casts it (InstanceSessionPoe2.UniqueWeaponMimics.cs); it takes no infusion and gains no energy.
    private IEnumerable<byte[]> SpellReleaseAt(SpellCast c, double now, (int X, int Y)? mimic = null)
    {
        var from = mimic ?? c.Origin ?? Walk.Cell(now);
        // Where the client's action aims when the spell leaves: its target object's position now, else its own cell
        // (ReleaseAim). The cast's aim was taken at the use, a cast time earlier.
        var aimed = ReleaseAim(c.Cast, from, now, c.AtStart.Cell);
        using var release = measure?.Enter(measure.Emit("release", now, PlayerId, c.Cast.Target,
            new { family = c.Def.Kind.ToString(), c.Cast.Key, aim_at_use = c.Cast.AimCell, aim = (from.X + aimed.X, from.Y + aimed.Y) }, c.SkillId));
        c = c with { Cast = c.Cast with { From = from, Aim = aimed } };
        var def = c.Def;
        // A cast of a channel let go before its release does nothing: it takes no infusion and leaves no ground either.
        if (def.Kind == SpellKind.Channel && _spellChannel?.SkillId != c.SkillId) return [];
        if (IsChannel(def) && _spellChannel?.SkillId == c.SkillId)
        {
            // A channel consumes once, with its first cast (Incinerate).
            // Candlemaker's: "Consumes a Fire Infusion every 8 seconds while Channelling to remain Infused"; one that comes later infuses it
            // from then on (inferred).
            int every = def.First.Stat("incinerate_channel_consume_fire_infusion_per_X_ms");
            if (_spellChannel.Infused is null || every > 0 && now >= _spellChannelInfusedUntil)
            {
                _spellChannel = Infuse(_spellChannel with { Infused = null }, now);
                _spellChannelInfusedUntil = _spellChannel.Infused!.Count > 0 ? now + every / 1000.0 : now;
            }
            c = c with { Infused = _spellChannel.Infused, More = c.More * (1 + FlameStages(c, now) * def.First.Stat("incinerate_damage_+%_final_per_stage") / 100.0) };
        }
        else if (mimic is null) c = WithAlignedFate(c);
        var plain = c;
        if (mimic is null) c = Infuse(c, now);   // a channel has its own already
        if (mimic is null && c.Cast.Gem is { } castGem) GainEnergy(EnergyOnCast, EnergyMs(castGem.Effect, c.Cast.Combat) / 10.0, c.SkillId, c.Cast.Monster ?? -1, now);
        var main = MainOf(c);
        var at = SpellClamp(from, c.Aim, SpellActionRange(def));
        if (mimic is null)
        {
            foreach (var m in SpiritsOnRelease(c, now).ToList()) _stormMessages.Add(m);
            foreach (var m in ManifestSolerai(c, now)) _stormMessages.Add(m);
            foreach (var m in GrowBriar(at, now)) _stormMessages.Add(m);
        }
        SpellCopies(plain with { Release = null }, main, from, at, now);
        FragmentSelf(c with { Release = null }, main, from, at, now);
        return SpellLands(c, main, from, at, now);
    }

    // The stat set a cast plays: the infused one's where an infusion was consumed.
    private static SpellPayload MainOf(SpellCast c) =>
        c.Def.EffectId == "CometPlayer" && c.With(InfusionPoe2.Fire) && PartOf(c, "CometFireInfusionPlayer") is { } devastating ? devastating
        : Poe2Spells.IsSpark(c.Def.EffectId) && c.With(InfusionPoe2.Cold) && c.Def.Parts.FirstOrDefault(p => p.Id.EndsWith("SparkColdInfusedPlayer", StringComparison.Ordinal)) is { } circle ? circle
        : c.Def.EffectId == "IceNovaPlayer" && c.With(InfusionPoe2.Cold) && PartOf(c, "IceNovaColdInfusedPlayer") is { } frozen ? frozen : c.Def.Main!;

    // Astral Projection: a nova round the target location instead of the player (0x1427cb530). The warcries: CryAndEchoes.
    private bool NovaAtTarget(SpellCast c) => (c.Def.Kind == SpellKind.Nova || c.Cast.Gem?.Effect.Is("Nova") == true)
        && ModifiersOf(c.Cast).Stat("nova_skills_cast_at_target_location") != 0;

    // The spell, or a copy of it, does its work at a place.
    private IEnumerable<byte[]> SpellLands(SpellCast c, SpellPayload main, (int X, int Y) from, (int X, int Y) at, double now)
    {
        var def = c.Def;
        double radius = SpellRadius(main.Radius > 0 ? main.Radius : def.First.Radius, c);
        if (NovaAtTarget(c)) from = at;
        SpellLeavesGround(c, from, at, now);   // wave 81: the ground it leaves (InstanceSessionPoe2.GroundEffects.cs)
        if (LaysHazards(c, from, at, now)) return [];
        if (def.EffectId == FrostWallEffect)
        {
            PlaceFrostWall(c, from, now);
            return [];
        }
        switch (def.Kind)
        {
            case SpellKind.Projectile when def.EffectId == "EyeOfWinterPlayer":
                PlaceWinterEye(c, main, from, now);
                return [];
            case SpellKind.Projectile when Hovers(def):
                SpellHover(c, main, now);
                return [];
            case SpellKind.Projectile:
                int shards = Wildshards(c);
                SpellLaunch(c, main, (from.X, from.Y), c.Aim, (main == def.Main ? SpellProjectileCount(c, main) : main.Projectiles + c.Cast.ExtraProjectiles) + shards, now, nova: shards > 0);
                if (shards > 0) SpendWildshards(c.SkillId);
                return [];
            case SpellKind.Area when def.EffectId == RitualEffect:
                return PlaceRitual(c, main, at, radius, now);
            case SpellKind.Area or SpellKind.Storm when def.EffectId == TornadoEffect:
                return RaiseTornado(c, main, at, radius, now);
            case SpellKind.Area or SpellKind.Storm when main.Hit.Count == 0 && main.Dot.Count > 0:
                int burns = main.DurationMs > 0 ? main.DurationMs : def.First.DurationMs > 0 ? def.First.DurationMs : 1000;
                // Only a damage over time: a burning circle at the aim for its duration.
                var circle = SpellAddGround(new((at.X, at.Y), (at.X, at.Y), radius, [.. main.Dot.Select(d => (d.Type, d.PerSecond * SpellDotMore(c, d.Type, burns)))],
                    now + burns / 1000.0, $"ground:{c.SkillId}")
                    { Storm = def.Types.Contains("Storm"), Laid = (c, main), Grown = GrowingRadius(c, main.Radius > 0 ? main.Radius : def.First.Radius) }, 1, now);
                if (PlacesInscription(c))
                    Schedule(now + burns / 1000.0, t => InscriptionExpired(c.SkillId, ModifiersOf(c.Cast), at, t));
                return circle;
            case SpellKind.Area when def.First.Stat("hexblast_maximum_number_of_explosions") > 0:
                return SpellHexblast(c, main, at, radius, now);
            case SpellKind.Area when def.EffectId == "FrostBombPlayer":
            {
                int fuseMs = Poe2SkillRecordStats.DetonationMs(n => n == "base_skill_detonation_time" ? def.First.Stat(n) : SkillStatBag(c.SkillId).GetValueOrDefault(n));
                PlaceFrostBomb(c, main, at, radius, fuseMs / 1000.0, now);
                return [];
            }
            case SpellKind.Area when def.EffectId == EntangleEffect:
                return OpenFissures(c, main, from, now);
            case SpellKind.Area when def.EffectId == ThrashingVinesEffect:
                return GrowForest(c, main, at, now);
            case SpellKind.Area or SpellKind.Nova when def.EffectId == "FrostflameNovaPlayer":
                return SpellFrostflame(c, main, from, SpellRadius(def.First.Radius, c), now);
            case SpellKind.Area when def.EffectId == "SnapPlayer":
                return SpellSnap(c, at, radius, now);
            case SpellKind.Area when def.EffectId == "LightningConduitPlayer":
                return SpellConduit(c, main, from, radius, now);
            case SpellKind.Area:
            {
                // The supports' change of the fuse too, as the client's bomb has it (Poe2SkillRecordStats.DetonationMs).
                int delayMs = Poe2SkillRecordStats.DetonationMs(n => n == "base_skill_detonation_time" ? def.First.Stat(n) : SkillStatBag(c.SkillId).GetValueOrDefault(n))
                    + def.First.Stat("comet_fall_time_ms")
                    // Bone Blast: "ritual inscriptions that last for a short duration. When the duration ends, spikes of bone erupt" (its text).
                    + (PlacesInscription(c) ? main.DurationMs > 0 ? main.DurationMs : def.First.DurationMs : 0);
                if (delayMs <= 0) return SpellHitArea(c, main, at, radius, now);
                Schedule(now + delayMs / 1000.0, t => [.. def.First.Stat("base_skill_detonation_time") > 0
                    ? WithHitConditions(DetonationOnly, 0, () => SpellHitArea(c, main, at, radius, t)) : SpellHitArea(c, main, at, radius, t), .. CometSpawn(c, at, t)]);
                if (PlacesInscription(c)) Schedule(now + delayMs / 1000.0, t => InscriptionExpired(c.SkillId, ModifiersOf(c.Cast), at, t));
                return [];
            }
            case SpellKind.Nova when def.EffectId == "BoneCagePlayer":
                return PlaceBoneRing(c, main, from, now);
            case SpellKind.Nova:
                if (def.First.Stat("ice_nova_number_of_frost_bolts_to_cast_on") > 0 && FrostboltAt(NovaAtTarget(c) ? at : (from.X + c.Aim.X, from.Y + c.Aim.Y), now) is { } bolt) from = bolt.At(now);
                return SpellHitArea(c, main, from, radius, now);
            case SpellKind.Chain when def.First.Has("active_skill_show_cull_range"):
                return SpellSiphon(c, main, from, now);
            case SpellKind.Chain:
                return SpellChain(c, main, from, SpellPick(c, now), SpellChains(c, Math.Max(0, main.Chains) + (c.With(InfusionPoe2.Lightning) ? def.First.Stat("arc_chains_gained_from_infusion_consumption") : 0)), now);
            case SpellKind.Ground:
                return SpellWall(c, from, now);
            case SpellKind.Storm:
                SpellStorm(c, at, now);
                return [];
            case SpellKind.Orb:
                SpellOrb(c, at, now);
                return [];
            case SpellKind.Channel:
                return SpellCone(c, main, from, now);
            case SpellKind.Contagion:
                return SpellContagion(c, main, at, radius, now);
            case SpellKind.Bomb:
                return SpellPlantBomb(c, at, now);
            case SpellKind.Travel:
                return SpellWarpAt(c, at, radius, now);
            default:
                return [];
        }
    }

    /// <summary>
    /// The aim of a cast's release, relative to <paramref name="from"/> (the player's cell then): the target monster's
    /// cell at <paramref name="now"/> when the use named one (where it fell, once dead), else the cell the use aimed at.
    /// The client's action reads its target the same way whenever it aims: its target object's position when it has
    /// one, else its own cell (action <c>+0x148</c> entity → its Positioned <c>+0x444</c>, else <c>+0x150</c>: the
    /// target getter 0x141971330, and the turn-to-target 0x14197d4a0 that 30-odd action classes call, which reads the
    /// entity's world position × 0.092, 23/250, into cells). The <c>+0x150</c> cell is the 0x1c8's (0x141988600 from the
    /// 0x1c8 case 0x14215969b). A monster that died stays where it fell, so the aim stays there. So a spell cast at a
    /// walking monster leaves towards where the monster is when it leaves, not where it was when the cast began (before,
    /// Spark's sparks went at the old cell, a release time, about 0.36 s, behind a walking monster).
    /// </summary>
    /// <remarks>With <see cref="AimAtStart"/> (on), <paramref name="atStart"/>, the monster's cell when the action
    /// started, is the aim instead: the client's fire reads the action's <c>+0x150</c>, which follows the object only at
    /// the start.</remarks>
    private (int X, int Y) ReleaseAim(SkillCastPoe2 cast, (int X, int Y) from, double now, (int X, int Y)? atStart = null)
    {
        var cell = AimsAtStart && atStart is { } started && cast.Monster is not null ? started
            : cast.Monster is int m && m >= 0 && m < _monsters.Count ? MonsterCell(m, now) : TurnedAim(cast.AimCell, now) ?? cast.AimCell;
        return (cell.X - from.X, cell.Y - from.Y);
    }

    /// <summary>
    /// The enemy a spell for one enemy takes when the client names none (a use at the ground): the live one nearest the
    /// aimed cell (the cursor) within the spell's own reach of it, for a chain (Arc) else the one nearest the player; null
    /// for none, and for a spell that goes at a place (an area, a projectile, a storm). A boss away for an intermission is
    /// no target. Asked when the cast starts, and the cast then follows that enemy as one the client named. Asked at the
    /// release only, up to half a second later, a pack running at the player had moved on by up to 15 cells: the enemy
    /// aimed at was past the cursor and one from further back was there (Contagion, live 2026-12-25). <see cref="SpellPick"/>
    /// asks again at the release when there was none at the start or that one is dead.
    /// </summary>
    private int? SpellPickAtStart(SpellCast c)
    {
        var kind = c.Def.Kind;
        if (kind is not (SpellKind.Contagion or SpellKind.Bomb or SpellKind.Travel or SpellKind.Chain)) return null;
        double now = c.Cast.Now;
        var away = Enumerable.Range(0, _monsters.Count).Where(i => BossUntargetable(i, now)).ToHashSet();
        double reach = kind switch
        {
            SpellKind.Bomb => BombPickCells,
            SpellKind.Travel => WarpPickCells,
            SpellKind.Chain => Poe2Spells.DefaultRange / 2.0,
            _ => SpellRadius(c.Def.Main!.Radius > 0 ? c.Def.Main.Radius : c.Def.First.Radius, c),
        };
        return SpellNearest(SpellClamp(c.Cast.From, c.Aim, Poe2Spells.DefaultRange), reach, away, now)
            ?? (kind == SpellKind.Chain ? SpellNearest(c.Cast.From, Poe2Spells.DefaultRange, away, now) : null);
    }

    // The enemy of a cast at its release: the one it has, else a new pick from where the player and the aim are now.
    private int? SpellPick(SpellCast c, double now) =>
        c.Target is int t && MonsterAlive(t) ? t : SpellPickAtStart(c with { Cast = c.Cast with { Now = now } });

    // How far from the aimed cell a Living Bomb and a Lightning Warp look for their enemy (cells, ours).
    private const double BombPickCells = 10, WarpPickCells = 15;

    private static double SpellRadius(int units, SpellCast c) => SkillModifiers.Radius(units, c.Area) * CellsPerRadiusUnit + SpellSlack;

    // The aimed cell, or for one beyond the range the last cell within it on the way there: the client moves the action's
    // target to the cell nearest the aim whose distance from the caster is within the range (0x141c12210, called by the
    // release), so a spell aimed too far lands at its range and the player does not walk.
    private static (int X, int Y) SpellClamp((int X, int Y) from, (int X, int Y) aim, double range)
    {
        double length = Math.Sqrt((double)aim.X * aim.X + (double)aim.Y * aim.Y);
        if (length <= range) return (from.X + aim.X, from.Y + aim.Y);
        return (from.X + (int)(aim.X * range / length), from.Y + (int)(aim.Y * range / length));
    }

    /// <summary>How far from the caster a spell aimed at the ground may land, in cells: the client action's range (vtable
    /// +0x278, 0x141d812f0): 120 (+0x840, 0x1415ddf90) × (100 + spell_maximum_action_distance_+%) / 100. Frost Bomb's
    /// +400 % makes it 600; Orb of Storms has its own (<see cref="Poe2Orb.PlacementRange"/>).</summary>
    public static double SpellActionRange(SpellDef def) =>
        Poe2Spells.ActionRange * Math.Max(0, 100 + def.First.Stat("spell_maximum_action_distance_+%")) / 100.0;

    // ---- projectiles ----

    /// <summary>
    /// How many projectiles a player's spell fires: the client's volley count (<see cref="Poe2ProjectileCount.Volley"/>,
    /// 0x141b19bd0 → 0x141b1b390) over the record's stats, which the gem's record carries since the client reads them
    /// there only (<see cref="Poe2SkillRecordStats.PlayerProjectileStats"/>): the main stat set's base count and the
    /// supports' <c>number_of_additional_projectiles</c>, with Character.ot's innate minimum of one. With
    /// <see cref="Poe2SkillRecordStats.AdditionalCount"/> off, the earlier base + supports.
    /// </summary>
    private int SpellProjectileCount(SpellCast c, SpellPayload main)
    {
        var first = c.Def.First;
        bool fires = Poe2SkillRecordStats.FiresProjectiles(first.Stats, first.Flags);
        // Off, or a part the record's rule does not count (no projectile flag in either set): base + supports as before.
        if (!Poe2SkillRecordStats.AdditionalCount || !fires && !Poe2SkillRecordStats.FiresProjectiles(main.Stats, main.Flags))
            return main.Projectiles + c.Cast.ExtraProjectiles;
        // A later set with a count of its own where the first has none throws that many (Volcano's spray and slam: 3 to 5).
        const string Count = "base_number_of_projectiles";
        bool own = main != first && main.Stats.ContainsKey(Count) && !first.Stats.ContainsKey(Count);
        var stats = fires && !own ? first.Stats : main.Stats;
        var flags = fires && (!own || !Poe2SkillRecordStats.FiresProjectiles(main.Stats, main.Flags)) ? first.Flags : main.Flags;
        var extra = new Dictionary<string, int> { ["number_of_additional_projectiles"] = c.Cast.ExtraProjectiles };
        var view = Poe2ProjectileCount.RecordView(Poe2ProjectileCount.Stats(stats, flags, c.Def.Types, extra), innateMinimum: true);
        // The tree's chance of one more is not an attack's alone; by the text, rolled as an attack's (inferred for spells).
        var mine = GemModifiers(c.SkillId);
        var (more, doubled) = Poe2ProjectileCount.RolledVolley(Poe2ProjectileCount.ExtraChance(SkillPlayerStats(), bow: false),
            mine.Stat(Poe2ProjectileCount.TwoMoreChance), 0, c.Cast.Sequence, PlayerId, mine.Stat(Poe2ProjectileCount.DaggerDoubles));
        return (Math.Max(1, Poe2ProjectileCount.Volley(view, Poe2ProjectileCount.KindOf(c.Def.Types))) + more) * (doubled ? 2 : 1);
    }

    /// <summary>What a cast that Wildshards rolls adds to its volley, which then goes all round, the first along the aim: the client's
    /// 0x141cf3706 (word +0x6d8) and 0x141d0b1b0.</summary>
    public const int WildshardProjectiles = 8;

    // The client rolls it with the action's sequence and the number of the roll in it (0x141d17a60), which is the second (0x141cf3cf6
    // counts one before it), so both sides have the same casts.
    private int Wildshards(SpellCast c) =>
        Poe2ProjectileCount.Rolled(Math.Min(100, ModifiersOf(c.Cast).Stat("spell_skill_%_chance_to_fire_8_additional_projectiles_in_nova")
            + _wildshards.GetValueOrDefault(c.SkillId) * ModifiersOf(c.Cast).Stat(ShardChance)), c.Cast.Sequence, PlayerId, 2) * WildshardProjectiles;

    private double SpellProjectileSpeed(SpellCast c) => SpellProjectileSpeed(c.Def) * ProjectileSpeedFactor(c.SkillId) * c.Faster;

    /// <summary>A spell's projectile speed in cells per second (<see cref="Poe2Spells.ProjectileSpeeds"/>).</summary>
    public static double SpellProjectileSpeed(SpellDef def) =>
        Poe2Spells.ProjectileSpeeds.GetValueOrDefault(def.EffectId, Poe2Spells.DefaultProjectileSpeed) / UnitsPerCell;

    // How far a spell's projectiles fly (cells): projectile_maximum_range_override, else its duration at its speed (Spark,
    // Frostbolt; at most 150), else the default range.
    private static double SpellProjectileRange(SpellDef def, SpellPayload part, double speed)
    {
        int over = def.First.Stat("projectile_maximum_range_override");
        if (over > 0) return over * CellsPerRadiusUnit;
        int ms = part.DurationMs > 0 ? part.DurationMs : def.First.DurationMs;
        return ms > 0 ? Math.Min(150, speed * ms / 1000.0) : Poe2Spells.DefaultRange;
    }

    // n projectiles from `origin` towards `aim` (relative). With ProjectileGeometry, from where the client starts them
    // (the contact, Poe2Projectiles.Fire) in its fan or its circle (Poe2Projectiles.Fan), each stepping cell by cell and touching a
    // monster by the client's rule; else as before: the first along the aim, the others alternately either side of it
    // over the spread. All round for a nova of projectiles.
    private void SpellLaunch(SpellCast c, SpellPayload part, (double X, double Y) origin, (int X, int Y) aim, int n, double now, double? reach = null, bool nova = false)
    {
        double length = Math.Sqrt((double)aim.X * aim.X + (double)aim.Y * aim.Y);
        double angle = length == 0 ? Math.PI / 2 : Math.Atan2(aim.Y, aim.X);
        bool round = nova || part.Has("projectiles_nova") || GemModifiers(c.SkillId).Stat("projectiles_nova") != 0;   // also "Spells fire Projectiles in a circle"
        double spread = (c.Def.First.Stat("spark_pathing_width_bounds") > 0 || Poe2Spells.IsSpark(c.Def.EffectId) ? SparkSpreadDegrees : SpellSpreadDegrees) * Math.PI / 180;
        double speed = SpellProjectileSpeed(c), range = reach ?? SpellProjectileRange(c.Def, part, speed);
        n = Math.Max(1, n);
        var volley = new VolleyHitsPoe2();
        bool spark = SparkPaths && c.Def.First.Stat("spark_pathing_width_bounds") > 0;
        var own = ((int)Math.Round(origin.X), (int)Math.Round(origin.Y));
        if (ProjectileGeometry && ProjectileRelease(c, part, own, (own.Item1 + aim.X, own.Item2 + aim.Y), now) is { } release)
        {
            var points = Poe2Projectiles.Fan(release, n, FanStatsOf(c.Def, part) with { Nova = round });
            LastRelease = (release, points);
            if (spark)
            {
                SparkLaunch(c, part, release.SpawnCell, [.. points.Select(Poe2Projectiles.CellOf)], now);
                return;
            }
            int variation = SpeedVariationOf(x => c.Def.First.Stat(x), GemModifiers(c.SkillId), points.Length);
            FlyTogether(() =>
            {
                for (int k = 0; k < points.Length; k++)
                {
                    var flight = SpellContinuation(c, part).Join(volley.Launch(c.Def.EffectId));
                    flight.Central = k == (points.Length - 1) / 2;
                    flight.Clone = (byte)(InstanceSkillsPoe2.FirstDetachedClone + ((c.Release ?? 0) * points.Length + k) % 254);
                    double flies = speed * SpeedVariation(variation, c.Cast.Sequence, flight.Clone.Value, c.Cast.Caster ?? PlayerId);
                    SpellFlyCells(c, part, release.Spawn, points[k], flies, reach ?? SpellProjectileRange(c.Def, part, flies), now, flight, SeekerClone(c, k, points.Length));
                }
            });
            return;
        }
        LastRelease = null;
        if (spark)
        {
            SparkLaunch(c, part, own, round ? SparkFanAims(own, angle + Math.PI * (n - 1) / n, Math.Tau * (n - 1) / n, n) : SparkFanAims(own, angle, spread, n), now);
            return;
        }
        FlyTogether(() =>
        {
            for (int k = 0; k < n; k++)
            {
                double step = n == 1 ? 0 : spread / (n - 1), side = k == 0 ? 0 : (k % 2 == 1 ? 1 : -1) * ((k + 1) / 2) * step;
                double a = round ? angle + Math.Tau * k / n : angle + side;
                SpellFly(c, part, origin, (Math.Cos(a), Math.Sin(a)), speed, range, now, SpellContinuation(c, part).Join(volley.Launch(c.Def.EffectId)));
            }
        });
    }

    // The flights being decided: those of one launch and what comes of them (forks, chains) go on in the order of time, so that
    // of a volley, which shares its hit list (VolleyHitsPoe2), the one that is there first strikes. Each gives the time it has reached.
    private List<(double At, IEnumerator<double> Flight)>? _flights;

    private void FlyTogether(Action launch)
    {
        if (_flights is not null) { launch(); return; }
        var flights = _flights = [];
        try
        {
            launch();
            while (flights.Count > 0)
            {
                int k = 0;
                for (int j = 1; j < flights.Count; j++) if (flights[j].At < flights[k].At) k = j;
                var flight = flights[k].Flight;
                if (flight.MoveNext()) flights[k] = (flight.Current, flight);
                else flights.RemoveAt(k);
            }
        }
        finally { _flights = null; }
    }

    private void Fly(double from, IEnumerable<double> flight) => FlyTogether(() => _flights!.Add((from, flight.GetEnumerator())));

    // One projectile's flight, decided now from the monsters' estimated positions along the way: it strikes the first
    // live monster within ProjectileWidth (each once: a piercing one goes on), a wall stops it, and an explosion part
    // bursts where it stops. Ball Lightning does not strike: it discharges at the nearest target in its radius every
    // ball_lightning_base_hit_frequency_ms.
    private void SpellFly(SpellCast c, SpellPayload part, (double X, double Y) origin, (double X, double Y) dir, double speed, double range, double now,
        ProjectileContinuationPoe2? carried = null) => Fly(now, SpellFlight(c, part, origin, dir, speed, range, now, carried));

    private IEnumerable<double> SpellFlight(SpellCast c, SpellPayload part, (double X, double Y) origin, (double X, double Y) dir, double speed, double range, double now,
        ProjectileContinuationPoe2? carried)
    {
        int pulseMs = c.Def.First.Stat("ball_lightning_base_hit_frequency_ms");
        if (pulseMs > 0)
        {
            double radius = SpellRadius(c.Def.First.Radius, c);
            bool infused = c.With(InfusionPoe2.Fire);
            double slowing = infused ? c.Def.First.Stat("ball_lightning_infused_acceleration") / 100.0 : 0;
            double stands = slowing < 0 ? -1 / slowing : double.MaxValue, life = 0;
            while (life < stands && BallAlong(speed, slowing, life) < range) life += 0.01;
            var ball = new FlyingBall(t => ((int)Math.Round(origin.X + dir.X * BallAlong(speed, slowing, t - now)),
                (int)Math.Round(origin.Y + dir.Y * BallAlong(speed, slowing, t - now))), now + life);
            _balls.RemoveAll(b => now >= b.End);
            ball.Index = _balls.Count(b => ReferenceEquals(b.Cast, c.Cast));
            ball.Cast = c.Cast;
            _balls.Add(ball);
            var flight = SpellContinuation(c, part);
            double before = 0, was = 0;
            void Flown(double t, double along)       // its way since the last call
            {
                for (double d = before; d < along; d++)
                    flight.Trail.Add((now + was + (t - was) * (d - before) / (along - before), ((int)Math.Round(origin.X + dir.X * d), (int)Math.Round(origin.Y + dir.Y * d))));
                (before, was) = (along, t);
            }
            for (double t = pulseMs / 1000.0; BallAlong(speed, slowing, t) is double along && along <= range && 1 + slowing * t > 0; t += pulseMs / 1000.0)
            {
                (double X, double Y) p = (origin.X + dir.X * along, origin.Y + dir.Y * along);
                Flown(t, along);
                int flown = flight.Trail.Count;
                Schedule(now + t, at => ball.Destroyed ? [] :
                    WithFlameWall(c, flight, flown, () => BallLightningPulse(c, part, p, radius, at)));
            }
            if (infused)
            {
                Flown(life, Math.Min(range, BallAlong(speed, slowing, Math.Min(life, stands))));
                BallLightningInfused(c, ball, flight, origin, dir, speed, range, slowing, now);
            }
            if (carried is null && !infused) SpellReturn(c, part, SpellContinuation(c, part), (origin.X + dir.X * range, origin.Y + dir.Y * range), null, speed, now + range / speed);
            yield break;
        }
        var state = carried ?? SpellContinuation(c, part);
        var struck = state.Struck;
        var bolt = TrackBolt(c, origin, dir, speed, now, now + range / speed);
        if (bolt is not null) c = c with { Bolt = bolt };
        double end = range;
        bool continued = false;
        int? last = null;
        var open = ShotOpen(ProjectileCollisionRadius(c.Def));
        double untouched = NoTouchCells(ModifiersOf(c.Cast)), flownBefore = state.Flown;
        for (double along = 0; along <= range; along += FlightStep)
        {
            double t = now + along / speed, bx = origin.X + dir.X * along, by = origin.Y + dir.Y * along;
            yield return t;
            var cell = ((int)Math.Round(bx), (int)Math.Round(by));
            if (IceAt(cell, ProjectileWidth, t) is { } ice)
            {
                int steps = state.Trail.Count;
                Schedule(t, at => bolt?.Used == true ? [] : WithFlameWall(c, state, steps, () => ProjectileHitsIce(ice, c, part, at)));
                end = along;
                break;
            }
            if (along > 2 && open?.Invoke((int)Math.Floor(bx), (int)Math.Floor(by)) == false) { end = along; break; }
            state.Trail.Add((t, cell));
            state.Flown = flownBefore + along;
            if (state.Flown <= untouched) continue;
            int? hit = null;
            for (int i = 0; i < _monsters.Count && hit is null; i++)
            {
                if (!MeetsShots(i) || struck.Contains(i)) continue;
                var m = MonsterPosition(i, t);
                if ((m.X - bx) * (m.X - bx) + (m.Y - by) * (m.Y - by) <= ProjectileWidth * ProjectileWidth) hit = i;
            }
            if (hit is not int monster) continue;
            struck.Add(monster);
            state.Hits.Aimed.Remove(state);
            Provoke(monster);
            var (met, pierced, flown) = (state.HitConditions, state.PiercedEnemies, state.Trail.Count);
            Schedule(t, at => bolt?.Used == true ? [] : WithFlameWall(c, state, flown, () => WithHitConditions(met, pierced, () => c.Eye is not null ? EyeShardHit(c, part, monster, origin, at) : SpellHit(c, part, monster, origin, at, projectile: true))));
            TempestSplit(c, part, state, monster, speed, range, t);
            var step = SpellNextStep(state, monster, ((int)Math.Round(bx), (int)Math.Round(by)), t, out int? chainTo);
            if (step == ProjectileContinuationPoe2.Step.Pierce) continue;
            (end, last) = (along, monster);
            continued = SpellContinue(c, part, state, step, MonsterPosition(monster, t), dir, chainTo, speed, range - along, t);
            break;
        }
        if (!continued) state.Hits.Aimed.Remove(state);
        if (bolt is not null) bolt.End = now + end / speed;
        if (!continued && SpellReturn(c, part, state, (origin.X + dir.X * end, origin.Y + dir.Y * end), last, speed, now + end / speed)) yield break;
        if (continued || part == c.Def.Secondary || c.Def.Explosion is not { } explosion) yield break;
        (double X, double Y) stop = (origin.X + dir.X * end, origin.Y + dir.Y * end);
        var damage = BurstPart(explosion, part);
        double blast = SpellRadius(explosion.Radius, c);
        SpellBurst(c, damage, ((int)Math.Round(stop.X), (int)Math.Round(stop.Y)), blast, state, now + end / speed, bolt);
        FireballRing(c, part, ((int)Math.Round(stop.X), (int)Math.Round(stop.Y)), state, now + end / speed);
    }

    // ---- the client's projectile geometry (Poe2Projectiles) ----

    /// <summary>Whether the player's spell projectiles start, fan, step and touch as the client's do
    /// (<see cref="Poe2Projectiles"/>: the contact spawn, the fan 0x141b359d0, the cell stepper and the collision test
    /// 0x141e00b30); on by default, Game_POE2_PROJECTILE_GEOMETRY=0 keeps the earlier straight lines from the player's
    /// cell with a 4-cell width.</summary>
    public bool ProjectileGeometry { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_PROJECTILE_GEOMETRY") != "0";

    /// <summary>The last cast's release and fan points (tests, logs); null when the geometry was not used.</summary>
    internal (Poe2Projectiles.Release Release, Poe2Projectiles.Point[] Points)? LastRelease { get; private set; }

    /// <summary>Whether a projectile aimed at the player's own cell is played as the client plays it: the action's start
    /// moves its target cell by the cast's seeded draw and turns the player to it (<see cref="StartAim"/>), and the release
    /// does the same when the player stands on the target cell then (<see cref="Poe2Projectiles.Fire"/>). On by default;
    /// Game_POE2_OWN_CELL_AIM=0 keeps the earlier rule (a fixed direction, the old fan).</summary>
    public bool OwnCellAim { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_OWN_CELL_AIM") != "0";

    /// <summary>
    /// The target cell a projectile action of the player's moves to when it starts aimed at the player's own cell, or
    /// null when it does not move. The projectile action's start (0x141b17400, which every projectile action class calls
    /// first) compares the action's target cell (+0x150) with the caster's (+0x444, or +0x158 with +0x142 bit 13); when
    /// they are the same and the skill is not projectiles_rain (vtable +0x810, 0x141b16960: stat 0x2668), it draws the
    /// same seeded angle as the release's (<see cref="Poe2Projectiles.OwnCellAim"/>, here x − trunc(sin θ × −60), y +
    /// trunc(cos θ × 60), 0x141b17548-0x141b17593) and stores the cell (0x141988600). The start then turns the player to
    /// that cell (0x141a4a500 → 0x14197d540 with +0x150, 0x141a4a7f2), so the cast leaves that way: a Spark cast at the
    /// player's own feet flies about 60 cells off in the direction the seed picks, always the same one for one player.
    /// </summary>
    private (int X, int Y)? StartAim(SkillCastPoe2 cast, bool rain) =>
        OwnCellAim && ProjectileGeometry && !rain && cast.Monster is null && cast.AimCell == cast.From
            ? Poe2Projectiles.OwnCellAim(cast.From, ReleaseSeed(cast.Sequence)) : null;

    // The release of a projectile spell cast from `own` at `aim` (cells): the caster turned to the aim at the start
    // (0x141de9a10), the contact of the clip the client plays is turned with it, and Poe2Projectiles.Fire places the spawn
    // and the target. When the player stands on the aimed cell at the release, the facing is the start's (from the use's
    // cell to its aim) and Fire moves the aim by the cast's seed (OwnCellAim off: null, the earlier rule). The spawn is
    // walked out from the player's cell (walls stop it) and, for a skill that checks for targets between, pulled back onto
    // the nearest live monster in the corridor to the hand (Poe2Projectiles.Between). Null (the earlier rule) for
    // use_scaled_contact_offset (Glacial Lance's), not ported.
    private Poe2Projectiles.Release? ProjectileRelease(SpellCast c, SpellPayload part, (int X, int Y) own, (int X, int Y) aim, double now)
    {
        float facing = Poe2Projectiles.Facing(own, aim) ?? Poe2Projectiles.Facing(c.Cast.From, c.Cast.AimCell) ?? 0f;
        var first = c.Def.First;
        bool F(string flag) => part.Has(flag) || first.Has(flag);
        if (F("use_scaled_contact_offset")) return null;
        var row = Poe2Spells.ProjectileRows.GetValueOrDefault(c.Def.EffectId);
        var stats = ReleaseStatsOf(F, first.Stat("projectile_firing_forward_distance_override"),
            first.Stat("minimum_projectile_target_distance_+"), row?.CandidateRadius, c.Def.EffectId);
        string effect = c.Cast.Effect?.Id ?? c.Def.EffectId;
        var contact = PlayerContactAt(effect, c.Cast.Seconds);
        if (contact is null && (stats.ContactPosition || stats.ContactDirection))
            Poe2AnimationClips.NoteGap($"player {ClassRow.ObjectType} {effect} contact position",
                "player-clips.json has no contactAt for the clip (regenerate it with scripts/re/poe2/player_clips.py): the projectiles start 30 units ahead of the player's cell");
        return Poe2Projectiles.Fire(own, aim, contact, facing, stats, OwnCellAim ? ReleaseSeed(c.Cast.Sequence) : null, ShotOpen(),
            stats.CheckTargetsBetween ? ProjectileCandidates(now) : null);
    }

    /// <summary>The seed of a release of the player's (<see cref="Poe2Projectiles.FireSeed"/>): its 0x1c8's
    /// sequence, the cast itself (clone index 0, no hits yet, no repeats: spell_repeat_count is not in our records) and the
    /// player's object id.</summary>
    private Poe2Projectiles.FireSeed ReleaseSeed(ushort sequence, uint? caster = null) => new(sequence, 0, 0, 0, caster ?? PlayerId);

    // The release flags of a skill (its stat sets' flags through `has`): the corridor check needs the Projectiles row's
    // CollisionCandidateRadius, which only the rows known by name give; without one it is skipped and the gap logged.
    private static Poe2Projectiles.ReleaseStats ReleaseStatsOf(Func<string, bool> has, int forwardOverride, int minimumBonus,
        int? candidateRadius, string effectId)
    {
        bool between = has("check_for_targets_between_initiator_and_projectile_source");
        if (between && candidateRadius is null)
        {
            Poe2AnimationClips.NoteGap($"projectile row of {effectId}",
                "its Projectiles row is not known (Poe2Spells.ProjectileRows): no CollisionCandidateRadius, so a monster between the player and the hand is not checked");
            between = false;
        }
        return new(has("projectile_uses_contact_position"), has("projectile_uses_contact_direction"),
            has("maintain_projectile_direction_when_using_contact_position"), has("projectiles_not_offset"),
            forwardOverride, minimumBonus, between, candidateRadius ?? 0, has("projectile_cannot_fire_backwards"));
    }

    // The live monsters a release's corridor may find: their cells at `now` and their targeting size
    // (Poe2ClientReach.Body.Monster).
    private List<Poe2Projectiles.Candidate> ProjectileCandidates(double now)
    {
        var list = new List<Poe2Projectiles.Candidate>();
        for (int i = 0; i < _monsters.Count; i++)
            if (MeetsShots(i))
                list.Add(new(i, MonsterCell(i, now), MonsterBody(i).TargetingSize));
        return list;
    }

    // The fan's values of a spell: its stats and its Projectiles row's UseTargetLocation.
    private static Poe2Projectiles.FanStats FanStatsOf(SpellDef def, SpellPayload part)
    {
        var first = def.First;
        int S(string stat) => part.Stats.ContainsKey(stat) ? part.Stat(stat) : first.Stat(stat);
        return new(S("total_projectile_spread_angle_override"), S("multiple_projectiles_projectile_spread_+%"),
            S("fixed_projectile_spread"), part.Has("projectile_remove_default_spread") || first.Has("projectile_remove_default_spread"),
            S("minimum_per_projectile_spread_angle_degrees"),
            Poe2Spells.ProjectileRows.TryGetValue(def.EffectId, out var row) && row.UseTargetLocation,
            part.Has("reverse_projectile_spread") || first.Has("reverse_projectile_spread"));
    }

    // The collision radius of a spell's projectile: its Projectiles row's CollisionRadius when the row is known.
    private static int ProjectileCollisionRadius(SpellDef def) =>
        Poe2Spells.ProjectileRows.TryGetValue(def.EffectId, out var row) ? row.CollisionRadius : Poe2Spells.BaseProjectileCollisionRadius;

    /// <summary>Whether a projectile of collision radius <paramref name="collisionRadius"/> entering
    /// <paramref name="cell"/> at <paramref name="t"/> touches the i-th monster (its cell then and its
    /// body, <see cref="Poe2Projectiles.Touches"/>).</summary>
    private bool ProjectileTouches(int i, (int X, int Y) cell, int collisionRadius, double t) =>
        Poe2Projectiles.Touches(cell, collisionRadius, MonsterCell(i, t), MonsterBody(i).Size);

    // One projectile from `spawn` towards `point` (world units) for `range` cells: it steps into each cell of its line
    // (Poe2Projectiles.LineCells), the k-th at k / steps of its flight; a cell the walk map blocks stops it before it
    // enters (the move's terrain test comes first, 0x141dea88c); else the first live monster it touches there is struck
    // (each once: a piercing one goes on). An explosion part bursts where it stops; Ball Lightning pulses as before.
    private void SpellFlyCells(SpellCast c, SpellPayload part, Poe2Projectiles.Point spawn, Poe2Projectiles.Point point,
        double speed, double range, double now, ProjectileContinuationPoe2? carried = null, byte? seeker = null, bool made = true) => Fly(now, SpellCellFlight(c, part, spawn, point, speed, range, now, carried, seeker, made));

    private IEnumerable<double> SpellCellFlight(SpellCast c, SpellPayload part, Poe2Projectiles.Point spawn, Poe2Projectiles.Point point,
        double speed, double range, double now, ProjectileContinuationPoe2? carried, byte? seeker, bool made)
    {
        var start = Poe2Projectiles.CellOf(spawn);
        var u = (point - spawn).Unit();
        TraceShot(c.Def.EffectId, start.X, start.Y, u.X, u.Y, speed, 0);
        if (c.Def.First.Stat("ball_lightning_base_hit_frequency_ms") > 0)
        {
            SpellFly(c, part, (start.X, start.Y), (u.X, u.Y), speed, range, now, carried);
            yield break;
        }
        var dest = Poe2Projectiles.CellOf(spawn + u.Scale((float)(range * UnitsPerCell)));
        var cells = Poe2Projectiles.LineCells(start, dest);
        double total = speed > 0 ? Math.Sqrt(Math.Pow(dest.X - start.X, 2) + Math.Pow(dest.Y - start.Y, 2)) / speed : 0;
        double per = cells.Count > 0 ? total / cells.Count : 0;
        int radius = ProjectileCollisionRadius(c.Def);
        var state = carried ?? SpellContinuation(c, part);
        var struck = state.Struck;
        var stop = start;
        double end = 0;
        bool continued = false;
        int? last = null;
        var bolt = TrackBolt(c, (start.X, start.Y), (u.X, u.Y), speed, now, now + total);
        if (bolt is not null) c = c with { Bolt = bolt };
        var open = ShotOpen(radius);
        double untouched = NoTouchCells(ModifiersOf(c.Cast)), flown = state.Flown;   // the way before a chain or a fork counts (+0x560, 0x141d021ce)
        var way = seeker is byte clone && speed > 0 ? SeekingCells(c, state, clone, spawn, u, speed, range, now) : cells.Select((cell, k) => (cell, (k + 1) * per));
        // Who holds the cell it is made in is struck as it leaves (Poe2Projectiles.StartTouches); a chain's or a return's leg asks nothing there.
        if (made) way = way.Prepend((start, 0.0));
        double before = 0;
        foreach (var (cell, after) in way)
        {
            bool starts = made;
            made = false;
            int size = starts ? Poe2Projectiles.StartRadius : radius;
            double t = now + after;
            yield return t;
            state.Flown = flown + Distance(stop, start);
            if (IceAt(cell, size, t) is { } ice)
            {
                int trailLength = state.Trail.Count;
                Schedule(t, at => bolt?.Used == true ? [] :
                    WithFlameWall(c, state, trailLength, () => ProjectileHitsIce(ice, c, part, at)));
                end = after;
                break;
            }
            if (PustuleMet(cell, size, state.Hits.Objects) is { } pustule)
            {
                state.Hits.Objects.Add(pustule);
                Schedule(t, at => { if (bolt?.Used != true) PoisonObjectsBySpell(c, part, [pustule], at); return []; });
                var step = state.Next(false);
                if (step != ProjectileContinuationPoe2.Step.Pierce)
                {
                    end = after;
                    continued = SpellContinue(c, part, state, step, (pustule.Cell.X, pustule.Cell.Y), (u.X, u.Y), null, speed, range - after * speed, t);
                    break;
                }
            }
            if (!starts && open?.Invoke(cell.X, cell.Y) == false)
            {
                end = before;
                if (state.TerrainChainsLeft > 0 && ChainCandidate(state, stop, stop, t) is int off)
                {
                    state.ChainAtWall();
                    continued = SpellContinue(c, part, state, ProjectileContinuationPoe2.Step.Chain, (stop.X, stop.Y), (u.X, u.Y), off, speed, range - end * speed, now + end);
                }
                break;
            }
            if (!starts) state.Trail.Add((t, cell));
            int? hit = null;
            bool touches = untouched < 0 || flown + Distance(stop, start) > untouched;
            for (int i = 0; touches && i < _monsters.Count && hit is null; i++)
                if (MeetsShots(i) && !struck.Contains(i) && ProjectileTouches(i, cell, size, t)) hit = i;
            if (hit is int monster)
            {
                struck.Add(monster);
                state.Hits.Aimed.Remove(state);
                Provoke(monster);
                (double X, double Y) from = (spawn.X * Poe2Projectiles.CellsPerUnit, spawn.Y * Poe2Projectiles.CellsPerUnit);
                var (met, pierced, steps) = (state.HitConditions, state.PiercedEnemies, state.Trail.Count);
                Schedule(t, at => bolt?.Used == true ? [] : WithFlameWall(c, state, steps, () => WithHitConditions(met, pierced, () => c.Def.EffectId == "FrostDartsPlayer" ? FrostDartHit(c, part, monster, from, at)
                    : c.Eye is not null ? EyeShardHit(c, part, monster, from, at)
                    : SpellHit(c, part, monster, from, at, projectile: true))));
                TempestSplit(c, part, state, monster, speed, range, t);
                // The touch is tested before the move into the cell: a projectile that stops stays where it was; one
                // that pierces goes on, one that forks or chains makes its new flights from the monster struck.
                var step = SpellNextStep(state, monster, stop, t, out int? chainTo);
                if (step != ProjectileContinuationPoe2.Step.Pierce)
                {
                    (end, last) = (after, monster);
                    var m = MonsterCell(monster, t);
                    continued = SpellContinue(c, part, state, step, (m.X, m.Y), (u.X, u.Y), chainTo, speed, range - after * speed, t);
                    break;
                }
            }
            (stop, end) = (cell, after);
            before = after;
        }
        if (bolt is not null) bolt.End = now + end;
        if (!continued) state.Hits.Aimed.Remove(state);
        if (!continued && SpellReturn(c, part, state, (stop.X, stop.Y), last, speed, now + end)) continued = true;
        if (state.Central && _bountied.ContainsKey(c.SkillId))
            Schedule(now + end, t => SoaringTrail(c.SkillId, (start.X, start.Y), (stop.X, stop.Y), t));
        if (continued || part == c.Def.Secondary || c.Def.Explosion is not { } explosion) yield break;
        var damage = BurstPart(explosion, part);
        double blast = c.Blast ?? SpellRadius(explosion.Radius, c);
        SpellBurst(c, damage, stop, blast, state, now + end, bolt);
        FireballRing(c, part, stop, state, now + end);
    }

    // Where a projectile would end, it goes back to where the player is then (ProjectileContinuationPoe2.Returns); false when it ends here.
    private bool SpellReturn(SpellCast c, SpellPayload part, ProjectileContinuationPoe2 state, (double X, double Y) at, int? on, double speed, double when)
    {
        if (!state.TurnBack(on)) return false;
        Schedule(when, t =>
        {
            if (c.Bolt?.Used == true) return [];
            var home = Walk.Cell(t);
            double dx = home.X - at.X, dy = home.Y - at.Y, length = Math.Sqrt(dx * dx + dy * dy);
            SpellFlyFrom(c, part, at, length < 1 ? (1, 0) : (dx / length, dy / length), speed, length < 1 ? 0 : length, t, state, made: false);
            return [];
        });
        return true;
    }

    // What a projectile's explosion deals: its own damage, or the projectile's where its set has none (Fireball, Firebolt), as the damage of
    // an area then (its own is_area_damage).
    private static SpellPayload BurstPart(SpellPayload explosion, SpellPayload part) =>
        explosion.Hit.Count > 0 ? explosion : part with { Flags = part.Flags.Concat(explosion.Flags).ToHashSet(StringComparer.Ordinal) };

    // A projectile's explosion where it stops: its hits meet what the projectile has done, as its own strike does (forked,
    // chained, pierced).
    private void SpellBurst(SpellCast c, SpellPayload part, (int X, int Y) centre, double radius, ProjectileContinuationPoe2 state, double at, FlyingBolt? bolt = null)
    {
        var (met, pierced, flown) = (state.HitConditions, state.PiercedEnemies, state.Trail.Count);
        Schedule(at, x => bolt?.Used == true ? [] : WithFlameWall(c, state, flown, () => WithHitConditions(met, pierced, () => SpellHitArea(c, part, centre, radius, x, projectile: true))));
    }

    // ---- projectile continuation: pierce, fork, chain (ProjectileContinuationPoe2) ----

    // A spell projectile's budgets: its part's stats and flags with the cast's supports.
    private ProjectileContinuationPoe2 SpellContinuation(SpellCast c, SpellPayload part) =>
        ProjectileContinuationPoe2.Of(ModifiersOf(c.Cast), n => part.Stat(n) + SpellProjectileStat(n) + (n == ProjectileContinuationPoe2.ForkChance ? S(PassiveStatBag(), n) : 0)
            + (n == "number_of_additional_forks_base" ? ForksAfterMelee(observationTime) : 0)
            + (n == "number_of_chains" && Poe2ProjectileCount.ChainsOnceMore(GemModifiers(c.SkillId).Stat(Poe2ProjectileCount.ChainChance), c.Cast.Sequence, PlayerId) ? 1 : 0),
            n => part.Has(n) || SpellProjectileFlag(n), () => _random.Next(100), TerrainRoll(c.Cast.Sequence), Gamble(c.Cast.Sequence),
            forkRoll: () => ProjectileContinuationPoe2.ForkRoll(c.Cast.Sequence, PlayerId));

    // Ricochet's chance: the client draws 0 to 100 with the action's sequence, once for all its projectiles (0x141d01640).
    private Func<int> Gamble(uint sequence) => () => (int)new Poe2TinyMt(sequence, 0, PlayerId, 0, 0, 999, 0, 0).Below(300);   // the seed's sixth word: 0x141cf382e
    private Func<int> TerrainRoll(uint sequence) => () => (int)new Poe2TinyMt(sequence, 0, PlayerId, 0, 0, 0, 0, 0).Below(101);

    /// <summary>The stats of a projectile skill's supports that its client action reads from the record.</summary>
    internal static readonly (string Stat, uint Key)[] SupportFlightStats100 =
    [
        ("spell_skill_%_chance_to_fire_8_additional_projectiles_in_nova", 0x4e38u), (AvoidedWithin, 0x2f23u), ("random_projectile_direction", 0x322du),
        ("flamepierce_pierce_one_ignited_enemy", 0x720fu), ("flamepierce_minimum_added_fire_damage_if_pierced_ignited_enemy", 0x7210u), ("flamepierce_maximum_added_fire_damage_if_pierced_ignited_enemy", 0x7211u),
        ("freezefork_fork_once_on_hitting_frozen_enemy", 0x7212u), ("freezefork_minimum_added_cold_damage_if_forked_from_frozen_enemy", 0x7213u),
        ("freezefork_maximum_added_cold_damage_if_forked_from_frozen_enemy", 0x7214u), (ShardChance, 0x59aau),
    ];

    private const string AvoidedWithin = "enemies_within_x_units_avoid_your_projectiles";

    // Phasing: "cannot collide with targets until they have travelled at least {0} metre": the client compares the cells between
    // where the projectile is, before the step, and where it started with the stat (0x141cfaedd, 0x141d02180).
    private static double NoTouchCells(SkillModifiers? m) => m?.Stat(AvoidedWithin) is > 0 and var units ? units : -1;

    // The continuation conditions a projectile's hit meets (forked, chained, pierced: ProjectileContinuationPoe2.
    // HitConditions), for the supports' conditional "more" (ConditionalDamage) while the hit runs.
    private IReadOnlySet<string>? _hitConditions;
    private int _hitPierced;   // the enemies the projectile has pierced before (Pierce III)

    private IEnumerable<byte[]> WithHitConditions(IReadOnlySet<string> met, int pierced, Func<IEnumerable<byte[]>> hit)
    {
        if (met.Count == 0) return hit();
        var outer = (_hitConditions, _hitPierced);
        (_hitConditions, _hitPierced) = (met, pierced);
        try { return [.. hit()]; }
        finally { (_hitConditions, _hitPierced) = outer; }
    }

    // What a projectile does after striking the monster at time t; the chain's target when it chains.
    private ProjectileContinuationPoe2.Step SpellNextStep(ProjectileContinuationPoe2 state, int monster, (int X, int Y) at, double t, out int? chainTo)
    {
        chainTo = state.ChainsLeft > 0 ? ChainCandidate(state, MonsterCell(monster, t), at, t, monster) : null;
        return PiercesBroken(state, monster, t) ? ProjectileContinuationPoe2.Step.Pierce : AlwaysPierces(monster, t) ? state.PierceFreely() : state.Next(chainTo is not null, ignited: HasBuff(MonsterId(monster), "ignited", t), frozen: IsMonsterFrozen(monster, t));
    }

    /// <summary>Whom a projectile at <paramref name="at"/> chains to (<c>0x141d02a10</c>): the nearest to it of the live monsters
    /// within the chaining distance of <paramref name="from"/>, their targeting size added (<c>0x141d16260</c>), with a free line to it (<see cref="ChainLines"/>), never the one it
    /// <paramref name="leaves"/>. One already struck only when there is no other (<c>0x141d02d13</c>), and never with
    /// cannot_chain_to_previous_targets (<c>0x141d03086</c>): the projectile turns to it, but does not touch it again.
    /// Which of two equally near the client meets first is not read; here the one placed first.</summary>
    private int? ChainCandidate(ProjectileContinuationPoe2 state, (int X, int Y) from, (int X, int Y) at, double t, int? leaves = null)
    {
        var candidates = new List<int>();
        for (int i = 0; i < _monsters.Count; i++)
            if (MeetsShots(i) && i != leaves && !(state.NoReturn && state.Struck.Contains(i)) && Distance(MonsterCell(i, t), from) <= state.ChainRangeCells
                + MonsterBody(i).TargetingSize && ChainLineClear(from, MonsterCell(i, t))) candidates.Add(i);
        if (candidates.Where(i => !state.Struck.Contains(i)).ToList() is { Count: > 0 } fresh) candidates = fresh;
        // Not whom another of the volley is chaining to, while there is someone else (0x141d02d90).
        if (candidates.Where(i => !state.Hits.Aimed.Any(a => a.Value == i && a.Key != state)).ToList() is { Count: > 0 } free) candidates = free;
        return candidates.Count == 0 ? null : candidates.MinBy(i => MonsterCell(i, t) is var m ? (m.X - at.X) * (m.X - at.X) + (m.Y - at.Y) * (m.Y - at.Y) : 0);
    }

    internal delegate void RedirectSpark((double X, double Y) way, ProjectileContinuationPoe2 child, double directedDistance, bool made);

    // A fork's or chain's new flights from `at` (cells) at time t with the range left; false when it stops.
    private bool SpellContinue(SpellCast c, SpellPayload part, ProjectileContinuationPoe2 state, ProjectileContinuationPoe2.Step step,
        (double X, double Y) at, (double X, double Y) dir, int? chainTo, double speed, double rangeLeft, double t, RedirectSpark? redirect = null)
    {
        if (step == ProjectileContinuationPoe2.Step.Stop || rangeLeft <= 1) return false;
        void Launch((double X, double Y) way, ProjectileContinuationPoe2 child, double? chainDistance = null)
        {
            if (redirect is not null) redirect(way, child, chainDistance ?? 0, made: chainDistance is null);
            else SpellFlyFrom(c, part, at, way, speed, rangeLeft, t, child, made: chainDistance is null);
        }
        if (step == ProjectileContinuationPoe2.Step.Fork)
        {
            foreach (var d in ProjectileContinuationPoe2.ForkDirections(dir, state.ForkSpread, state.ForkCount)) Launch(d, state.Child());
            return true;
        }
        if (step == ProjectileContinuationPoe2.Step.Split)
        {
            foreach (var d in SplitDirections(at, state, t)) Launch(d, state.SplitChild());
            return true;
        }
        if (chainTo is not int target) return false;
        var to = MonsterPosition(target, t);
        double dx = to.X - at.X, dy = to.Y - at.Y, length = Math.Sqrt(dx * dx + dy * dy);
        if (length < 1e-9) return false;
        state.Hits.Aimed[state] = target;
        Launch((dx / length, dy / length), state, length);
        return true;
    }

    // A continuing flight from a cell: the client's cell stepping with ProjectileGeometry, else the straight line.
    private void SpellFlyFrom(SpellCast c, SpellPayload part, (double X, double Y) at, (double X, double Y) dir, double speed, double range,
        double t, ProjectileContinuationPoe2 state, bool made = true)
    {
        if (!ProjectileGeometry)
        {
            SpellFly(c, part, at, dir, speed, range, t, state);
            return;
        }
        float k = 1 / Poe2Projectiles.CellsPerUnit;
        var spawn = new Poe2Projectiles.Point((float)((Math.Floor(at.X) + 0.5) * k), (float)((Math.Floor(at.Y) + 0.5) * k));
        var point = new Poe2Projectiles.Point(spawn.X + (float)(dir.X * 100), spawn.Y + (float)(dir.Y * 100));
        SpellFlyCells(c, part, spawn, point, speed, range, t, state, made: made);
    }

    // ---- Spark: the client's own wandering paths ----

    /// <summary>Whether Spark's sparks fly the client's paths (<see cref="Poe2SparkPath"/>: same seed, same legs, same
    /// end) instead of a straight line; on by default, Game_POE2_SPARK_PATHS=0 flies them straight as before.</summary>
    public bool SparkPaths { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_SPARK_PATHS") != "0";

    /// <summary>How far along each spark's fan direction the aim point lies (cells): 150 world units (the default fan
    /// 0x141b359d0, 0x141b35ae0, when the action's +0xa88 and reverse_projectile_spread are both off). Only its
    /// direction reaches the spark (0x141bdd8b6), rounded to whole cells as the client's is.</summary>
    public const double SparkAimCells = 150 / UnitsPerCell;

    /// <summary>The sparks the last cast flew (tests, logs): their seeds and flights.</summary>
    internal IReadOnlyList<(Poe2SparkPath.Seed Seed, Poe2SparkPath.Flight Flight)> LastSparks { get; private set; } = [];

    // The earlier fan of sparks (ProjectileGeometry off, or a release not ported): SparkSpreadDegrees round the aim, each
    // aimed SparkAimCells out.
    private static (int X, int Y)[] SparkFanAims((int X, int Y) from, double angle, double spread, int n) =>
        [.. Enumerable.Range(0, n).Select(k =>
        {
            double a = angle + (n == 1 ? 0 : (k - (n - 1) / 2.0) * spread / (n - 1));
            return (from.X + (int)Math.Round(Math.Cos(a) * SparkAimCells), from.Y + (int)Math.Round(Math.Sin(a) * SparkAimCells));
        })];

    // The sparks of a cast, in the client's firing order (0x141b35bd0: left to right over the fan, the clone indices 2, 3,
    // … from the cast's counter, 0x141b2bbbc). Each flies its own path from the spawn cell towards its aim cell
    // (Poe2SparkPath.Fly): with ProjectileGeometry, the client's contact spawn and fan points (Poe2Projectiles).
    private void SparkLaunch(SpellCast c, SpellPayload part, (int X, int Y) from, (int X, int Y)[] aims, double now)
    {
        int n = aims.Length;
        var first = c.Def.First;
        var stats = new Poe2SparkPath.Stats(
            DurationMs: part.DurationMs > 0 ? part.DurationMs : first.DurationMs,
            PathingWidthBounds: first.Stat("spark_pathing_width_bounds"),
            RandomDurationPercent: first.Stat("spark_random_duration_%"),
            AlternateSideChancePercent: first.Stat("spark_chance_to_force_alternate_angle_side_%"),
            AbsoluteAngleOverrideDegrees: first.Stat("spark_projectile_absolute_angle_override_deg"));
        double clearMs = first.Stat("spark_min_time_between_target_clearing_ms");
        float speed = (float)(SpellProjectileSpeed(c) * UnitsPerCell);
        var flown = new List<(Poe2SparkPath.Seed, Poe2SparkPath.Flight)>();
        var sparks = new List<(Poe2SparkPath.Flight, ProjectileContinuationPoe2)>();
        var volley = new VolleyHitsPoe2();
        Dictionary<IceSegment, long>? struckIce = _iceWall.Count > 0 ? new() : null;
        // Dynamic ice is tested at flight time, not as static terrain when tracing each leg.
        var terrain = ShotGrid is null && _openGround is not null ? _openGround : ShotOpen(ProjectileCollisionRadius(c.Def));
        for (int k = 0; k < n; k++)
        {
            var seed = new Poe2SparkPath.Seed(c.Cast.Sequence, (byte)(2 + k), c.Release.HasValue ? c.RepeatsLeft : 0, PlayerId);
            var flight = Poe2SparkPath.Fly(seed, from, aims[k], speed, stats, terrain);
            flown.Add((seed, flight));
            double x = aims[k].X - from.X, y = aims[k].Y - from.Y, far = Math.Max(1e-6, Math.Sqrt(x * x + y * y));
            TraceShot(c.Def.EffectId, from.X, from.Y, x / far, y / far, SpellProjectileSpeed(c), 0);      // the way it leaves by; it turns on its path
            var state = SpellContinuation(c, part);
            if (ProjectileGeometry)
            {
                state.Share(volley);   // Spark's own per-window hit limit also applies to its continuations.
                sparks.Add((flight, state));
            }
            else SparkFly(c, part, flight, clearMs > 0 ? clearMs / 1000 : double.PositiveInfinity, state, now, struckIce);
        }
        if (sparks.Count > 0) Fly(now, SparksFlyCells(c, part, sparks,
            new SparkVolley(from, clearMs > 0 ? clearMs / 1000 : double.PositiveInfinity, now, terrain, struckIce)));
        LastSparks = flown;
    }

    // One spark along its legs without ProjectileGeometry (else SparksFlyCells): it strikes the first live monster it touches
    // (within ProjectileWidth of where it is); a piercing one goes
    // on; its own hit list forgets the monsters it struck every spark_min_time_between_target_clearing_ms since its spawn
    // (build 27491293, 0x141f48667: +0x7d4), so a spark that goes on can strike a monster again in a later window. An explosion part
    // bursts where it stops.
    private void SparkFly(SpellCast c, SpellPayload part, Poe2SparkPath.Flight flight, double clearSeconds, ProjectileContinuationPoe2 state, double now,
        Dictionary<IceSegment, long>? struckIce)
    {
        double cellsPerSecond = SpellProjectileSpeed(c);
        double step = cellsPerSecond > 0 ? FlightStep / cellsPerSecond : 0.01;
        var struck = state.Struck;
        long activeWindow = 0;
        double untouched = NoTouchCells(ModifiersOf(c.Cast));
        double end = flight.End;
        int? last = null;
        for (double t = 0; t <= end; t += step)
        {
            long window = double.IsInfinity(clearSeconds) ? 0 : (long)(t / clearSeconds);
            var (bx, by) = Poe2SparkPath.At(flight, t);
            double at = now + t;
            var cell = ((int)Math.Round(bx), (int)Math.Round(by));
            if (struckIce is not null && SparkMeetsIce(c, part, state, cell, ProjectileWidth, at, struckIce, window))
            {
                end = t;
                break;
            }
            state.Trail.Add((at, cell));
            if (window != activeWindow) { struck.Clear(); activeWindow = window; }
            state.Flown = flight.Legs.Count > 0 ? Distance(flight.Legs[0].From, cell) : 0;
            if (state.Flown <= untouched) continue;
            int? hit = null;
            for (int i = 0; i < _monsters.Count && hit is null; i++)
            {
                if (!MeetsShots(i) || struck.Contains(i)) continue;
                var m = MonsterPosition(i, at);
                if ((m.X - bx) * (m.X - bx) + (m.Y - by) * (m.Y - by) <= ProjectileWidth * ProjectileWidth) hit = i;
            }
            if (hit is not int monster) continue;
            struck.Add(monster);
            Provoke(monster);
            var point = (bx, by);
            var (met, pierced, flown) = (state.HitConditions, state.PiercedEnemies, state.Trail.Count);
            Schedule(at, x => WithFlameWall(c, state, flown, () => WithHitConditions(met, pierced, () => SpellHit(c, part, monster, point, x, projectile: true))));
            if (SparkPierces(c, part, state, flight, monster, cell, t, at, out bool continued)) continue;
            if (continued) return;
            (end, last) = (t, monster);
            break;
        }
        var turned = Poe2SparkPath.At(flight, end);
        if (SpellReturn(c, part, state, turned, last, cellsPerSecond, now + end)) return;
        if (c.Def.Explosion is not { } explosion) return;
        var stop = Poe2SparkPath.At(flight, end);
        var damage = BurstPart(explosion, part);
        double blast = SpellRadius(explosion.Radius, c);
        SpellBurst(c, damage, ((int)Math.Round(stop.X), (int)Math.Round(stop.Y)), blast, state, now + end);
    }

    // All the branches of a volley share its launch clock, hit resets and crystal contacts.
    private sealed record SparkVolley((int X, int Y) Origin, double ClearSeconds, double Launched,
        Func<int, int, bool>? Terrain, Dictionary<IceSegment, long>? StruckIce)
    {
        public long Window;
    }

    // A pierce keeps the seeded path. Redirect just the remaining legs on a fork, split or chain.
    // The legacy mode without cell geometry keeps its straight continuation.
    private bool SparkPierces(SpellCast c, SpellPayload part, ProjectileContinuationPoe2 state, Poe2SparkPath.Flight flight,
        int monster, (int X, int Y) cell, double elapsed, double at, out bool continued, SparkVolley? volley = null)
    {
        double speed = SpellProjectileSpeed(c), remaining = Math.Max(0, flight.Duration - elapsed) * speed;
        void Redirect((double X, double Y) way, ProjectileContinuationPoe2 child, double directedDistance, bool made)
        {
            // As on launch, Spark's shared cooldown is independent of the generic volley switch.
            child.Share(state.Hits);
            var path = Poe2SparkPath.Redirect(flight, elapsed, volley!.Origin, MonsterCell(monster, at),
                way, directedDistance, volley.Terrain);
            Fly(at, SparksFlyCells(c, part, [(path, child)], volley, made));
        }
        RedirectSpark? redirect = volley is null ? null : Redirect;
        TempestSplit(c, part, state, monster, speed, remaining, at, redirect);
        var step = SpellNextStep(state, monster, cell, at, out int? chainTo);
        continued = false;
        if (step == ProjectileContinuationPoe2.Step.Pierce) return true;
        if (step == ProjectileContinuationPoe2.Step.Stop) return false;
        var leg = flight.Legs.FirstOrDefault(l => l.End >= elapsed);
        var dir = ((double)leg.To.X - leg.From.X, (double)leg.To.Y - leg.From.Y);
        continued = SpellContinue(c, part, state, step, MonsterPosition(monster, at), dir, chainTo, speed, remaining, at, redirect);
        return false;
    }

    // The sparks of one cast, their legs stepped as the client's move does (Poe2Projectiles.LineCells, the k-th cell of a leg at
    // k / steps of it), all of them in the order of time: each cell is tested against the monsters there then with the spark's
    // collision radius (Spark's Projectiles row: 1) before it is entered. They share the list of whom they struck, cleared every
    // spark_min_time_between_target_clearing_ms: "Projectiles fired at the same time can Hit the same target no more than once per
    // second"; one that meets a monster struck in this window flies on through it.
    private IEnumerable<double> SparksFlyCells(SpellCast c, SpellPayload part, List<(Poe2SparkPath.Flight Flight, ProjectileContinuationPoe2 State)> sparks,
        SparkVolley volley, bool made = true)
    {
        int radius = ProjectileCollisionRadius(c.Def);
        double now = volley.Launched;
        var flownBefore = sparks.Select(s => s.State.Flown).ToArray();
        var steps = new List<(double At, int Spark, (int X, int Y) Cell)>();
        var stops = new ((int X, int Y) Cell, double At, int? On)?[sparks.Count];
        var last = new (int X, int Y)[sparks.Count];
        for (int n = 0; n < sparks.Count; n++)
        {
            var flight = sparks[n].Flight;
            last[n] = flight.Legs.Count > 0 ? flight.Legs[0].From : default;
            if (made && flight.Legs.Count > 0) steps.Add((flight.Legs[0].Start, n, last[n]));   // the cell it is made in (Poe2Projectiles.StartTouches)
            foreach (var leg in flight.Legs)
            {
                var cells = Poe2Projectiles.LineCells(leg.From, leg.To);
                double per = cells.Count > 0 ? (leg.End - leg.Start) / cells.Count : 0;
                for (int k = 0; k < cells.Count && leg.Start + (k + 1) * per is var t && t <= flight.End; k++) steps.Add((t, n, cells[k]));
            }
        }
        var struck = sparks[0].State.Struck;
        double untouched = NoTouchCells(ModifiersOf(c.Cast));
        var continued = new bool[sparks.Count];
        var left = new HashSet<int>();
        foreach (var (t, n, cell) in steps.OrderBy(x => x.At))   // a stable sort: a spark's own steps stay in order
        {
            double at = now + t;
            yield return at;   // interleave chain and fork flights with the other sparks in this volley
            long window = (long)(t / volley.ClearSeconds);
            if (window != volley.Window) { struck.Clear(); volley.Window = window; }
            if (stops[n] is not null) continue;
            bool starts = made && left.Add(n);
            if (volley.StruckIce is { } struckIce && SparkMeetsIce(c, part, sparks[n].State, cell,
                starts ? Poe2Projectiles.StartRadius : radius, at, struckIce, window))
            {
                stops[n] = (last[n], t, null);
                continue;
            }
            var state = sparks[n].State;
            if (!starts) state.Trail.Add((at, cell));
            state.Flown = flownBefore[n] + Distance(sparks[n].Flight.Legs[0].From, last[n]);
            if (state.Flown <= untouched) { last[n] = cell; continue; }
            int? hit = null;
            for (int i = 0; i < _monsters.Count && hit is null; i++)
                if (MeetsShots(i) && !struck.Contains(i) && ProjectileTouches(i, cell, starts ? Poe2Projectiles.StartRadius : radius, at)) hit = i;
            if (hit is int monster)
            {
                struck.Add(monster);
                state.Hits.Aimed.Remove(state);
                Provoke(monster);
                (double X, double Y) point = (last[n].X, last[n].Y);
                var (met, pierced, flown) = (state.HitConditions, state.PiercedEnemies, state.Trail.Count);
                Schedule(at, x => WithFlameWall(c, state, flown, () => WithHitConditions(met, pierced, () => SpellHit(c, part, monster, point, x, projectile: true))));
                if (!SparkPierces(c, part, state, sparks[n].Flight, monster, last[n], t, at, out continued[n], volley))
                {
                    stops[n] = (last[n], t, monster);
                    continue;
                }
            }
            last[n] = cell;
        }
        for (int n = 0; n < sparks.Count; n++)
        {
            if (continued[n]) continue;
            sparks[n].State.Hits.Aimed.Remove(sparks[n].State);
            var ((x, y), at) = stops[n] is { } s ? (s.Cell, s.At) : (last[n], sparks[n].Flight.End);
            SpellReturn(c, part, sparks[n].State, (x, y), stops[n]?.On, SpellProjectileSpeed(c), now + at);
        }
        if (c.Def.Explosion is not { } explosion) yield break;
        var damage = BurstPart(explosion, part);
        double blast = SpellRadius(explosion.Radius, c);
        for (int n = 0; n < sparks.Count; n++)
        {
            if (continued[n] || sparks[n].State.Returning) continue;   // at the end of its way back
            var (stop, end) = stops[n] is { } s ? (s.Cell, s.At) : (last[n], sparks[n].Flight.End);
            SpellBurst(c, damage, stop, blast, sparks[n].State, now + end);
        }
    }

    // ---- areas, chains, cones ----

    // Every live monster within `radius` cells of `centre` takes the part's hit (a projectile's explosion: bound to the
    // projectile's action, as its strike).
    private IEnumerable<byte[]> SpellHitArea(SpellCast c, SpellPayload part, (int X, int Y) centre, double radius, double now,
        bool projectile = false)
    {
        var sent = new List<byte[]>();
        for (int i = 0; i < _monsters.Count; i++)
            if (MonsterAlive(i) && InArea(i, centre, radius, now)) sent.AddRange(SpellHit(c, part, i, (centre.X, centre.Y), now, projectile, burst: true));
        if (_traps.Count > 0) sent.AddRange(DetonatePlannedTraps(GemOf(c.Cast.SkillId)?.Gem, (cell, size) => Distance(cell, centre) <= radius + size, now));
        if (_standing.Count > 0) sent.AddRange(SpellHitsBells(centre, radius, now));
        if (part.Hit.Count > 0) PoisonObjectsBySpell(c, part, PoisonablesFor(c.Def.EffectId, cell => Distance(cell, centre) <= radius), now);
        if (part.Hit.Count > 0) sent.AddRange(HitIceWall((cell, size) => Distance(cell, centre) <= radius + size, () => SpellDamageToIce(c, part, now), now,
            shatters: ConsumesFreeze(c.SkillId),
            pushed: cell => SpellPushesIce(c, part, cell, centre)));
        return sent;
    }

    // How often a spell chains with its supports. The client's sum (0x141d08790) has the chains of the infusion in it when what is more of them comes
    // to it (0x141d088a0); a projectile's, as Arc is one, are none with projectiles_cannot_chain.
    private int SpellChains(SpellCast c, int own) =>
        ModifiersOf(c.Cast) is var m && m.CannotChain && c.Cast.Effect?.Is("Projectile") == true ? 0 : ProjectileContinuationPoe2.BeamChains(m, own);

    // Arc: the monster aimed at or picked (SpellPick), then `chains` jumps, each to the nearest monster not struck yet
    // within the chain distance of the last.
    private IEnumerable<byte[]> SpellChain(SpellCast c, SpellPayload part, (int X, int Y) from, int? first, int chains, double now)
    {
        if (first is not int current) return [];
        var sent = new List<byte[]>();
        var struck = new HashSet<int> { current };
        double reach = (c.Def.First.Stat("arc_chain_distance") is > 0 and var first0 ? first0 : SpellStat(part, "arc_chain_distance")) is int d and > 0 ? d * CellsPerRadiusUnit : DefaultChainCells;
        (double X, double Y) origin = (from.X, from.Y);
        for (int k = 0; ; k++)
        {
            // Every strike after the first has chained (Chain I-III on 1.0: less hit damage after chaining).
            int struckNow = current;
            var with = origin;
            sent.AddRange(k == 0 ? SpellHit(c, part, struckNow, with, now)
                : WithHitConditions(ChainedStrike, 0, () => SpellHit(c, part, struckNow, with, now)));
            if (k >= chains) break;
            var at = MonsterCell(current, now);
            if (SpellNearest(at, reach, struck, now, line: true) is not int next) break;
            origin = (at.X, at.Y);
            struck.Add(current = next);
        }
        return sent;
    }

    private static readonly IReadOnlySet<string> ChainedStrike = new HashSet<string> { SupportsPoe2.Conditions.ChainedHit };

    /// <summary>Whether what goes on from one target to the next needs a free line to it (env <c>Game_POE2_CHAIN_LINE</c>, on unless "0"): the
    /// client looks for the next target of a projectile that chains (1.0 0x141d18040), of Lightning Arrow's beams (0x141fa3b50, 0x141fa05e0),
    /// of Arc (0x141ce6990) and of Galvanic Field's bolts (0x141e4dd30) only among those whose line to where it is crosses no cell closed to
    /// projectiles (0x14218b8a0, layer 1). The rest that chains here does the same, inferred. Not replayed: the client's second question on
    /// that line, whether a height on it is more than 15 over the two ends (0x142193f50).</summary>
    public bool ChainLines { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_CHAIN_LINE") != "0";

    // Asked from the target back, as the client does; where it comes from is not asked itself (a wall's own cell in a level without a shot grid).
    private bool ChainLineClear((int X, int Y) from, (int X, int Y) target) =>
        !ChainLines || from == target || ShotOpen() is not { } open || open(target.X, target.Y) && LineCells(target, from).All(c => c == from || open(c.X, c.Y));

    // `line`: only one with a free line to there.
    private int? SpellNearest((int X, int Y) at, double within, HashSet<int> except, double now, bool line = false)
    {
        int? best = null; double bestD = double.MaxValue;
        for (int i = 0; i < _monsters.Count; i++)
        {
            if (!MeetsShots(i) || except.Contains(i)) continue;
            double d = Distance(MonsterCell(i, now), at);
            if (d <= within + MonsterBody(i).TargetingSize && d < bestD && (!line || ChainLineClear(at, MonsterCell(i, now)))) (best, bestD) = (i, d);
        }
        return best;
    }

    // Incinerate: the monsters in a cone in front of the player (incinerate_cone_angle each side of the aim, the radius
    // long) take the hit and burn (the part's damage over time) while they stay in it.
    private IEnumerable<byte[]> SpellCone(SpellCast c, SpellPayload part, (int X, int Y) from, double now)
    {
        bool infused = c.With(InfusionPoe2.Fire);
        double radius = SpellRadius((int)Math.Round((part.Radius > 0 ? part.Radius : 30)
            * (1 + (infused ? c.Def.First.Stat("incinerate_base_area_of_effect_radius_+%_if_consumed_fire_infusion") : 0) / 100.0)), c);
        int exposes = infused ? c.Def.First.Stat("incinerate_applies_%_exposure_if_consumed_fire_infusion") : 0;
        // 1.0 has the same 20 of Incinerate under active_skill_cone_angle (its description files give the stat no text).
        int own = c.Def.First.Stat("incinerate_cone_angle") is > 0 and var named ? named
            : c.Def.First.Stat("incinerate_maximum_stages") > 0 ? c.Def.First.Stat("active_skill_cone_angle") : 0;
        double half = Math.Max(15, own > 0 ? own
            : (c.Def.First.Stat("active_skill_cone_angle") is > 0 and var whole ? whole / 2.0 : 30) * (1 + c.Def.First.Stat("blight_cone_angle_+%") / 100.0));   // Soul Extraction's quality
        var aim = _spellChannel?.Cast.SkillId == c.SkillId && _heldCast is { } held ? held.Aim : c.Aim;
        var sent = new List<byte[]>();
        foreach (int i in MonstersInCone((from.X, from.Y), (aim.X, aim.Y), radius, half, now))
        {
            bool fullLife = AtFullLife(i);
            BlightSlows(i, c.Def.First, now);
            if (exposes > 0) sent.AddRange(ExposeMonster(i, ExposureSeconds, now, exposes, skillId: c.SkillId));
            sent.AddRange(SpellHit(c, part, i, (from.X, from.Y), now));
            double drained = DrainedAilmentMore(c, part, i, now, sent);
            foreach (var (type, perSecond) in part.Dot) sent.AddRange(SpellAddDot(i, $"{c.SkillId}:{type}", perSecond * SpellDotMore(c, type) * AgonyMore(c, fullLife) * drained, now + 1, now));
        }
        return sent;
    }

    // ---- ground effects, storms, orbs ----

    // A ground effect: a segment (a wall across the aim, Flame Wall) or a circle, burning the monsters in it.
    internal sealed record SpellGround((double X, double Y) A, (double X, double Y) B, double Radius,
        IReadOnlyList<(Poe2DamageType Type, double PerSecond)> Dot, double Until, string Key)
    {
        public double Until { get; set; } = Until;

        // The objects the client shows it with (InstanceSessionPoe2.FlameWall.cs).
        public List<uint> Pieces { get; } = [];
        // Whether the skill's types name it a storm (Tornado).
        public bool Storm { get; init; }

        // What its flames add to projectiles (InstanceSessionPoe2.FlameWallShots.cs).
        public FlameWallGate? Gate { get; set; }

        // Its radius after so many seconds, when it grows (Growing Storm).
        public Func<double, double>? Grown { get; init; }
        public double Began { get; set; }
        public double RadiusAt(double now) => Grown?.Invoke(now - Began) ?? Radius;

        // A wall in a circle (Fortress): the circle's radius round A; what stands inside is not on the wall.
        public double Circle { get; init; }
        public bool Fissure { get; init; }   // Ahn's Citadel: from A on to B

        // Where its middle is when it moves (Tornado with Advancing Storm).
        public Func<double, (int X, int Y)>? Way { get; init; }
        public (double X, double Y) CentreAt(double now) => Way is { } way ? way(now) : A;
        public double DistanceTo((double X, double Y) p, double now) => Way is { } way && way(now) is var at ? SpellSegmentDistance(p, at, at) : DistanceTo(p);

        public double DistanceTo((double X, double Y) p) => Circle > 0
            ? Math.Abs(Math.Sqrt((p.X - A.X) * (p.X - A.X) + (p.Y - A.Y) * (p.Y - A.Y)) - Circle) : SpellSegmentDistance(p, A, B);

        // The cast and the part that laid it, for what the debuff does when it is inflicted (Drain Ailments), once a monster.
        public (SpellCast Cast, SpellPayload Part)? Laid { get; init; }
        public Dictionary<int, double> Drained { get; } = [];

        // The corpse and the skill of a Profane Ritual (InstanceSessionPoe2.ProfaneRitual.cs).
        public (Corpse Corpse, uint SkillId)? Ritual { get; init; }
    }

    internal readonly List<SpellGround> _spellGrounds = [];

    /// <summary>Spell ground effects burning now (tests).</summary>
    public int SpellGroundEffects { get { lock (_lock) return _spellGrounds.Count; } }

    // Flame Wall: a wall of wall_maximum_length across the aim (console_cast_on_self_custom_range is the client's own, in the aim it sends: only
    // its input code reads it, 0x1401e3e5f and 0x1401e8686);
    // its hit on the monsters in it, then its burn for its duration.
    private IEnumerable<byte[]> SpellWall(SpellCast c, (int X, int Y) from, double now)
    {
        var def = c.Def;
        var main = def.Main!;
        double length = Math.Sqrt((double)c.Aim.X * c.Aim.X + (double)c.Aim.Y * c.Aim.Y);
        (double X, double Y) dir = length == 0 ? (1, 0) : (c.Aim.X / length, c.Aim.Y / length);
        double distance = Math.Min(length, SpellActionRange(def));
        (double X, double Y) centre = (from.X + dir.X * distance, from.Y + dir.Y * distance);
        // The client takes virtual_wall_maximum_length x the area as grid cells (0x141e1d040), not as area units.
        int most = (int)(main.Stat("wall_maximum_length", 50) * Math.Max(0, 100 + ModifiersOf(c.Cast).Stat("wall_maximum_length_+%")) / 100.0);
        int cells = (int)(most * c.Area);
        // Fortress: the same length laid round the aim (0x141e1d5ae).
        double circle = ModifiersOf(c.Cast).Stat("wall_is_created_in_a_circle_instead") != 0 ? cells / (2 * Math.PI) : 0;
        if (circle > 0) centre = (Math.Round(from.X + (double)c.Aim.X), Math.Round(from.Y + (double)c.Aim.Y));
        // Ahn's Citadel: as long, but from the aimed place on, away from the caster (0x141e1d428). That it runs straight is ours: the
        // client's bends by rolls that were not read.
        bool fissure = ModifiersOf(c.Cast).Stat("wall_is_created_along_a_fissure_instead") != 0;
        double half = cells / 2.0;
        (double X, double Y) a = (centre.X - dir.Y * half, centre.Y + dir.X * half), b = (centre.X + dir.Y * half, centre.Y - dir.X * half);
        if (fissure) (a, b, circle) = (centre, (centre.X + dir.X * cells, centre.Y + dir.Y * cells), 0);
        double width = 3.5;     // ours: the client names no width of the wall
        var sent = new List<byte[]>();
        if (main.Hit.Count > 0)
            foreach (int i in circle > 0 ? MonstersOnCircle(centre, circle, width, now) : MonstersOnSegment(a, b, width, now)) sent.AddRange(SpellHit(c, main, i, centre, now));
        var dot = (def.DotPart ?? main).Dot.Select(d => (d.Type, d.PerSecond * SpellDotMore(c, d.Type))).ToList();
        int ms = main.DurationMs > 0 ? main.DurationMs : def.First.DurationMs;
        if (dot.Count > 0 && ms > 0)
        {
            var wall = new SpellGround(circle > 0 ? centre : a, circle > 0 ? centre : b, width, dot, now + ms / 1000.0, $"ground:{c.SkillId}") { Circle = circle, Fissure = fissure, Laid = (c, def.DotPart ?? main) };
            sent.AddRange(SpellAddGround(wall, def.First.Stat("number_of_allowed_firewalls", 3) + ModifiersOf(c.Cast).LimitAdded, now));
            PlaceFlameWall(wall, c, from, centre, cells, now);
        }
        return sent;
    }

    // A new ground effect; the oldest of the same skill goes past the skill's limit.
    private List<int> MonstersOnCircle((double X, double Y) centre, double circle, double width, double now)
    {
        var line = new SpellGround(centre, centre, width, [], now, "") { Circle = circle };
        return [.. Enumerable.Range(0, _monsters.Count).Where(i => MonsterAlive(i) && line.DistanceTo(MonsterPosition(i, now)) <= width)];
    }

    private List<byte[]> SpellAddGround(SpellGround g, int limit, double now)
    {
        var sent = new List<byte[]>();
        var same = _spellGrounds.Where(x => x.Key == g.Key).ToList();
        while (same.Count >= Math.Max(1, limit)) { sent.AddRange(EndSpellGround(same[0], now)); same.RemoveAt(0); }
        g.Began = now;
        _spellGrounds.Add(g);
        sent.AddRange(GroundBurns(g, now));   // those in it from its beginning burn from then on
        SpellWakeTick(now);
        return sent;
    }

    // The monsters in a ground effect get its damage over time until the next tick, but not past its end.
    private List<byte[]> GroundBurns(SpellGround g, double now)
    {
        var sent = new List<byte[]>();
        for (int i = 0; i < _monsters.Count; i++)
            if (MonsterAlive(i) && g.DistanceTo(MonsterPosition(i, now), now) <= g.RadiusAt(now) + MonsterBody(i).TargetingSize)
            {
                if (!g.Drained.TryGetValue(i, out double drained))
                    g.Drained[i] = drained = g.Laid is { } laid && g.Dot.Count > 0 ? DrainedAilmentMore(laid.Cast, laid.Part, i, now, sent) : 1;
                foreach (var (type, perSecond) in g.Dot) sent.AddRange(SpellAddDot(i, $"{g.Key}:{type}", perSecond * drained, Math.Min(now + DotTickSeconds, g.Until), now));
            }
        return sent;
    }

    private static double SpellSegmentDistance((double X, double Y) p, (double X, double Y) a, (double X, double Y) b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y, l2 = dx * dx + dy * dy;
        double t = l2 == 0 ? 0 : Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / l2, 0, 1);
        double x = a.X + dx * t - p.X, y = a.Y + dy * t - p.Y;
        return Math.Sqrt(x * x + y * y);
    }

    // A storm at `centre` for its duration: a bolt every interval at a random monster in the storm (else at random in
    // it), hitting round where it falls (after firestorm_fall_time_ms). The storm is the larger radius, a bolt the
    // smaller. A skill has a number of storms at a time (<skill>_max_number_of_storms with the supports' limit: the
    // client's virtual_firestorm_max_number_of_storms 0x47f5 and virtual_icestorm_... 0x5f04, 0x141e1afd0 → the deployed
    // limit 0x141c14e90): a new one ends the oldest past it. Thunderstorm's strikes come lightning_storm_hit_frequency_ms
    // apart, each up to its variance sooner or later (0x141dcfa75), and a monster struck is not struck again for
    // lightning_storm_hit_prevention_duration_ms (0x141dcfdc0).
    private void SpellStorm(SpellCast c, (int X, int Y) centre, double now)
    {
        SpellStormOf(c, c.Def.Main!, centre, now);
        // Firestorm: a cold and a lightning infusion each bring a storm of their own beside it (the client starts one action
        // more with the stat set, 0x141e18566-0x141e1858d), whose bolts have that set's radius. Ours: the fire infusion's size,
        // speed and damage are theirs too.
        foreach (var (type, id) in new[] { (InfusionPoe2.Cold, "FirestormColdInfusionPlayer"), (InfusionPoe2.Lightning, "FirestormLightningInfusionPlayer") })
            if (c.With(type) && PartOf(c, id) is { } bolts) SpellStormOf(c, bolts, centre, now);
    }

    private void SpellStormOf(SpellCast c, SpellPayload main, (int X, int Y) aimed, double now)
    {
        var p = c.Def.First;
        bool beside = main != c.Def.Main, fire = c.With(InfusionPoe2.Fire);
        if (fire) c = c with { More = c.More * (1 + p.Stat("firestorm_damage_+%_final_if_consumed_fire_infusion") / 100.0) };
        int r1 = beside ? main.Radius : p.Radius, r2 = p.SecondaryRadius + (fire ? p.Stat("firestorm_secondary_radius_+_if_consumed_fire_infusion") : 0);
        // Growing Storm: the storm's own seconds add to its area's increases, a whole number (0x141d78f9b, for every radius of it).
        var m = ModifiersOf(c.Cast);
        int perSecond = m.Stat(StormGrowthStat), most = m.Stat(StormGrowthCap);
        (double Storm, double Bolt) Radii(double age)
        {
            var grown = perSecond == 0 ? c : c with { Area = c.Area * GrownRadius(m, StormGrowth(perSecond, most, age)) };
            return (SpellRadius(Math.Max(r1, r2), grown), SpellRadius(r2 > 0 && r1 > 0 ? Math.Min(r1, r2) : 8, grown));
        }
        int interval = p.Stat("lightning_storm_hit_frequency_ms") is int f and > 0 ? f
            : p.Stat("fire_storm_fireball_delay_ms") is int g and > 0 ? g : p.Stat("rain_hit_delay_ms", 250);
        if (fire) interval = Math.Max(1, (int)Math.Round(interval / (1 + p.Stat("firestorm_bolt_frequency_+%_if_consumed_fire_infusion") / 100.0)));
        int fall = p.Stat("firestorm_fall_time_ms");
        double until = now + Math.Max(1000, p.DurationMs) / 1000.0;
        int variance = Math.Min(p.Stat("lightning_storm_hit_frequency_variance_ms"), interval - 1);
        double prevention = p.Stat("lightning_storm_hit_prevention_duration_ms") / 1000.0;
        int limit = p.Stat("firestorm_max_number_of_storms") + p.Stat("lightning_storm_max_number_of_storms") + p.Stat("icestorm_max_number_of_storms");
        if (limit > 0 && !beside)
        {
            limit = LimitOf(c, limit);
            var others = _spellStorms.Where(s => s.SkillId == c.SkillId).ToList();
            for (int i = 0; i < others.Count && 1 + others.Count - i > limit; i++) SpellStormEnd(others[i]);
        }
        var state = new SpellStormState(c.SkillId, StormWay(m, c, aimed), age => Radii(age).Storm) { Began = now };
        if (main.Flags.Contains(DrenchFlag)) state.Rain = at => Radii(at).Storm;
        _spellStorms.Add(state);
        if (state.Rain is not null) Drench(c, state, now);
        for (double t = now + Next(); t <= until; t += Next())
            Schedule(t, start =>
            {
                if (state.Ended) return [];
                double age = start - state.Began;
                if (fall <= 0) return Strike(start, age);
                Schedule(start + fall / 1000.0, at => Strike(at, age + fall / 1000.0));   // on its way: it lands even when the storm ends
                return [];
            });
        ScheduleAction(until, _ => SpellStormEnd(state));

        double Next() => (interval + (variance > 0 ? _random.Next(-variance, variance + 1) : 0)) / 1000.0;

        // By the storm's age, which stands while the client is paused.
        IEnumerable<byte[]> Strike(double at, double age)
        {
            var (storm, bolt) = Radii(age);
            var centre = state.CentreAfter(age);
            bool Open(int i) => MonsterAlive(i) && !(state.StruckAt.TryGetValue(i, out double struck) && age - struck < prevention);
            var inside = Enumerable.Range(0, _monsters.Count).Where(i => Open(i) && InArea(i, centre, storm, at)).ToList();
            (int X, int Y) spot = inside.Count > 0 ? MonsterCell(inside[_random.Next(inside.Count)], at)
                : (centre.X + _random.Next(-(int)storm, (int)storm + 1) / 2, centre.Y + _random.Next(-(int)storm, (int)storm + 1) / 2);
            var sent = new List<byte[]>();
            for (int i = 0; i < _monsters.Count; i++)
                if (Open(i) && InArea(i, spot, bolt, at))
                {
                    if (prevention > 0) state.StruckAt[i] = age;
                    sent.AddRange(SpellHit(c, main, i, (spot.X, spot.Y), at));
                }
            return sent;
        }
    }

    /// <summary>When a moving storm first sets off (its timer at 0x141db1726), and again every so often.</summary>
    internal const double StormSetsOffSeconds = 0.25;

    // Where the storm is after so many seconds. Advancing Storm: it begins at the player and goes his way to the aim at the support's
    // speed (cells a second, as a type's base_speed: 0x141db29e6 sets the object's own, Positioned +0x554), on past it, until something
    // is in the way.
    private Func<double, (int X, int Y)> StormWay(SkillModifiers m, SpellCast c, (int X, int Y) aimed)
    {
        int speed = m.Stat("support_storm_base_movement_speed");
        if (speed <= 0 || m.Stat("storm_skills_spawn_at_initiator_location") == 0) return _ => aimed;
        // Morgana's Tempest: "60% more Storm travel speed", to a whole number (0x1427fc300).
        speed = (int)Math.Round(speed * (100 + m.Stat("support_approaching_storms_movement_speed_+%_final")) / 100.0, MidpointRounding.AwayFromZero);
        var from = c.Cast.From;
        double length = Distance(from, aimed);
        if (length <= 0) return _ => from;
        return age =>
        {
            int far = (int)(Math.Max(0, age - StormSetsOffSeconds) * speed);
            var end = (from.X + (int)Math.Round((aimed.X - from.X) / length * far), from.Y + (int)Math.Round((aimed.Y - from.Y) / length * far));
            var last = from;
            foreach (var cell in LineCells(from, end))
            {
                if (_playerWalkable?.Invoke(cell.X, cell.Y) == false) break;
                last = cell;
            }
            return last;
        };
    }

    // Growing Storm on a storm that is a circle of damage over time (Tornado).
    private Func<double, double>? GrowingRadius(SpellCast c, int units)
    {
        var m = ModifiersOf(c.Cast);
        int perSecond = m.Stat(StormGrowthStat), most = m.Stat(StormGrowthCap);
        return perSecond == 0 ? null : age => SpellRadius(units, c with { Area = c.Area * GrownRadius(m, StormGrowth(perSecond, most, age)) });
    }

    private const string StormGrowthStat = "skill_area_of_effect_+%_per_second_of_storm_current_lifetime_up_to_cap", StormGrowthCap = "skill_area_of_effect_+%_from_storm_current_lifetime_cap";

    internal static int StormGrowth(int perSecond, int most, double seconds) =>
        (int)(perSecond * (float)seconds) is var grown && most != 0 ? Math.Min(grown, most) : grown;

    // How much larger the radius gets by so much more increased area (percent) beside the increases there are.
    private static double GrownRadius(SkillModifiers m, int more) =>
        100 + m.AreaIncrease is > 0 and var area ? Math.Sqrt((area + more) / (double)area) : 1;

    // A storm that is out: its skill, when it began, where it is and how large after so many seconds, its age
    // when it last struck each monster and whether it has ended.
    internal sealed class SpellStormState(uint skillId, Func<double, (int X, int Y)> centreAfter, Func<double, double> radiusAfter)
    {
        public uint SkillId => skillId;
        public double Began { get; set; }
        public (int X, int Y) CentreAfter(double age) => centreAfter(age);
        public (int X, int Y) Centre(double now) => centreAfter(now - Began);
        public double Radius(double now) => radiusAfter(now - Began);
        public Dictionary<int, double> StruckAt { get; } = [];
        public Func<double, double>? Rain { get; set; }      // the radius of its rain (InstanceSessionPoe2.Thunderstorm.cs)
        public bool Ended;
    }

    internal readonly List<SpellStormState> _spellStorms = [];

    private void SpellStormEnd(SpellStormState storm)
    {
        storm.Ended = true;
        _spellStorms.Remove(storm);
    }

    /// <summary>The player's storms that are out now with a body of this size at this cell in them. A storm is a skill whose
    /// ActiveSkillTypes name Storm: Firestorm, Icestorm, Thunderstorm and Tornado here; the others are not on the server.
    /// The bolts' own area at the storm's edge does not count (ours: the client works out neither stat that asks).</summary>
    private int StormsAt((int X, int Y) cell, double size, double now) =>
        _spellStorms.Count(s => Distance(cell, s.Centre(now)) <= s.Radius(now) + size)
        + _spellGrounds.Count(g => g.Storm && now < g.Until && g.DistanceTo(cell) <= g.RadiusAt(now) + size);

    /// <summary>The cells of the player's storms that are out now, oldest first (tests).</summary>
    public IReadOnlyList<(int X, int Y)> SpellStorms { get { lock (_lock) return [.. _spellStorms.Select(s => s.Centre(observationTime))]; } }

    // A deployed orb, as the client's cloned action is one: its class, where it is, and whether the limit, the leash or
    // its last hit has ended it before its duration.
    internal sealed class SpellOrbState(bool stormCloud, (int X, int Y) centre, int leash)
    {
        public int Leash => leash;
        public bool StormCloud => stormCloud;
        public uint SkillId { get; init; }
        public (int X, int Y) Centre => centre;
        public bool Ended;
        // A Solar Orb's own clock (the client's +0x504): the time it began, in ms its period, next pulse and end; while Flameblast is
        // channelled on it (PausedAt) it stands still. A new Timing drops the pulses scheduled before (InstanceSessionPoe2.FlameblastOrb.cs).
        public Func<double, IEnumerable<byte[]>>? Pulse { get; init; }
        public double Zero, PeriodMs, NextMs, EndMs;
        public double? PausedAt;
        public int Timing;
    }

    internal readonly List<SpellOrbState> _spellOrbs = [];

    private void SpellOrbEnd(SpellOrbState orb, double? expired = null)
    {
        // "The Orb leaves behind a Lightning Infusion Remnant when it expires": at its duration or its last bolt.
        if (expired is double now && !orb.Ended && orb.StormCloud) LeaveInfusion(InfusionPoe2.Lightning, orb.Centre, orb.SkillId, now);
        orb.Ended = true;
        _spellOrbs.Remove(orb);
    }

    // Every frame: an Orb of Storms whose caster is further than its leash ends for good (0x141cd5b8c-0x141cd5beb), also
    // when the player comes back before its next bolt.
    private void SpellOrbLeashes(double now)
    {
        if (_spellOrbs.Count == 0) return;
        var player = Walk.Cell(now);
        foreach (var orb in _spellOrbs.Where(o => o.StormCloud && Distance(player, o.Centre) > o.Leash).ToList()) SpellOrbEnd(orb);
    }

    /// <summary>The cells of the player's orbs that are out now, oldest first (tests).</summary>
    public IReadOnlyList<(int X, int Y)> SpellOrbs { get { lock (_lock) return [.. _spellOrbs.Select(o => o.Centre)]; } }

    /// <summary>An orb at <paramref name="centre"/> for its duration: Orb of Storms strikes the nearest monster in its
    /// radius with a chaining bolt every orb_of_storms_base_bolt_frequency_ms (at most
    /// orb_of_storms_maximum_number_of_hits); Solar Orb pulses round itself every solar_orb_base_pulse_frequency_ms.</summary>
    /// <remarks>
    /// With <see cref="Poe2SkillRecordStats.OrbEnabled"/> (on) the orb is the client's own (<see
    /// cref="Poe2SkillRecordStats.Orb"/>): the client draws the orb, fires its bolts and ends it by itself from the stats
    /// of the skill's record, and no message of ours takes part, so the server runs the same rules on the same numbers
    /// (<see cref="InstanceGemsPoe2.OrbOf"/>). Orb of Storms is placed as the release places it (<see
    /// cref="Poe2SkillRecordStats.StormCloudPlacement"/>), strikes at once and then every period, each bolt taking one of its
    /// hits whether it finds a monster or not, and ends at its duration, at its last hit, when the player is further
    /// than its leash, or when a new orb is over the limit; Solar Orb pulses from one period in until its duration.
    /// Ours, where the client's side is not read: the bolt takes the nearest monster in the radius (the client's choice
    /// among those its query 0x141a06960 finds), the radius gets <see cref="SpellSlack"/> as every spell's, the chain's
    /// reach stays <see cref="SpellChain"/>'s, and
    /// Solar Orb's radius stays the shared convention's.
    /// </remarks>
    private void SpellOrb(SpellCast c, (int X, int Y) centre, double now)
    {
        var p = c.Def.First;
        var main = c.Def.Main!;
        if (InstanceGemsPoe2.OrbOf(c.Cast.Effect?.ActiveSkill, p.Stats, p.DurationMs, ModifiersOf(c.Cast)) is { } o)
        {
            if (o.StormCloud)
            {
                var caster = Walk.Cell(now);
                if (o.PlacementRange > 0) centre = SpellClamp(caster, (centre.X - caster.X, centre.Y - caster.Y), o.PlacementRange);
                centre = Poe2SkillRecordStats.StormCloudPlacement(caster, centre, o.SecondaryRadius, o.MinimumPlacementPercent);
            }
            // The limit (0x141a057f0, 0x141af9980): while this orb and the others of its class are more than the maximum,
            // the others end, oldest first; this one stays.
            var others = _spellOrbs.Where(x => x.StormCloud == o.StormCloud).ToList();
            for (int i = 0; i < others.Count && 1 + others.Count - i > o.MaximumOrbs; i++) SpellOrbEnd(others[i]);
            double reach = o.StormCloud ? o.Radius + SpellSlack : SpellRadius(p.Radius, c);
            var orb = new SpellOrbState(o.StormCloud, centre, o.Leash)
            {
                SkillId = c.SkillId, Zero = now, PeriodMs = o.PeriodMs, EndMs = o.DurationMs,
                Pulse = o.StormCloud ? null : at => SpellHitArea(c, main, centre, reach, at),
            };
            _spellOrbs.Add(orb);
            if (!o.StormCloud)
            {
                TimeSolarOrb(orb, o.PeriodMs);
                return;
            }
            int[] times = [.. o.FiringTimesMs()];
            for (int n = 0; n < times.Length; n++)
            {
                bool last = o.Hits > 0 && n + 1 >= o.Hits;
                Schedule(now + times[n] / 1000.0, at =>
                {
                    if (orb.Ended) return [];
                    // SpellOrbLeashes looks at the frames; this at the bolt's own time, between two of them.
                    if (Distance(Walk.Cell(at), orb.Centre) > o.Leash) { SpellOrbEnd(orb); return []; }
                    if (last) SpellOrbEnd(orb, at);
                    return SpellNearest(orb.Centre, reach, [], at, line: true) is int first ? SpellChain(c, main, orb.Centre, first, o.Chains, at) : [];
                });
            }
            // The duration's end only takes the orb off the limit's list: no bolt is due after it.
            Schedule(now + o.DurationMs / 1000.0, at => { if (!orb.Ended) SpellOrbEnd(orb, at); return []; });
            return;
        }
        int interval = p.Stat("orb_of_storms_base_bolt_frequency_ms") is int a and > 0 ? a : p.Stat("solar_orb_base_pulse_frequency_ms", 1000);
        int hits = p.Stat("orb_of_storms_maximum_number_of_hits", int.MaxValue);
        if (interval <= 0) return;
        double until = now + SpellSeconds(c, Math.Max(1000, p.DurationMs)), radius = SpellRadius(p.Radius, c);
        int k = 0;
        for (double t = now + Math.Min(interval, 1000) / 1000.0; t <= until && k < hits; t += interval / 1000.0, k++)
            Schedule(t, at => main.Chains > 0
                ? SpellNearest(centre, radius, [], at, line: true) is int first ? SpellChain(c, main, centre, first, SpellChains(c, main.Chains), at) : []
                : SpellHitArea(c, main, centre, radius, at));
    }

    // ---- damage over time debuffs: Contagion, Essence Drain, ignite, the ground ----

    internal sealed class SpellDot
    {
        public required int Monster;
        public required string Key;
        public double PerSecond, Until, Due, Began;
        // Up to when its damage is counted, and what of the time before is not paid yet, at the rate and for the seconds it had then.
        public double From, Owed, OwedSeconds;
        public double Since { get => From; set => From = value; }   // the same, as InstanceSessionPoe2.LifeDrain.cs names it
        // Decay it puts on and takes off a second, and its extra damage for that, as a share of its own (InstanceSessionPoe2.Decay.cs).
        public double Inflicts, Consumes, WithDecay;
        public bool Chaos => Key.EndsWith(":Chaos", StringComparison.Ordinal) || Key.StartsWith("poison", StringComparison.Ordinal) || Key.StartsWith("plague:", StringComparison.Ordinal) || Key.StartsWith(GasPoison, StringComparison.Ordinal);
        public bool Aggravated;     // "always treats the target as moving" (KeywordPopups Aggravate), until it expires
        public CombatMeasurementPoe2.Link? Trace;
        public SpellCast? Spreads;
        public string? Buff;        // the debuff that shows it
        public bool Haunted;        // inflicted on a Haunted enemy, whose more is in PerSecond (InstanceSessionPoe2.Killstreak.cs)
        public double Inflicted => Haunted ? PerSecond / (1 + HauntedAilmentPercent / 100.0) : PerSecond;
        public int Spread;          // how often its Contagion has spread
        public (uint SkillId, int Percent) Breaks;   // the share of its damage that breaks armour (Corrosion)
        public double BreakDue;
        public uint Plagues;        // a poison's skill with Bursting Plague; 0 for every other
        public bool Unstored;       // a poison that Plague Bearer does not store (InstanceSessionPoe2.SpiritBuffs.cs)
        // A poison's: how long it was inflicted for, how many its source may have at once, and whom it was on before.
        public double Seconds;
        public int Limit = 1;
        public HashSet<int> Had = [];
        // How far an ignite spreads (Wildfire), and since when each other monster has been that near; infinite: it has it already.
        public int SpreadsWithin;
        public double SpreadsAfter = SpreadSeconds;
        public Dictionary<int, double>? Near;
        // Blood Loss counts it (KeywordPopups BloodLoss: all physical damage over time).
        public bool AsFire;         // a bleeding that deals fire damage (Blistering Bond)
        public bool Physical => Key == "bleeding" && !AsFire || Key == "tornado_shot" || Key.EndsWith(":Physical", StringComparison.Ordinal);
        // Its damage type, whose resistance it meets; null when the key names none.
        public Poe2DamageType? Type => Physical ? Poe2DamageType.Physical : Chaos ? Poe2DamageType.Chaos : Key == "ignite" || AsFire ? Poe2DamageType.Fire
            : Enum.TryParse<Poe2DamageType>(Key[(Key.LastIndexOf(':') + 1)..], out var t) && !char.IsDigit(Key[^1]) ? t : null;
    }

    private readonly List<SpellDot> _spellDots = [];

    /// <summary>The spells' damage over time on the i-th monster now, per second (tests).</summary>
    public double MonsterSpellDot(int i) { lock (_lock) return _spellDots.Where(d => d.Monster == i).GroupBy(d => d.Key).Sum(g => StrongestOnly(g.Key) ? g.Max(d => d.PerSecond) : g.Sum(d => d.PerSecond)); }

    // An ignite and a bleeding: "Debuffs of the same type do not stack — only the copy with the strongest effect applies" (KeywordPopups
    // Debuff), and the copies are there "independently" (Aggravated Bleeding, Aggravated Ignite). So each keeps its own rate and end, and
    // of those that last the strongest deals its damage. That a weaker one's time runs on meanwhile is inferred from "copy".
    private static bool StrongestOnly(string key) => key is "bleeding" or "ignite" or ChaosIgnite;

    // The damage over time that the last SpellAddDot put on or made stronger; null when it added nothing to those there.
    private SpellDot? _addedDot;

    // Whether `other` keeps d from dealing damage while it lasts; `first`: it stands before d, which decides between two equal ones.
    private bool Outdoes(SpellDot other, SpellDot d, bool first) =>
        (other.PerSecond * OwnFactor(other)).CompareTo(d.PerSecond * OwnFactor(d)) is var c
            && (c > 0 || c == 0 && (other.Aggravated == d.Aggravated ? first : other.Aggravated));

    private IEnumerable<SpellDot> Outdoing(SpellDot d)
    {
        bool first = true;
        foreach (var other in _spellDots)
            if (other == d) first = false;
            else if (other.Monster == d.Monster && other.Key == d.Key && Outdoes(other, d, first)) yield return other;
    }

    // For how many seconds since its last payment a damage over time dealt its damage: from its beginning at the earliest, to its end at
    // the latest, and not while a stronger one of its kind lasted.
    private double DealtSeconds(SpellDot d, double now)
    {
        double from = d.From;
        if (StrongestOnly(d.Key)) foreach (var other in Outdoing(d)) from = Math.Max(from, Math.Min(now, other.Until));
        return Math.Max(0, Math.Min(now, d.Until) - from);
    }

    // Counts what those of a key on a monster have dealt up to now, before one of them changes; the next tick pays it.
    private void SettleDots(int monster, string key, double now)
    {
        var dealt = _spellDots.Where(d => d.Monster == monster && d.Key == key).Select(d => (Dot: d, Seconds: DealtSeconds(d, now))).ToList();
        CountIgnited(dealt);
        foreach (var (d, seconds) in dealt)
        {
            d.Owed += d.PerSecond * OwnFactor(d) * seconds;
            d.OwedSeconds += seconds;
            d.From = now;
        }
    }

    // A damage over time on a monster: one of a key at a time (PoE: the same skill's debuff does not stack), the stronger
    // kept, the duration refreshed (ignites and bleedings: StrongestOnly); its buff when it has one (contagion), with the buff's
    // implementation data. One that has ended gives nothing on but its last unpaid part.
    private IEnumerable<byte[]> SpellAddDot(int monster, string key, double perSecond, double until, double now, string? buff = null,
        SpellCast? spreads = null, IReadOnlyList<uint>? data = null, bool passedOn = false, bool aggravated = false)
    {
        _addedDot = null;
        if (BossTakesNone(monster, now)) return [];
        // Withering Disintegration "You deal no Damage over Time": the debuff stays, without its damage.
        if (Poe2PassiveStats.Enabled && Poe2PassiveStats.Has(PassiveStatBag(), Poe2PassiveStats.WitheringDisintegration)) perSecond = 0;
        if (!DealsDot(key)) perSecond = 0;
        bool asFire = key == "bleeding" && BleedsFire;
        if (!passedOn) perSecond *= 1 + BagStat(CovenantDotDamage) / 100.0;
        bool haunted = DamagingAilment(key) && MonsterHaunted(monster, now);
        if (haunted) perSecond *= 1 + HauntedAilmentPercent / 100.0;
        SettleDots(monster, key, now);
        bool alone = StrongestOnly(key);
        aggravated |= key == "bleeding" && Keystone(CrimsonAssault);
        var on = _spellDots.Where(d => d.Monster == monster && d.Key == key && (!alone || now < d.Until)).ToList();
        IEnumerable<byte[]> Shown() => buff is null ? [] : ApplyBuff(MonsterId(monster), buff,
            _spellDots.Where(d => d.Monster == monster && d.Key == key).Select(d => d.Until).DefaultIfEmpty(until).Max() - now, now, spreads?.SkillId ?? 0, data: data);
        // One as strong that lasts as long leaves nothing for the new one to deal; one that the new one outdoes in both gives way to it.
        if (alone && on.Any(d => d.PerSecond >= perSecond && d.Until >= until && d.Aggravated == aggravated && (d.PerSecond > perSecond || d.Until > until))) return Shown();
        var outdone = alone ? on.Where(d => d.PerSecond <= perSecond && d.Until <= until && (!d.Aggravated || aggravated)).ToList() : on;
        var dot = outdone.FirstOrDefault();
        foreach (var d in outdone.Skip(1))
        {
            (dot!.Due, dot.BreakDue, dot.Owed, dot.OwedSeconds) = (dot.Due + d.Due, dot.BreakDue + d.BreakDue, dot.Owed + d.Owed, dot.OwedSeconds + d.OwedSeconds);
            _spellDots.Remove(d);
        }
        var sent = new List<byte[]>();
        if (dot is not null && now >= dot.Until)
        {
            sent.AddRange(PoisonExpired(dot, now));
            if (now > dot.Until) SetDecay(dot, now);
            (dot.PerSecond, dot.Until, dot.Began, dot.Aggravated, dot.Trace) = (0, 0, now, false, null);
            (dot.Spreads, dot.Buff, dot.Spread, dot.Breaks, dot.Plagues, dot.Unstored) = (null, null, 0, default, 0, false);
        }
        var previous = dot?.Trace;
        double oldRate = dot?.PerSecond ?? 0;
        if (dot is null)
        {
            _spellDots.Add(dot = new SpellDot { Monster = monster, Key = key, Began = now, From = now });
            SetDecay(dot, now);
        }
        dot.Haunted = haunted;
        if (perSecond > dot.PerSecond) dot.AsFire = asFire;
        // A stronger poison has its own time, not that of the weaker one whose place it takes.
        dot.Until = IsPoisonKey(key) && perSecond > dot.PerSecond ? until : Math.Max(dot.Until, until);
        dot.PerSecond = Math.Max(dot.PerSecond, perSecond);
        dot.Seconds = until - now;
        dot.Aggravated |= aggravated;
        _addedDot = dot;
        dot.Spreads ??= spreads;
        dot.Buff ??= buff;
        var application = measure?.Emit("dot_apply", now, null, MonsterId(monster), new { key, candidate_rate = perSecond, prior_rate = oldRate,
            rate = dot.PerSecond, until = dot.Until, previous = previous?.Id, mode = previous is null ? "new" : "refresh" });
        if (previous is null || perSecond > oldRate) dot.Trace = application;
        SpellWakeTick(now);
        WakeLifeDrain(now);
        sent.AddRange(Shown());
        return sent;
    }

    // The keys of the damage over time of ground effects (one of them is renewed until it is left).
    private const string GroundDotKey = "ground:";

    // The supports' duration is in the spell's own data already (SupportMechanicsPoe2.WithDuration, at the use).
    private static double SpellSeconds(SpellCast c, int ms) => ms / 1000.0;

    // Contagion's description: "Afflict a single enemy ... If the enemy dies while affected by Contagion, it spreads itself,
    // Curses, and other Chaos damage over time Debuffs on the target to nearby enemies." The monster clicked or
    // picked at the use (SpellPickAtStart); once that one is dead, or with none then, the nearest to the aim within the skill's radius.
    private IEnumerable<byte[]> SpellContagion(SpellCast c, SpellPayload part, (int X, int Y) centre, double radius, double now)
    {
        if (SpellPick(c, now) is not int first || !MonsterTargetable(first, now)) return [];
        var sent = new List<byte[]>();
        // "Additional Enemies targeted when Cast" (the gem's quality): the nearest to the first (inferred), in the skill's area round it.
        var at = MonsterCell(first, now);
        int[] more = [.. Enumerable.Range(0, _monsters.Count).Where(k => k != first && MonsterTargetable(k, now) && InArea(k, at, radius, now))
            .OrderBy(k => Distance(MonsterCell(k, now), at)).Take(c.Def.First.Stat("contagion_number_of_additional_targets"))];
        foreach (int i in more.Prepend(first))
        {
            Provoke(i);
            if (part.Hit.Count > 0) sent.AddRange(SpellHit(c, part, i, i == first ? (centre.X, centre.Y) : at, now));
            if (!MonsterAlive(i)) continue;
            sent.AddRange(SpellInfect(c, part, i, now));
            sent.Add(InstanceContagionPoe2.Apply(MonsterId(i)));
        }
        return sent;
    }

    /// <summary>What a Contagion that has spread <paramref name="times"/> times multiplies its damage by: "Debuff deals
    /// 100% more Damage for each time it has spread, up to 300%" (contagion_spread_magnitude_+%_final and
    /// contagion_maximum_spread_magnitude_+%_final).</summary>
    public static double ContagionSpreadMore(SpellPayload part, int times)
    {
        int each = part.Stat("contagion_spread_magnitude_+%_final"), most = part.Stat("contagion_maximum_spread_magnitude_+%_final");
        int more = each * Math.Max(0, times);
        return 1 + (most > 0 ? Math.Min(most, more) : more) / 100.0;
    }

    // Contagion on a monster, spread `times` times so far.
    private IEnumerable<byte[]> SpellInfect(SpellCast c, int i, double now, int times = 0) => SpellInfect(c, c.Def.Main!, i, now, times);

    private IEnumerable<byte[]> SpellInfect(SpellCast c, SpellPayload part, int i, double now, int times = 0)
    {
        double end = now + SpellSeconds(c, part.DurationMs > 0 ? part.DurationMs : c.Def.First.DurationMs);
        var sent = new List<byte[]>();
        double drained = DrainedAilmentMore(c, part, i, now, sent);
        var data = ContagionDebuffVisual ? ContagionDebuffData(c) : null;
        foreach (var (type, perSecond) in part.Dot)
            sent.AddRange(SpellAddDot(i, $"{c.SkillId}:{type}", perSecond * SpellDotMore(c, type) * AgonyMore(c, AtFullLife(i)) * ContagionSpreadMore(c.Def.First, times) * drained, end, now, "contagion", c, data));
        if (times > 0 && _spellDots.FirstOrDefault(d => d.Monster == i && d.Spreads is not null) is { } dot) dot.Spread = Math.Max(dot.Spread, times);
        return sent;
    }

    /// <summary>Sends the contagion debuff (BuffDefinitions 499, Implementation ContagionDebuff) to the client with its
    /// implementation data (<see cref="ContagionDebuffData"/>). Off (the default) the debuff is the server's only and the
    /// client shows none (Game_POE2_CONTAGION_DEBUFF=1; PORTING-POE2.md "Contagion crash", to check live).</summary>
    public bool ContagionDebuffVisual { get; set; }

    /// <summary>MiscAnimated ContagionSpread (row 716, contagion_sml.ao): its HASH32 on build 26744644, the key the
    /// ContagionDebuff object looks its death effect up by (0x1418af930 → 0x1423f5da0).</summary>
    public const uint ContagionSpreadHash = 4263802907;

    /// <summary>
    /// The 8 u32s ContagionDebuff's object reads from 0x1eb's trailing list (buff +0xa0; scripts/re/poe2/buff_impls.py):
    /// [0] the distance (grid cells round the dead monster) of the client's own spread query (0x142019890 →
    /// 0x14201a770): the skill's area radius; [2] kept at +0x1c (no reader found): 0; [4] kept at +0x18: when not 0 the
    /// object also listens to the Actor (+0x648) and 0x1420197d0 fires it under that value: 0, so only the death fires
    /// it (the Life listener 0x142019780); [5] the MiscAnimated HASH32 spawned on the corpse (0x141f20470):
    /// ContagionSpread; [7] a MiscEffectPacks row, read only when [5] is InvisibleMiscAnimated: 0. [1], [3] and [6]
    /// are not read.
    /// </summary>
    internal static uint[] ContagionDebuffData(int radiusUnits, double area)
    {
        uint radius = (uint)Math.Max(0, Math.Round(radiusUnits * area));
        return [radius, 0, 0, 0, 0, InvisibleMiscAnimatedHash, 0, ContagionDeathPack];
    }

    /// <summary>1.0.1's own art for the death: MiscAnimated's ContagionSpread is PoE1's purple circle on the ground, PoE2's is the
    /// effect pack ContagionDeath (MiscEffectPacks row 800: contagionAfflictedDeath.epk, the wisps and the rot left on the
    /// corpse), which the debuff plays on the dead monster when [5] is InvisibleMiscAnimated (0x141b37420).</summary>
    public const uint InvisibleMiscAnimatedHash = 1961802202, ContagionDeathPack = 800;

    private static uint[] ContagionDebuffData(SpellCast c) => ContagionDebuffData(c.Def.First.Radius, c.Area);

    // The bombs (Living Bomb) and the periodic work: damage over time and ground effects every DotTickSeconds, while any
    // is there (a scheduled entry of the engine; no tick of its own).
    private bool _spellTicking;

    // What a bleeding deals of its own rate: twice when its target moves or it is aggravated.
    private double OwnFactor(SpellDot d) => d.Aggravated || d.Key == "bleeding" && MonsterWalking(d.Monster) ? Poe2AilmentConstants.BleedingMovingFactor : 1;

    // The same, and nothing beside a stronger one: bleeding and ignite do not stack.
    private double BleedingFactor(SpellDot d, double now) => Outdoing(d).Any(other => now < other.Until) ? 0 : OwnFactor(d);

    // What the bleedings on a monster still deal of their rates, each while it is the strongest.
    private double BleedingLeft(int i, double now)
    {
        double left = 0, from = now;
        while (_spellDots.Where(d => d.Monster == i && d.Key == "bleeding" && from < d.Until).MaxBy(d => d.PerSecond) is { } next)
        {
            left += next.PerSecond * (next.Until - from);
            from = next.Until;
        }
        return left;
    }

    // What the i-th monster takes of damage over time of one type: its resistance. Armour and the
    // player's penetration count for hits only (KeywordPopups Bleeding, Ignite, Poison, Armour, Penetration). A shock comes in DamageMonster.
    private double MonsterDotTaken(int i, SpellDot d, double now) => d.Type is not { } type ? 1
        : DotTaken(i, type, now);

    // What the monster takes of a damage over time's own rate now. Withered and the increased physical damage taken are in one sum with
    // the shock that DamageMonster puts on it (virtual_physical_damage_taken_over_time_+% 0x142772a60). Which of several bleedings deals
    // its damage, and its own factor, are not in it (BleedingFactor, OwnFactor).
    private double DotTaken(SpellDot d, double now) =>
        AlsoTaken(d.Monster, now, WitheredTaken(d.Monster, now) + (CombatRules && d.Type == Poe2DamageType.Physical ? MonsterPhysicalTaken(d.Monster, now) : 0))
            * MonsterDotTaken(d.Monster, d, now) * StormfireFactor(d, now);

    private void SpellWakeTick(double now)
    {
        if (_spellTicking) return;
        _spellTicking = true;
        Schedule(now + DotTickSeconds, SpellDotTick);
    }

    private IEnumerable<byte[]> SpellDotTick(double now)
    {
        using var globalTick = measure?.Enter(null);
        var sent = new List<byte[]>();
        double dt = DotTickSeconds;
        foreach (var g in _spellGrounds.ToList())
        {
            if (now >= g.Until)
            {
                sent.AddRange(EndSpellGround(g, now));
                if (g.Ritual is { } ritual)
                {
                    sent.AddRange(CompleteRitual(ritual.Corpse, ritual.SkillId, now));
                    sent.AddRange(InscriptionExpired(ritual.SkillId, GemModifiers(ritual.SkillId), ritual.Corpse.Cell, now));
                }
                continue;
            }
            sent.AddRange(GroundBurns(g, now));
        }
        var accrued = new Dictionary<(int Monster, bool Chaos, bool Past), double>();
        var physical = new Dictionary<(int Monster, bool Chaos, bool Past), double>();
        var contributors = measure is null ? null : new Dictionary<(int Monster, bool Chaos, bool Past), List<long>>();
        // All first, as one that is paid or gone would count no more against the others.
        var dealt = _spellDots.Select(d => (d, DealtSeconds(d, now))).ToList();
        CountIgnited(dealt);
        foreach (var (d, lasted) in dealt)
        {
            if (!MonsterAlive(d.Monster))
            {
                ContagionDeath(d.Monster, now);     // a death DamageMonster did not see
                using var ended = measure?.Enter(measure.Emit("dot_end", now, null, MonsterId(d.Monster), new { d.Key, reason = "death" }, parent: d.Trace));
                _spellDots.Remove(d);
                _decay.Remove(d.Monster);
                continue;
            }
            double raw = d.Owed + d.PerSecond * OwnFactor(d) * lasted;
            if (d.Plagues != 0) GainPlague(d.Monster, d.Plagues, raw);
            d.Due += raw * DecayTick(d, d.OwedSeconds + lasted) * DotTaken(d, now) * DotFactor(d.Monster, now);     // on the exact amount: whole points lose it at a few damage a second
            (d.Owed, d.OwedSeconds, d.From) = (0, 0, now);
            d.Due = WithDotRest(d);
            if (d.Due >= 1 && FeedsSpectralFire(d.Monster, d.Key, Math.Floor(d.Due))) d.Due -= Math.Floor(d.Due);
            if (d.Due >= 1)
            {
                bool past = PastShieldKey(d.Key);
                var sum = (d.Monster, d.Chaos && (MonsterLinked(d.Monster, now) || !past && ShieldOf(d.Monster) > 0), past && ShieldOf(d.Monster) > 0);
                accrued[sum] = accrued.GetValueOrDefault(sum) + Math.Floor(d.Due);
                if (d.Physical) physical[sum] = physical.GetValueOrDefault(sum) + Math.Floor(d.Due);
                var component = measure?.Emit("dot_tick", now, null, MonsterId(d.Monster), new { key = d.Key, rate = d.PerSecond,
                    whole = (int)Math.Floor(d.Due), fraction = d.Due - Math.Floor(d.Due) }, parent: d.Trace);
                if (component is not null && contributors is not null)
                {
                    if (!contributors.TryGetValue(sum, out var ids)) contributors[sum] = ids = [];
                    ids.Add(component.Id);
                }
                if (IsPoisonKey(d.Key) && !d.Unstored) StorePlague(Math.Floor(d.Due));
                if (d.Breaks.Percent > 0)
                {
                    d.BreakDue += Math.Floor(d.Due) * d.Breaks.Percent / 100;
                    int broken = (int)d.BreakDue;
                    d.BreakDue -= broken;
                    if (broken > 0) sent.AddRange(BreakArmour(d.Breaks.SkillId, d.Monster, broken, now));
                }
                d.Due -= Math.Floor(d.Due);
            }
            // What lies on the ground gives its damage anew every tick: it stays one more, so that the part of a point goes on.
            if (now >= d.Until + (d.Key.StartsWith("ground:", StringComparison.Ordinal) ? dt : 0))
            {
                measure?.Emit("dot_end", now, null, MonsterId(d.Monster), new { d.Key, reason = "expired", remainder = d.Due }, parent: d.Trace);
                KeepDotRest(d);
                _spellDots.Remove(d);
                sent.AddRange(PoisonExpired(d, now));
            }
        }
        sent.AddRange(SpreadIgnites(now));
        foreach (var (sum, damage) in accrued)
        {
            var (i, chaos, past) = sum;
            if (!MonsterAlive(i)) continue;
            using var combined = measure?.Enter(measure.Emit("dot_application", now, null, MonsterId(i),
                new { contributors = contributors?.GetValueOrDefault(sum)?.ToArray(), amount = (int)damage }));
            (_bloodShare, _pastShield, _dotDamage) = (physical.GetValueOrDefault(sum) / damage, past, true);
            try { sent.AddRange(WithChaosShare(chaos ? 1 : 0, 1, () => DamageMonster(i, (int)damage, now, mitigated: true, hit: false))); }     // a death spreads a Contagion (OnMonsterKilled)
            finally { (_bloodShare, _pastShield, _dotDamage) = (0, false, false); }
            sent.AddRange(CrushedDotBreaks(i, physical.GetValueOrDefault(sum), now));
            if (MonsterAlive(i)) continue;
            foreach (var d in _spellDots.Where(d => d.Monster == i && d.Spreads is not null).ToList())
            {
                using var ended = measure?.Enter(measure.Emit("dot_end", now, null, MonsterId(i), new { d.Key, reason = "death_spread" }, parent: d.Trace));
                _spellDots.Remove(d);
            }
        }
        sent.AddRange(ShowDecay(now));
        _spellTicking = false;
        WakeLifeDrain(now);
        if (_spellDots.Count > 0 || _spellGrounds.Count > 0) SpellWakeTick(now);
        return sent;
    }

    private bool MonsterWalking(int i) => i < _monsterStates.Length && _monsterStates[i].Walk.Walking;

    // DamageMonster is dealing damage over time: no hit, so no stun and no warcry's empowerment. What the monster takes of it
    // (its resistance, a shock, its Toughness) is in the amount already.
    private bool _dotDamage;

    // The share of a damage over time of a type the i-th monster takes: its resistance and curses, without the player's
    // penetration (hits only).
    private double DotTaken(int i, Poe2DamageType type, double now) => CombatRules ? RulesTaken(i, type, now, byPlayer: false)
        : MonsterTakenMore(i, (Poe2SkillKinds.Element)(1 << (int)type), now);

    // For the life bars (InstanceSessionPoe2.LifeDrain.cs): what a debuff deals a second now, before DotFactor; a weaker bleeding or ignite
    // beside a stronger one deals nothing. The extra damage of Decay is left out.
    private double DotRateNow(SpellDot d, double now) => d.PerSecond * (StrongestOnly(d.Key) ? BleedingFactor(d, now) : OwnFactor(d)) * DotTaken(d, now);

    // What it has done by `at` and SpellDotTick has not dealt yet, in points of the monster's life.
    private double DotUnpaid(SpellDot d, double at) =>
        d.Due + (d.Owed + d.PerSecond * OwnFactor(d) * DealtSeconds(d, at)) * DotTaken(d, at) * DotFactor(d.Monster, at);

    // All of that has been dealt.
    private static void DotPaid(SpellDot d, double at) =>
        (d.Due, d.Owed, d.OwedSeconds, d.From) = (0, 0, 0, Math.Max(d.From, Math.Min(at, d.Until)));

    // A monster died. With Contagion on it, the Contagion (once more spread), the other chaos damage over time debuffs and
    // the curses go to every monster within the radius, each poison to skill_spreads_each_poison_X_times... of them that have not
    // had it. The damage over time starts its full duration again: the gem's text before 1.0 said it and "all other Chaos damage over time
    // debuffs spread to nearby enemies and refresh their durations", today's text says neither (PoE1's are "not reset"; not
    // checked on a live 1.0.1). Curses keep the time they had left: no rule found.
    private void ContagionDeath(int dead, double now)
    {
        var had = _spellDots.Where(d => d.Monster == dead && d.Until > now).ToList();
        if (had.FirstOrDefault(d => d.Spreads is not null) is not { } contagion || ReferenceEquals(_contagiousCorpses.GetValueOrDefault(dead), contagion)) return;
        var others = had.Where(d => d != contagion && d.Chaos && d.Spreads is null && !d.Key.StartsWith(GroundDotKey, StringComparison.Ordinal)).ToList();
        var curses = DebuffsOn(dead, now).Where(d => d.Kind == Poe2SkillKinds.Kind.Curse).ToList();
        var at = MonsterCell(dead, now);
        _contagiousCorpses[dead] = contagion;
        // Once the blow is dealt out: what spreads may meet monsters the same blow kills.
        Schedule(now, t => ContagionSpread(contagion, others, curses, dead, at, t));
    }

    private IEnumerable<byte[]> ContagionSpread(SpellDot contagion, List<SpellDot> others, List<Debuff> curses, int dead, (int X, int Y) at, double now)
    {
        var c = contagion.Spreads!;
        double radius = SpellRadius(c.Def.First.Radius, c);
        var near = Enumerable.Range(0, _monsters.Count).Where(i => i != dead && MonsterTargetable(i, now) && InArea(i, at, radius, now))
            .OrderBy(i => Distance(MonsterCell(i, now), at)).ToList();
        var sent = new List<byte[]>();
        foreach (int i in near)
        {
            Provoke(i);
            sent.AddRange(SpellInfect(c, i, now, contagion.Spread + 1));
            foreach (var d in others.Where(d => !IsPoisonKey(d.Key)))
                sent.AddRange(SpellAddDot(i, d.Key, d.PerSecond, now + d.Seconds, now, d.Buff == EssenceDrainDebuff ? d.Buff : null, passedOn: true));
            foreach (var curse in curses) sent.AddRange(LandCurse(i, curse, now));
            sent.Add(InstanceContagionPoe2.Source(MonsterId(i), MonsterId(dead)));      // first: the particles read it as they start
            sent.Add(InstanceContagionPoe2.Play(MonsterId(i)));
        }
        int poisons = Math.Max(1, c.Def.First.Stat("skill_spreads_each_poison_X_times_across_available_targets_when_spreading_poisons"));
        foreach (var poison in others.Where(d => d.Key.StartsWith("poison:", StringComparison.Ordinal)))
        {
            poison.Had.Add(dead);
            foreach (int to in near.Where(i => !poison.Had.Contains(i)).Take(poisons).ToList())
                sent.AddRange(AddPoison(to, "poison", poison.PerSecond, poison.Seconds, poison.Limit, poison.Had, now, poison.Breaks));
        }
        return sent;
    }

    // ---- Living Bomb, Lightning Warp ----

    internal sealed record SpellBomb(int Monster, SpellCast Cast, double Until, long Life, CombatMeasurementPoe2.Link? Trace);

    internal readonly List<SpellBomb> _spellBombs = [];

    // How many of a skill's things may be there at once: its own number with virtual_total_limit_+, twice with skill_has_double_limit.
    private int LimitOf(SpellCast c, int own) => ModifiersOf(c.Cast) is var m ? Math.Max(1, (own + m.LimitAdded) * (m.Stat("skill_has_double_limit") != 0 || SkillStatBag(c.SkillId).GetValueOrDefault("skill_has_double_limit") != 0 ? 2 : 1)) : own;

    // The bomb goes into the monster aimed at, or picked (SpellPick); as many at a time as
    // living_bomb_number_of_bombs_allowed (0x142763b60: the base and virtual_total_limit_+, doubled by skill_has_double_limit; the oldest goes).
    private IEnumerable<byte[]> SpellPlantBomb(SpellCast c, (int X, int Y) at, double now)
    {
        // A copy (Spell Cascade) lands beside the aim: it picks round its own place, not round the aim again.
        int? monster = c.Target is int t && MonsterAlive(t) ? t
            : SpellNearest(at, BombPickCells, Enumerable.Range(0, _monsters.Count).Where(i => BossUntargetable(i, now)).ToHashSet(), now);
        if (monster is not int m) return [];
        int limit = LimitOf(c, c.Def.First.Stat("living_bomb_base_number_of_bombs_allowed", 1));   // 0x142763b60
        while (_spellBombs.Count(b => b.Cast.SkillId == c.SkillId) >= limit) _spellBombs.Remove(_spellBombs.First(b => b.Cast.SkillId == c.SkillId));
        Provoke(m);
        _spellBombs.Add(new(m, c, now + Math.Max(1000, c.Def.First.DurationMs) / 1000.0,
            LifeLessShieldTaken(m), measure?.Emit("plant_bomb", now, PlayerId, MonsterId(m), new { limit }, c.SkillId)));
        if (!_bombTicking) { _bombTicking = true; Schedule(now, SpellBombStep); }
        return [];
    }

    private bool _bombTicking;

    // The seeds are looked at with every frame, so one bursts with the damage that is enough, not at the next tick of the damage
    // over time.
    private IEnumerable<byte[]> SpellBombStep(double now)
    {
        var sent = SpellBombTick(now).ToList();
        if (_spellBombs.Count > 0) Schedule(now + 1 / 30.0, SpellBombStep); else _bombTicking = false;
        return sent;
    }

    // "Dealing enough damage to the enemy, or killing it outright, causes the seed to explode": 200 % of its ailment
    // threshold since it was planted (living_bomb_damage_threshold_%_of_ailment_threshold). One whose duration ends is lost.
    // Living Bomb's leaves a fire infusion.
    private IEnumerable<byte[]> SpellBombTick(double now)
    {
        var sent = new List<byte[]>();
        foreach (var b in _spellBombs.ToList())
        {
            bool enough = b.Life - LifeLessShieldTaken(b.Monster) >= MonsterAilmentThreshold(b.Monster) * b.Cast.Def.First.Stat("living_bomb_damage_threshold_%_of_ailment_threshold", 200) / 100.0;
            if (now < b.Until && !enough && MonsterAlive(b.Monster)) continue;
            _spellBombs.Remove(b);
            if (!enough && MonsterAlive(b.Monster)) continue;
            if (b.Cast.Def.Types.Contains("GeneratesInfusion"))   // not Untether's
                LeaveInfusion(InfusionPoe2.Fire, MonsterCell(b.Monster, now), b.Cast.SkillId, now);
            using var trigger = measure?.Enter(measure.Emit("trigger", now, PlayerId, MonsterId(b.Monster),
                new { reason = enough ? "damage" : "target_dead" }, b.Cast.SkillId, parent: b.Trace));
            // The client's bomb bursts by itself only when its time is up: an event without data sets it off (0x1416cfc50).
            sent.AddRange(ActionEvent(b.Cast, 0, []));
            sent.AddRange(SpellHitArea(b.Cast, b.Cast.Def.Main!, MonsterCell(b.Monster, now), SpellRadius(b.Cast.Def.First.Radius, b.Cast), now));
        }
        return sent;
    }

    // ---- the hit ----

    /// <summary>The action hit flags of a spell hit: damage dealt (0x4000), a spell (0x0080) and bit 1 &lt;&lt; type per
    /// damage type (physical 0x01, fire 0x02, cold 0x04, lightning 0x08, chaos 0x10: Chaos Bolt's 0x4090 of wave 26 and
    /// the melee hits' physical bit 0x01 fit it; not seen live for the others).</summary>
    public static ushort SpellHitFlags(IEnumerable<Poe2DamageType> types) =>
        (ushort)(0x4080 | types.Aggregate(0, (f, t) => f | 1 << (int)t));

    // The factor of a spell's own damage over time of a type.
    // `ms`: how long it lasts, as far as it has a duration. Acute Affliction: "{0}% more non-Ailment damage over time if their duration is
    // less than one second".
    private double SpellDotMore(SpellCast c, Poe2DamageType type, int ms = 0) => (SpellsDeal(type) ? 1 : 0) * c.More * FlaskSpellMore(c.SkillId, type) * SpellDotIncreases(c, type) * (100 + (c.Way?.More ?? 0)) / 100 * WithWay(c.Way,
        () => ModifiersOf(c.Cast) is var m ? m.OverTimeFactor(TypeOf(type), StateConditions(m, c.SkillId, observationTime), (c.Def.DotPart ?? c.Def.Main)?.Flags)
            * (ms is > 0 and < 1000 ? 1 + m.Stat("support_swift_affliction_non_ailment_damage_over_time_+%_final_if_duration_below_1_second") / 100.0 : 1) : 1);

    // total_<type>_dot_multiplier_+ (fire 0x14274d610, chaos 0x14274d9c0): a factor of its own on every skill's damage over time
    // (0x1426d82b3, 0x1426e0383 and their like). The ailments do not read it.
    private double DotMultiplier(Poe2DamageType type) => !Poe2PassiveStats.Enabled ? 1
        : Math.Max(0, 1 + S(PassiveStatBag(), $"{type.ToString().ToLowerInvariant()}_dot_multiplier_+") / 100.0);

    // The supports' damage on a spell's hit on the i-th monster by type: conversion, gain, the types they remove and each
    // type's "more" with the conditions the hit meets. `area`: whether the stat set that hits has is_area_damage.
    private List<(Poe2DamageType Type, int Amount)> SpellSupported(SkillModifiers mods, List<(Poe2DamageType Type, int Amount)> rolled, int i,
        uint skillId, bool calculated = false, bool area = true)
    {
        if (mods.IsEmpty) return rolled;
        var split = DamagePoe2.From(t => rolled.Where(r => TypeOf(r.Type) == t).Sum(r => (double)r.Amount));
        var supported = mods.Apply(split, conditions: HitConditionsOn(i, mods, skillId), pierced: _hitPierced, calculated: calculated, area: area);
        return [.. DamagePoe2.Types.Select(t => (SpellType(t), (int)Math.Round(supported[t], MidpointRounding.AwayFromZero))).Where(r => r.Item2 > 0)];
    }

    private static DamageType TypeOf(Poe2DamageType type) => type switch
    {
        Poe2DamageType.Fire => DamageType.Fire, Poe2DamageType.Cold => DamageType.Cold, Poe2DamageType.Lightning => DamageType.Lightning,
        Poe2DamageType.Chaos => DamageType.Chaos, _ => DamageType.Physical,
    };

    private static Poe2SkillKinds.Element ElementOf(Poe2DamageType type) => type switch
    {
        Poe2DamageType.Fire => Poe2SkillKinds.Element.Fire, Poe2DamageType.Cold => Poe2SkillKinds.Element.Cold,
        Poe2DamageType.Lightning => Poe2SkillKinds.Element.Lightning, Poe2DamageType.Chaos => Poe2SkillKinds.Element.Chaos,
        _ => Poe2SkillKinds.Element.Physical,
    };

    // One spell hit on the i-th monster: each element rolled and scaled, the supports' damage by type, each part against
    // the monster's resistance, the engine's hit (0x1cd with the elements' flags, 0x1cf, the death), the cull, the
    // ailments, and the spell's damage over time on it (Essence Drain). A projectile's hit names the cast's detached clone, the action that owns the client's projectile
    // (InstanceSkillsPoe2.ProjectileHit).
    private IEnumerable<byte[]> SpellHit(SpellCast c, SpellPayload part, int i, (double X, double Y) from, double now,
        bool projectile = false, bool burst = false)
    {
        if (_energised is not { } barrier || !projectile || burst || _monsterLife[i] <= 0) return SpellHitTraced(c, part, i, from, now, projectile, burst);
        var point = MonsterCell(i, now);
        return [.. SpellHitTraced(c, part, i, from, now, projectile, burst), .. VoltaicBeams(barrier, i, point, now)];
    }

    private IEnumerable<byte[]> SpellHitTraced(SpellCast c, SpellPayload part, int i, (double X, double Y) from, double now, bool projectile, bool burst)
    {
        if (MonsterTrace is not { } trace || _monsterLife[i] <= 0) return SpellHitOnce(c, part, i, from, now, projectile, burst);
        // Lab only, as HitMonster's line for an attack.
        int before = _monsterLife[i];
        var sent = SpellHitOnce(c, part, i, from, now, projectile, burst).ToList();
        var (at, her) = (MonsterCell(i, now), PlayerCellAt(now));
        TraceArea(i, now);
        trace($"lab-set {MonsterId(i)} {part.Id}");      // which of the spell's stat sets the next line's hit is of
        trace(FormattableString.Invariant($"lab-hit {MonsterId(i)} by {c.Def.EffectId} actor {c.Cast.Caster ?? PlayerId} from {from.X:0},{from.Y:0} at {at.X},{at.Y} her {her.X},{her.Y} life {before}->{_monsterLife[i]}"));
        return sent;
    }

    // Lab only: a projectile leaves now; `late` seconds after its own time.
    private void TraceShot(string effect, double x, double y, double ux, double uy, double speed, double late, uint? actor = null) =>
        MonsterTrace?.Invoke(FormattableString.Invariant($"lab-shot {effect} actor {actor ?? PlayerId} late {late * 1000:0.0} from {x:0.##},{y:0.##} way {ux:0.###},{uy:0.###} speed {speed:0.0}"));

    private IEnumerable<byte[]> SpellHitOnce(SpellCast c, SpellPayload part, int i, (double X, double Y) from, double now,
        bool projectile = false, bool burst = false)
    {
        if (!MonsterAlive(i) || part.Hit.Count == 0 || BossTakesNone(i, now)) return [];
        if (c.Cast.Caster is uint caster) return FindMinion(caster) is { } companion ? [.. CompanionSpellHit(companion, c, part, i, from, now), .. projectile && !burst ? SpiritsOnHit(c, now) : []] : [];
        part = WithCurseGain(part, i, now);
        using var impact = measure?.Enter(measure.Emit("spell_impact", now, PlayerId, MonsterId(i), new { more = c.More }, c.SkillId));
        // The part's damage by the client's calculators (the player's increases in it), else the gem's own values with
        // the passives' increase applied in HitMonster (wave 101).
        var offence = OffenceCalc ? PlayerOffenceLocked(c.Cast, now, part, Poe2PassiveStats.Enabled ? TargetIncrease(i, CombatStatsLocked(now), attack: false, projectile, now) + OwnVersusFrozen(c.SkillId, i, now) : 0, DamageAddedAgainst(i, now), projectile ? _wallAdded : null, i) : null;
        var calculated = offence is null ? null : SpellDamageOf(offence);
        var hits = calculated ?? part.Hit;
        if (hits.Count == 0) return [];
        bool fullLife = AtFullLife(i);   // before the hit: what the hit then inflicts is on a full-life enemy (inferred)
        // What the supports and the use's way make of a roll: the lucky critical's better roll goes the same steps as the first.
        List<(Poe2DamageType Type, int Amount)> ByWay(List<(Poe2DamageType Type, int Amount)> of)
        {
            of = WithWay(c.Way, () => SpellSupported(ModifiersOf(c.Cast), of, i, c.SkillId, calculated is not null, part.Flags.Contains("is_area_damage")));
            return c.Way is { More: not 0 } empowered ? [.. of.Select(r => (r.Type, (int)Math.Round(r.Amount * (100 + empowered.More) / 100.0, MidpointRounding.AwayFromZero)))] : of;
        }
        var raws = new List<(int Raw, bool Lucky)>();
        var rolled = hits.Select(h =>
        {
            int raw = h.Type == Poe2DamageType.Lightning && ModifiersOf(c.Cast).Stat(AtItsEnds) != 0 ? CombatRandom.NextDouble() < 0.5 ? h.Minimum : h.Maximum : Roll((h.Minimum, h.Maximum));
            // One more roll, by whichever luck: a hit is lucky only once.
            bool luck = h.Type == Poe2DamageType.Physical && PhysicalIsLucky || LuckyChance(i, h.Type == Poe2DamageType.Lightning, now) is > 0 and var lucky && Roll(lucky);
            if (luck) raw = Math.Max(raw, Roll((h.Minimum, h.Maximum)));
            raws.Add((raw, luck));
            int amount = (int)Math.Round(raw * c.More, MidpointRounding.AwayFromZero);
            measure?.Emit("damage_roll", now, PlayerId, MonsterId(i), new { type = h.Type.ToString(), h.Minimum, h.Maximum, raw, amount, more = c.More }, c.SkillId);
            return (h.Type, Amount: raw > 0 ? Math.Max(1, amount) : 0);
        }).ToList();
        rolled = ByWay(rolled);
        if (offence is not null && SpellCriticalFactor(c.Cast, offence, i, now, projectile) * ParriedSpellMore(i, now) is var factor and not 1)
        {
            // Lucky: each type rolled again, the better roll counts.
            if (LuckySpellCritical()) rolled = ByWay([.. hits.Select((h, k) => (h.Type, Math.Max(raws[k].Raw, raws[k].Lucky ? 0 : Roll((h.Minimum, h.Maximum))) is > 0 and var best
                ? Math.Max(1, (int)Math.Round(best * c.More, MidpointRounding.AwayFromZero)) : 0))]);
            rolled = [.. rolled.Select(r => (r.Type, (int)Math.Round(r.Amount * factor, MidpointRounding.AwayFromZero)))];
        }
        if (Keystone(AvatarOfFire)) rolled = [.. rolled.Where(r => r.Type == Poe2DamageType.Fire)];
        if (NoElementalDamage) rolled = [.. rolled.Where(r => r.Type is Poe2DamageType.Physical or Poe2DamageType.Chaos)];
        var spirit = SpiritHitMore(i, now, calculated is not null);
        double own = MonsterChillSlow(i, now) > 0 ? 1 + SkillStatBag(c.SkillId).GetValueOrDefault("active_skill_damage_+%_final_vs_chilled_enemies") / 100.0 : 1;   // Ice Nova's quality
        // Frostbolt's quality: "more Projectile Damage after Piercing an Enemy".
        if (projectile && _hitPierced > 0) own *= 1 + SkillStatBag(c.SkillId).GetValueOrDefault("active_skill_projectile_damage_+%_final_if_pierced_enemy") / 100.0;
        if (_hitBy is null) own *= DemonSpellMore();
        rolled = [.. rolled.Select(r => (r.Type, (int)Math.Round(r.Amount * spirit[TypeOf(r.Type)] * own, MidpointRounding.AwayFromZero)))];
        GainAffinity(DamagePoe2.From(e => rolled.Where(r => TypeOf(r.Type) == e).Sum(r => (double)r.Amount)), now);
        bool wasFrozen = FrozenForSkills(i, now);
        double physical = rolled.Where(r => r.Type == Poe2DamageType.Physical).Sum(r => (double)r.Amount);
        (_hitChords, _hitArrow) = (Chords.None, Arrows.None);
        int impales = ImpalesInflicted(i, c.SkillId, LastSpellCritical, null, now) + CrystalImpales(c, part);
        var extracted = new List<byte[]>();
        bool poisoned = HasBuff(MonsterId(i), "poison", now);
        var impaled = ExtractImpale(i, c.SkillId, now, extracted, impales, spell: true);
        if (impaled.Physical > 0) rolled = [.. rolled, (Poe2DamageType.Physical, WholeHit(impaled.Physical))];
        if (impaled.Chaos > 0) rolled = [.. rolled, (Poe2DamageType.Chaos, WholeHit(impaled.Chaos))];
        if (impaled.Lightning > 0) rolled = [.. rolled, (Poe2DamageType.Lightning, WholeHit(impaled.Lightning))];
        if (c.Cast.PinnedGain > 0 && PinOf(i, now) is not null && _hitBy is null)
            rolled = [.. rolled, (Poe2DamageType.Physical, WholeHit(rolled.Sum(r => (double)r.Amount) * c.Cast.PinnedGain / 100))];
        bool pierced = CombatRules && IgnoresReduction();
        if (MonsterMoltenGold(i, now))
        {
            var gilded = AsGilded(i, DamagePoe2.From(e => rolled.Where(r => TypeOf(r.Type) == e).Sum(r => (double)r.Amount)), now);
            rolled = [.. new[] { Poe2DamageType.Physical, Poe2DamageType.Fire, Poe2DamageType.Cold, Poe2DamageType.Lightning, Poe2DamageType.Chaos }
                .Select(t => (t, WholeHit(gilded[TypeOf(t)]))).Where(r => r.Item2 > 0)];
        }
        double Taken((Poe2DamageType Type, int Amount) r) => CombatRules && r.Type == Poe2DamageType.Physical
            ? PhysicalHitTaken(i, r.Amount, now, pierced) : r.Amount * MonsterTakenMore(i, ElementOf(r.Type), now, c.SkillId) * TypeTakenMore(i, r.Type, now, byPlayer: _hitBy is null);
        _ignoresPositiveResistance = offence is not null && LastSpellCritical && CriticalsIgnoreResistance(now);
        _criticalHit = LastSpellCritical;
        var met = new List<(Poe2DamageType Type, double Damage)>();
        _hitEmpowered = EmpoweredSpell(c);
        try { met.AddRange(rolled.Select(r => (r.Type, Taken(r)))); }
        finally { _hitEmpowered = false; }
        double taken = met.Sum(r => r.Damage);
        if (MonsterTrace is not null) TraceParts(i, DamagePoe2.From(e => met.Where(r => TypeOf(r.Type) == e).Sum(r => r.Damage)), LastSpellCritical);
        _criticalHit = false;
        if (offence is not null) EnergyOnSpellCritical(c.SkillId, taken, i, now);
        int before = _monsterLife[i];
        bool critical = offence is not null && LastSpellCritical && _hitBy is null;
        bool culls = (part.Has(CullFlag) || SpellFlag(part, "spells_have_culling_strike") || WornFlag(CullFlag) || LastSpellCritical && CriticalsCull()) && InCullRange(i);   // before the damage (KeywordPopups CullingStrike)
        // A hit whose every type the supports take away (Pure Brutality on fire) deals nothing.
        double chaos = met.Where(r => r.Type == Poe2DamageType.Chaos).Sum(r => r.Damage);
        _ignoresPositiveResistance = false;
        bool wasShocked = now < SpellAilmentOf(i).ShockUntil, wasBroken = MonsterArmourFullyBroken(i, now);
        var was = LookBefore(i, now);
        short? push = SpellKnockbackOf(c, part, i, from);
        (_bloodShare, _bloodOfHit) = (_hitBy is null && taken > 0 ? HitBloodShare(met.Where(r => r.Type == Poe2DamageType.Physical).Sum(r => r.Damage) / taken) : 0, true);
        var sent = new List<byte[]>(WithChaosShare(chaos, taken, () => WithParts(DamagePoe2.From(e => met.Where(r => TypeOf(r.Type) == e).Sum(r => r.Damage)), () => HitMonster(c.Cast, i, WholeHit(taken), now,
            flags: SpellHitFlags((rolled.Count > 0 ? rolled.Select(r => r.Type) : hits.Select(h => h.Type)).Distinct()),
            projectile: projectile, calculated: calculated is not null, byType: true,
            origin: push is null ? null : ((int)Math.Round(from.X), (int)Math.Round(from.Y)), knockback: push)),
            met.Where(r => r.Type == Poe2DamageType.Physical).Sum(r => r.Damage), met.Where(r => r.Type == Poe2DamageType.Cold).Sum(r => r.Damage)));
        (_bloodShare, _bloodOfHit) = (0, false);
        NoteDealt(_hitsDealt, now);
        if (critical)
        {
            OnOwnCritical(c.SkillId, i, melee: false, now);
            sent.AddRange(TriggerElementalStorm(rolled, i, now));
        }
        sent.AddRange(extracted);
        sent.AddRange(AfterExtraction(i, c.SkillId, impaled, poisoned, now));
        double coldOfHit = rolled.Where(r => r.Type == Poe2DamageType.Cold).Sum(r => (double)r.Amount);
        sent.AddRange(ImpaleMonster(i, ColdImpales(c, part) ? physical + coldOfHit : ImpaleBase(physical, coldOfHit, c.SkillId, now), impales, c.SkillId, now, spell: true));
        if (_hitBy is null) sent.AddRange(AnvilsWeight(c.SkillId, i, taken, now));
        if (_hitBy is null) sent.AddRange(ChaosBreaks(c.SkillId, i, chaos, now));
        sent.AddRange(CrushedBreaks(c.SkillId, i, rolled.Where(r => r.Type == Poe2DamageType.Physical).Sum(Taken), now));
        if (_hitBy is null) sent.AddRange(CrushMonster(c.SkillId, i, now));
        if (_hitBy is null && LastSpellCritical) sent.AddRange(LoseRageOnCritical(ModifiersOf(c.Cast), now));
        if (wasShocked) sent.AddRange(Fulminate(i, c.SkillId, c.Cast.Sequence, DamagePoe2.From(e => rolled.Where(r => TypeOf(r.Type) == e).Sum(r => (double)r.Amount)), now));
        if (MonsterAlive(i) && (culls |= NodeCulls(i, before, attack: false, now))) sent.AddRange(Cull(i, now));
        else if (culls && _hitBy is null) sent.AddRange(SupportsOnCull(ModifiersOf(c.Cast), i, now));      // the blow itself took the rest
        sent.AddRange(ExposeAndWitherOnHit(i, c.SkillId, now));
        // Chaos Bolt of the Withered Wand: so many Withered with each hit (1, 2 from level 10, 3 from 19).
        if (part.Stat("apply_x_wither_on_hit") is > 0 and var withers && MonsterAlive(i))
            for (int n = 0; n < withers; n++)
                sent.AddRange(Wither(i, part.Stat("active_skill_withered_base_duration_ms") / 1000.0 * GemModifiers(c.SkillId).DurationMultiplier, c.SkillId, now));
        // "Breaks Armour equal to {0}% of Physical Damage dealt".
        if (part.Stat("armour_break_physical_damage_%_dealt_as_armour_break") is > 0 and var ownBreaks && MonsterAlive(i))
            sent.AddRange(BreakArmour(c.SkillId, i, (int)(rolled.Where(r => r.Type == Poe2DamageType.Physical).Sum(Taken) * ownBreaks / 100), now));
        sent.AddRange(UniqueAfterHit(i, before, attack: false, c.SkillId, now, wasBroken, wasFrozen));
        BreakOwnArmour(rolled.Where(r => r.Type == Poe2DamageType.Physical).Sum(Taken), now);
        if (projectile && !burst) sent.AddRange(SpiritsOnHit(c, now));   // the projectile itself, not what bursts from it
        if (wasFrozen) sent.AddRange(BreakFrozen(c.SkillId, i, physical, now));
        if (MonsterTargetable(i, now))
        {
            _blackflameHit = Blackflame(c.Cast);
            sent.AddRange(SpellApplyAilments(c, part, i, rolled, now));
            _blackflameHit = false;
            sent.AddRange(BreakByDamage(c.SkillId, i, physical, now));
            if (part.Stat("fungal_terrain_hinder_on_hit_%") is > 0 and var hinders && Rolled(hinders / 100.0)) sent.AddRange(HinderMonster(i, c.SkillId, now));
            sent.AddRange(HinderOnSpellHit(i, c.SkillId, now, SpellStat(part, "spells_chance_to_hinder_on_hit_%")));
            if (part.Stat("global_chance_to_blind_on_hit_%") is > 0 and var blinds && Chance(blinds)) sent.AddRange(BlindMonster(i, now, c.SkillId));
            // "Break Armour on Critical Hit with Spells equal to {0}% of Physical Damage dealt".
            if (LastSpellCritical && physical > 0 && Poe2PassiveStats.Enabled && S(PassiveStatBag(), "armour_break_equal_to_%_physical_damage_dealt_on_critical_strike_with_spells") is > 0 and var breaks)
                sent.AddRange(BreakArmour(c.SkillId, i, (int)(physical * breaks / 100), now));
            // Concussive Spells.
            if (HitDebuffs && LastSpellCritical && physical > 0 && ModifiersOf(c.Cast).Stat("spell_daze_on_critical_hit_dealing_physical_damage") != 0) sent.AddRange(DazeMonster(i, now, c.SkillId));
            sent.AddRange(BlindFullLife(c.SkillId, i, fullLife, now));
        }
        if (MonsterAlive(i)) sent.AddRange(ElementalDischarge(c.SkillId, ModifiersOf(c.Cast), i, now));
        if (c.Cast.By is null) sent.AddRange(TriggersAfterHit(c.SkillId, ModifiersOf(c.Cast), i, was, LastSpellCritical, now));
        if (c.Cast.By is null && _groundingRods.Count > 0 && part.Has(LightningFlag)) sent.AddRange(RodStruck(i, MonsterCell(i, now), now));
        if (!c.Cast.Is("SkillGrantedBySupport") && rolled.Any(r => r.Type == Poe2DamageType.Lightning && r.Amount > 0)) sent.AddRange(SummonLivingLightning(c.SkillId, i, now));
        int stays = part == c.Def.Main && c.Def.DotPart is { DurationMs: > 0 and var its } ? its : 1000;
        if (c.Cast.Is("Cold") && c.Cast.Is("Spell")) sent.AddRange(CallMoonbeams(i, c.SkillId, now));
        if (part == c.Def.Main && c.Def.Kind == SpellKind.Projectile && c.Def.DotPart is { } dotPart && dotPart != part && MonsterAlive(i))
        {
            double drained = DrainedAilmentMore(c, dotPart, i, now, sent);
            foreach (var (type, perSecond) in dotPart.Dot)
                sent.AddRange(SpellAddDot(i, $"{c.SkillId}:{type}", perSecond * SpellDotMore(c, type, stays) * AgonyMore(c, fullLife) * drained, now + stays / 1000.0, now,
                    c.Def.EffectId == "EssenceDrainPlayer" ? EssenceDrainDebuff : null));
        }
        return sent;
    }

    private int SpellMaximumLife(int i) => Math.Max(1, (int)_monsters[i].Object.Life);
}

/// <summary>The keys of K1's spells in the skill registry (their own type: a static field of the session would not be set
/// yet when the registry is built in the session's type initializer).</summary>
public static class Poe2SpellKeys
{
    /// <summary>The spells K1 plays, by GrantedEffects Id: the skill gems' and the weapons' own (staves, wands; Chaos
    /// Bolt stays on its live-tested path of wave 26).</summary>
    public static readonly IReadOnlyList<string> All =
    [
        // Skill gems (tier 1 to 13).
        "SparkPlayer", "IceNovaPlayer", "FrostBombPlayer", "FlameWallPlayer", "ContagionPlayer", "VolcanoPlayer", "EntanglePlayer",
        "BoneCagePlayer", "EssenceDrainPlayer", "FireballPlayer", "FrostDartsPlayer", "LivingBombPlayer", "OrbOfStormsPlayer",
        "ArcPlayer", "BonestormPlayer", "EmberFusilladePlayer", "FrostboltPlayer", "SnapPlayer", "ThunderstormPlayer",
        "DetonateDeadPlayer", "ProfaneRitualPlayer", "FrostWallPlayer", "IncineratePlayer", "LightningWarpPlayer",
        "ThrashingVinesPlayer", "BallLightningPlayer", "CometPlayer", "FirestormPlayer", "HexblastPlayer", "TornadoPlayer",
        "EyeOfWinterPlayer", "FlameblastPlayer", "LightningConduitPlayer",
        // The weapons' own spells (ItemInherentSkills) and the other player spells of gems.json.
        "FireboltPlayer", "FreezingShardsPlayer", "LightningBoltPlayer", "SolarOrbPlayer", "ReapPlayer", "SoulrendPlayer",
        "EnervatingNovaPlayer", "BoneBlastPlayer", "PowerSiphonPlayer", "VolatileDeadPlayer", "CorpseCloudPlayer",
        "ExsanguinatePlayer", "CoilingBoltsPlayer", "IcestormPlayer", "FrostflameNovaPlayer", "MomentOfVulnerabilityPlayer",
        "GrimPillarsPlayer", "BitterDeadPlayer", "DetonateLivingPlayer", "VileDisruptionPlayer", "HisWinnowingFlamePlayer",
        "HisFoulEmergencePlayer", "ScatteringCalamityPlayer",
    ];

    /// <summary>The channelled spells: one action for the whole hold (the engine's echo off, the first use sends it).</summary>
    public static readonly IReadOnlySet<string> Channels = new HashSet<string> { "IncineratePlayer", "FlameblastPlayer", "VolcanoPlayer", "BonestormPlayer" };
}
