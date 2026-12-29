using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

// Spell Echo and Spell Cascade: the copies of a spell's action (client 0x141dafb5d). An echo comes at the same place, a cascade to both sides
// of it on an axis drawn from the action's seed.
public sealed partial class InstanceSessionPoe2
{
    internal const string SpellEchoes = "support_spell_echo_number_of_echo_cascades", EchoedArea = "echoed_spell_area_of_effect_+%",
        CascadesPerSide = "support_spell_cascade_number_of_cascades_per_side", CascadeArea = "support_spell_cascade_area_of_effect_+%_for_cascade";

    /// <summary>Time between two echoes: GameConstants SpellEchoCascadeDelayMs (0x141db03c0).</summary>
    internal const double SpellEchoSeconds = 0.5;

    /// <summary>Time between two cascades outwards (0x141db042b).</summary>
    internal const double SpellCascadeSeconds = 0.25;

    /// <summary>When the copy at an offering comes (Kulemak's Dominion, 0x141db04c1): one for each supported offering that stands, its damage
    /// changed by the support's percent (0x141db02af).</summary>
    internal const double OfferingCopySeconds = 0.1;

    /// <summary>How far cascade number 1 lies from the middle, in cells: twice the radius x 0.67, from 10 to 50 (0x141dafcb2).</summary>
    internal static double CascadeStep(int radius) => Math.Clamp(2 * radius * 0.67, 10, 50);

    /// <summary>The axis of the cascades (0x141daf880): an angle drawn from sequence, clone, repeats left and caster.</summary>
    internal static (int X, int Y) CascadeAxis(ushort sequence, uint caster)
    {
        float angle = new Poe2TinyMt(sequence, 0, 0, caster).Uniform(0f, 2 * MathF.PI);
        return ((int)(MathF.Sin(angle) * 100), (int)(MathF.Cos(angle) * 100));
    }

    internal const string EchoChance = "base_spell_%_chance_to_echo";
    internal const string MysticAvalanche = "cascadable_spells_final_echo_also_cascades_to_sides";

    // Now and Again adds to a single roll, including for a hand-cast Cascadable curse.
    private int ChanceToEcho(uint skillId, bool cascadable) => SkillStatBag(skillId).GetValueOrDefault(EchoChance)
        + (cascadable ? BagStat("ascendancy_spell_deja_vu_skill_echo_chance_%") + BagStat(EchoChance) : 0);

    /// <summary>Whether a cast echoes once more by chance (0x141daf97c-0x141daf98c): the action's generator, after the draw for the
    /// cascades' axis, gives 1 to 100, and at or under the chance it does. The client rolls the same for what it draws.</summary>
    internal static bool EchoesByChance(ushort sequence, uint caster, int percent)
    {
        if (percent <= 0) return false;
        var random = new Poe2TinyMt(sequence, 0, 0, caster);
        random.Uniform(0f, 2 * MathF.PI);
        return random.Range(1, 100) <= percent;
    }

    // The same spell with more area added to its other increases.
    private SpellCast WithAreaIncrease(SpellCast c, int more)
    {
        int increased = Math.Max(-99, ModifiersOf(c.Cast).AreaIncrease);
        return more == 0 ? c : c with { Area = c.Area * Math.Sqrt(Math.Max(0, 100 + increased + more) / (100.0 + increased)) };
    }

    // KeywordPopups ElementalInfusion: "If a Skill repeats or reoccurs, each of them must Consume an Infusion separately to gain the effect."
    private IEnumerable<byte[]> CopyLands(SpellCast copy, (int X, int Y) from, (int X, int Y) at, double now)
    {
        copy = Infuse(copy, now);
        // Each copy's area calls Raging Spirits too, within the action's most. No text says so: the guides count two skulls for a small
        // spell with Spell Cascade.
        return [.. SpiritsOnRelease(copy, now), .. SpellLands(copy, MainOf(copy), from, at, now)];
    }

    // `c`: the cast before it consumed anything; `main`: the set the first one played, whose radius spaces the cascades.
    private void SpellCopies(SpellCast c, SpellPayload main, (int X, int Y) from, (int X, int Y) at, double now)
    {
        var m = ModifiersOf(c.Cast);
        bool cascadable = c.Cast.Gem?.Effect.Is("Cascadable") == true;
        int byChance = ChanceToEcho(c.SkillId, cascadable);
        int echoes = m.Stat(SpellEchoes) + _sealsBroken.GetValueOrDefault(c.SkillId) * m.Stat(EchoesPerSeal) + (EchoesByChance(c.Cast.Sequence, PlayerId, byChance) ? 1 : 0), perSide = m.Stat(CascadesPerSide), units = main.Radius > 0 ? main.Radius : c.Def.First.Radius;
        if (echoes > 0)
        {
            var echo = WithAreaIncrease(c, m.Stat(EchoedArea));
            for (int n = 1; n <= echoes; n++)
                Schedule(now + n * SpellEchoSeconds, t =>
                {
                    _spellEchoes.Add(t);
                    return CopyLands(echo, from, at, t);
                });
        }
        var middle = c.Def.Kind == SpellKind.Nova && !NovaAtTarget(c) ? from : at;
        int radius = (int)(units * c.Area);
        if (cascadable)
            foreach (var o in _offerings.Where(o => o.Cascades && now < o.Until))
                if (CascadePlace(Walk.Cell(now), o.Centre, radius) is { } place)
                    Schedule(now + OfferingCopySeconds, t => CopyLands(c with { More = c.More * Math.Max(0, 1 + o.CascadeDamage / 100.0) },
                        (from.X + place.X - middle.X, from.Y + place.Y - middle.Y), (at.X + place.X - middle.X, at.Y + place.Y - middle.Y), t));
        void Sides(int count, double delay, int echoArea)
        {
            var cascade = WithAreaIncrease(c, m.Stat(CascadeArea) + echoArea);
            // Beside the target a seed goes into who is there, not into the target again.
            if (c.Def.Kind == SpellKind.Bomb) cascade = cascade with { Cast = c.Cast with { Monster = null } };
            foreach (var (after, place) in Cascades(c.Cast.Sequence, count, radius, middle, now))
                Schedule(now + delay + after, t => CopyLands(cascade,
                    (from.X + place.X - middle.X, from.Y + place.Y - middle.Y), (at.X + place.X - middle.X, at.Y + place.Y - middle.Y), t));
        }
        if (perSide > 0) Sides(perSide, 0, 0);
        // Mystic Avalanche (35046): one pair on the last echo only. Reuse the cast's random axis
        // and normal cascade delay; the side copies themselves never start another echo.
        if (echoes > 0 && cascadable && BagStat(MysticAvalanche) > 0)
            Sides(1, echoes * SpellEchoSeconds, m.Stat(EchoedArea));
    }

