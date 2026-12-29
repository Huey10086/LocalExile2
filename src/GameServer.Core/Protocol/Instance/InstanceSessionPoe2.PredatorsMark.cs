using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// What Pounce sets off besides its blow (ActiveSkills wolf_pounce, wolf_cross_slash_mark and wolf_warcry_wolf, client 1.0.1): "Predator's Mark
/// will be Triggered targeting the highest Rarity enemy Hit, or if a Mark gem is socketed into this Skill, that Mark will be Triggered instead.
/// Using this Skill allows any Wolf Minions you have to leap immediately." The marked takes skill_wolf_mark_damage_taken_+%_per_nearby_enemy for
/// each of its enemies within 6 metres, up to ..._cap (0x142783ce7: the buff's stat times number_of_nearby_enemies, one of the sum of increased
/// damage taken). "If the target dies, the Mark will Activate to Trigger the Summon Wolf skill": one wolf, with
/// skill_cross_slash_triggered_summon_+_wolves_if_rare or _if_unique more, up to number_of_wolves_allowed, "that follows you as long as it lives".
/// <para>Inferred: the mark is laid wolf_pounce_mark_shockwave_delay_ms after the landing (the action arms a timer of that length there,
/// 0x141ecba60); of several of the same rarity the first one hit has it; the mark's effect increases both of its values; the wolf rises where the
/// marked died and is Wolf Pack's variety (the summoning effect names its MinionType, WolfMinion, and no variety); a socketed mark pays its cost and
/// has its cooldown, as Hand of Chayula's; without them neither mark is laid.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    internal const string PredatorsMark = "WolfPounceMarkPlayer", SummonWolf = "WolfPounceSummonWolfPlayer";
    private const string WolfVarieties = "Metadata/Monsters/Wolves/";
    private const int NearbyMarkCells = 60;     // "within 6 metres of it"

    /// <summary>Predator's Mark on a monster: whose gem laid it, and what each enemy near the marked adds to the damage it takes, up to the cap.</summary>
    internal sealed record PredatorPrey(uint Skill, int PerEnemy, int Cap);

    // Pounce landed on these.
    private void MarkPrey(AttackUse use, int set, IReadOnlyList<int> struck, double now)
    {
        if (use.Gem.Effect.Id != Pounce || set != 0 || struck.Count == 0) return;
        List<int> hit = [.. struck.Distinct()];
        Schedule(now + use.Value(0, "wolf_pounce_mark_shockwave_delay_ms") / 1000.0, t =>
        {
            if (hit.Where(i => MonsterAlive(i) && !BossUntargetable(i, t)).OrderByDescending(i => _monsters[i].Object.Rarity).Select(i => (int?)i).FirstOrDefault() is not int prey) return [];
            var own = _socketedSkills.Keys.Where(id => (id & ~0xf00u) == use.SkillId && SocketedGemOf(id)?.Gem.Effect.Is("Mark") == true).Order().ToList();
            return own.Count == 0 ? LayPredatorsMark(use.SkillId, prey, t) : own.SelectMany(id => TriggerSocketedMark(id, prey, t)).ToList();
        });
    }

    private IEnumerable<byte[]> LayPredatorsMark(uint skill, int i, double now)
    {
        if (Poe2SkillKinds.Of(PredatorsMark) is not { } info || OfPounce(skill, PredatorsMark) is not var (gem, combat)) return [];
        double effect = Math.Max(0, 1 + PassiveStatBag().GetValueOrDefault("mark_effect_+%") / 100.0);
        int Of(string stat) => (int)Math.Round(gem.Effect.Stat(combat, 0, stat) * effect, MidpointRounding.AwayFromZero);
        var prey = new PredatorPrey(skill, Of("skill_wolf_mark_damage_taken_+%_per_nearby_enemy"), Of("skill_wolf_mark_damage_taken_+%_cap"));
        var at = MonsterCell(i, now);
        return [.. ShowTriggered(skill, gem, at), .. Curse(skill, PredatorsMark, info, combat, at, MonsterId(i), now, prey: prey)];
    }

    // One of Pounce's two further skills at the gem's level and quality, with its supports.
    private (Poe2Gems.Gem Gem, Poe2Gems.Combat Combat)? OfPounce(uint skill, string effect) =>
        GemOf(skill) is { } g && SecondEffect(skill, effect) is { } gem && InstanceGemsPoe2.SupportedCombat(gem, g.Level, SupportsOf(g.Slot), SkillPlayerStats()) is { } combat
            ? (gem, combat) : null;

    // What Predator's Mark adds to the damage the i-th monster takes, percent.
    private int PreyTaken(int i, double now)
    {
        if (_debuffs.Count == 0 || DebuffsOn(i, now).FirstOrDefault(d => d.Prey is not null)?.Prey is not { } prey) return 0;
        var at = MonsterCell(i, now);
        int near = (_playerLife > 0 && Distance(Walk.Cell(now), at) <= NearbyMarkCells ? 1 : 0)
            + _minions.Count(m => m.Life > 0 && Distance(MinionCell(m, now), at) <= NearbyMarkCells);
        return Math.Min(prey.PerEnemy * near, prey.Cap);
    }

    // The mark activates: the marked died, or a skill activates every mark (Cross Slash).
    private IEnumerable<byte[]> ActivatePredatorsMark(int i, double now)
    {
        if (DebuffsOn(i, now).FirstOrDefault(d => d.Prey is not null)?.Prey is not { } prey) return [];
        var at = MonsterCell(i, now);
        var rarity = _monsters[i].Object.Rarity;
        // The client ends a dead monster's buffs itself (CancelOnDeath).
        var gone = DropMark(i, now, PredatorsMark).ToList();
        return [.. MonsterAlive(i) ? gone : [], .. MarkActivated(prey.Skill, i, now), .. CallWolves(prey.Skill, rarity, at, now)];
    }

    private IEnumerable<byte[]> CallWolves(uint skill, MonsterRarity rarity, (int X, int Y) at, double now)
    {
        if (_playerLife <= 0 || OfPounce(skill, SummonWolf) is not var (gem, combat) || WolfType(combat) is not { } type) return [];
        int Of(string stat) => gem.Effect.Stat(combat, 0, stat);
        int wolves = 1 + rarity switch
        {
            MonsterRarity.Rare => Of("skill_cross_slash_triggered_summon_+_wolves_if_rare"),
            MonsterRarity.Unique => Of("skill_cross_slash_triggered_summon_+_wolves_if_unique"),
            _ => 0,
        };
        var sent = ShowTriggered(skill, gem, at).ToList();
        for (int k = 0; k < wolves; k++)
            sent.AddRange(SpawnMinion(type, at, double.PositiveInfinity, skill, TemporaryLimit(Of("number_of_wolves_allowed")), now));
        return sent;
    }

    private Poe2Monster? WolfType(Poe2Gems.Combat combat) => Poe2SkillKinds.Of("WolfPackPlayer")?.Variety is { } wolf ? SkillMinionType(wolf, combat) : null;

    // The type at the gem level's minion level: registered on entering, as the other skills' minions.
    private IEnumerable<Poe2Monster> PounceWolfTypes()
    {
        foreach (byte slot in _gems.Keys.Order().ToList())
            if (_gems[slot].Gem.Effect.Id == Pounce && OfPounce(InstanceGemsPoe2.GemSkillId(slot), SummonWolf) is var (_, combat) && WolfType(combat) is { } type) yield return type;
    }

    // Pounce is used: the wolves' leap is ready.
    private void WolvesMayLeap()
    {
        foreach (var m in _minions.Where(m => m.Monster.VarietyId.StartsWith(WolfVarieties, StringComparison.Ordinal)))
            foreach (var leap in m.Monster.Kit?.CompanionMoves?.Where(o => o.Kind == CompanionMoveKind.Leap) ?? []) m.MovesReady.Remove(leap.SkillId);
    }

    // A meta skill triggers the mark in its socket on the i-th monster: with its cost and its cooldown.
    private IEnumerable<byte[]> TriggerSocketedMark(uint id, int i, double now, int effect = 0)
    {
        if (SocketedGemOf(id) is not { } inner || Poe2SkillKinds.Of(inner.Gem.Effect.Id) is not { Kind: Poe2SkillKinds.Kind.Mark } info || GemCombat(id) is not { } combat) return [];
        var at = MonsterCell(i, now);
        var cast = CastOf(_socketedSkills[id], inner.Gem.Effect.Id, 0, MonsterId(i), (0, 0), now, repeat: false, null);
        if (!CooldownReady(cast, now) || !SpendMana(id, out var spent)) return [];
        StartCooldown(cast);
        return [InstanceSkillsPoe2.TriggeredAction(PlayerId, id, NextActionSequence(PlayerId), at.X, at.Y, TriggeredPartFlags), .. spent,
            .. Curse(id, inner.Gem.Effect.Id, info, combat, at, MonsterId(i), now, effect)];
    }
}
