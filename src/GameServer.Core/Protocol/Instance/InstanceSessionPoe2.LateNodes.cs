using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Nodes on mechanics that came late: the Molten Fissures' further aftershocks, the jagged ground at a fissure's end, the Vampiric
/// Boost after a life flask and what takes from a monster's life regeneration.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // ---- Molten Fissures ----

    /// <summary>"Your Molten Fissures Aftershock every 4 seconds": the first one four seconds after the fissure, from where it starts
    /// (0x141fe7c21, 0x141fe7d2a; that the time runs from the slam on, not from the end of its way, is inferred).</summary>
    public const double MoltenEverySeconds = 4;

    private void MoltenAftershocksTick(double now)
    {
        if (_moltenFissures.Count == 0) return;
        bool every = BagStat("molten_fissures_aftershock_every_4_seconds") != 0;
        foreach (var f in _moltenFissures.ToList())
        {
            if (!every || f.Lines.Count == 0) { f.Next = null; continue; }
            f.Next ??= f.Since + MoltenEverySeconds > now ? f.Since + MoltenEverySeconds : now + MoltenEverySeconds;
            if (now < f.Next || now >= f.Until) continue;
            f.Next += MoltenEverySeconds;
            Propagate([(f, f.Lines[0], 0)], now);
        }
    }

    // "Your Warcries cause your Molten Fissures to Aftershock": those the warcry reaches, from the place nearest to it (0x141d9a9eb;
    // the reach is the one that shatters Earthshatter's pillars), each at most once in half a second as by a slam (inferred).
    private void WarcryFissures((int X, int Y) from, double radius, double now)
    {
        if (BagStat("warcries_cause_molten_fissures_to_aftershock") != 0) ShakeFissures(from, radius, now);
    }

    // "Fissures created by Empowered Attacks create Jagged Ground with a radius of {0} metres at the end of the Fissures" (0x141fe99b0):
    // the radius is its own, not the skill's area (0x141c243e0), the time the default one. Under every line's end, a branch's too.
    // The client has it on Volcanic Fissure's way; Earthshatter's by the text (inferred).
    private IEnumerable<byte[]> FissureEnds(FissureRun run, double now)
    {
        if (run.Aftershock || !run.Use.Empowered || !run.Use.Gem.Effect.Is("CreatesFissure")
            || BagStat("empowered_attack_fissures_create_jagged_ground_base_radius") is not (> 0 and var radius)) return [];
        return LayJagged(run.Use, run.Line.At(run.Line.Length), AreaCells(radius), JaggedGroundSeconds * GroundDuration(run.Use.Modifiers), now,
            place: $":end{_groundSerial + 1}");       // each its own: the next fissure's does not take it away
    }

    // ---- Vampiric Boost ----

    private const string FlaskBoostBuff = "next_strike_is_vampirically_boosted";
    private bool _flaskBoost;

    // "Your next Strike Skill is Vampirically Boosted after using a Life Flask": one strike, however many flasks (the client's buff
    // has no stacks); it waits without an end (inferred).
    private IEnumerable<byte[]> LifeFlaskBoosts(double now)
    {
        if (BagStat("next_strike_is_vampirically_boosted_after_using_life_flask") == 0) return [];
        _flaskBoost = true;
        return ShowBuff(PlayerId, FlaskBoostBuff, double.PositiveInfinity, now);
    }

    // The next strike takes it, one that is boosted already too: it is the next one (inferred).
    private bool TakeFlaskBoost(Poe2Gems.Gem gem, double now)
    {
        if (!_flaskBoost || !gem.Is("Strike")) return false;
        _flaskBoost = false;
        _stormMessages.AddRange(HideBuff(PlayerId, FlaskBoostBuff, now));
        return true;
    }

    // ---- A monster's life regeneration ----

    /// <summary>For how long a minion's critical hit and an extracted Impale take from it (the stats' names).</summary>
    public const double MinionCriticalRegenSeconds = 4, ExtractedRegenSeconds = 8;

    private readonly Dictionary<int, double> _minionCriticalAt = [];
    private readonly Dictionary<int, List<double>> _extractedFrom = [];

    // "Enemies your Undead Minions Critically Hit".
    private void MinionCritical(Minion m, int i, double now)
    {
        if (GemOf(m.SkillId)?.Gem.Effect.Is("CreatesUndeadMinion") == true) _minionCriticalAt[i] = now;
    }

    private void NoteExtracted(int i, int count, double now)
    {
        if (!_extractedFrom.TryGetValue(i, out var at)) _extractedFrom[i] = at = [];
        at.RemoveAll(t => now - t >= ExtractedRegenSeconds);
        at.AddRange(Enumerable.Repeat(now, count));
    }

    private void ForgetRegeneration(int i) { _minionCriticalAt.Remove(i); _extractedFrom.Remove(i); _struckCriticallyAt.Remove(i); _surprised.Remove(i); }

    private const string CriticalRegeneration = "critical_hits_apply_life_regeneration_rate_+%_for_4_seconds";
    private readonly Dictionary<int, double> _struckCriticallyAt = [];

    /// <summary>What is left of a monster's life regeneration (1: all). Every one of these is the monster's own
    /// life_regeneration_rate_+%, as Abyssal Wasting's is, so they are one sum.</summary>
    internal double RegenerationFactor(int i, double now)
    {
        double wasting = WastingFactor(i, now);
        if (!Poe2PassiveStats.Enabled) return wasting;
        // "Enemies you Fully Armour Break cannot Regenerate Life".
        if (BagStat("broken_armour_enemies_cannot_regenerate_life") != 0 && MonsterArmourFullyBroken(i, now)) return 0;
        int more = 0;
        if (BagStat("enemies_cursed_by_you_have_life_regeneration_rate_+%") is not 0 and var cursed && MonsterCursed(i, now)) more += cursed;
        if (BagStat("enemies_in_presence_life_regeneration_+%") is not 0 and var near && InPresence(i, now)) more += near;
        if (BagStat("minion_critical_hits_apply_life_regeneration_rate_+%_for_4_seconds") is not 0 and var critical
            && _minionCriticalAt.TryGetValue(i, out double at) && now - at < MinionCriticalRegenSeconds) more += critical;
        if (BagStat(CriticalRegeneration) is not 0 and var struck && _struckCriticallyAt.TryGetValue(i, out double hit) && now - hit < MinionCriticalRegenSeconds) more += struck;
        if (BagStat("enemies_from_which_you_extract_impale_life_regeneration_rate_+%_for_8_seconds_per_impale_extracted") is not 0 and var each
            && _extractedFrom.TryGetValue(i, out var taken)) more += each * taken.Count(t => now - t < ExtractedRegenSeconds);
        return Math.Max(0, wasting + more / 100.0);
    }
}