    // The cascades of an action: how long after it each comes, and where.
    private List<(double After, (int X, int Y) Place)> Cascades(ushort sequence, int perSide, int radius, (int X, int Y) middle, double now)
    {
        var (x, y) = CascadeAxis(sequence, PlayerId);
        double scale = CascadeStep(radius) / Math.Sqrt((double)x * x + (double)y * y);
        var (dx, dy) = ((int)Math.Floor(x * scale + 0.5), (int)Math.Floor(y * scale + 0.5));
        var places = new List<(double, (int, int))>();
        for (int n = 1; n <= perSide; n++)
            foreach (int side in (int[])[n, -n])
                if (CascadePlace(Walk.Cell(now), (middle.X + side * dx, middle.Y + side * dy), radius) is { } place)
                    places.Add((n * SpellCascadeSeconds, place));
        return places;
    }

    // What a curse cast by hand does beside its curse: a fire one calls Raging Spirits when it goes off, and Spell Echo and Spell Cascade
    // copy it (it is Cascadable), each copy with its own activation delay. The copies count from the use, as the curse itself does here.
    // Open: how the copies of Cursed Ground count for its limit; it has none so far.
    private void CurseUsed(uint skillId, string effectId, Poe2SkillKinds.Info info, Poe2Gems.Combat combat, (int X, int Y) at, ushort action, double release, double now, int broken)
    {
        var m = GemModifiers(skillId);
        double radius = combat.Stat("active_skill_base_area_of_effect_radius", 15) * m.RadiusMultiplier;
        double units = IsFireSpell(skillId) ? radius : 0;   // only the Raging Spirits check depends on Fire
        Schedule(release, t => SpiritsOfArea(PlayerId, action, units, t));
        if (m.Stat("curse_apply_as_curse_zone") != 0) return;
        double AreaWith(int more) => Math.Sqrt(Math.Max(0, 100 + Math.Max(-99, m.AreaIncrease) + more) / (100.0 + Math.Max(-99, m.AreaIncrease)));
        void Copy(double after, (int X, int Y) place, double area, bool isEcho = false)
        {
            Schedule(release + after, t => SpiritsOfArea(PlayerId, action, units * area, t));
            Schedule(now + after, t =>
            {
                if (isEcho) _spellEchoes.Add(t);
                return Curse(skillId, effectId, info, combat, place, null, t, area: area);
            });
        }
        bool cascadable = GemOf(skillId)?.Gem.Effect.Is("Cascadable") == true;
        int echoes = m.Stat(SpellEchoes) + broken * m.Stat(EchoesPerSeal) + (EchoesByChance(action, PlayerId, ChanceToEcho(skillId, cascadable)) ? 1 : 0);
        for (int n = 1; n <= echoes; n++) Copy(n * SpellEchoSeconds, at, AreaWith(m.Stat(EchoedArea)), isEcho: true);
        if (m.Stat(CascadesPerSide) is > 0 and var perSide)
            foreach (var (after, place) in Cascades(action, perSide, (int)radius, at, now)) Copy(after, place, AreaWith(m.Stat(CascadeArea)));
        if (echoes > 0 && cascadable && BagStat(MysticAvalanche) > 0)
            foreach (var (after, place) in Cascades(action, 1, (int)radius, at, now))
                Copy(echoes * SpellEchoSeconds + after, place, AreaWith(m.Stat(CascadeArea) + m.Stat(EchoedArea)));
    }

    // Where a copy lies whose place is not open (0x141db08c0): the last open cell before it on the player's line, or the first behind it when
    // that is nearer; none when the way there is closed.
    private (int X, int Y)? CascadePlace((int X, int Y) player, (int X, int Y) place, int radius)
    {
        if (_playerWalkable is not { } open) return place;
        double distance = Distance(player, place);
        bool Seen((int X, int Y) to) => LineCells(player, to).All(cell => open(cell.X, cell.Y));
        if (distance <= 0 || open(place.X, place.Y) && Seen(place)) return place;
        (int X, int Y) Along(double by) => (place.X + (int)Math.Round((place.X - player.X) / distance * by), place.Y + (int)Math.Round((place.Y - player.Y) / distance * by));
        var start = Along(-(2 * radius * 0.33 - 6));
        var last = start;
        foreach (var cell in LineCells(start, place))
        {
            if (!Seen(cell)) break;
            last = cell;
        }
        return last == start ? null : last;
    }
}
