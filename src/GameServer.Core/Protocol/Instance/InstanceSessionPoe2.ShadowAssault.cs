using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Shadow Assault (build 27491293): "Strike rapidly three times, with the Final Strike creating a Shade that dashes through enemies, and
/// causing any other Shades you have to teleport to the target and repeat the dash."
/// <para>shadow_assault.geal: the new Shade appears where the player stands, at once; the others appear 30 cells from the target, one
/// every 100 ms, each 60 degrees further round it.</para>
/// <para>The dash (class ShadowAssaultShadeStab, 0x142036200) always goes its full way in the direction it was aimed: the step distance
/// (0x141d853e0, less for a faster attack) and the dash range, less one. It keeps 4 cells from other Shades (0x1420363e0). It is the
/// Shade's own action with the clip ShadowAssaultDashShade.</para>
/// Ours: it hits, at the clip's contact, what is within half the width of the clip's rectangle of its way; the first of the others stands
/// 60 degrees round from the player; without a target the others stay. Open: Ambushing.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string FinalAssault = "ShadowAssaultFinalStrikePlayer", ShadeStab = "ShadowAssaultShadeStabPlayer";

    /// <summary>shadow_assault.geal and shadow_assault_shade_stab.geal (cells, seconds, degrees), and the width of the dash clip's rectangle
    /// (100 model units).</summary>
    public const double ShadeOffset = 30, ShadeStagger = 0.1, ShadeAngle = 60, ShadesApart = 4, ShadeStabWidth = 100 / UnitsPerCell;

    /// <summary>How far a Shade dashes (cells): 0x141f20ae0 of 0x141d853e0, less one (0x142036269).</summary>
    public static double ShadeDashCells(int step, int range, double attackSpeed) => (attackSpeed > 1 ? (int)(step / attackSpeed) : step) + range - 1;

    // The records of what a Shade can be told to do, by the id of the skill whose Shades do it.
    private IReadOnlyList<GrantedSkillPoe2> ShadeSkills()
    {
        var records = new List<GrantedSkillPoe2>();
        foreach (byte slot in _gems.Keys.Order())
            if (ShadeActionOf(_gems[slot].Gem.Effect.Id) is { } action && _gemTable?.Triggered(action) is { } gem
                && InstanceGemsPoe2.Skill(gem, GemOf(InstanceGemsPoe2.GemSkillId(slot))!.Value.Level, slot, HandOf(_player.Skills), SupportsOf(slot), playerStats: SkillPlayerStats()) is { } record)
                records.Add(record);
        return records;
    }

    private static string? ShadeActionOf(string effect) => effect switch
    {
        "ShadowAssaultPlayer" => ShadeStab,
        ShadowExtraction => Backstab,
        _ => null,
    };

    // The final strike's contact.
    private void AssaultWithShades(AttackUse use, int struck, int? monster, (int X, int Y) from, (int X, int Y) aim, double contact)
    {
        if (use.Id(struck) != FinalAssault || aim == default) return;
        Schedule(contact, t =>
        {
            var others = StandingShades().ToList();
            var sent = CreateShade(use.SkillId, from, t).ToList();
            if (StandingShades().LastOrDefault() is not { } made || others.Contains(made)) return sent;
            sent.AddRange(ShadeDash(made, use.SkillId, aim, t));
            if (monster is not int target) return sent;
            double first = Math.Atan2(-aim.Y, -aim.X);
            int k = 0;
            foreach (var other in others.Where(o => o.Life > 0))
            {
                int turn = ++k;
                Schedule(t + turn * ShadeStagger, at =>
                {
                    if (other.Life <= 0 || !_minions.Contains(other) || !MonsterAlive(target)) return [];
                    var centre = MonsterCell(target, at);
                    double angle = first + turn * ShadeAngle * Math.PI / 180;
                    var cell = PlayerMoveEnd(centre, ((int)Math.Round(Math.Cos(angle) * ShadeOffset), (int)Math.Round(Math.Sin(angle) * ShadeOffset)), ShadeOffset);
                    if (cell == centre) return [];
                    other.Walk.Place(cell, at);
                    return [InstanceMovementPoe2.Teleport(other.Id, cell.X, cell.Y), .. ShadeDash(other, use.SkillId, (centre.X - cell.X, centre.Y - cell.Y), at)];
                });
            }
            return sent;
        });
    }

    private IEnumerable<byte[]> ShadeDash(Minion shade, uint skillId, (int X, int Y) aim, double now)
    {
        var from = MinionCell(shade, now);
        double length = Math.Sqrt((double)aim.X * aim.X + (double)aim.Y * aim.Y);
        (int X, int Y) Along(double cells) => ((int)Math.Round(aim.X / length * cells), (int)Math.Round(aim.Y / length * cells));
        (int X, int Y) GoesTo(AttackUse use, double speed)
        {
            double far = ShadeDashCells(use.Value(0, "melee_conditional_step_distance"), use.Value(0, "base_melee_dash_range"), speed);
            var end = PlayerMoveEnd(from, Along(far), far + 1);
            for (double way = Distance(from, end); way >= 1 && StandingShades().Any(o => o != shade && Distance(MinionCell(o, now), end) < ShadesApart); way--)
                end = (from.X + Along(way - 1).X, from.Y + Along(way - 1).Y);
            return end;
        }
        return ShadeActs(shade, skillId, ShadeStab, aim, now, GoesTo, (start, end, t) => Enumerable.Range(0, _monsters.Count).Where(i => _monsterLife[i] > 0
            && FromLine(MonsterCell(i, t), start, end) <= ShadeStabWidth / 2 + MonsterBody(i).TargetingSize));
    }

    // One attack of a Shade: where it ends for the use and its speed, and whom it reaches on its way there. The Shade is there from the
    // clip's contact on.
    private IEnumerable<byte[]> ShadeActs(Minion shade, uint skillId, string effect, (int X, int Y) aim, double now, Func<AttackUse, double, (int X, int Y)> goesTo,
        Func<(int X, int Y), (int X, int Y), double, IEnumerable<int>> reaches, uint? target = null)
    {
        if (_gemTable?.Triggered(effect) is not { } gem || TriggeredUse(skillId, gem, now, shade: true) is not { } use) return [];
        ushort sequence = NextActionSequence(shade.Id);
        use = use with { Sequence = sequence, Actor = shade.Id, Aim = aim };
        if (use.FlagsOf(0).Contains(BothWeapons)) use = InHand(use, now);     // with two daggers it strikes with both
        var clock = PlayerAttackClock(skillId, use.Weapon, use.Combat, sequence);
        double seconds = clock.Seconds, contact = HitTime(PlayerContacts(effect, skillId, seconds, clock.ByHand), 0, 1, now, seconds, effect);
        var from = MinionCell(shade, now);
        var end = goesTo(use, use.Weapon.AttackMs / 1000.0 / seconds);
        Schedule(contact, t =>
        {
            if (!_minions.Contains(shade) || shade.Life <= 0) return [];
            shade.Walk.Place(end, t);
            var (min, max) = use.Damage(0);
            var sent = new List<byte[]>();
            foreach (int i in reaches(from, end, t).ToList()) sent.AddRange(HitMonster(i, min, max, 0, from, melee: true, t, use, 0));
            return sent;
        });
        return [InstanceSkillsPoe2.ActionStarted(shade.Id, from.X, from.Y, from.X + aim.X, from.Y + aim.Y, skillId, 0x400, target, sequence)];
    }
}
