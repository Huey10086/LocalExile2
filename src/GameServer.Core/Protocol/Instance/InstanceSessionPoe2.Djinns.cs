using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The Disciple of Varashta's djinns: Navira (water), Ruzhan (fire) and Kelari (sand), "invulnerable" minions that follow the player
/// and act on a Command, and Kelari's Malediction, the Corpse Beetles.
/// <para>A summon gem holds its first Command as its second skill (<see cref="HandRules"/>); the others are gems of their own that
/// other nodes grant. <c>command_minion_skill_index_offset</c> says which of the djinn's commandable skills a Command means
/// (0x141c7daa0), and each skill's cooldown and stored uses are the djinn's. All numbers are the djinn's own rows at its level
/// (monster-skills.json, <see cref="MinionCommand.At"/>).</para>
/// <para>Ours, as the client's data names no value: a Command given while the djinn acts waits for that action's end; the knives of
/// Kelari's volley erupt <see cref="KnifeEruptSeconds"/> after they land; a wave that follows a skill's first hit comes at the
/// action's end; the blades of one release hit an enemy once.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string WaterDjinn = "SummonWaterDjinnPlayer", FireDjinn = "SummonFireDjinnPlayer", SandDjinn = "SummonSandDjinnPlayer",
        CorpseBeetles = "CorpseBeetlesPlayer", BeetleVariety = "Metadata/Monsters/Monsters/CorpseBeetlePlayerSummoned", HandSlam = "CommandSandDjinnHandSlamPlayer";

    /// <summary>From a knife's landing to its eruption, "after a short delay" (seconds; ours).</summary>
    public const double KnifeEruptSeconds = 0.5;

    /// <summary>KeywordPopups "Recently": "the past 4 seconds".</summary>
    private const double RecentSeconds = 4;

    private delegate IEnumerable<byte[]> DjinnSkill(InstanceSessionPoe2 s, Minion by, MinionCommand skill, (int X, int Y) aim, uint? target, double end, double now);

    private sealed record DjinnOrder(string Summon, int Index, DjinnSkill Does, Func<InstanceSessionPoe2, double, bool>? Usable = null);

    private static readonly Dictionary<string, DjinnOrder> DjinnOrders = new(StringComparer.Ordinal)
    {
        ["CommandWaterDjinnBubblePlayer"] = new(WaterDjinn, 0, (s, by, k, aim, _, _, now) => s.MakeBubble(by, k, aim, now)),
        ["CommandWaterDjinnGroundBurstPlayer"] = new(WaterDjinn, 1, (s, by, k, _, _, _, now) => s.FractureChilledGround(by, k, now)),
        ["CommandWaterDjinnESRechargePlayer"] = new(WaterDjinn, 2, (s, by, k, _, _, _, now) => s.ForceRecharge(by, k, now),
            (s, _) => s._playerEnergyShield < s._maximumEnergyShield),
        ["CommandWaterDjinnOasisPlayer"] = new(WaterDjinn, 3, (s, by, k, _, _, _, now) => s.MakeOasis(by, k, now)),
        ["CommandFireDjinnLivingBombPlayer"] = new(FireDjinn, 0, (s, by, k, aim, target, _, now) => s.PlaceBomb(by, k, aim, target, now)),
        ["CommandFireDjinnFireRunesPlayer"] = new(FireDjinn, 1, (s, by, k, aim, _, _, now) => s.HurlSword(by, k, aim, now)),
        ["CommandFireDjinnMeteorPlayer"] = new(FireDjinn, 2, (s, by, k, aim, _, end, now) => s.FallAsMeteor(by, k, aim, end, now)),
        ["CommandFireDjinnMassFusillade"] = new(FireDjinn, 3, (s, by, k, aim, _, end, now) => s.FireEmbers(by, k, aim, end, now)),
        ["CommandSandDjinnKnifeThrowPlayer"] = new(SandDjinn, 0, (s, by, k, aim, _, _, now) => s.ThrowKnives(by, k, aim, now)),
        ["CommandSandDjinnExplosiveTeleportPlayer"] = new(SandDjinn, 1, (s, by, k, aim, _, _, now) => s.BlastAndLeaveClone(by, k, aim, now)),
        [HandSlam] = new(SandDjinn, 2, (_, _, _, _, _, _, _) => []),
    };

    // A property: HandRules, whose initializer reads it, may be initialized before this file's fields.
    private static (string Summon, string Command)[] DjinnFirstCommands =>
        [(WaterDjinn, "CommandWaterDjinnBubblePlayer"), (FireDjinn, "CommandFireDjinnLivingBombPlayer"), (SandDjinn, "CommandSandDjinnKnifeThrowPlayer")];

    private static IEnumerable<HandRule> DjinnRules()
    {
        foreach (var (summon, command) in DjinnFirstCommands)
            yield return new(summon, command, Release: (s, cast, now) => s.OrderDjinn(command, cast.SkillId, AimOf(s, cast, now), cast.Target, now),
                Ready: (s, now) => s.DjinnFor(command, now) is not null);
        yield return new(CorpseBeetles, "CommandCorpseBeetleExplodePlayer", Release: (s, cast, now) => s.RushBeetles(cast.SkillId, AimOf(s, cast, now), cast.Target, now),
            Ready: (s, _) => s._minions.Exists(m => m.Monster.VarietyId == BeetleVariety && m.Life > 0));
    }

    private static (int X, int Y) AimOf(InstanceSessionPoe2 s, SkillCastPoe2 cast, double now) =>
        cast.Target is uint t && s.TargetCell(t, now) is { } cell ? cell : (cast.From.X + cast.Aim.X, cast.From.Y + cast.Aim.Y);

    private static void RegisterDjinnSkills(SkillRegistryPoe2 registry)
    {
        foreach (string command in DjinnOrders.Keys)
            if (command == HandSlam)
                registry.Add(command, new((s, cast) => s.HangBlades(cast)) { WhileMoving = true, Release = (s, cast) => s.DropBlades(cast) });
            else if (!DjinnFirstCommands.Any(c => c.Command == command))
                registry.Add(command, new((s, cast) =>
                {
                    double contact = s.PlayerContacts(cast.Key, cast.SkillId, cast.Seconds) is [var first, ..] ? first : cast.Seconds;
                    s.Schedule(cast.Start + contact, t => s.OrderDjinn(command, cast.SkillId, AimOf(s, cast, t), cast.Target, t), cancellable: true);
                    return [];
                }) { Held = false });
    }

    internal static bool IsOnlyCommanded(string? variety) => variety is BeetleVariety || variety is not null
        && variety.StartsWith("Metadata/Monsters/Maraketh", StringComparison.Ordinal) && variety.EndsWith("Djinn", StringComparison.Ordinal);

    // The djinn a Command means with a use of that skill left, or null. The client greys the skill the same way.
    private (Minion By, MinionCommand Skill)? DjinnFor(string command, double now)
    {
        var order = DjinnOrders[command];
        if (order.Usable?.Invoke(this, now) == false || SocketedSkill(order.Summon) is not uint summon) return null;
        foreach (var m in _minions)
            if (m.SkillId == summon && m.Life > 0 && m.Monster.Kit?.Commands is { } skills && order.Index < skills.Count && UsesLeft(m, skills[order.Index], now) > 0)
                return (m, skills[order.Index]);
        return null;
    }

    private static int UsesLeft(Minion m, MinionCommand skill, double now) =>
        skill.Skill.StoredUses - (m.CommandsBack?.GetValueOrDefault(skill.SkillId)?.Count(back => back > now) ?? 0);

    // Stored uses come back one after the other.
    private static void SpendUse(Minion m, MinionCommand skill, double now)
    {
        m.CommandsBack ??= [];
        if (!m.CommandsBack.TryGetValue(skill.SkillId, out var spent)) m.CommandsBack[skill.SkillId] = spent = [];
        spent.RemoveAll(back => back <= now);
        spent.Add((spent.Count == 0 ? now : spent.Max()) + skill.CooldownSeconds);
    }

    /// <summary>The uses a djinn's skill has left, by the Command that means it; 0 without the djinn.</summary>
    public int DjinnUses(string command, double now) { lock (_lock) return DjinnFor(command, now) is var (by, skill) ? UsesLeft(by, skill, now) : 0; }

    // Seconds until a Command can be given; infinite without its djinn or what the order needs.
    private double DjinnReadyIn(string command, double now)
    {
        if (DjinnFor(command, now) is not null) return 0;
        var order = DjinnOrders[command];
        if (order.Usable?.Invoke(this, now) == false || SocketedSkill(order.Summon) is not uint summon) return double.PositiveInfinity;
        return _minions.Where(m => m.SkillId == summon && m.Life > 0 && m.Monster.Kit?.Commands is { } skills && order.Index < skills.Count)
            .Select(m => m.CommandsBack?.GetValueOrDefault(m.Monster.Kit!.Commands![order.Index].SkillId)?.Where(back => back > now).DefaultIfEmpty(now).Min() - now ?? 0)
            .DefaultIfEmpty(double.PositiveInfinity).Min();
    }

    private bool DjinnRefuses(uint skillId, double now) =>
        GemOf(skillId)?.Gem.Effect.Id is { } effect && DjinnOrders.ContainsKey(effect) && DjinnFor(effect, now) is null;

    private IEnumerable<byte[]> OrderDjinn(string command, uint skillId, (int X, int Y) aim, uint? target, double now)
    {
        if (DjinnFor(command, now) is not var (by, skill)) return [];
        SpendUse(by, skill, now);
        return [.. CommandGives(skillId, [by], now), .. Act(by, skill, aim, target, now, (contact, end) => DjinnOrders[command].Does(this, by, skill, aim, target, end, contact))];
    }

    // A djinn's action, after the one it is in; what it does comes at its clip's contact. `does` gets that time and the action's end.
    private IEnumerable<byte[]> Act(Minion by, MinionCommand skill, (int X, int Y) aim, uint? target, double now, Func<double, double, IEnumerable<byte[]>> does, bool melee = false)
    {
        double start = Math.Max(now, by.FreeAt), seconds = skill.CastSeconds, contact = seconds * ContactPoint;
        var from = MinionCell(by, now);
        ushort sequence = NextActionSequence(by.Id);
        if (ClockedAction(by.Monster, skill.Animation, from, aim, (int)Math.Round(seconds * 1000), melee, sequence) is { } clocked)
            (contact, seconds) = (clocked.Contact, clocked.Duration);
        by.FreeAt = start + seconds;
        Schedule(start + contact, t =>
        {
            if (!Here(by)) return [];
            by.Sequence = sequence;
            return [.. does(t, start + seconds), .. CalmingWave(by, skill, t)];
        });
        if (start > now)
        {
            Schedule(start, t => Here(by) ? Begin(t) : []);
            return [];
        }
        return Begin(now);

        List<byte[]> Begin(double t)
        {
            var at = MinionCell(by, t);
            var sent = new List<byte[]>();
            if (by.Walk.Stop(t) is { } stop) sent.Add(SendWalk(by.Id, by.Walk, stop, t));
            sent.Add(InstanceSkillsPoe2.ActionStarted(by.Id, at.X, at.Y, aim.X, aim.Y, skill.SkillId, MonsterActionFlags, target, sequence));
            return sent;
        }
    }

    private bool Here(Minion m) => m.Life > 0 && _minions.Contains(m);

    // Following, as the other minions without a target do.
    private IEnumerable<byte[]> DjinnFollows(Minion m, (int X, int Y) player, double now)
    {
        if (!_rushing.ContainsKey(m) && MinionWalksOn(m, now)) m.NextDecision = now;
        else if (m.Walk.Tick(now) is { } arrived) yield return SendWalk(m.Id, m.Walk, arrived, now);
        if (_rushing.ContainsKey(m) || now < m.NextDecision || now < m.FreeAt) yield break;
        m.NextDecision = now + MinionDecisionSeconds;
        var at = MinionCell(m, now);
        double far = Distance(at, player);
        if (InCoin(m))
        {
            // On the side it comes from (ours), without a roll: the fight's own rolls stay as they are.
            if (far > MinionFollow) foreach (var msg in PlaceDjinn(m, BesidePlayer(now, m.Monster.Variety, Math.Atan2(at.Y - player.Y, at.X - player.X)), now)) yield return msg;
            yield break;
        }
        if (far > MinionLeash) m.Following = true;
        var goal = PlayerAhead(player, now);
        if (!m.Following || Distance(at, goal) <= MinionFollow)
        {
            m.Following = false;
            if (m.Walk.Walking && m.Walk.Stop(now) is { } stop) yield return SendWalk(m.Id, m.Walk, stop, now);
            yield break;
        }
        foreach (var msg in WalkMinion(m, at, goal, MinionFollow - 1, now)) yield return msg;
    }

    private IEnumerable<byte[]> PlaceDjinn(Minion by, (int X, int Y) cell, double now)
    {
        by.Walk.Place(cell, now);
        return [InstanceMovementPoe2.Teleport(by.Id, cell.X, cell.Y)];
    }

    private IEnumerable<byte[]> DjinnsTick(double now) =>
        [.. BubbleTick(now), .. OasisTick(now), .. FireRunesTick(now), .. BeetlesTick(now), .. RushTick(now), .. ShowDjinnCoins(now)];

    // ---- Their hits ----

    // While a djinn's ailments are worked out: the player's own increases are not its (InstanceSessionPoe2.HitStats.cs).
    private bool _minionAilments;

    private readonly List<(uint Skill, double At)> _damagingUses = [];

    // "active_skill_tracks_number_of_damaging_skills_recently_for_minions": the player's uses of skills that deal damage. With Barya of
    // Ruzhan's ascendancy_enable_fire_djinn_passive each of them also brings Ruzhan's Zealotry.
    private void NoteDamagingUse(UseSkillPoe2 use, double now)
    {
        if (SocketedSkill(FireDjinn) is not uint summon) return;
        var gem = GemOf(use.SkillId)?.Gem;
        bool damaging = gem is not null ? gem.Is("Attack") || gem.Is("Hit") || gem.Is("DamageOverTime")
            : _player.Skills?.FirstOrDefault(s => s.Id == use.SkillId) is { } own && AttackPoe2.Of(own) is not null;
        if (!damaging) return;
        _damagingUses.RemoveAll(u => now - u.At >= RecentSeconds);
        _damagingUses.Add((use.SkillId, now));
        if (BagStat("ascendancy_enable_fire_djinn_passive") == 0) return;
        if (_minions.Find(m => m.SkillId == summon && m.Life > 0) is not { } ruzhan
            || ruzhan.Monster.Kit?.Unasked.FirstOrDefault(k => k.Skill.Active == "djinn_fire_slice") is not { } slice
            || now < ruzhan.FreeAt || UsesLeft(ruzhan, slice, now) <= 0) return;
        var player = Walk.Cell(now);
        (int X, int Y) aim = use.TargetId is uint t && TargetCell(t, now) is { } cell ? cell : (player.X + use.X, player.Y + use.Y);
        double reach = AreaCells(slice.At("attack_maximum_action_distance_+"));
        int struck = Enumerable.Range(0, _monsters.Count).Where(i => MonsterTargetable(i, now) && InArea(i, aim, reach, now))
            .OrderBy(i => Distance(MonsterCell(i, now), aim)).DefaultIfEmpty(-1).First();
        if (struck < 0) return;
        SpendUse(ruzhan, slice, now);
        var place = MonsterCell(struck, now);
        // "emerges": beside its target, on the player's side of it.
        double far = Math.Max(1, Distance(player, place)), share = Math.Min(1, (MonsterBody(struck).TargetingSize + 2) / far);
        (int X, int Y) beside = ((int)Math.Round(place.X + (player.X - place.X) * share), (int)Math.Round(place.Y + (player.Y - place.Y) * share));
        _stormMessages.AddRange(PlaceDjinn(ruzhan, beside, now));
        _stormMessages.AddRange(Act(ruzhan, slice, place, MonsterId(struck), now, (at, _) => SliceAround(ruzhan, slice, struck, at), melee: true));
    }

    // "Strike enemies near your target": the clip's damage pattern is a whole turn round Ruzhan (djinn_fire_slash_01, 280 units), and the
    // hit is an area's. All it passes are struck at the moment it passes his target.
    private IEnumerable<byte[]> SliceAround(Minion by, MinionCommand skill, int aimed, double now)
    {
        var at = MinionCell(by, now);
        double reach = ClockedSwing(by.Monster, skill.Animation, at, MonsterCell(aimed, now), (int)Math.Round(skill.CastSeconds * 1000), true, 0) is { } t
            && AnimationClips.ClipOf(t.Ao, t.Clip)?.Patterns is { Length: > 0 } patterns ? patterns.Max(p => p.Length) / UnitsPerCell : 0;
        return [.. Enumerable.Range(0, _monsters.Count).Where(i => MonsterAlive(i) && (i == aimed || MonsterTargetable(i, now) && InArea(i, at, reach, now))).ToList()
            .SelectMany(i => Slice(by, skill, i, now))];
    }

    // Zealotry: a Strike with the djinn's own attack, part of its physical damage as fire, that inflicts Exposure.
    private IEnumerable<byte[]> Slice(Minion by, MinionCommand skill, int i, double now)
    {
        double fire = skill.At("active_skill_base_physical_damage_%_to_convert_to_fire") / 100.0;
        var sent = new List<byte[]>(DjinnHit(by, skill, 0, i, now, parts: whole =>
        {
            int burnt = (int)Math.Round(whole * fire, MidpointRounding.AwayFromZero);
            return [(Poe2DamageType.Physical, whole - burnt), (Poe2DamageType.Fire, burnt)];
        }));
        if (MonsterAlive(i) && Roll(skill.At("inflict_exposure_on_hit_%_chance"))) sent.AddRange(ExposeMonster(i, ExposureSeconds, now, skillId: skill.SkillId));
        return sent;
    }

    // What a djinn's gem gives it: "{0}% more damage for each damaging Skill you've used Recently" (Ruzhan).
    private double DjinnMore(Minion by, double now) =>
        SkillStatBag(by.SkillId).GetValueOrDefault("djinn_damage_+%_final_per_number_of_damaging_skills_my_parent_has_used_recently") is not 0 and var each
            ? 1 + each * _damagingUses.Count(u => now - u.At < RecentSeconds) / 100.0 : 1;

    // One hit of a djinn's skill: its stat set's damage, its own critical chance and what its rows say of the target.
    private IEnumerable<byte[]> DjinnHit(Minion by, MinionCommand skill, int set, int i, double now, double more = 1,
        Func<int, IReadOnlyList<(Poe2DamageType Type, int Amount)>>? parts = null)
    {
        if (!MonsterAlive(i)) return [];
        int S(string id) => skill.At(id, set);
        var gem = SkillStatBag(by.SkillId);
        if (HasBuff(MonsterId(i), "ignited", now)) more *= 1 + S("active_skill_damage_+%_final_vs_burning_enemies") / 100.0;
        if (MonsterImmobilised(i, now)) more *= 1 + S("active_skill_damage_+%_final_vs_immobilised_enemies") / 100.0;
        if (_monsters[i].Object.Rarity == MonsterRarity.Unique) more *= 1 + S("active_skill_damage_+%_final_vs_unique_enemies") / 100.0;
        double critical = AllyCritical(by, i, now, skill.Skill.Critical > 0 ? skill.Skill.Critical : null,
            S("base_critical_strike_multiplier_+") + gem.GetValueOrDefault("base_critical_strike_multiplier_+"));
        var (min, max) = skill.DamageOf(set);
        int whole = Math.Max(1, (int)Math.Round((_random.Next(min, max + 1) * more * DjinnMore(by, now) + PresenceAddedDamage(by, now))
            * MinionDamageMore(by, now) * (1 + UnholyMightOf(by, now) / 100.0) * critical, MidpointRounding.AwayFromZero));
        var type = by.Elements.HasFlag(Poe2SkillKinds.Element.Fire) ? Poe2DamageType.Fire
            : by.Elements.HasFlag(Poe2SkillKinds.Element.Cold) ? Poe2DamageType.Cold : Poe2DamageType.Physical;
        IReadOnlyList<(Poe2DamageType Type, int Amount)> rolled = parts?.Invoke(whole) ?? [(type, whole)];
        var elements = parts is null ? by.Elements : by.Elements | Poe2SkillKinds.Element.Physical;
        var sent = HitWith(elements, by, () => DamageMonster(i, whole, now, stun: S("active_skill_hit_damage_stun_multiplier_+%_final")));
        if (!MonsterAlive(i)) return sent;
        var flags = set == 0 ? skill.Skill.Flags : skill.Skill.More?[set - 1].Flags;
        _minionAilments = true;
        try
        {
            sent.AddRange(HitWith(elements, by, () => ApplyHitAilments(by.SkillId, S, f => flags?.Contains(f, StringComparer.Ordinal) == true,
                by.Supports ?? new SkillModifiers(), i, rolled, now, attack: false)));
        }
        finally { _minionAilments = false; }
        sent.AddRange(WeakenToCriticals(i, S("apply_X_stacks_of_critical_weakness_on_hit") + gem.GetValueOrDefault("apply_X_stacks_of_critical_weakness_on_hit"), by.SkillId, now));
        if (S("maim_on_hit_%") is > 0 and var maim && Roll(maim)) sent.AddRange(MaimMonster(MaimMovePercent, by.SkillId, i, MaimSeconds, now));
        if (S("global_chance_to_blind_on_hit_%") is > 0 and var blind && Roll(blind)) sent.AddRange(HitWith(elements, by, () => BlindMonster(i, now, by.SkillId)));
        return sent;
    }

    private List<byte[]> DjinnHits(Minion by, MinionCommand skill, int set, (int X, int Y) centre, double units, double now, double more = 1)
    {
        var sent = new List<byte[]>();
        for (int i = 0; i < _monsters.Count; i++)
            if (MonsterAlive(i) && InArea(i, centre, AreaCells(units), now)) sent.AddRange(DjinnHit(by, skill, set, i, now, more));
        return sent;
    }

    private const string AreaStat = "active_skill_base_area_of_effect_radius", SecondAreaStat = "active_skill_base_secondary_area_of_effect_radius",
        LastsStat = "base_skill_effect_duration";

    // ---- Navira ----

    private const string CalmingBuff = "water_djinn_mana_regeneration", RechargeBuff = "water_djinn_energy_shield_recharge_buff", InBubbleBuff = "inside_allied_djinn_bubble_aura",
        BubbleObject = "Metadata/Effects/Spells/ascendancy_classes/disciple_of_the_djinns/djinn_water/DjinnWaterBubble";

    private readonly Dictionary<string, double> _djinnBuffUntil = [];

    // A buff of the player's with stats for some time; again it starts anew.
    private IEnumerable<byte[]> GrantFor(string buff, double seconds, double now, uint skillId, params (string Id, uint Key, int Value)[] stats)
    {
        double until = _djinnBuffUntil[buff] = now + seconds;
        Schedule(until, t => t >= _djinnBuffUntil.GetValueOrDefault(buff) - 1e-6 ? GiveSpiritStats(buff, t) : []);
        return [.. ApplyBuff(PlayerId, buff, seconds, now, skillId, values: [.. stats.Select(s => s.Value)]), .. GiveSpiritStats(buff, now, stats)];
    }

    // "When you Command Navira to use a Skill, she also emits a restorative wave": increased mana regeneration for who it touches (the
    // player; the server's allies have no mana).
    private IEnumerable<byte[]> CalmingWave(Minion by, MinionCommand skill, double now)
    {
        if (by.Monster.Kit?.Unasked.FirstOrDefault(k => k.Skill.Active == "djinn_triggered_wave") is not { } wave || skill == wave
            || Distance(MinionCell(by, now), Walk.Cell(now)) > AreaCells(wave.At(AreaStat))) return [];
        return GrantFor(CalmingBuff, wave.At(LastsStat) / 1000.0, now, by.SkillId,
            ("mana_regeneration_rate_+%", 0x7d, SkillStatBag(by.SkillId).GetValueOrDefault("water_djinn_mana_wave_mana_regeneration_rate_+%")));
    }

    private sealed record Bubble((int X, int Y) Centre, double Radius, double Until, int Absorbs, Minion By, MinionCommand Skill, uint Id)
    {
        public double Life;
        public bool Shown;
    }

    private Bubble? _bubble;

    /// <summary>What Navira's bubble can still absorb, or null without one.</summary>
    public int? BubbleLife(double now) { lock (_lock) return _bubble is { } b && now < b.Until ? (int)b.Life : null; }

    private IEnumerable<byte[]> MakeBubble(Minion by, MinionCommand skill, (int X, int Y) aim, double now)
    {
        var sent = _bubble is { } old ? EndBubble(old, now).ToList() : [];
        double life = Math.Floor(_maximumMana / 100.0 * skill.At("water_djinn_water_bubble_health_per_100_mana_on_target"));
        _bubble = new(aim, AreaCells(skill.At(AreaStat)), now + skill.At(LastsStat) / 1000.0, skill.At("water_djinn_water_bubble_absorb_damage_%_enemy_outside_bubble"),
            by, skill, PlaceSkillObject(BubbleObject, aim, now, owner: PlayerId)) { Life = life };
        return [.. sent, .. BubbleTick(now)];
    }

    private IEnumerable<byte[]> BubbleTick(double now)
    {
        if (_bubble is not { } b) return [];
        if (now >= b.Until || _playerLife <= 0) return EndBubble(b, now);
        bool inside = Distance(Walk.Cell(now), b.Centre) <= b.Radius;
        if (inside == b.Shown) return [];
        b.Shown = inside;
        return inside ? ApplyBuff(PlayerId, InBubbleBuff, b.Until - now, now, b.By.SkillId, values: [b.Absorbs]) : RemoveBuff(PlayerId, InBubbleBuff);
    }

    private List<byte[]> EndBubble(Bubble b, double now)
    {
        _bubble = null;
        var sent = new List<byte[]>();
        if (b.Id != 0) sent.Add(RemoveWorldObject(b.Id));
        if (b.Shown) sent.AddRange(RemoveBuff(PlayerId, InBubbleBuff));
        return sent;
    }

    // "absorbs a portion of the damage dealt by enemies standing outside the shield"; destroyed by it, it becomes Chilled Ground.
    private IEnumerable<byte[]> BubbleTakes(Hurt hurt, int monster, double now)
    {
        if (_bubble is not { } b || hurt.Damage <= 0 || monster < 0 || now >= b.Until || Distance(Walk.Cell(now), b.Centre) > b.Radius
            || Distance(MonsterCell(monster, now), b.Centre) <= b.Radius) return [];
        int taken = (int)Math.Min(Math.Floor(b.Life), Math.Round(hurt.Damage * b.Absorbs / 100.0, MidpointRounding.AwayFromZero));
        hurt.Damage -= taken;
        b.Life -= taken;
        if (b.Life >= 1) return [];
        return [.. EndBubble(b, now), .. AddGround(new("ChilledGround", 0, b.Centre, AreaCells(b.Skill.At(SecondAreaStat)),
            b.Skill.At("base_secondary_skill_effect_duration") / 1000.0, Hostile: false, Dot: [], Key: "djinn:bubble"), now)];
    }

    // The Chilled Ground near Navira ("nearby": within the skill's area of her).
    private List<Ground> ChilledNear(Minion by, MinionCommand skill, double now)
    {
        var at = MinionCell(by, now);
        double reach = AreaCells(skill.At(AreaStat));
        return [.. _grounds.Where(g => g.Spec.Type == "ChilledGround" && Math.Sqrt((g.Spec.Centre.X - at.X) * (g.Spec.Centre.X - at.X)
            + (g.Spec.Centre.Y - at.Y) * (g.Spec.Centre.Y - at.Y)) <= reach + g.Radius(now))];
    }

    private IEnumerable<byte[]> FractureChilledGround(Minion by, MinionCommand skill, double now)
    {
        var sent = new List<byte[]>();
        foreach (var g in ChilledNear(by, skill, now))
        {
            var on = Enumerable.Range(0, _monsters.Count).Where(i => MonsterAlive(i) && Covers(g, MonsterPosition(i, now), now)).ToList();
            if (on.Count == 0) continue;
            sent.AddRange(EndGround(g, now, fade: true));
            foreach (int i in on) sent.AddRange(DjinnHit(by, skill, 0, i, now));
        }
        return sent;
    }

    private IEnumerable<byte[]> ForceRecharge(Minion by, MinionCommand skill, double now)
    {
        StartRecharge(now);
        return GrantFor(RechargeBuff, skill.At(LastsStat) / 1000.0, now, by.SkillId,
            ("energy_shield_recharge_rate_+%", 0x86, skill.At("djinn_granted_energy_shield_recharge_rate_+%")));
    }

    private const string OasisBuff = "oasis_ground_buff";
    private MinionCommand? _oasis;
    private double _oasisFrom = double.NaN;

    private IEnumerable<byte[]> MakeOasis(Minion by, MinionCommand skill, double now)
    {
        var sent = new List<byte[]>();
        _oasis = skill;
        foreach (var g in ChilledNear(by, skill, now))
        {
            sent.AddRange(EndGround(g, now, fade: false));
            sent.AddRange(AddGround(new("Oasis", 0, g.Spec.Centre, g.Radius(now), skill.At(LastsStat) / 1000.0, Hostile: false, Dot: [], Key: "djinn:oasis", Limit: int.MaxValue), now));
        }
        return [.. sent, .. OasisTick(now)];
    }

    // Standing in the Oasis: damage recouped as life and mana, and charges for the life and mana flasks.
    private IEnumerable<byte[]> OasisTick(double now)
    {
        var at = Walk.Cell(now);
        if (_oasis is not { } skill || _playerLife <= 0 || !_grounds.Exists(g => g.Spec.Type == "Oasis" && Covers(g, (at.X, at.Y), now)))
        {
            if (double.IsNaN(_oasisFrom)) return [];
            _oasisFrom = double.NaN;
            return [.. RemoveBuff(PlayerId, OasisBuff), .. GiveSpiritStats(OasisBuff, now)];
        }
        int life = skill.At("oasis_damage_recouped_as_life_%"), mana = skill.At("oasis_damage_recouped_as_mana_%"),
            charges = skill.At("oasis_x_charges_for_life_and_mana_flasks_per_minute");
        bool enters = double.IsNaN(_oasisFrom);
        double passed = enters ? 0 : now - _oasisFrom;
        _oasisFrom = now;
        var sent = new List<byte[]>();
        if (enters) sent.AddRange(ApplyBuff(PlayerId, OasisBuff, double.PositiveInfinity, now, values: [life, mana, charges]));
        sent.AddRange(GiveSpiritStats(OasisBuff, now, ("damage_taken_goes_to_life_over_4_seconds_%", Poe2Build.Stat(0x2272), life), ("damage_taken_goes_to_mana_%", Poe2Build.Stat(0x42a), mana)));
        sent.AddRange(AddFlaskCharges((kind, _) => kind is Poe2FlaskRules.Kind.Life or Poe2FlaskRules.Kind.Mana ? charges / 60.0 * passed : 0));
        return sent;
    }

    // ---- Ruzhan ----

    private sealed record Bomb(int Monster, double Until, Minion By, MinionCommand Skill);

    private readonly List<Bomb> _bombs = [];

    /// <summary>The monsters that carry Ruzhan's brand, one entry each brand.</summary>
    public IReadOnlyList<int> Branded { get { lock (_lock) return [.. _bombs.Select(b => b.Monster)]; } }

    // The enemy a Command names, else the one nearest to the aim within `units` of it; -1 for none.
    private int Marked(uint? target, (int X, int Y) aim, double units, double now) =>
        target is uint id && MonsterIndex(id) is int named && named >= 0 && MonsterAlive(named) ? named
            : Enumerable.Range(0, _monsters.Count).Where(i => MonsterTargetable(i, now) && InArea(i, aim, AreaCells(units), now))
                .OrderBy(i => Distance(MonsterCell(i, now), aim)).DefaultIfEmpty(-1).First();

    // "place a fiery brand on an enemy".
    private IEnumerable<byte[]> PlaceBomb(Minion by, MinionCommand skill, (int X, int Y) aim, uint? target, double now)
    {
        int on = Marked(target, aim, skill.At(AreaStat), now);
        if (on < 0) return [];
        // Past the limit the oldest goes without its blast, as with other limits.
        while (_bombs.Count > 0 && _bombs.Count >= skill.At("living_bomb_base_number_of_bombs_allowed")) _bombs.RemoveAt(0);
        var bomb = new Bomb(on, now + skill.At("base_skill_detonation_time") / 1000.0, by, skill);
        _bombs.Add(bomb);
        Schedule(bomb.Until, t => BlowUp(bomb, t));
        return [];
    }

    private IEnumerable<byte[]> BlowUp(Bomb bomb, double now)
    {
        int k = _bombs.FindIndex(b => ReferenceEquals(b, bomb));
        if (k < 0) return [];
        _bombs.RemoveAt(k);
        return DjinnHits(bomb.By, bomb.Skill, 0, MonsterCell(bomb.Monster, now), bomb.Skill.At(AreaStat), now);
    }

    // "or when Detonated": a Detonator's hit on who carries it.
    private IEnumerable<byte[]> DetonateBrands(int i, double now) => [.. _bombs.Where(b => b.Monster == i).ToList().SelectMany(b => BlowUp(b, now))];

    internal sealed record FireRune((int X, int Y) At, double From, double Until, Minion By, MinionCommand Skill);

    internal readonly List<FireRune> _fireRunes = [];

    /// <summary>Where Ruzhan's runes lie.</summary>
    public IReadOnlyList<(int X, int Y)> FireRunes { get { lock (_lock) return [.. _fireRunes.Select(r => r.At)]; } }

    // The sword strikes where it lands and leaves its runes round that place. Untold, the client draws none, and their pattern is ours
    // (evenly over the area); else they lie where it rolls them, each a hazard that arms (InstanceSessionPoe2.DjinnLooks.cs).
    private IEnumerable<byte[]> HurlSword(Minion by, MinionCommand skill, (int X, int Y) aim, double now)
    {
        if (!FireRunesShown) return SwordLands(by, skill, aim, null, now);
        var from = MinionCell(by, now);
        aim = NoNearer(from, aim, skill.At("djinn_fire_rune_minimum_target_distance"));
        ushort sequence = by.Sequence;
        Schedule(now + Distance(from, aim) / MinionShotCellsPerSecond, t => Here(by) ? SwordLands(by, skill, aim, sequence, t) : []);
        return [];
    }

    private List<byte[]> SwordLands(Minion by, MinionCommand skill, (int X, int Y) aim, ushort? shown, double now)
    {
        var sent = new List<byte[]>();
        for (int i = 0; i < _monsters.Count; i++)
            if (MonsterAlive(i) && InArea(i, aim, 1, now)) sent.AddRange(DjinnHit(by, skill, 0, i, now));
        int count = skill.At("fire_djinn_number_of_flame_runes_placed");
        double lasts = skill.At(LastsStat, 1) / 1000.0;
        if (shown is ushort sequence)
        {
            const byte Clone = InstanceSkillsPoe2.FirstDetachedClone;
            sent.Add(InstanceSkillsPoe2.DetachedAction(by.Id, FireRuneAction, skill.SkillId, sequence, Clone, RuneWaveData(aim, count)));
            foreach (var (at, delay) in RunePlaces(new(sequence, Clone, by.Id, 0, 0, 0, 0, 0), aim, count, skill.At(AreaStat, 1), skill.At(AreaStat), PassValue, GroundValue))
                _fireRunes.Add(new(at, now + delay + RuneArmingSeconds, now + delay + RuneArmingSeconds + lasts, by, skill));
        }
        else
        {
            double area = AreaCells(skill.At(AreaStat)), turn = _random.NextDouble() * Math.PI * 2;
            for (int k = 0; k < count; k++)
            {
                double far = area * Math.Sqrt((k + 0.5) / count), angle = turn + k * Math.PI * (3 - Math.Sqrt(5));
                (int X, int Y) cell = ((int)Math.Round(aim.X + Math.Cos(angle) * far), (int)Math.Round(aim.Y + Math.Sin(angle) * far));
                if (_walkable?.Invoke(cell.X, cell.Y) == false) continue;
                _fireRunes.Add(new(cell, now, now + lasts, by, skill));
            }
        }
        while (_fireRunes.Count > skill.At("fire_djinn_maximum_flame_runes_allowed")) _fireRunes.RemoveAt(0);
        return sent;
    }

    // "If an enemy steps on a rune, it erupts in a fiery tornado": hits at its tick rate as long as it stands.
    private IEnumerable<byte[]> FireRunesTick(double now)
    {
        for (int k = _fireRunes.Count - 1; k >= 0; k--)
        {
            var r = _fireRunes[k];
            bool stepped = now >= r.From && now < r.Until && Enumerable.Range(0, _monsters.Count).Any(i => MonsterTargetable(i, now) && InArea(i, r.At, AreaCells(r.Skill.At(AreaStat, 1)), now));
            if (now < r.Until && !stepped) continue;
            _fireRunes.RemoveAt(k);
            if (!stepped) continue;
            double every = Math.Max(0.05, r.Skill.At("fire_djinn_flame_rune_tick_rate_ms", 2) / 1000.0), lasts = r.Skill.At(LastsStat, 2) / 1000.0;
            for (int n = 0; n * every < lasts - 1e-9; n++)
                Schedule(now + n * every, t => DjinnHits(r.By, r.Skill, 2, r.At, r.Skill.At(AreaStat, 2), t));
        }
        return [];
    }

    private IEnumerable<byte[]> FallAsMeteor(Minion by, MinionCommand skill, (int X, int Y) aim, double end, double now)
    {
        Schedule(Math.Max(now, end), t => Here(by) ? DjinnHits(by, skill, 1, aim, skill.At(AreaStat, 1), t) : []);
        return [.. PlaceDjinn(by, aim, now), .. DjinnHits(by, skill, 0, aim, skill.At(AreaStat), now)];
    }

    // "conjure two volleys of flaming embers and fire them forward. The embers explode on impact": half of its projectiles each, fanned
    // as any volley, the second at the action's end; an ember explodes on the first enemy on its way.
    private IEnumerable<byte[]> FireEmbers(Minion by, MinionCommand skill, (int X, int Y) aim, double end, double now)
    {
        int count = skill.At("base_number_of_projectiles"), first = (count + 1) / 2;
        Schedule(Math.Max(now, end), t => Here(by) ? Embers(count - first, t) : []);
        return Embers(first, now);

        IEnumerable<byte[]> Embers(int embers, double t)
        {
            var from = MinionCell(by, t);
            foreach (var (dx, dy) in AttacksPoe2.Volley((aim.X - from.X, aim.Y - from.Y), embers))
            {
                (double X, double Y) far = (from.X + dx * EmberCells, from.Y + dy * EmberCells);
                int met = Enumerable.Range(0, _monsters.Count).Where(i => MonsterTargetable(i, t)
                        && SpellSegmentDistance(MonsterPosition(i, t), (from.X, from.Y), far) <= 1 + MonsterBody(i).TargetingSize)
                    .OrderBy(i => Distance(MonsterCell(i, t), from)).DefaultIfEmpty(-1).First();
                if (met < 0) continue;
                var at = MonsterCell(met, t);
                Schedule(t + Distance(from, at) / MinionShotCellsPerSecond, hit => DjinnHits(by, skill, 0, at, skill.At(AreaStat, 1), hit));
            }
            return [];
        }
    }

    /// <summary>How far an ember flies (cells; ours, twice a minion's shot).</summary>
    public const double EmberCells = MinionRangedReach * 2;

    // ---- Kelari ----

    // "a volley of knives at the target location. The knives burrow into the ground, then erupt": a knife hits who stands where it
    // lands, and its eruption all round that place. Where the knives fall within the area is chance. The client draws them when it is told.
    private IEnumerable<byte[]> ThrowKnives(Minion by, MinionCommand skill, (int X, int Y) aim, double now)
    {
        if (!DjinnKnivesShown) return KnivesLand(by, skill, aim, null, now);
        ushort sequence = by.Sequence;
        Schedule(now + Distance(MinionCell(by, now), aim) / MinionShotCellsPerSecond, t => Here(by) ? KnivesLand(by, skill, aim, sequence, t) : []);
        return [];
    }

    private List<byte[]> KnivesLand(Minion by, MinionCommand skill, (int X, int Y) aim, ushort? shown, double now)
    {
        var sent = new List<byte[]>();
        var cells = new List<(int X, int Y)>();
        double area = AreaCells(skill.At(AreaStat));
        for (int k = skill.At("djinn_knife_throw_number_of_knives_created"); k > 0; k--)
        {
            double far = area * Math.Sqrt(_random.NextDouble()), angle = _random.NextDouble() * Math.PI * 2;
            (int X, int Y) cell = ((int)Math.Round(aim.X + Math.Cos(angle) * far), (int)Math.Round(aim.Y + Math.Sin(angle) * far));
            cells.Add(cell);
            for (int i = 0; i < _monsters.Count; i++)
                if (MonsterAlive(i) && InArea(i, cell, 0, now)) sent.AddRange(DjinnHit(by, skill, 0, i, now));
            Schedule(now + KnifeEruptSeconds, t => DjinnHits(by, skill, 1, cell, skill.At(SecondAreaStat, 1), t));
        }
        if (shown is ushort sequence)
            sent.Insert(0, InstanceSkillsPoe2.DetachedAction(by.Id, KnifeThrowAction, skill.SkillId, sequence, InstanceSkillsPoe2.FirstDetachedClone,
                KnivesData(MinionCell(by, now), cells, (float)KnifeEruptSeconds)));
        return sent;
    }

    private readonly List<((int X, int Y) At, double Until)> _clones = [];
    private int _teleportsInSequence;

    /// <summary>The clones Kelari left that still stand.</summary>
    public int KelariClones(double now) { lock (_lock) return _clones.Count(c => now < c.Until); }

    // Consecutive: while a clone of the use before still stands. It explodes at its own, slower cast.
    private IEnumerable<byte[]> BlastAndLeaveClone(Minion by, MinionCommand skill, (int X, int Y) aim, double now)
    {
        _clones.RemoveAll(c => now >= c.Until);
        _teleportsInSequence = _clones.Count > 0 ? _teleportsInSequence + 1 : 0;
        double slower = Math.Max(0.01, 1 + skill.At("explosive_teleport_clone_cast_speed_+%_final", 1) / 100.0);
        foreach (var clone in _clones)
            Schedule(now + skill.CastSeconds * ContactPoint / slower, t => DjinnHits(by, skill, 1, clone.At, skill.At(AreaStat), t));
        _clones.Clear();
        double more = 1 + Math.Min(MostTeleportDamage, _teleportsInSequence * skill.At("djinn_damage_+%_final_per_teleport_in_sequence")) / 100.0;
        _clones.Add((aim, now + skill.At(LastsStat) / 1000.0));
        return [.. PlaceDjinn(by, aim, now), .. DjinnHits(by, skill, 0, aim, skill.At(AreaStat), now, more)];
    }

    /// <summary>"up to a maximum of 300% more", the skill's own text.</summary>
    public const int MostTeleportDamage = 300;

    private (Minion By, MinionCommand Skill, (int X, int Y) Aim, double Start)? _kelariBlades;

    /// <summary>How many blades Kelari has made in this channel; 0 without one.</summary>
    public int KelariBlades(double now) { lock (_lock) return BladesNow(now); }

    // A stage each cast time of Kelari's (ours: he channels alongside), the first at once.
    private int BladesNow(double now) => _kelariBlades is not var (_, skill, _, start) ? 0
        : Math.Clamp(1 + (int)Math.Floor((now - start) / skill.CastSeconds + 1e-6), 1, Math.Max(1, skill.At("sand_djinn_hand_slam_maximum_number_of_stages")));

    private IEnumerable<byte[]> HangBlades(SkillCastPoe2 cast)
    {
        if (cast.Repeat && _kelariBlades is not null || DjinnFor(HandSlam, cast.Now) is not var (by, skill)) return [];
        var aim = AimOf(this, cast, cast.Now);
        SpendUse(by, skill, cast.Now);
        _kelariBlades = (by, skill, aim, cast.Start);
        by.FreeAt = double.PositiveInfinity;
        var at = MinionCell(by, cast.Now);
        var sent = new List<byte[]>();
        if (by.Walk.Stop(cast.Now) is { } stop) sent.Add(SendWalk(by.Id, by.Walk, stop, cast.Now));
        sent.Add(InstanceSkillsPoe2.ActionStarted(by.Id, at.X, at.Y, aim.X, aim.Y, skill.SkillId, MonsterActionFlags, cast.Target, NextActionSequence(by.Id)));
        sent.AddRange(CommandGives(cast.SkillId, [by], cast.Now));
        sent.AddRange(CalmingWave(by, skill, cast.Now));
        return sent;
    }

    // "Upon release, his blades plunge into the ground and create shockwaves": the widest one's area; each stage makes them wider and
    // the hit stronger, and each blade's own area is up to 20 % smaller or larger (0x141df4b10).
    private IEnumerable<byte[]> DropBlades(SkillCastPoe2 cast)
    {
        if (_kelariBlades is not var (by, skill, aim, _)) return [];
        double now = cast.Now;
        int stages = BladesNow(now);
        _kelariBlades = null;
        by.FreeAt = now;
        if (!Here(by)) return [];
        int least = skill.At("djinn_hand_slam_minimum_area_of_effect_+%_final"), most = skill.At("djinn_hand_slam_maximum_area_of_effect_+%_final");
        double widest = Enumerable.Range(0, stages).Max(_ => _random.Next(least, most + 1));
        double area = (1 + widest / 100.0) * (1 + (stages - 1) * skill.At("djinn_hand_slam_area_of_effect_+%_final_per_additional_stage") / 100.0);
        return DjinnHits(by, skill, 0, aim, skill.At(AreaStat) * Math.Sqrt(Math.Max(0, area)), now,
            1 + (stages - 1) * skill.At("djinn_hand_slam_damage_+%_final_per_additional_stage") / 100.0);
    }

    // ---- Kelari's Malediction ----

    private double _nextBeetle = double.NaN;
    private readonly Dictionary<Minion, (int Monster, (int X, int Y) Cell)> _rushing = [];

    // "passively Consume Corpses in your Presence, causing Corpse Beetle Minions to burst forth": one each interval, none past the limit.
    private IEnumerable<byte[]> BeetlesTick(double now)
    {
        if (StatsWhileOn(CorpseBeetles) is not { } stats || SocketedSkill(CorpseBeetles) is not uint skill || SkillKind(skill) is not { } kind || _playerLife <= 0)
        {
            if (double.IsNaN(_nextBeetle)) return [];
            _nextBeetle = double.NaN;
            var gone = new List<byte[]>();
            for (int k = _minions.Count - 1; k >= 0; k--)
                if (_minions[k].Monster.VarietyId == BeetleVariety) gone.AddRange(Unsummon(k, now));
            return gone;
        }
        // cooldown_recovery_modifiers_also_apply_to_repeat_interval
        double every = Math.Max(1, stats.GetValueOrDefault("base_cooldown_modifiable_repeat_interval_ms")) / 1000.0 / Math.Max(0.01, 1 + PlayerCooldownRecovery() / 100.0);
        if (double.IsNaN(_nextBeetle)) _nextBeetle = now + every;
        int most = stats.GetValueOrDefault("maximum_corpse_beetles_allowed");
        if (now < _nextBeetle || _minions.Count(m => m.Monster.VarietyId == BeetleVariety && !_rushing.ContainsKey(m)) >= most) return [];
        var player = Walk.Cell(now);
        if (AllCorpses(now).Where(c => Distance(c.Cell, player) <= PresenceCells()).MinBy(c => Distance(c.Cell, player)) is not { } corpse
            || SkillMinionType(BeetleVariety, kind.Combat) is not { } type) return [];
        _nextBeetle = now + every;
        return [.. ConsumeCorpse(corpse, skill, now), .. SpawnMinion(type, corpse.Cell, double.PositiveInfinity, skill, 0, now)];
    }

    // "On your Command, they rush the target and explode": of the enemies within command_target_rarity_prioritisation_radius of the aim
    // the rarest, then the nearest.
    private IEnumerable<byte[]> RushBeetles(uint skillId, (int X, int Y) aim, uint? target, double now)
    {
        int on = target is uint id && MonsterIndex(id) is int named && named >= 0 && MonsterAlive(named) ? named
            : Enumerable.Range(0, _monsters.Count).Where(i => MonsterTargetable(i, now) && InArea(i, aim, AreaCells(BeetleTargetUnits), now))
                .OrderByDescending(i => _monsters[i].Object.Rarity).ThenBy(i => Distance(MonsterCell(i, now), aim)).DefaultIfEmpty(-1).First();
        var obeying = _minions.Where(m => m.Monster.VarietyId == BeetleVariety && m.Life > 0).ToList();
        foreach (var m in obeying)
            if (_rushing.TryAdd(m, (on, aim))) m.NextDecision = now;
        return obeying.Count == 0 ? RushTick(now) : [.. CommandGives(skillId, obeying, now), .. RushTick(now)];
    }

    private const int BeetleTargetUnits = 20;

    private IEnumerable<byte[]> RushTick(double now)
    {
        if (_rushing.Count == 0) return [];
        var sent = new List<byte[]>();
        foreach (var (m, to) in _rushing.ToList())
        {
            if (!Here(m) || m.Monster.Kit?.Commands is not [var burst, ..]) { _rushing.Remove(m); continue; }
            var goal = to.Monster >= 0 && MonsterAlive(to.Monster) ? MonsterCell(to.Monster, now) : to.Cell;
            var at = MinionCell(m, now);
            // It stops at the target's side; one whose way ends before that explodes where it stands.
            double near = 2 + (to.Monster >= 0 ? MonsterBody(to.Monster).TargetingSize : 0);
            if (Distance(at, goal) > near)
            {
                if (now < m.NextDecision) continue;
                m.NextDecision = now + MinionDecisionSeconds;
                var walk = WalkMinion(m, at, goal, near - 1, now).ToList();
                sent.AddRange(walk);
                if (walk.Count > 0 || m.Walk.Walking) continue;
            }
            _rushing.Remove(m);
            m.Life = 0;
            sent.AddRange(Unsummon(_minions.IndexOf(m), now));
            sent.AddRange(DjinnHits(m, burst, 0, at, burst.At(AreaStat), now));
        }
        return sent;
    }
}
