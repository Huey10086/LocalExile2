using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

public sealed partial class SkillModifiers
{
    internal int Echoes, EchoArea, BlockSeal, SealEcho, SealArea;
    internal int CascadeSides, CascadeArea;
    internal bool ProjectNova;
    internal int WildChance, WildGain, WildChancePerStack, CastToSpeed;

    internal bool ApplyEchoSupport(string stat, int value)
    {
        switch (stat)
        {
            case "support_spell_echo_number_of_echo_cascades": Echoes += value; return true;
            case "echoed_spell_area_of_effect_+%": EchoArea += value; return true;
            case "skill_gain_seal_every_x_hits_blocked": BlockSeal = Math.Max(BlockSeal, value); return true;
            case "skill_echoes_per_seal_broken": SealEcho += value; return true;
            case "skill_area_of_effect_+%_per_broken_seal": SealArea += value; return true;
            case "support_spell_cascade_number_of_cascades_per_side": CascadeSides += value; return true;
            case "support_spell_cascade_area_of_effect_+%_for_cascade": CascadeArea += value; return true;
            case "nova_skills_cast_at_target_location": ProjectNova |= value > 0; return true;
            case "spell_skill_%_chance_to_fire_8_additional_projectiles_in_nova": WildChance += value; return true;
            case "gain_X_wildshard_stacks_on_cast": WildGain += value; return true;
            case "spell_skill_%_chance_to_fire_8_additional_projectiles_in_nova_per_wildshard_stack": WildChancePerStack += value; return true;
            case "cast_speed_additive_modifiers_also_apply_to_projectile_speed_at_%_value": CastToSpeed += value; return true;
            default: return false;
        }
    }

    internal double ExtraRadius(int increase)
    {
        int basis = Math.Max(1, 100 + AreaIncrease);
        return Math.Sqrt(Math.Max(0, basis + increase) / (double)basis);
    }
}

public sealed partial class InstanceSessionPoe2
{
    private void GrantBlockSeals()
    {
        foreach (byte slot in _supports.Keys)
        {
            uint id = InstanceGemsPoe2.FirstGemSkillId + slot;
            if (GemOf(id) is not { } g || GemModifiers(id) is not { BlockSeal: > 0, SealCap: > 0 } mod) continue;
            var clock = ClockFor(id, g.Gem.Row);
            clock.Blocks = Math.Min(clock.Blocks + 1, mod.BlockSeal * mod.SealCap);
        }
    }

    private static int BreakSeals(SupportClock clock, SkillModifiers m, SkillCastPoe2 cast)
    {
        if (m.SealCap <= 0 || m.SealedSkill <= 0) return 0;
        if (m.BlockSeal > 0)
        {
            int broken = Math.Min(m.SealCap, clock.Blocks / m.BlockSeal);
            clock.Blocks %= m.BlockSeal;
            return broken;
        }
        if (m.SealInterval <= 0) return 0;
        double interval = Math.Max(.01, cast.Seconds * m.SealInterval / 100d);
        double elapsed = cast.Now - (clock.LastSeal ?? cast.Now);
        int seals = Math.Clamp((int)(elapsed / interval), 0, m.SealCap);
        clock.LastSeal = cast.Now - (seals == m.SealCap ? 0 : elapsed % interval);
        return seals;
    }

    private SpellCast PrepareEchoes(SpellCast c, double release)
    {
        if (_staffSeals != null) StaffUnleash(c, release);
        var cast = c.Cast;
        if (cast.ResolvedSupports is not { } m || cast.Is("Channel") ||
            (m.Echoes <= 0 && m.SealedSkill <= 0) || GemOf(cast.SkillId) is not { } g) return c;
        int seals = BreakSeals(ClockFor(cast.SkillId, g.Gem.Row), m, cast);
        int area = m.SealArea * seals;
        var paid = c with { Area = c.Area * m.ExtraRadius(area) };
        int echoes = m.Echoes + seals * m.SealEcho;
        var echo = c with { Area = c.Area * m.ExtraRadius(area + m.EchoArea) };
        // Use the same local spacing as Unleash. Releasing the payload never starts another paid action.
        for (int n = 1; n <= echoes; n++)
            Schedule(release + .1 * n, t => SpellReleaseAt(echo, t), cancellable: true);
        var repeat = paid with { More = paid.More * Math.Max(0, 1 + m.SealDamage / 100d) };
        for (int n = 1; n <= seals * m.SealRepeats; n++)
            Schedule(release + .1 * (echoes + n), t => SpellReleaseAt(repeat, t), cancellable: true);
        return paid;
    }

    private void SpellCascade(SpellCast c, (int X, int Y) centre, double radius, double now)
    {
        if (c.Cast.ResolvedSupports is not { CascadeSides: > 0 } m || radius <= 0) return;
        double angle = _random.NextDouble() * Math.PI;
        var side = c with { Area = c.Area * Math.Sqrt(Math.Max(0, 1 + m.CascadeArea / 100d)) };
        // Both sides of the target share one axis. Use the pre-cascade radius as local spacing.
        for (int n = -m.CascadeSides; n <= m.CascadeSides; n++)
        {
            if (n == 0) continue;
            var spot = (centre.X + (int)Math.Round(n * radius * Math.Cos(angle)),
                        centre.Y + (int)Math.Round(n * radius * Math.Sin(angle)));
            Schedule(now, t => SpellReleaseAt(side, t, spot));
        }
    }

    private bool WildNova(SpellCast c)
    {
        if (c.Cast.ResolvedSupports is not { } m) return false;
        if (m.WildGain <= 0 || m.WildChancePerStack <= 0 || GemOf(c.SkillId) is not { } g)
            return Roll(m.WildChance);
        var clock = ClockFor(c.SkillId, g.Gem.Row);
        clock.Shards += m.WildGain;
        if (!Roll(m.WildChance + clock.Shards * m.WildChancePerStack)) return false;
        clock.Shards = 0;
        return true;
    }

    private double SupportedSpeed(SpellCast c)
    {
        var m = c.Cast.ResolvedSupports;
        if (m == null) return SpellProjectileSpeed(c.Def);
        int speed = m.ProjectileSpeedIncrease;
        if (m.CastToSpeed != 0) speed += GearCastSpeed * m.CastToSpeed / 100;
        return SpellProjectileSpeed(c.Def) * Math.Max(.01, (1 + speed / 100d) * m.ProjectileSpeedMore);
    }
}
