using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The Master at Arms' warband skills (build 27491293): Forge of the Molten One, Tempest of the Snowy Peaks and Conduit of the
/// Stormy Seas. Each hurls the main hand's weapon to the aim, where it stands as an object (MiscObjects RedbladeForge,
/// MutewindTempest, BrinerotConduit) for its duration or until its hits are used up; "Reusing this Skill recalls your weapon", and
/// until then it "Cannot Attack with thrown weapon": the weapon set it was thrown from. What each sets off is dealt "by your thrown
/// weapon" (its triggered effects, gems.json "triggered").
/// <list type="bullet">
/// <item><b>Forge</b>: every redblade_forge_stack_interval_ms within its radius gives the player a Redblade-Forged (buff
/// redblade_forge, BuffLimit 10); a strike consumes one for a flare (RedbladeForgeFlarePlayer). A slam that reaches the sphere
/// makes it erupt (RedbladeForgeEruptionPlayer).</item>
/// <item><b>Tempest</b>: a projectile of the player's that touches it becomes a copy that flies on for tornado_shot_projectile_range
/// (0x141cf8ad0: as Tornado Shot's, but not turned and at full damage) and bursts where it ends (MutewindTempestSnowballPlayer);
/// a slam costs it tempest_of_the_mutewind_durability_consumed_by_slams and bursts under every enemy in its radius after
/// mutewind_slam_trigger_delay_ms. With Myriad Flurry three stand (number_of_sacrificed_weapons_to_create, 0x14282d4f0), 40% less
/// durable, and a projectile touches them without being copied.</item>
/// <item><b>Conduit</b>: a strike on it raises a Living Conduit, a projectile through it a Brinerot Arc. Several weapons stand in
/// equal shares of the turn round the aim, the first a quarter to the side, active_skill_secondary_area_of_effect_radius away (0x1420240e0).</item>
/// </list>
/// Inferred: one copy of a projectile (the data names no number); the flare's width (our cone, its tip drawn back by
/// active_skill_cone_pullback_%); the arcs leave towards the nearest enemy; stacks stay until consumed; the time inside the
/// sphere counts only while in it; a projectile that is not copied still uses up a hit of the tempest (Avalanche names tempests
/// destroyed by projectiles). Open for the lab: what the client expects for the recall, and the durability buffs.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string ForgeEffect = "RedbladeForgePlayer", MutewindTempestEffect = "MutewindTempestPlayer", ConduitEffect = "BrinerotConduitPlayer",
        FlareEffect = "RedbladeForgeFlarePlayer", EruptionEffect = "RedbladeForgeEruptionPlayer", SnowballEffect = "MutewindTempestSnowballPlayer",
        LivingConduitEffect = "BrinerotLivingLightningPlayer", LivingConduitBolt = "BrinerotLivingLightningZapPlayer", ArcEffect = "BrinerotArcingLightningPlayer",
        ForgedBuff = "redblade_forge";
    internal const int ForgedMost = 10;
    public const string ForgeObject = "Metadata/Effects/Spells/duelist_redblade_forge/redblade_forge",
        TempestObject = "Metadata/Effects/Spells/tempest_of_the_mutewind/tempest", ConduitObject = "Metadata/Effects/Spells/duelist_brinerot_conduit/conduit";

    // object_size of the three .ot.
    private static double ThrownSize(string effect) => effect == ForgeEffect ? 6 : 16;

    // Its triggered effect, what it takes to use it up, the element of its weapon that is added while it is out.
    // In a class of its own: the skill registry asks for it while this class's fields are still being set.
    private static class WarbandTable
    {
        internal static readonly Dictionary<string, (string Object, string Durability, DamageType Element, string Added, uint Low, uint High)> Of = new()
        {
            [ForgeEffect] = (ForgeObject, "redblade_forge_maximum_durability", DamageType.Fire, "fire", 45, 46),
            [MutewindTempestEffect] = (TempestObject, "tempest_of_the_mutewind_base_durability", DamageType.Cold, "cold", 52, 53),
            [ConduitEffect] = (ConduitObject, "brinerot_conduit_maximum_durability", DamageType.Lightning, "lightning", 59, 60),
        };
    }

    private static Dictionary<string, (string Object, string Durability, DamageType Element, string Added, uint Low, uint High)> Warbands => WarbandTable.Of;

    private sealed class ThrownWeapon(uint skill, string effect, AttackUse use, (int X, int Y) cell, double until, int left, byte set)
    {
        public uint Skill => skill;
        public string Effect => effect;
        public AttackUse Use => use;
        public (int X, int Y) Cell => cell;
        public double Until = until, Inside;
        public int Left = left;
        public byte Set => set;
        public uint Id;
        public ushort Sequence;   // of the throw's action
        public required Dictionary<string, AttackUse> Parts;   // what it sets off, with the weapon it was thrown with
    }

    private readonly List<ThrownWeapon> _thrownWeapons = [];
    private int _forged;
    private (uint Skill, ushort? Sequence)? _echoedStrike;
    private double _thrownTicked;

    /// <summary>The weapons thrown by the warband skills: the skill's effect, the cell, and the hits they still take.</summary>
    public IReadOnlyList<(string Effect, (int X, int Y) Cell, int Left)> ThrownWeapons { get { lock (_lock) return [.. _thrownWeapons.Select(w => (w.Effect, w.Cell, w.Left))]; } }

    /// <summary>The player's stacks of Redblade-Forged.</summary>
    public int RedbladeForged { get { lock (_lock) return _forged; } }

    private static void RegisterWarbands(SkillRegistryPoe2 registry)
    {
        foreach (string effect in Warbands.Keys) registry.Add(effect, new SkillBehaviourPoe2((s, cast) => s.HurlWeapon(cast)) { Held = false });
    }

    // "Cannot Attack with thrown weapon until recalled".
    private bool WeaponIsThrown(uint skillId) => _thrownWeapons.Any(w => w.Set == _weaponSet) && MainHand is not null
        && (_player.Skills?.FirstOrDefault(s => s.Id == skillId) is { } record && AttackPoe2.Of(record) is not null) && GemOf(skillId)?.Gem.Effect.Is("Attack") != false;

    // A use of the skill whose weapon is out: it comes back. Null: it is not out.
    private IReadOnlyList<byte[]>? RecallWeapon(uint skillId, double now)
    {
        if (!_thrownWeapons.Any(w => w.Skill == skillId)) return null;
        foreach (var w in _thrownWeapons.Where(w => w.Skill == skillId).ToList()) EndThrown(w, now);
        return StormMessages();
    }

    private IEnumerable<byte[]> HurlWeapon(SkillCastPoe2 cast)
    {
        double contact = PlayerContacts(cast.Key, cast.SkillId, cast.Seconds) is [var first, ..] ? first : cast.Seconds;
        Schedule(cast.Start + contact, t => Hurl(cast.SkillId, cast.AimCell, t, cast.Sequence), cancellable: true);
        return [];
    }

    private IEnumerable<byte[]> Hurl(uint skill, (int X, int Y) aim, double now, ushort sequence = 0)
    {
        if (GemOf(skill) is not { } g || !Warbands.TryGetValue(g.Gem.Effect.Id, out var band) || TriggeredUse(skill, g.Gem, now) is not { } use) return [];
        var sent = new List<byte[]>();
        var parts = new Dictionary<string, AttackUse>();
        foreach (string part in PartsOf(g.Gem.Effect.Id))
            if (_gemTable?.Triggered(part) is { } gem && TriggeredUse(skill, gem, now) is { } made) parts[part] = made;
        bool myriad = g.Gem.Effect.Id == MutewindTempestEffect && MyriadFlurry;
        int count = myriad ? 3 : g.Gem.Effect.Id == ConduitEffect && PassiveStatBag().GetValueOrDefault("create_2_brinerot_conduits") != 0 ? 2 : 1;
        int durability = Math.Max(1, (int)(use.Value(0, band.Durability) * (myriad ? 0.6 : 1)));
        var from = Walk.Cell(now);
        double beside = AreaCells(use.Value(0, "active_skill_base_secondary_area_of_effect_radius")) * use.Modifiers.RadiusMultiplier,
            across = Math.Atan2(aim.Y - from.Y, aim.X - from.X) + Math.PI / 2;
        double until = now + use.Value(0, "base_skill_effect_duration") / 1000.0 * use.Modifiers.DurationMultiplier;
        for (int k = 0; k < count; k++)
        {
            double turn = across + k * 2 * Math.PI / count;
            var cell = count == 1 ? aim : (aim.X + (int)Math.Round(Math.Cos(turn) * beside), aim.Y + (int)Math.Round(Math.Sin(turn) * beside));
            _thrownWeapons.Add(new(skill, g.Gem.Effect.Id, use, cell, until, durability, _weaponSet)
                { Parts = parts, Id = PlaceSkillObject(band.Object, cell, now, owner: PlayerId), Sequence = sequence });
        }
        int share = PassiveStatBag().GetValueOrDefault($"weaponmaster_added_attack_damage_%_of_sacrificed_weapon_{band.Added}_damage");
        if (share > 0 && MainHand?.Weapon?.DamageByType is { } own)
        {
            var (low, high) = band.Element switch
            {
                DamageType.Fire => (own.FireMinimum, own.FireMaximum),
                DamageType.Cold => (own.ColdMinimum, own.ColdMaximum),
                _ => (own.LightningMinimum, own.LightningMaximum),
            };
            if (high > 0)
                sent.AddRange(GiveSpiritStats("thrown:" + band.Added, now, ($"attack_minimum_added_{band.Added}_damage", band.Low, low * share / 100),
                    ($"attack_maximum_added_{band.Added}_damage", band.High, high * share / 100)));
        }
        return sent;
    }

    // "Create 3 Tempests with 40% less Durability", "Tempests no longer copy Projectiles".
    private bool MyriadFlurry => PassiveStatBag().GetValueOrDefault("tempest_of_the_mutewind_create_three_tempests") != 0;

    private static string[] PartsOf(string effect) => effect switch
    {
        ForgeEffect => [FlareEffect, EruptionEffect],
        MutewindTempestEffect => [SnowballEffect],
        _ => [LivingConduitBolt, ArcEffect],
    };

    // What the thrown weapon sets off: as the player is now when he holds the set it was thrown from, else as he was at the throw.
    private AttackUse? Part(ThrownWeapon w, string effect, double now)
    {
        if (w.Set == _weaponSet && _gemTable?.Triggered(effect) is { } gem && TriggeredUse(w.Skill, gem, now) is { } fresh) w.Parts[effect] = fresh;
        return w.Parts.GetValueOrDefault(effect);
    }

    private void EndThrown(ThrownWeapon w, double now)
    {
        if (!_thrownWeapons.Remove(w)) return;
        if (w.Id != 0) _stormMessages.Add(RemoveWorldObject(w.Id));
        if (!_thrownWeapons.Any(o => o.Effect == w.Effect)) _stormMessages.AddRange(GiveSpiritStats("thrown:" + Warbands[w.Effect].Added, now));
    }

    // One of its hits is used up.
    private bool WearThrown(ThrownWeapon w, int by, double now)
    {
        w.Left -= by;
        if (w.Left > 0) return false;
        EndThrown(w, now);
        return true;
    }

    private void ThrownTick(double now)
    {
        double passed = Math.Clamp(now - _thrownTicked, 0, 1);
        _thrownTicked = now;
        foreach (var w in _thrownWeapons.ToList())
        {
            double away = Distance(w.Cell, Walk.Cell(now)), recall = AreaCells(w.Use.Value(0, "titan_hand_distance_limit_for_recall"));
            if (now >= w.Until || _playerLife <= 0 || recall > 0 && away > recall) { EndThrown(w, now); continue; }
            double every = w.Use.Value(0, "redblade_forge_stack_interval_ms") / 1000.0;
            if (every <= 0 || away > SetRadius(w.Use, 0)) continue;
            for (w.Inside += passed; w.Inside >= every - 1e-9; w.Inside -= every) GainForged(w.Skill, now);
        }
    }

    private void GainForged(uint skill, double now)
    {
        if (_forged < ForgedMost) _forged++;
        // The Forge's action (reader 0x142024fd0): not 0 draws "rweaponbuff" on the player's body while the thrown weapon stands (0x141792d00).
        // Inferred: that is a Redblade-Forged gained.
        if (Untried.Contains(ForgedShown) && _thrownWeapons.FirstOrDefault(w => w.Skill == skill) is { } thrown)
            _stormMessages.Add(InstanceSkillsPoe2.ActionData(PlayerId, thrown.Use.Gem.Effect.Action, skill, thrown.Sequence, [1]));
        _stormMessages.AddRange(ApplyBuff(PlayerId, ForgedBuff, double.PositiveInfinity, now, skill, stacks: _forged));
    }

    // A strike of the player's lands: it consumes a Redblade-Forged. Heat Mirage: "Consuming Redblade-Forged causes a Forged Mirage to Echo the Strike".
    private void StrikeForged(AttackUse strike, (int X, int Y) player, (int X, int Y) centre, double now)
    {
        if (_forged <= 0 || strike.Actor is not null || !strike.Gem.Is("Strike") || strike.Gem.Effect.Is("Triggered")
            || _echoedStrike == (strike.SkillId, strike.Sequence)) return;
        if (SocketedSkill(ForgeEffect) is not uint skill) return;
        var flare = _thrownWeapons.FirstOrDefault(w => w.Effect == ForgeEffect) is { } w ? Part(w, FlareEffect, now)
            : _gemTable?.Triggered(FlareEffect) is { } gem ? TriggeredUse(skill, gem, now) : null;
        if (flare is null) return;
        _forged--;
        _echoedStrike = (strike.SkillId, strike.Sequence);
        _stormMessages.AddRange(_forged > 0 ? ApplyBuff(PlayerId, ForgedBuff, double.PositiveInfinity, now, skill, stacks: _forged) : RemoveBuff(PlayerId, ForgedBuff));
        (double X, double Y) way = centre == player ? strike.Aim : (centre.X - player.X, centre.Y - player.Y);
        double far = Math.Sqrt(way.X * way.X + way.Y * way.Y), length = SetRadius(flare, 0), back = length * flare.Value(0, "active_skill_cone_pullback_%") / 100;
        if (far <= 0) way = (1, 0); else way = (way.X / far, way.Y / far);
        Schedule(now, t =>
        {
            var (min, max) = flare.Damage(0);
            return MonstersInCone((player.X - way.X * back, player.Y - way.Y * back), way, length + back, AttackFollowUpsPoe2.ConeDegrees / 2, t)
                .Where(i => { var c = MonsterCell(i, t); return (c.X - player.X) * way.X + (c.Y - player.Y) * way.Y >= -AreaSlack; })
                .SelectMany(i => HitMonster(i, min, max, 0, player, melee: false, t, flare, 0)).ToList();
        });
    }

    /// <summary>What an Echo deals: "The Echo deals 50% less damage, but is otherwise identical ... and is part of the same Skill use"
    /// (KeywordPopups Echo).</summary>
    internal const double EchoShare = 0.5;

    // The hits of a strike that consumed a Redblade-Forged, once more by the mirage.
    private void EchoStrike(SkillHit hit, IReadOnlyCollection<int> struck, (int X, int Y) player, double now)
    {
        if (hit.Use is not { Actor: null } use || struck.Count == 0 || _echoedStrike != (use.SkillId, use.Sequence)
            || PassiveStatBag().GetValueOrDefault("redblade_forge_stack_consumption_creates_forged_mirage") == 0) return;
        var echo = Weaker(use, EchoShare) with { More = use.More * EchoShare };
        int Share(int damage) => (int)Math.Round(damage * EchoShare, MidpointRounding.AwayFromZero);
        List<int> targets = [.. struck];
        Schedule(now, t => targets.Where(MonsterAlive)
            .SelectMany(i => HitMonster(i, Share(hit.Minimum), Share(hit.Maximum), hit.Stun, player, melee: true, t, echo, hit.Set)).ToList());
    }

    // An attack's blow that covers an area reaches the thrown weapons in it.
    private IEnumerable<byte[]> HitThrown(AttackUse? use, Func<(int X, int Y), double, bool> covers, double now)
    {
        if (_thrownWeapons.Count == 0 || use is not { Actor: null } || use.Has(0, "cannot_damage_bell_or_anvil")) return [];
        bool slam = use.Gem.Effect.Is("Slam"), strike = !slam && use.Gem.Is("Strike");
        var sent = new List<byte[]>();
        foreach (var w in _thrownWeapons.Where(w => covers(w.Cell, ThrownSize(w.Effect))).ToList())
            switch (w.Effect)
            {
                case ForgeEffect when slam && Part(w, EruptionEffect, now) is { } eruption:
                    WearThrown(w, 1, now);
                    long before = _monsterLife.Sum(l => (long)l);
                    sent.AddRange(AttackArea(eruption, 0, w.Cell, SetRadius(eruption, 0), now));
                    // Forged in Pain: "Molten Eruptions grant Redblade-Forged on Hit".
                    if (_monsterLife.Sum(l => (long)l) < before && Rolled(PassiveStatBag().GetValueOrDefault("titan_hand_eruption_%_chance_to_grant_redblade_forge_stack_on_hit") / 100.0)) GainForged(w.Skill, now);
                    break;
                case MutewindTempestEffect when slam:
                    WearThrown(w, Math.Max(1, w.Use.Value(0, "tempest_of_the_mutewind_durability_consumed_by_slams")), now);
                    BurstUnder(w, now + w.Use.Value(0, "mutewind_slam_trigger_delay_ms") / 1000.0, now);
                    break;
                case ConduitEffect when strike:
                    sent.AddRange(RaiseLivingConduit(w, now));
                    WearThrown(w, 1, now);
                    break;
            }
        return sent;
    }

    // Bursts of ice under every enemy within the tempest's radius.
    private void BurstUnder(ThrownWeapon w, double at, double now)
    {
        if (Part(w, SnowballEffect, now) is not { } burst) return;
        double reach = SetRadius(w.Use, 0);
        Schedule(at, t => Enumerable.Range(0, _monsters.Count).Where(i => MonsterAlive(i) && InArea(i, w.Cell, reach, t)).Select(i => MonsterCell(i, t)).ToList()
            .SelectMany(c => AttackArea(burst, 0, c, SetRadius(burst, 0), t)).ToList());
    }

    // The tempest a projectile of the player's touches at this point of its flight.
    private ThrownWeapon? TempestAt(SkillProjectile p, double x, double y) => p.Copied || p.Use is not { Actor: null } ? null
        : _thrownWeapons.FirstOrDefault(w => w.Effect == MutewindTempestEffect && !p.Conduits.Contains(w.Id) && Distance(w.Cell, ((int)Math.Round(x), (int)Math.Round(y))) <= ThrownSize(MutewindTempestEffect) + p.CollisionRadius);

    // The projectile is taken in, its copy flies on and bursts where it ends. Avalanche: "Tempests destroyed by Projectiles Trigger
    // Icy Slam under enemies within their radius".
    private SkillProjectile? CopyThrough(SkillProjectile p, ThrownWeapon w, double now)
    {
        p.Conduits.Add(w.Id);
        var burst = Part(w, SnowballEffect, now);
        if (WearThrown(w, 1, now) && PassiveStatBag().GetValueOrDefault("tempest_of_the_mutewind_projectile_destroyed_tempests_release_snowball_nova") != 0) BurstUnder(w, now, now);
        if (MyriadFlurry) return null;
        // Beyond the tempest it hits whom it has hit before: a new list, for itself alone.
        var continuation = p.Continuation?.Child().Join(new());   // a launch of its own, with a new hit list
        return new SkillProjectile
        {
            X = w.Cell.X, Y = w.Cell.Y, Ux = p.Ux, Uy = p.Uy, Release = now, Length = AreaCells(w.Use.Value(0, "tornado_shot_projectile_range")), Radius = p.Radius,
            Minimum = p.Minimum, Maximum = p.Maximum, Stun = p.Stun, FromPlayer = false, Copied = true,
            CollisionRadius = p.CollisionRadius, CellsPerSecond = p.CellsPerSecond, Use = p.Use, Set = p.Set, Follows = p.Follows,
            PierceLeft = p.PierceLeft, ChainsLeft = p.ChainsLeft, Continuation = continuation, Hits = continuation?.Hits ?? new(),
            Ends = burst is null ? null : (cell, t) => AttackArea(burst, 0, cell, SetRadius(burst, 0), t),
        };
    }

    // The conduits at this point of a projectile's way that it has not passed yet.
    private IEnumerable<ThrownWeapon> ConduitsAt(SkillProjectile p, double x, double y) => p.Use is not { Actor: null } by || by.Gem.Effect.Id == ArcEffect ? []
        : _thrownWeapons.Where(w => w.Effect == ConduitEffect && !p.Conduits.Contains(w.Id)
            && Distance(w.Cell, ((int)Math.Round(x), (int)Math.Round(y))) <= ThrownSize(ConduitEffect) + p.CollisionRadius);

    // A projectile of the player's passes through the conduits at this point of its flight.
    private void PassConduits(SkillProjectile p, double x, double y, List<SkillProjectile> arcs, double now)
    {
        foreach (var w in ConduitsAt(p, x, y).ToList())
        {
            p.Conduits.Add(w.Id);
            arcs.AddRange(Arcs(w, now));
            WearThrown(w, 1, now);
        }
    }

    // Brinerot Arc. Deadly Current: "Brinerot Arc Chains an additional time".
    private IEnumerable<SkillProjectile> Arcs(ThrownWeapon w, double now)
    {
        if (Part(w, ArcEffect, now) is not { } use) yield break;
        int count = use.Value(0, "base_number_of_projectiles") + use.Modifiers.AdditionalProjectiles;
        int chains = use.Value(0, "number_of_chains") + PassiveStatBag().GetValueOrDefault("brinerot_conduit_additional_arcing_lightning_chains");
        int near = Enumerable.Range(0, _monsters.Count).Where(MonsterAlive).OrderBy(i => Distance(MonsterCell(i, now), w.Cell)).FirstOrDefault(-1);
        if (near < 0 || count <= 0) yield break;
        var at = MonsterCell(near, now);
        var aim = at == w.Cell ? (X: 1, Y: 0) : (X: at.X - w.Cell.X, Y: at.Y - w.Cell.Y);
        var (min, max) = use.Damage(0);
        var together = new VolleyHitsPoe2();
        foreach (var (ux, uy) in AttacksPoe2.Volley(aim, count))
        {
            var continuation = AttackContinuation(use, new Poe2Gems.Hit(0, 0, 1, 0, chains), now)?.Join(together);
            yield return new SkillProjectile
            {
                X = w.Cell.X, Y = w.Cell.Y, Ux = ux, Uy = uy, Release = now, Length = AttackPoe2.RangedAttackRange, FromPlayer = false, Use = use, Set = 0,
                Minimum = min, Maximum = max, ChainsLeft = chains, CollisionRadius = Poe2Spells.BaseProjectileCollisionRadius,
                CellsPerSecond = AttackProjectileSpeed(ArcEffect) * SpeedFactor(use.Modifiers), Continuation = continuation, Hits = continuation?.Hits ?? together.For(use.Has(0, VolleyHitsPoe2.ShotgunFlag)),
            };
        }
    }

    // Lightning Strikes: "Conduit of the Stormy Seas also Triggers Brinerot Arc when you use a Strike within its radius".
    private void StrikeByConduit(AttackUse strike, (int X, int Y) player, double now)
    {
        if (_thrownWeapons.Count == 0 || strike.Actor is not null || !strike.Gem.Is("Strike") || _conduitStrike == (strike.SkillId, strike.Sequence)
            || PassiveStatBag().GetValueOrDefault("brinerot_conduit_arcs_on_owner_strike") == 0) return;
        _conduitStrike = (strike.SkillId, strike.Sequence);
        foreach (var w in _thrownWeapons.Where(w => w.Effect == ConduitEffect && Distance(w.Cell, player) <= SetRadius(w.Use, 0)).ToList())
            _skillProjectiles.AddRange(Arcs(w, now));
    }

    private (uint Skill, ushort? Sequence)? _conduitStrike;

    private IEnumerable<byte[]> RaiseLivingConduit(ThrownWeapon w, double now)
    {
        if (_gemTable?.Triggered(LivingConduitEffect) is not { } summon || GemOf(w.Skill) is not { } g || summon.At(g.Level)?.Combat is not { } level
            || Part(w, LivingConduitBolt, now) is not { } bolt || _gemTable.Triggered(LivingConduitBolt) is not { } zap || LivingLightningType(zap, g.Level) is not { } type) return [];
        int attacks = summon.Effect.Sets?[0].Stats.GetValueOrDefault("living_lightning_maximum_number_of_attacks") ?? 0;
        double seconds = PlayerAttackClock(w.Skill, bolt.Weapon, bolt.Combat).Seconds;
        var modifiers = SupportsPoe2.Modifiers(summon, SupportsOf((byte)InstanceGemsPoe2.SlotOf(w.Skill)), SkillPlayerStats());
        return SpawnMinion(type, w.Cell, level.Stat("base_skill_effect_duration") / 1000.0 * modifiers.DurationMultiplier, w.Skill,
            level.Stat("base_number_of_living_lightning_allowed"), now, m => (m.Untargetable, m.Bolts) = (true, new Bolts(bolt, seconds, attacks)));
    }
}
