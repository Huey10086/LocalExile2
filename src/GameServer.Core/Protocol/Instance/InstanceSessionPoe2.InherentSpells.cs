using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

public sealed partial class InstanceSessionPoe2
{
    private SkillCastPoe2? _staffSeals, _awaitingField;
    private double _staffRecovery;
    private int _fieldSerial;

    private static void RegisterInherentSpells(SkillRegistryPoe2 registry)
    {
        registry.Add("DarkPactPlayer", new SkillBehaviourPoe2((s, cast) => s.UsePact(cast)));
        registry.Add("AbyssalPactPlayer", new SkillBehaviourPoe2((s, cast) => s.UsePact(cast)));
        registry.Add("GalvanicFieldBuffPlayer", new SkillBehaviourPoe2((s, cast) =>
        {
            s._awaitingField = cast;
            return [];
        }) { Held = false });
        registry.Add("UnleashPlayer", new SkillBehaviourPoe2((s, cast) =>
        {
            s._staffSeals = cast;
            return [];
        }) { Held = false });
    }

    private bool StillGranted(SkillCastPoe2 cast) =>
        _playerLife > 0 && cast.Gem is not null && ReferenceEquals(GemOf(cast.SkillId)?.Gem, cast.Gem);

    private bool CanUseInherentSpell(SkillCastPoe2 cast) => cast.Key switch
    {
        "AbyssalPactPlayer" => cast.Gem is not null && PactDonor(cast, cast.Now) is not null,
        "DarkPactPlayer" => cast.Gem is not null && (PactDonor(cast, cast.Now) is not null ||
            (cast.Flag("skeletal_chains_no_minions_targets_self") && _playerLife > 1)),
        "UnleashPlayer" => cast.Gem is not null && cast.Now >= _staffRecovery,
        "GalvanicFieldBuffPlayer" => cast.Gem is not null,
        _ => true
    };

    private Minion? PactDonor(SkillCastPoe2 cast, double now)
    {
        return _minions.Where(p => p.Device is null && !p.Untargetable && p.Expires > now && p.Life > 0)
            .Where(p => Distance(Walk.Cell(now), MinionCell(p, now)) <= AttackPoe2.RangedAttackRange &&
                ShotLineClear(Walk.Cell(now), MinionCell(p, now)))
            .OrderByDescending(p => p.Id == cast.Target)
            .ThenBy(p => Distance(cast.AimCell, MinionCell(p, now))).ThenBy(p => p.Id).FirstOrDefault();
    }

    private IEnumerable<byte[]> UsePact(SkillCastPoe2 cast)
    {
        var minion = PactDonor(cast, cast.Now);
        Schedule(cast.Start + cast.Seconds, now =>
        {
            if (!StillGranted(cast)) return [];
            bool chaos = cast.Key == "DarkPactPlayer";
            string type = chaos ? "chaos" : "physical";
            int share = cast.Stat("skeletal_chains_aoe_%_health_dealt_as_" + type + "_damage");
            if (share <= 0 || cast.LevelSet() is not { } section || !section.Damage.TryGetValue(type, out var range)) return [];
            var sent = new List<byte[]>();
            var centre = Walk.Cell(now);
            int cost;
            double more = cast.DamageMore;
            if (minion != null)
            {
                int index = _minions.IndexOf(minion);
                if (index < 0 || minion.Life <= 0 || minion.Expires <= now) return [];
                centre = MinionCell(minion, now);
                cost = Math.Min(minion.Life, Math.Max(1, WholeHit(minion.MaximumLife * share / 100d)));
                minion.Life -= cost;
                if (minion.Life == 0) sent.AddRange(Unsummon(index, now));
                else sent.Add(InstanceCombatPoe2.LifeUpdate(minion.Id, minion.Life));
            }
            else
            {
                if (!chaos || !cast.Flag("skeletal_chains_no_minions_targets_self")) return [];
                cost = Math.Min(_playerLife - 1, Math.Max(1, WholeHit(_maximumLife * share / 100d)));
                if (cost <= 0) return [];
                _playerLife -= cost;
                sent.Add(InstanceCombatPoe2.LifeUpdate(PlayerId, _playerLife));
                more *= 1 + cast.Stat("skeletal_chains_no_minions_damage_+%_final") / 100d;
            }
            foreach (int i in MonstersInRadius(centre, cast.RadiusCells(), now))
                if (MonsterAliveInWorld(i) && ShotLineClear(centre, MonsterCell(i, now)))
                    sent.AddRange(Secondary(i, WholeHit((Roll(range) + cost) * more), chaos ? DamageType.Chaos : DamageType.Physical, now));
            return sent;
        }, cancellable: true);
        return [];
    }

    private void StaffUnleash(SpellCast c, double release)
    {
        var cast = c.Cast;
        if (_staffSeals is not { } staff || !StillGranted(staff) || !cast.Is("Spell") ||
            cast.Now >= staff.Now + staff.Stat("base_osm_duration") / 1000d || cast.Is("Channel") || cast.Is("Cooldown") ||
            cast.Combat?.CooldownMs > 0 || cast.Is("CannotRepeat") || cast.Is("Triggered") || cast.Is("Sustained")) return;
        _staffSeals = null;
        _staffRecovery = cast.Now + cast.Seconds * staff.Stat("staff_unleash_cooldown_%_of_cast_time") / 100d;
        int count = staff.Stat("staff_unleash_number_of_seals_for_next_skill");
        for (int n = 1; n <= count; n++) Schedule(release + .1 * n, t => SpellReleaseAt(c, t), cancellable: true);
    }

    private double GalvanicChance => _awaitingField is { } source && StillGranted(source)
        ? 1 + source.Stat("galvanic_field_shock_chance_+%_final") / 100d : 1;

    private void AnchorField(int i, double now)
    {
        if (_awaitingField is not { } field || !StillGranted(field) ||
            field.LevelSet(1) is not { } section || !section.Damage.TryGetValue("lightning", out var range)) return;
        _awaitingField = null;
        int serial = ++_fieldSerial;
        double delay = field.Stat("base_galvanic_field_beam_delay_ms", 1) / 1000d;
        double until = now + field.Stat("base_skill_effect_duration", 1) / 1000d;
        double radius = field.RadiusCells(1);
        int chains = field.Stat("number_of_chains", 1);
        IEnumerable<byte[]> Pulse(double t)
        {
            if (serial != _fieldSerial || !StillGranted(field) || !MonsterAliveInWorld(i) || t > until) yield break;
            var from = MonsterCell(i, t);
            HashSet<int> hit = [];
            for (int n = 0; n <= chains; n++)
            {
                int? victim = SpellNearest(from, n == 0 ? radius : AttacksPoe2.ChainCells, hit, t, true);
                if (victim is not int target) break;
                hit.Add(target);
                from = MonsterCell(target, t);
                foreach (var msg in Secondary(target, WholeHit(Roll(range) * field.DamageMore), DamageType.Lightning, t))
                    yield return msg;
            }
            if (t + delay <= until) Schedule(t + delay, Pulse);
        }
        if (delay > 0) Schedule(now + delay, Pulse);
    }
}
