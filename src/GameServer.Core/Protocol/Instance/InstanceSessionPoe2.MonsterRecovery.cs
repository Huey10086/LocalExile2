using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Monsters regenerating life, counted by the same rule as the player's (LifeRegenTick) with each look at the modifiers
/// (<see cref="ModTickSeconds"/>). Its rate is the sum of
/// <list type="bullet">
/// <item>the modifier MonsterLifeRegenerationRatePercentage1 (life_regeneration_rate_per_minute_% 120, 2 % of its maximum life a second);</item>
/// <item>the healing skills of monsters (<see cref="Poe2MonsterHeals"/>): the Oathsworn's cleansing light, the Foul Blacksmith's
/// mushroom, the Ngamahu Ravager's roar; a new one of the same buff replaces the old;</item>
/// <item>the Healing Nova of MonsterHealingNova1: every 9 seconds (the daemon's charge-up of 1 second, whose cooldown of 8 does
/// not recover meanwhile) while the player is within its 105 cells, on the pack but not on its bearer, and a debuff on the
/// player ("60% reduced Recovery rate of Life and Energy Shield"; the server has no recovery rate of energy shield);</item>
/// <item>the Consecrated Ground a boss lays, on its own side while it stands there; two do not add up.</item>
/// </list>
/// "Targets you have Extracted Impale from cannot ever recover life" (Belmund's Bane) ends it for good. The skills whose numbers
/// or trigger only the server AI's files hold (Blood-fevered Wisewoman, Tawhoa's healing aura, the Vaal banner) heal nothing.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private sealed record MonsterHealing(double From, double Until, int PerMinute);

    // MinAgroRange = MaxAgroRange of the nova's daemon.
    private const double NovaAggroCells = 105;

    private readonly Dictionary<int, double> _monsterRegenFraction = [];
    private readonly HashSet<int> _neverRecovers = [];
    private readonly Dictionary<(int Monster, string Buff), MonsterHealing> _monsterHealing = [];
    private readonly Dictionary<int, double> _nextNova = [];
    private double _monsterRegenFrom = double.NaN;
    private double _sporesUntil = double.NegativeInfinity;
    private int _spores;

    public Poe2MonsterHeals MonsterHeals { get; set; } = Poe2MonsterHeals.Default;

    /// <summary>The healing buffs on the i-th monster at <paramref name="now"/>, with their rates in percent a minute (tests).</summary>
    public IReadOnlyDictionary<string, int> MonsterHealingOn(int i, double now)
    {
        lock (_lock) return _monsterHealing.Where(h => h.Key.Monster == i && now >= h.Value.From && now < h.Value.Until).ToDictionary(h => h.Key.Buff, h => h.Value.PerMinute);
    }

    private IEnumerable<byte[]> MonsterRegenTick(double now)
    {
        double from = double.IsNaN(_monsterRegenFrom) ? now : Math.Min(_monsterRegenFrom, now);
        _monsterRegenFrom = now;
        foreach (var m in NovaTick(now)) yield return m;
        var holy = _grounds.Where(g => g.Spec is { Hostile: true, LifeRegenerationPerMinute: > 0 }).ToList();
        for (int i = 0; i < _monsters.Count; i++)
        {
            if (IsAway(i)) continue;
            // Percent of its maximum life.
            double percent = Math.Max(0, MonsterModStat(i, "life_regeneration_rate_per_minute_%")) * (now - from) / 60;
            if (_monsterHealing.Count > 0)
                foreach (var (_, h) in _monsterHealing.Where(h => h.Key.Monster == i))
                    percent += Math.Max(0, Math.Min(now, h.Until) - Math.Max(from, h.From)) * h.PerMinute / 60;
            if (holy.Count > 0 && MonsterAlive(i))
            {
                var at = MonsterPosition(i, now);
                percent += holy.Where(g => Covers(g, at, now)).Select(g => g.Spec.LifeRegenerationPerMinute).DefaultIfEmpty(0).Max() * (now - from) / 60.0;
            }
            percent *= RegenerationFactor(i, now) * StolenRecoveryRate(i, now);   // Abyssal Wasting and the nodes (InstanceSessionPoe2.LateNodes.cs)
            if (percent <= 0) continue;
            int most = StolenRecoveryLimit(i, SpellMaximumLife(i), now);
            if (!MonsterAlive(i) || _monsterLife[i] >= most || _neverRecovers.Contains(i)) { _monsterRegenFraction.Remove(i); continue; }
            double gained = _monsterRegenFraction.GetValueOrDefault(i) + most * percent / 100;
            int whole = (int)gained;
            _monsterRegenFraction[i] = gained - whole;
            if (whole <= 0) continue;
            _monsterLife[i] = (int)Math.Min(most, (long)_monsterLife[i] + whole);
            yield return InstanceCombatPoe2.LifeUpdate(MonsterId(i), _monsterLife[i]);
        }
        foreach (var key in _monsterHealing.Where(h => h.Value.Until <= now || !MonsterAlive(h.Key.Monster)).Select(h => h.Key).ToList()) _monsterHealing.Remove(key);
        if (_spores == 0 || now < _sporesUntil) yield break;
        _spores = 0;
        ForgetCombatStats();
        foreach (var m in BuiltUpChanged(now)) yield return m;
    }

    // The i-th monster's skill heals its side around a place.
    private List<byte[]> HealMonsters(int i, Poe2MonsterHeals.Heal heal, (double X, double Y) at, double now)
    {
        var sent = new List<byte[]>();
        double radius = AreaCells(heal.Radius);
        for (int j = 0; j < _monsters.Count; j++)
        {
            if (!MonsterAlive(j) || IsDaemon(j) || _monsters[j].Object.Team != _monsters[i].Object.Team || j == i && !heal.Self) continue;
            var p = MonsterPosition(j, now);
            if ((p.X - at.X) * (p.X - at.X) + (p.Y - at.Y) * (p.Y - at.Y) > radius * radius) continue;
            foreach (string ailment in heal.Cures) sent.AddRange(CureMonster(j, ailment, now));
            var (seconds, perMinute) = heal.For(_monsters[j].Object.Rarity);
            _monsterHealing[(j, heal.Buff)] = new(now, now + seconds, perMinute);
            if (MonsterModVisuals) sent.AddRange(ApplyBuff(MonsterId(j), heal.Buff, seconds, now, sourceId: MonsterId(i)));
        }
        return sent;
    }

    private void ForgetFightHealing(int i)
    {
        _monsterRegenFraction.Remove(i);
        if (_monsterHealing.Count > 0)
            foreach (var key in _monsterHealing.Keys.Where(k => k.Monster == i).ToList()) _monsterHealing.Remove(key);
    }

    private IEnumerable<byte[]> CureMonster(int i, string ailment, double now)
    {
        // A missing buff icon does not mean the monster is free of the ailment.
        _spellAilments.TryGetValue(i, out var a);
        switch (ailment)
        {
            case "ignited":
                if (a is not null) EndFlammability(i);
                _spellDots.RemoveAll(d => d.Monster == i && d.Key == "ignite");
                break;
            case "chilled" when a is not null: a.ChillUntil = a.SecondChillUntil = now; break;
            case "shocked" when a is not null: a.ShockUntil = now; a.Shocks.Clear(); break;
            case "frozen" when a is not null && a.FrozenUntil > now:
                var s = _monsterStates[i];
                if (s.FreeAt == a.FrozenUntil) s.FreeAt = now;
                if (s.NextDecision == a.FrozenUntil) s.NextDecision = now;
                a.FrozenUntil = now;
                break;
        }
        return HasBuff(MonsterId(i), ailment, now) ? HideBuff(MonsterId(i), ailment, now) : [];
    }

    // Whom the i-th monster's healing move is for: the ally in its range that has the smallest share of its life, itself too
    // (ours: the AI's own choice is the server's). Null: nobody is hurt.
    private (int X, int Y)? HurtAlly(int i, double range, double now)
    {
        var at = MonsterCell(i, now);
        return Enumerable.Range(0, _monsters.Count).Where(j => MonsterAlive(j) && !IsDaemon(j) && _monsters[j].Object.Team == _monsters[i].Object.Team
                && _monsterLife[j] < SpellMaximumLife(j) && Distance(MonsterCell(j, now), at) <= range)
            .OrderBy(j => (double)_monsterLife[j] / SpellMaximumLife(j)).Select(j => ((int X, int Y)?)MonsterCell(j, now)).FirstOrDefault();
    }

    // ---- The Healing Nova ----

    private IEnumerable<byte[]> NovaTick(double now)
    {
        if (MonsterHeals.Nova is not { } nova || MonsterHeals.Of(nova.Heal) is not { } heal) yield break;
        for (int i = 0; i < _monsters.Count; i++)
        {
            if (_monsters[i].Rolled is not { } rolled || !rolled.ModIds.Contains(nova.Mod)) continue;
            // Its helper charges it up then (InstanceSessionPoe2.MonsterHelpers.cs); one without a helper casts it himself.
            if (Poe2ModHelper.Enabled && _monsters[i].Helpers.Any(h => h.Mod == nova.Mod)) continue;
            bool near = MonsterAlive(i) && _playerLife > 0 && Distance(MonsterCell(i, now), Walk.Cell(now)) <= NovaAggroCells;
            if (!near)
            {
                _nextNova.Remove(i);
                foreach (var m in NovaWarned(i)) yield return m;
                continue;
            }
            double cast = nova.CastMs / 1000.0;
            if (!_nextNova.TryGetValue(i, out double due)) due = _nextNova[i] = now + cast;     // the charge-up begins
            if (now >= due - cast && now < due) foreach (var m in WarnOfNova(i, now)) yield return m;
            if (now < due) continue;
            foreach (var m in NovaWarned(i)) yield return m;
            _nextNova[i] = due + nova.CooldownMs / 1000.0 + cast;
            var at = MonsterPosition(i, now);
            foreach (var m in HealMonsters(i, heal, at, now)) yield return m;
            var p = Walk.Cell(now);
            double radius = AreaCells(nova.Debuff.Radius);
            if ((p.X - at.X) * (p.X - at.X) + (p.Y - at.Y) * (p.Y - at.Y) > radius * radius) continue;
            (_spores, _sporesUntil) = (nova.Debuff.Value, now + nova.Debuff.Seconds);
            ForgetCombatStats();
            foreach (var m in ApplyBuff(PlayerId, nova.Debuff.Buff, nova.Debuff.Seconds, now, MonsterId(i)).Concat(BuiltUpChanged(now))) yield return m;
        }
    }

    // Its debuff on the player (BuiltUpModifiers): life_and_energy_shield_recovery_rate_+% is both rates.
    private IEnumerable<(string Id, uint Key, int Value)> NovaModifiers()
    {
        if (_spores == 0) yield break;
        yield return ("life_recovery_rate_+%", 2708, _spores);
        yield return ("energy_shield_recovery_rate_+%", 2710, _spores);
    }
}
