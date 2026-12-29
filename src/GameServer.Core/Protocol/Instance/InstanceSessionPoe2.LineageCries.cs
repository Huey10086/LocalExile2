using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The lineage supports of warcries (Agents/docs/poe2-gem-mechanics.md, "Lineage supports"): Paquate's Pact, whose life cost grows with
/// each use, and Vruun's Aftermath, which breaks the ice around the cry.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // ---- Paquate's Pact ----

    internal const string PactCostStat = "support_corrupting_cry_%_life_cost_per_supported_skill_trigger_or_use_recently_up_to_30%";
    private const string PactPerLife = "support_corrupting_cry_apply_corrupted_blood_+%_final_permyriad_per_10_upfront_life_cost_of_triggering_skill";

    /// <summary>The most of the maximum life the support adds to a cost, in percent (0x1427cf1f6).</summary>
    public const int PactMostPercent = 30;

    private readonly Dictionary<uint, Recent> _pactUses = [];
    private readonly Dictionary<uint, int> _lifePaid = [];     // the life each skill's last use cost
    private int _pactTold;

    // The percent of the maximum life the skill costs besides: each use or trigger of it Recently (0x1427cf0e0). The stat comes from the
    // sockets: GemModifiers asks for the gem, and that asks for this cost.
    private int PactPercent(uint skillId, double now) => !_pactUses.TryGetValue(skillId, out var uses) ? 0
        : Math.Clamp(SupportsOf((byte)InstanceGemsPoe2.SlotOf(skillId)).Sum(s => s.Gem.SupportData?.At(s.Level)?.Stats.GetValueOrDefault(PactCostStat) ?? 0) * uses.Within(RecentlySeconds, now), 0, PactMostPercent);

    /// <summary>A percent of the maximum life as a cost: cut, at least 1 (0x1427cfa0b).</summary>
    internal static int LifeCostOf(int maximumLife, int percent) => percent <= 0 ? 0 : Math.Max(1, (int)(maximumLife * (percent / 100f)));

    // The gem as its slot pays for it now.
    private Poe2Gems.Gem WithPactCost(Poe2Gems.Gem gem, byte slot)
    {
        if (_pactUses.Count == 0 || LifeCostOf(_maximumLife, PactPercent(InstanceGemsPoe2.GemSkillId(slot), observationTime)) is not (> 0 and var life)) return gem;
        return gem with { Levels = [.. gem.Levels.Select(l => l.Combat is { } c ? l with { Combat = c with { AddedLife = life } } : l)] };
    }

    private void PactUsed(uint skillId, double now)
    {
        if (GemModifiers(skillId).Stat(PactCostStat) == 0) return;
        if (!_pactUses.TryGetValue(skillId, out var uses)) _pactUses[skillId] = uses = new();
        uses.Add(now);
    }

    // The client reads the cost from the skill's record: it goes out anew when a use is added or no longer Recent.
    private IEnumerable<byte[]> PactTick(double now)
    {
        if (_pactUses.Count == 0) return [];
        int percent = _pactUses.Keys.Sum(id => PactPercent(id, now));
        if (percent == _pactTold) return [];
        _pactTold = percent;
        return PassiveSkillRecordsChanged();
    }

    // Twisted Pact: "{0}% more Corrupted Blood per 10 upfront Life cost of the triggering skill".
    private double PactMore(uint skillId, IReadOnlyDictionary<string, int>? stats) =>
        1 + (stats?.GetValueOrDefault(PactPerLife) ?? 0) * (_lifePaid.GetValueOrDefault(skillId) / 10) / 10_000.0;

    // ---- Vruun's Aftermath ----

    /// <summary>The Ice Crystals and Ice Fragments that must go for each of its additional attacks' share (0x141d9a5a4).</summary>
    public const int AftermathPer = 5;

    // "cause Ice Crystals to explode", "Detonate your Ice Fragments": those in the cry's area (0x141d98f70); how many they were.
    private int BreakIce(SkillModifiers m, (int X, int Y) at, double radius, List<byte[]> sent, double now)
    {
        // Counted before the first explodes: its explosion, or a fragment's, may break the next, and that one goes by the cry too.
        var crystals = m.Stat("support_warcries_explode_ice_crystals") == 0 ? []
            : _standing.Where(o => !o.Bell && !o.Anvil && Distance(o.Cell, at) <= radius + o.Size).ToList();
        // Frost Wall's crystals too (InstanceSessionPoe2.FrostWall.cs).
        var wall = m.Stat("support_warcries_explode_ice_crystals") == 0 ? []
            : _iceWall.Where(o => now >= o.From && now < o.Until && Distance(o.Cell, at) <= radius + CrystalSize).ToList();
        int broken = crystals.Count + wall.Count;
        if (m.Stat("support_warcries_detonate_your_ice_fragments") != 0)
        {
            foreach (var group in _fragments.ToList())
            {
                bool Nearby(FragmentFlight f) => f.Down <= now && Distance(f.Cell, at) <= radius;
                var near = group.Flights.FindAll(Nearby);
                if (near.Count == 0) continue;
                broken += near.Count;
                group.Flights.RemoveAll(Nearby);
                if (group.Flights.Count == 0) _fragments.Remove(group);
                var due = new FragmentGroup(group.Use, near, now) { Wider = group.Wider, Struck = group.Struck, StruckAgain = group.StruckAgain };
                _fragments.Add(due);
                sent.AddRange(DetonateFragments(due, now));
            }
            foreach (var pieces in _pieces.Where(p => p.Ice && p.Down <= now && Distance(p.Cell, at) <= radius).GroupBy(p => p.Skill).ToList())
            {
                var near = pieces.Where(_pieces.Remove).ToList();
                if (near.Count == 0) continue;
                broken += near.Count;
                sent.AddRange(Land(pieces.Key, [.. near.Select(p => p.Cell)], near.Exists(p => p.Each), now, near[0].Wider));
            }
        }
        foreach (var crystal in crystals)
            if (_standing.Contains(crystal)) sent.AddRange(BreakCrystal(crystal, false, now));
        foreach (var piece in wall) sent.AddRange(StrikeIce(piece, double.PositiveInfinity, now));
        return broken;
    }

    // "Empower {0} additional Attacks" for every five of them (cut, 0x141d9a5b1).
    private static int AftermathAttacks(SkillModifiers m, int broken) =>
        m.Stat("support_warcries_empower_x_additional_per_5_total_ice_crystals_or_fragments_destroyed") * (broken / AftermathPer);
}
