using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Ritual Sacrifice (the Ritualist's As the Whispers Demand; the client's action HeadHunt, build 27643583, 0x141c6cd80): "Sacrifice the Corpse of a
/// Rare Monster to grant you its Modifiers for a duration, or gain a single random Modifier at the cost of your own life force."
/// <para>The use's target is the corpse. A player who walks by direction and names none gets the nearest rare one within 15 cells (0x141c6d660,
/// 0x141c6d8c0). Without one he stabs himself, which the client starts only with head_hunt_without_a_corpse (the node's stat): "removes {0}% of
/// maximum Life to grant a random Monster Modifier, replacing any previous Modifier gained this way".</para>
/// The modifiers are held and act as those Behead steals (InstanceSessionPoe2.StolenEffects.cs). Inferred: the modifiers of a corpse replace those
/// of the corpse before, and the two ways stand beside each other. Ours: the random one is picked among the modifiers that do something for a
/// player here, by the weights a monster without a tag of its own rolls them with; the data has no list for it. It does not kill him.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    internal const string SacrificeRitualEffect = "RitualSacrificePlayer";
    private const string SacrificeBuff = "primalist_stolen_mods", CorpseNotNeeded = "head_hunt_without_a_corpse";
    private const double SacrificePickCells = 15;

    private bool _sacrificeShown;

    static void RegisterRitualSacrifice(SkillRegistryPoe2 registry) =>
        registry.Add(SacrificeRitualEffect, new SkillBehaviourPoe2((s, cast) => s.BeginRitualSacrifice(cast)) { Held = false, WhileMoving = true });

    // The corpse a use takes; null: himself.
    private Corpse? RareCorpse(uint? target, double now)
    {
        var rare = AllCorpses(now).Where(c => c.Index >= 0 && RarityOf(c.Index) == MonsterRarity.Rare);
        if (target is not null) return rare.FirstOrDefault(c => c.Id == target);
        var at = Walk.Cell(now);
        return !MovesByDirection ? null : rare.Where(c => Distance(c.Cell, at) <= SacrificePickCells).MinBy(c => Distance(c.Cell, at));
    }

    private bool SacrificesHimself => Poe2PassiveStats.Enabled && S(PassiveStatBag(), CorpseNotNeeded) != 0;

    private IEnumerable<byte[]> BeginRitualSacrifice(SkillCastPoe2 cast)
    {
        Schedule(CastContact(cast), now =>
        {
            if (_playerLife <= 0) return [];
            double until = now + SkillSeconds(cast);
            var sent = new List<byte[]>();
            if (cast.Target is uint id)
            {
                if (AllCorpses(now).Find(c => c.Id == id) is not { Index: >= 0 } corpse) return [];
                sent.AddRange(Sacrificed(StolenBy.Corpse, _monsters[corpse.Index].Rolled?.Affixes ?? [], cast, until, now));
                sent.AddRange(ConsumeCorpse(corpse, cast.SkillId, now));
                return sent;
            }
            if (!SacrificesHimself || RandomModifier() is not { } mod) return [];
            int before = _playerLife;
            _playerLife = Math.Max(1, before - (int)((long)_maximumLife * SkillStat(cast, "head_hunt_%_life_to_remove_on_self_stab") / 100));
            measure?.Emit("pool", now, PlayerId, PlayerId, new { pool = "life", cause = "sacrifice", before, after = _playerLife, maximum = _maximumLife, lost = before - _playerLife }, cast.SkillId);
            return [InstanceCombatPoe2.LifeUpdate(PlayerId, _playerLife), .. Sacrificed(StolenBy.Himself, [mod], cast, until, now)];
        }, cancellable: true);
        return [];
    }

    private List<byte[]> Sacrificed(StolenBy by, IReadOnlyList<Poe2MonsterRarity.Mod> mods, SkillCastPoe2 cast, double until, double now)
    {
        foreach (string id in _stolen.Where(s => s.Value.By == by).Select(s => s.Key).ToList()) _stolen.Remove(id);
        foreach (var mod in mods) TakeModifier(mod, by, now, until);
        var his = _stolen.Values.Where(s => s.By != StolenBy.Blow).ToList();
        var sent = GiveStolen(now).ToList();
        if (his.Count == 0) return [.. sent, .. SacrificeShown(now)];
        _sacrificeShown = true;
        return [.. sent, .. ApplyBuff(PlayerId, SacrificeBuff, his.Max(s => s.Until) - now, now, cast.SkillId, stacks: his.Count)];
    }

    // The buff goes with the last of them.
    private List<byte[]> SacrificeShown(double now)
    {
        if (!_sacrificeShown || _stolen.Values.Any(s => s.By != StolenBy.Blow)) return [];
        _sacrificeShown = false;
        return [.. RemoveBuff(PlayerId, SacrificeBuff)];
    }

    private Poe2MonsterRarity.Mod? RandomModifier()
    {
        var tags = new HashSet<string> { "default" };
        var pool = MonsterMods.Affixes.Where(m => m.Level <= _level && HelpsPlayer(m)).Select(m => (Mod: m, Weight: m.WeightFor(tags))).Where(m => m.Weight > 0).ToList();
        int roll = TriggerRandom.Next(Math.Max(1, pool.Sum(m => m.Weight)));
        foreach (var (mod, weight) in pool)
            if ((roll -= weight) < 0) return mod;
        return null;
    }
}
