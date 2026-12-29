using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Thunderstorm's rain. "Enemies in the area are Drenched, causing them to become Shocked or Frozen more easily. Plants in the area become
/// Overgrown." The buff `wet` (BuffDefinitions 1538) carries the two values, shock_chance_on_self_+%_final_from_wet_debuff and
/// hit_damage_freeze_multiplier_+%_final_on_self_from_wet_debuff, and stays for the second duration after the rain.
/// </summary>
/// <remarks>A plant is overgrown where the client's test (0x141ed8850) finds rain within its radius and 3 cells, when all_plants_spawn_overgrown is
/// set, or by chance_for_plants_to_be_overgrown_% (0x141ed93a0), or by chance_%_for_plants_to_overgrow_when_entering_your_presence the first
/// time it is within the presence radius and those 3 cells of the player (0x141ee99c0: each plant keeps whom it has asked; the roll is of the
/// numbers of the use that made it, so the server's is the client's where it knows them). The client asks for as long as a plant stands, for the chance only once (its byte +0x1ea), so a plant already there turns too.
/// Navira's Oasis does the same ("Plants in the area become Overgrown"); the client is told by the server that a plant is
/// (from_code_server_plant_skill_should_be_wet). Inferred: the Oasis has the rain's margin, and of a patch of Thorny Ground its centre counts.
/// How often the rain looks for enemies is ours; that the ground the client looks for is this rain is from the text.</remarks>
public sealed partial class InstanceSessionPoe2
{
    private const string DrenchFlag = "base_inflicts_drenched", DrenchedBuff = "wet";
    private const double DrenchStep = 0.1, OvergrowMargin = 3;

    private readonly Dictionary<int, (double Until, double Shown, int Shock, int Freeze)> _drenched = [];

    /// <summary>What Drenched adds to the chance to shock the monster and to the freeze that hits build up on it, in percent; 0 and 0: it is not.</summary>
    internal (int Shock, int Freeze) DrenchedOf(int i, double now) => _drenched.TryGetValue(i, out var on) && now < on.Until ? (on.Shock, on.Freeze) : default;

    // Shock Conduction II guarantees a shock only on a hit that could already shock.
    private bool ShockDrenched(SkillModifiers mods, int i, double now) =>
        mods.ShockDrenched && !mods.NeverInflicts.Contains(AilmentPoe2.Shock) && _drenched.TryGetValue(i, out var on) && now < on.Until;

    /// <summary>For tests: the monster is Drenched until a time.</summary>
    internal void DrenchForTest(int i, double until, int shock, int freeze) { lock (_lock) _drenched[i] = (until, until, shock, freeze); }

    private void Drench(SpellCast c, SpellStormState storm, double at) => Schedule(at, now =>
    {
        if (storm.Ended || storm.Rain is not { } rain) return [];
        var p = c.Def.First;
        var sent = new List<byte[]>();
        double lasts = p.Stat("base_secondary_skill_effect_duration") / 1000.0, more = 1 + p.Stat("active_skill_drenched_magnitude_+%_final") / 100.0;
        int most = p.Stat("thunderstorm_wet_debuff_cannot_apply_to_targets_above_level");      // 0: any
        int shock = (int)(p.Stat("thunderstorm_wet_debuff_shock_chance_on_+%_final") * more), freeze = (int)(p.Stat("thunderstorm_wet_debuff_hit_damage_freeze_multiplier_+%_final") * more);
        for (int i = 0; i < _monsters.Count; i++)
        {
            if (!MonsterAlive(i) || most > 0 && _monsters[i].Level > most || !InArea(i, storm.Centre(now), rain(now), now)) continue;
            double shown = _drenched.TryGetValue(i, out var on) && now < on.Until ? on.Shown : 0;
            if (shown - now < lasts / 2)
            {
                sent.AddRange(ApplyBuff(MonsterId(i), DrenchedBuff, lasts, now, c.SkillId, values: [shock, freeze]));
                shown = now + lasts;
            }
            bool wet = DrenchedOf(i, now) != default;
            _drenched[i] = (now + lasts, shown, shock, freeze);
            if (!wet) sent.AddRange(ConquerorsOnDrench(i, now));
        }
        Drench(c, storm, now + DrenchStep);
        return sent;
    });

    // Whether a plant that grows at the cell is overgrown.
    private bool Overgrows((int X, int Y) cell, double now) => OvergrowingGround(cell, now) || PlantByChance(now);

    // Whether a plant that stands at the cell becomes overgrown: rain, or Navira's Oasis (InstanceSessionPoe2.Djinns.cs).
    private bool OvergrowingGround((double X, double Y) cell, double now) => Rained(cell, now) || _grounds.Exists(g => g.Spec.Type == "Oasis" && now < g.Ends
        && Math.Sqrt((cell.X - g.Spec.Centre.X) * (cell.X - g.Spec.Centre.X) + (cell.Y - g.Spec.Centre.Y) * (cell.Y - g.Spec.Centre.Y)) <= g.Radius(now) + OvergrowMargin);

