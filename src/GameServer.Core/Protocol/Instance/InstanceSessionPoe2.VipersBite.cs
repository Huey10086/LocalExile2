using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Viper's Bite (build 27643583, action ViperBite, vtable 0x14392a818; settings of metadata/skills/viper_bite/viper_bite.geal): "all regular
/// Poison on the target is transformed into Necrotic Poison and its duration is refreshed"; when that is to deal
/// <c>viper_bite_expected_ailment_threshold_%_poison_damage_to_create_serpent</c> of the target's ailment threshold, a serpent comes out of
/// the ground there. "The serpent deals damage when it emerges and again when its jaws slam shut", and its poison is Necrotic too.
/// <para>The client makes and draws the serpent by itself (0x141ff4830), where the target stood at the stab: only on a target that is poisoned
/// and that the server has marked with is_primed_for_vipers_bite (0x141ff4710), which also highlights it. The hits are at the "bite" events of
/// the serpent's clip. A second one (the alternate quality) it rolls from the use's own numbers, so the server rolls the same.</para>
/// <para>Inferred: a second serpent's target, when several are in reach, as the client's order of them is not known.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string VipersBite = "VipersBitePlayer", SerpentGrowth = "viper_bite_serpent_area_on_kill_+%_final_magnitude";
    internal const uint PrimedForVipersBiteKey = 0x74a2, SerpentAreaKey = 0x712b;   // is_primed_for_vipers_bite, viper_bite_serpent_area_+%_final

    // viper_bite.geal: serpent_delay_ms, second_serpent_min_additional_delay_ms and _max_, second_serpent_min_range and _max_range.
    private const float SerpentDelayMs = 50, SecondSerpentLeastMs = 150, SecondSerpentMostMs = 250;
    private const int SecondSerpentLeastCells = 20, SecondSerpentMostCells = 60;
    // The "bite" events of vipersBite_01 to _03, seconds.
    private static readonly double[] SerpentBites = [0, 0.19855];
    private const int MostSerpentGrowth = 50;   // "up to 50%"

    private readonly HashSet<int> _primedForViper = [];
    private int _serpentGrown;     // percent, "for each enemy it has killed in this area"
    private bool _serpentHits;     // the hit is one of its bites

    // Which enemies the client highlights and has a serpent for: those whose regular poison is heavy enough.
    private IEnumerable<byte[]> VipersBiteTick(double now)
    {
        int share = 0;
        foreach (var (slot, g) in _gems)
            if (g.Gem.Effect.Id == VipersBite) share = g.Gem.Effect.Stat(GemCombat(InstanceGemsPoe2.GemSkillId(slot)), 0, "viper_bite_expected_ailment_threshold_%_poison_damage_to_create_serpent");
        if (share <= 0 && _primedForViper.Count == 0) yield break;
        var primed = share <= 0 ? [] : _spellDots.Where(d => d.Until > now && PlainPoison(d) && MonsterAlive(d.Monster)).GroupBy(d => d.Monster)
            .Where(p => p.Sum(d => d.PerSecond * d.Seconds) >= MonsterAilmentThreshold(p.Key) * share / 100).Select(p => p.Key).ToHashSet();
        foreach (int i in _primedForViper.Except(primed).ToList())
        {
            _primedForViper.Remove(i);
            yield return InstanceCombatPoe2.StatsUpdate(MonsterId(i), [(PrimedForVipersBiteKey, 0)]);
        }
        foreach (int i in primed)
            if (_primedForViper.Add(i)) yield return InstanceCombatPoe2.StatsUpdate(MonsterId(i), [(PrimedForVipersBiteKey, 1)]);
    }

    // The stab has struck the i-th monster.
    private void LureSerpent(AttackUse use, int set, int i, double now)
    {
        if (set != 0 || use.Gem.Effect.Id != VipersBite || !_primedForViper.Contains(i)) return;
        var random = new Poe2TinyMt(use.Sequence, 0, PlayerId, 0, 0, 0, 0, 0);
        var at = MonsterCell(i, now);
        SerpentBite(use, at, now + SerpentDelayMs / 1000);
        if (use.Value(QualityGifts ? 1 : 0, "viper_bite_%_chance_to_summon_additional_snake") <= random.Range(0, 99)) return;
        var others = Enumerable.Range(0, _monsters.Count).Where(k => k != i && MonsterTargetable(k, now)
            && Distance(MonsterCell(k, now), at) is >= SecondSerpentLeastCells and <= SecondSerpentMostCells).ToList();
        if (others.Count == 0) return;
        int other = others[random.Range(0, others.Count - 1)];
        SerpentBite(use, MonsterCell(other, now), now + (SerpentDelayMs + random.Uniform(SecondSerpentLeastMs, SecondSerpentMostMs)) / 1000);
    }

    private void SerpentBite(AttackUse use, (int X, int Y) at, double comes)
    {
        // The client multiplies the radius by it (0x141ff4979), as it is when the serpent is made.
        double radius = SetRadius(use, 1) * (1 + _serpentGrown / 100.0);
        foreach (double bite in SerpentBites) Schedule(comes + bite, t =>
        {
            var alive = Enumerable.Range(0, _monsters.Count).Where(MonsterAlive).ToList();
            List<byte[]> sent;
            _serpentHits = true;
            try { sent = AttackArea(use, 1, at, radius, t).ToList(); }
            finally { _serpentHits = false; }
            int before = _serpentGrown;
            _serpentGrown = Math.Min(MostSerpentGrowth, before + use.Value(1, SerpentGrowth) * alive.Count(i => !MonsterAlive(i)));
            if (_serpentGrown != before) sent.AddRange(PassiveSkillRecordsChanged());
            return sent;
        });
    }

    // The record's stats with how much the serpent has grown, by which the client draws it.
    private GrantedSkillPoe2 WithSerpent(GrantedSkillPoe2 record, Poe2Gems.Gem gem) =>
        gem.Effect.Id != VipersBite || _serpentGrown == 0 ? record
            : record with { SkillStats = [.. (record.SkillStats ?? []).Where(s => s.Key != SerpentAreaKey), (SerpentAreaKey, _serpentGrown)] };
}
