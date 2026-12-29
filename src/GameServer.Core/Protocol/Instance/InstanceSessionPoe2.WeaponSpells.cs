using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The spells ordinary staves and wands grant (ItemInherentSkills): Sigil of Power (Chiming Staff) and Wither (Primordial
/// Wand); Unleash has its own file. All values are the granted level's in gems.json.
/// <list type="bullet">
/// <item>Sigil of Power: "Place a Sigil on the ground, providing a powerful Spell Damage Buff to you and Allies while standing in it. The
/// Buff becomes more powerful the more mana you spend while standing in the Sigil"; "Gains a Stage when you Spend a total of 50% of your
/// Maximum Mana while in Area", "Maximum 4 Stages", "Buff grants 10% more Spell damage per Stage". Its object (MiscObjects 89, state
/// <c>stage</c>) has looks for the stages 1 to 4 and the first is its bare one, so a new sigil has one stage (inferred). The buff
/// <c>circle_of_power_buff</c> shows its count (ShowCount): the stage. Ours: mana spent beyond a stage counts for the next; an ally's
/// share is that of a minion that casts.</item>
/// <item>Wither: "Channel a debilitating hex that Withers enemies in the area": each time the channel's cast time is over, one Withered
/// (<see cref="Wither"/>) for active_skill_withered_base_duration_ms. The client's area is an object of its own that goes to the
/// aim at wither_channeled_move_targeting_area_X_units_per_second (0x141dc3ac0), handed to its walk as it is: cells a second. One
/// Withered a cast time is inferred. Not used: the constant <c>chaos_damage_taken_+%</c> 6, which the text of Withered replaced.</item>
/// </list>
/// Ours: a sigil goes when the weapon does, as Mana Tempest does with its gem.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string SigilEffect = "SigilOfPowerPlayer", SigilObject = "Metadata/Monsters/Anomalies/CircleOfPower", SigilBuff = "circle_of_power_buff",
        SigilDamage = "circle_of_power_spell_damage_+%_final", WitherEffect = "WitherPlayer";

    /// <summary>Stat key of <c>circle_of_power_spell_damage_+%_final</c> (Stats row 11346, + 1).</summary>
    public static uint SigilDamageKey => 11347u;

    static void RegisterWeaponSpells(SkillRegistryPoe2 registry)
    {
        registry.Add(SigilEffect, OnContact((s, cast, t) => s.PlaceSigil(cast, t)) with { WhileMoving = true });
        registry.Add(EchoingStrikesEffect, new SkillBehaviourPoe2((s, cast) => s.ReadyEchoes(cast)) { Held = false, WhileMoving = true });
        registry.Add(UnleashEffect, new SkillBehaviourPoe2((s, cast) => s.ReadySpell(cast)) { Held = false, WhileMoving = true });
        registry.Add(WitherEffect, new SkillBehaviourPoe2((s, cast) => s.WitherUse(cast)) { Echo = false, WhileMoving = true, Release = (s, _) => { s._witherArea = null; return []; } });
    }

    // ---- Sigil of Power ----

    internal sealed class Sigil(SkillCastPoe2 cast, (int X, int Y) cell, double radius, double until, uint id)
    {
        public SkillCastPoe2 Cast => cast;
        public int Stat(string name) => SkillStat(cast, name);
        public int More => Stage * Stat("circle_of_power_spell_damage_+%_final_per_stage");
        public (int X, int Y) Cell => cell;
        public double Radius => radius;
        public double Until { get; set; } = until;
        public uint Id => id;
        public int Stage { get; set; } = 1;
        public double Spent { get; set; }                // towards the next stage
    }

    internal readonly List<Sigil> _sigils = [];
    private (Sigil? In, int Stage) _sigilTold;

    /// <summary>The Sigils of Power that stand (tests, logs).</summary>
    public IReadOnlyList<((int X, int Y) Cell, double Radius, int Stage)> SigilsOfPower { get { lock (_lock) return [.. _sigils.Select(s => (s.Cell, s.Radius, s.Stage))]; } }

    private IEnumerable<byte[]> PlaceSigil(SkillCastPoe2 cast, double now)
    {
        var m = GemModifiers(cast.SkillId);
        var sent = new List<byte[]>();
        int limit = Math.Max(1, SkillStat(cast, "base_number_of_sigil_of_power_allowed") + m.LimitAdded);
        while (_sigils.Count >= limit) sent.AddRange(EndSigil(_sigils[0]));
        var cell = cast.AimCell;
        var (id, create) = SpawnObject(SigilObject, SigilStates(cell, 1).Blob(), now);
        sent.Add(create);
        _sigils.Add(new(cast, cell, AreaCells(SkillStat(cast, "active_skill_base_area_of_effect_radius")) * m.RadiusMultiplier,
            now + SkillStat(cast, "base_skill_effect_duration") / 1000.0 * m.DurationMultiplier, id));
        return [.. sent, .. SigilTick(now)];
    }

    private static SkillObjectPoe2 SigilStates((int X, int Y) cell, int stage) =>
        new(SigilObject, cell.X, cell.Y) { States = new Dictionary<string, int> { ["stage"] = stage } };

    private IEnumerable<byte[]> EndSigil(Sigil sigil)
    {
        _sigils.Remove(sigil);
        return [RemoveWorldObject(sigil.Id)];
    }

    private Sigil? SigilAt((int X, int Y) cell) => _sigils.Where(s => Distance(cell, s.Cell) <= s.Radius).MaxBy(s => s.More);

    private IEnumerable<byte[]> SigilTick(double now)
    {
        if (_sigils.Count == 0 && _sigilTold.In is null) return [];
        var sent = new List<byte[]>();
        foreach (var over in _sigils.Where(s => now >= s.Until || !StillGranted(s.Cast)).ToList()) sent.AddRange(EndSigil(over));
        var on = _playerLife > 0 ? SigilAt(Walk.Cell(now)) : null;
        if ((on, on?.Stage ?? 0) is var tell && tell == _sigilTold) return sent;
        _sigilTold = tell;
        sent.AddRange(on is null ? [.. RemoveBuff(PlayerId, SigilBuff), .. GiveSpiritStats(SigilBuff, now)]
            : [.. ApplyBuff(PlayerId, SigilBuff, on.Until - now, now, on.Cast.SkillId, stacks: on.Stage), .. GiveSpiritStats(SigilBuff, now, (SigilDamage, SigilDamageKey, on.More))]);
        return sent;
    }

    // Mana the player spent: for every sigil he stands in.
    private void SpentInSigil(int mana, double now)
    {
        var at = Walk.Cell(now);
        foreach (var s in _sigils.Where(s => now < s.Until && Distance(at, s.Cell) <= s.Radius))
        {
            double need = _maximumMana * s.Stat("base_circle_of_power_mana_%_spend_per_upgrade") / 100.0;
            int most = s.Stat("circle_of_power_max_stages"), before = s.Stage;
            if (need <= 0) continue;
            for (s.Spent += mana; s.Stage < most && s.Spent >= need; s.Spent -= need) s.Stage++;
            if (s.Stage != before)
                _stormMessages.Add(InstanceProgressionPoe2.ComponentUpdate(s.Id, (byte)SkillObjectPoe2.ComponentIndex(SigilObject, "StateMachine"), SigilStates(s.Cell, s.Stage).StateMachineData()));
        }
    }

    // What an ally that casts deals more in one.
    private double SigilAllyMore(Minion m, double now) =>
        _sigils.Count > 0 && CastsSpells(m) && SigilAt(MinionCell(m, now)) is { } on ? 1 + on.More / 100.0 : 1;

    // ---- Wither ----

    private sealed class WitherField((double X, double Y) at, double moved)
    {
        public (double X, double Y) At { get; set; } = at;
        public double Moved { get; set; } = moved;
    }

    private WitherField? _witherArea;

    /// <summary>The middle of the area the channelled Wither covers (tests, logs).</summary>
    public (double X, double Y)? WitherArea { get { lock (_lock) return _witherArea?.At; } }

    private IEnumerable<byte[]> WitherUse(SkillCastPoe2 cast)
    {
        var sent = new List<byte[]>();
        if (!cast.Repeat || _witherArea is null)
        {
            var at = cast.AimCell;
            _witherArea = new(at, cast.Start);
            sent.Add(StartPlayerAction(cast.From.X, cast.From.Y, at.X, at.Y, cast.SkillId, cast.Flags, cast.Monster is not null ? cast.Target : null));
        }
        var field = _witherArea;
        Schedule(cast.Start + cast.Seconds, t => ReferenceEquals(field, _witherArea) ? Withers(cast, field, t) : [], cancellable: false);
        return sent;
    }

    private IEnumerable<byte[]> Withers(SkillCastPoe2 cast, WitherField field, double now)
    {
        if (_playerLife <= 0) return [];
        var area = field.At;
        var m = GemModifiers(cast.SkillId);
        var held = _heldCast is { } h && h.SkillId == cast.SkillId ? h : cast;
        (double dx, double dy) = (held.AimCell.X - area.X, held.AimCell.Y - area.Y);
        double way = Math.Sqrt(dx * dx + dy * dy), step = SkillStat(cast, "wither_channeled_move_targeting_area_X_units_per_second") * Math.Max(0, now - field.Moved);
        field.Moved = now;
        field.At = area = way <= step ? held.AimCell : (area.X + dx / way * step, area.Y + dy / way * step);
        (int X, int Y) centre = ((int)Math.Round(area.X), (int)Math.Round(area.Y));
        double radius = AreaCells(SkillStat(cast, "active_skill_base_area_of_effect_radius")) * m.RadiusMultiplier,
            seconds = SkillStat(cast, "active_skill_withered_base_duration_ms") / 1000.0 * m.DurationMultiplier;
        return [.. Enumerable.Range(0, _monsters.Count).Where(i => MonsterAlive(i) && InArea(i, centre, radius, now)).ToList().SelectMany(i => Wither(i, seconds, cast.SkillId, now))];
    }
}