    private void OvergrowTick(double now)
    {
        OvergrowInPresence(now);
        if (_standingVines.Count + _vinePlants.Count + _pustules.Count == 0 && !_minions.Exists(CanOvergrow) && !_hazards.Exists(h => h.WetMore > 0) && !_grounds.Exists(g => g.Spec.Type == Thorns)
            || !_spellStorms.Exists(s => s.Rain is not null) && !_grounds.Exists(g => g.Spec.Type == "Oasis")) return;
        OvergrowPlants(cell => OvergrowingGround(cell, now), now);
    }

    // The plants that stand at such a cell are overgrown from now on. A fissure is asked piece by piece (InstanceSessionPoe2.Entangle.cs).
    private void OvergrowPlants(Func<(int X, int Y), bool> there, double now) => OvergrowPlants((_, cell) => there(cell), now);

    private void OvergrowPlants(Func<object, (int X, int Y), bool> there, double now)
    {
        void Grew(uint skill, (int X, int Y) cell) => _stormMessages.AddRange(PlantOvergrew(skill, cell, now));
        foreach (var vine in _standingVines.Where(v => !v.Overgrown && there(v, v.Root))) { vine.Overgrown = true; Grew(vine.Skill, vine.Root); }
        foreach (var plant in _vinePlants.Where(p => !p.Overgrown && there(p, p.Cell))) { plant.Overgrown = true; Grew(plant.Use.SkillId, plant.Cell); }
        foreach (var pustule in _pustules.Where(p => !p.Overgrown && there(p, p.Cell))) { pustule.Overgrown = true; Grew(pustule.Use.SkillId, pustule.Cell); }
        foreach (var h in _hazards.Where(h => h.WetMore > 0 && !h.Overgrown && there(h, h.At))) { h.Overgrown = true; Grew(h.Use!.SkillId, h.At); }
        OvergrowTotems(there, now);
        foreach (var g in _grounds.Where(g => g.Spec.Type == Thorns && !g.Overgrown && there(g, ((int)Math.Round(g.Spec.Centre.X), (int)Math.Round(g.Spec.Centre.Y)))).ToList())
        {
            g.Overgrown = true;
            Grew(g.Plant, ((int)Math.Round(g.Spec.Centre.X), (int)Math.Round(g.Spec.Centre.Y)));
            _stormMessages.AddRange(LengthenGround(g, g.Ends - now, now));   // it expires half as fast
        }
    }

    /// <summary>How many of Vine Arrow's plants are overgrown (tests).</summary>
    internal int OvergrownVinePlants { get { lock (_lock) return _vinePlants.Count(p => p.Overgrown); } }

    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, object> _plantsMet = new();

    // "{0}% chance for Plants to Overgrow when entering your Presence": once for each plant.
    private void OvergrowInPresence(double now)
    {
        if (!Poe2PassiveStats.Enabled || S(CombatStatsLocked(now), "chance_%_for_plants_to_overgrow_when_entering_your_presence") is not (> 0 and var chance)) return;
        double reach = PresenceCells() + OvergrowMargin;
        var player = Walk.Cell(now);
        bool Turns(object plant, ushort? sequence)
        {
            if (!_plantsMet.TryAdd(plant, plant)) return false;
            return (sequence is { } use ? new Poe2TinyMt(use, 0, PlayerId, PlayerId, 0, 0, 0, 0).Range(0, 99) : _random.Next(100)) < chance;
        }
        foreach (var fissure in _vineFissures)
            foreach (var piece in fissure.Pieces)
                if (piece.Starts <= now && piece.Left > 0 && SpellSegmentDistance(player, piece.From, piece.Front(now)) <= reach && Turns(fissure, fissure.Sequence)) piece.Overgrown = true;
        OvergrowPlants((plant, cell) => Distance(cell, player) <= reach
            && Turns(plant, plant is Poisonable { Use.Sequence: var known } && known != NoActionSequence ? known : null), now);
    }

    private bool Rained((double X, double Y) cell, double now) => _spellStorms.Any(s => s.Rain is { } rain && s.Centre(now) is var centre
        && Math.Sqrt((cell.X - centre.X) * (cell.X - centre.X) + (cell.Y - centre.Y) * (cell.Y - centre.Y)) <= rain(now) + OvergrowMargin);

    // "Overgrow allied Plants in your Presence when you use a Flask" (overgrow_plants_in_presence_on_flask_use; the client has no reader): the
    // fissures' pieces that have begun to grow and every other plant that still stands.
    private void OvergrowOnFlask(double now)
    {
        if (!Poe2PassiveStats.Enabled || PassiveStatBag().GetValueOrDefault("overgrow_plants_in_presence_on_flask_use") == 0) return;
        double reach = PresenceCells();
        var player = Walk.Cell(now);
        foreach (var piece in _vineFissures.SelectMany(f => f.Pieces))
            if (piece.Starts <= now && piece.Left > 0 && SpellSegmentDistance(player, piece.From, piece.Front(now)) <= reach) piece.Overgrown = true;
        OvergrowPlants(cell => Distance(cell, player) <= reach, now);
    }

    private bool PlantByChance(double now)
    {
        var player = CombatStatsLocked(now);
        return S(player, "all_plants_spawn_overgrown") != 0 || S(player, "chance_for_plants_to_be_overgrown_%") is > 0 and var chance && _random.Next(100) < chance;
    }
}
