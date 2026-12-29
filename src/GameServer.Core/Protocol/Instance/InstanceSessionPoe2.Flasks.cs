using GameServer.Core.Accounts;
using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>The character's flasks (PORTING-POE2.md, wave 32): the flask bar's inventory, a use that spends charges and
/// recovers life or mana over the flask's time, the charges kills give back, and the mana pool the server keeps for it.</summary>
public sealed partial class InstanceSessionPoe2
{
    internal readonly Poe2Inventory _flasks = new(InstanceFlasksPoe2.FlaskInventoryId,
        InstanceInventoriesPoe2.PlayerDefaults[InstanceFlasksPoe2.FlaskRow].Width, InstanceInventoriesPoe2.PlayerDefaults[InstanceFlasksPoe2.FlaskRow].Height);
    private readonly List<byte[]> _flaskChanges = [];
    internal int _playerMana;

    // A flask's recovery: Amount into Pool over Seconds, Applied so far. Used is when the flask was used, Start when its
    // recovery began (none while it waits for its turn). Queues: it waits for those of its pool used before it (every
    // recovery, unless the player's "… Flask Effects do not Queue"). Keeps: full life (mana) does not end it.
    private sealed class Recovery(byte pool, int amount, double used, double seconds)
    {
        public byte Pool = pool;
        public int Amount = amount, Applied;
        public CombatMeasurementPoe2.Link? Trace;
        public double Used = used, Seconds = Math.Max(0.1, seconds);
        public double? Start;
        public bool Queues = true, Keeps, Shown, Overflows;   // Overflows: "Mana Recovery from Flasks can Overflow maximum Mana during Effect"
        public Dictionary<string, int>? Local;   // the flask's own stats
        public int ToMinions;   // the percent of it the minions get too
        // The flask's own mods about Runic Ward (InstanceSessionPoe2.Ward.cs): the life goes to the ward instead; the percent of the
        // ward lost at the end, the Guard from it in percent and its time; the percent of life lost a minute without ward.
        public bool ToWard;
        public int WardLostAtEnd, GuardOfLostWard, WardlessLifeLoss;
        public double GuardSeconds;
        public (byte X, byte Y)? Constant;   // the flask bar cell of a flask that applies its effect constantly
    }

    private readonly List<Recovery> _recoveries = [];
    // When the last queued recovery of a pool ended: the next one goes on from there.
    private readonly Dictionary<byte, double> _recoveryQueueFree = [];

    // Whether a recovery is running, which it starts when its turn has come.
    private bool RecoveryRuns(Recovery r)
    {
        if (r.Start is not null) return true;
        if (r.Queues && _recoveries.TakeWhile(a => a != r).Any(a => a.Queues && a.Pool == r.Pool && a.Applied < a.Amount)) return false;
        r.Start = r.Queues && _recoveryQueueFree.TryGetValue(r.Pool, out double free) ? Math.Max(r.Used, free) : r.Used;
        return true;
    }

    /// <summary>The flasks of the flask bar, as items (their charges in <see cref="Item.Charges"/>).</summary>
    public IReadOnlyList<Poe2Inventory.Entry> Flasks { get { lock (_lock) return [.. _flasks.Items]; } }

    /// <summary>The player's current mana (the server's: flasks refill it; skills do not spend it yet).</summary>
    public int PlayerMana { get { lock (_lock) return _playerMana; } }

    // The two flasks a new PoE2 character has (Lesser Life Flask, Lesser Mana Flask) for a character whose items were never
    // saved (as the starting weapon, InitEquipment; 0xde on entering, after the inventory). Called after InitItems (the saved flasks) and InitExperience (the
    // mana maximum).
    private void InitFlasks(bool startingFlasks)
    {
        _playerMana = _maximumMana;
        if (!startingFlasks || _flasks.Items.Count > 0) return;
        foreach (var (id, x) in new[] { (Poe2Items.LesserLifeFlask, (byte)0), (Poe2Items.LesserManaFlask, (byte)1) })
            if (_itemTypes.GetValueOrDefault(id) is { Flask: not null } type
                && _flasks.Restore(Poe2Items.CreateFlask(type) with { Charges = type.Flask.MaxCharges }, type.Width, type.Height, x, 0) is { } change)
                _flaskChanges.Add(change);
    }

    private uint _savedFlaskRevision;

    // Drinking, kills and passive regeneration can all change charges several times in one frame. Save the final
    // inventory once through the same ordered queue as an item move, before handing off or closing this session.
    public void FlushFlaskCharges()
    {
        lock (_lock)
        {
            if (_onItems is null || _savedFlaskRevision == _flasks.Revision) return;
            _onItems(SaveItems());
            _savedFlaskRevision = _flasks.Revision;
        }
    }

    private IEnumerable<byte[]> FlaskMessages() => _flaskChanges;

    /// <summary>Mana regenerates this share of the maximum per second: Character.ot
    /// character_inherent_mana_regeneration_rate_per_minute_% 240 (wave 104).</summary>
    public const double ManaRegenPerSecond = World.Poe2CombatRules.ManaRegenerationPerSecond;

    private double _manaRegenFrom, _manaFraction;

    // A gem skill's mana cost (gems.json "mana", the level's CostAmounts) off the player's mana: false, and no use, when
    // there is not enough; the new mana (0x1cf on the mana pool) when there was a cost.
    // `cost`: whose cost it is, when not the skill's as the player uses it (a totem's use, InstanceSessionPoe2.TotemCosts.cs).
    private bool SpendMana(uint skillId, out byte[][] sent, Poe2Gems.Combat? cost = null)
    {
        int plants = _manaForPlants;
        if (cost is null) NotePlantUse(skillId);     // not a totem's use
        if (!SpendCost(skillId, out sent, cost)) { _manaForPlants = plants; return false; }
        sent = [.. sent, .. ConsumeFlasks(skillId), .. DrainMinion(skillId, observationTime), .. SpellDrains(skillId, observationTime), .. BunkerbusterRevives(skillId), .. SpendDefiler(skillId, observationTime), .. ConsumeCorpses(skillId, observationTime), .. ConsumeSupportCharges(skillId, observationTime), .. NoteCadence(skillId, observationTime), .. SpendRageforged(skillId, observationTime), .. Reprieve(skillId, observationTime), .. ConsumeLichCharge(skillId, observationTime)];
        return true;
    }

    // Greater Arcana Affinity of Pale Sovereign's Demand, 7000 ms: "the next Spell you cast yourself" costs nothing at its use, the first at
    // once and another so long after the last free one (both inferred). What a channel costs by the second stays.
    internal const string FreeSpellEvery = "next_spell_you_cast_yourself_ignores_upfront_skill_costs_every_x_ms";
    private double _freeSpellAt = double.NegativeInfinity;

    private bool NextSpellIsFree(double now) => now >= _freeSpellAt && BagStat(FreeSpellEvery) > 0;

    // `ask`: only whether it can be paid; nothing is spent.
    private bool SpendCost(uint skillId, out byte[][] sent, Poe2Gems.Combat? cost = null, bool ask = false)
    {
        sent = [];
        if (!ask) _lifePaid.Remove(skillId);
        if (RunsOn(skillId)) return true;   // InstanceSessionPoe2.ChannelCost.cs
        bool unpaid = cost is null && NextSpellIsFree(observationTime) && GemOf(skillId)?.Gem.Is("Spell") == true;
        if (!unpaid && !AffordsChannel(skillId)) return false;
        int rage = unpaid || GemCombat(skillId) is null ? 0 : AddedRageCost(skillId);
        if (rage > _rage) return false;
        int part = unpaid ? 0 : _maximumMana * (GemCombat(skillId)?.PercentCosts?.GetValueOrDefault("ManaPercent") ?? 0) / 100;
        if (part > _playerMana) return false;
        if (!GrenadeFlask(skillId, out var flask, out int charges) || !unpaid && !SpendPools(skillId, out sent, cost, ask: ask)) return false;
        if (ask) return true;
        if (unpaid) _freeSpellAt = observationTime + BagStat(FreeSpellEvery) / 1000.0;
        if (flask is not null && _flasks.Replace(flask.Id, flask.Item with { Charges = flask.Item.Charges - charges }) is { } change)
            sent = [.. sent, change];
        var ward = new List<byte[]>();
        AttackSpendsWard(skillId, ward);
        BoostWithWard(skillId, ward);
        sent = [.. sent, .. LoseLifeOnUse(), .. SacrificeForShield(skillId, observationTime), .. ward, .. SupportsOnUse(skillId)];
        if (part > 0)
        {
            _playerMana = Math.Max(0, _playerMana - part);
            sent = [.. sent, .. TellCost(InstanceCombatPoe2.ManaPool, part)];
        }
        if (rage > 0)
        {
            var paid = new List<byte[]>();
            SpendRage(rage, observationTime, paid);
            sent = [.. sent, .. paid];
        }
        return true;
    }

    // What the supports of a skill take from the player when it is used, besides its cost.
    private IEnumerable<byte[]> SupportsOnUse(uint skillId)
    {
        foreach (var lost in LostToChaosSkill(skillId)) yield return lost;
        if (GemModifiers(skillId) is not { IsEmpty: false } m) yield break;
        foreach (var lost in LoseOnUse(skillId, m)) yield return lost;
        foreach (var paid in PayFelling(skillId, m)) yield return paid;
        // Extraction: "Supported Skills Sacrifice {0}% of Life on use"; "Sacrificing Life cannot reduce you below 1 Life"
        // (KeywordPopups Sacrifice). Of the life the player has: the stats of a share of the maximum say "maximum_life".
        if (m.Stat("sacrifice_%_life_on_skill_use") is > 0 and var share && Math.Min(_playerLife - 1, _playerLife * share / 100) is > 0 and var life)
        {
            _playerLife -= life;
            LostLife(life);
            measure?.Emit("pool", observationTime, PlayerId, PlayerId, new { pool = "life", cause = "sacrifice", before = _playerLife + life,
                after = _playerLife, maximum = _maximumLife, amount = life }, skillId);
            yield return InstanceCombatPoe2.LifeUpdate(PlayerId, _playerLife);
        }
    }

    internal bool SpendPools(uint skillId, out byte[][] sent, Poe2Gems.Combat? cost = null, int percent = 100, bool ask = false)
    {
        sent = [];
        if ((cost ?? ShotCombat(skillId) ?? GemCombat(skillId)) is not { } combat || combat is { Mana: <= 0, TotalMana: <= 0, Ward: <= 0, EnergyShield: <= 0, AddedLife: <= 0 }) return true;
        // Blood Magic's and Sanguimancy's life costs (the record carries life_cost, InstanceGemsPoe2.Skill).
        var (mana, life, shield) = Poe2PassiveStats.Costs(PassiveStatBag(), combat, GemOf(skillId)?.Gem.Effect.Types);
        if (percent != 100) (mana, life, shield) = (mana * percent / 100, life * percent / 100, shield * percent / 100);
        if (_mysticism && mana > 0 && GemOf(skillId)?.Gem.Effect.Is("Spell") == true) (mana, shield) = (0, shield + mana);   // Mysticism
        mana = BloomMana(mana);
        if (LifeFlaskPaysMana(mana) is > 0 and var paid) (mana, life) = (mana - paid, life + paid);
        // Defy II: "Insufficient Mana doesn't prevent the use of Supported Skills while Surrounded": it costs what there is.
        if (_playerMana < mana && GemModifiers(skillId).Stat("skills_are_usable_without_mana_cost_while_surrounded") != 0 && Surrounded(observationTime)) mana = _playerMana;
        // "Insufficient Mana doesn't prevent your Sword Skills": what there is of it is spent (ours).
        if (_playerMana < mana && Poe2PassiveStats.Enabled && WeaponWord == "sword" && GemOf(skillId)?.Gem is { } blade && IsSwordSkill(blade)
            && S(PassiveStatBag(), "insufficient_mana_does_not_prevent_use_of_sword_skills") != 0) mana = _playerMana;
        int inTempest = life + Math.Min(mana, _playerMana);
        // LifeHeld: a life that cannot change pays no cost (patch notes 1.0.0c, web; the client's text says only that it cannot change).
        if (_playerMana < mana && !(GemOf(skillId)?.Gem.Is("Spell") == true && AtmosphericMana(observationTime)) || life > 0 && (_playerLife <= life || LifeHeld) || _playerEnergyShield < shield) return false;
        var pools = new List<byte[]>();
        int divinity = Poe2PassiveStats.DivinityCost(PassiveStatBag(), combat, GemOf(skillId)?.Gem.Effect.Types);
        if (_playerDivinity < divinity) return false;
        if (ask) return _playerWard >= combat.Ward;
        if (!SpendWard(combat.Ward, skillId, pools)) return false;
        SpendDivinity(divinity, skillId, pools);
        if (life > 0)
        {
            _lifePaid[skillId] = life;
            _playerLife -= life;
            LostLife(life);
            measure?.Emit("pool", observationTime, PlayerId, PlayerId, new { pool = "life", cause = "cost", before = _playerLife + life,
                after = _playerLife, maximum = _maximumLife, cost = life }, skillId);
            GloryOfLife(life, skillId, observationTime);
            pools.AddRange(TellCost(InstanceCombatPoe2.LifePool, life));
            pools.AddRange(FlaskChargesOfLifeCost(life));
            SpentLife(life, observationTime);
        }
        if (shield > 0)
        {
            _playerEnergyShield -= shield;
            measure?.Emit("pool", observationTime, PlayerId, PlayerId, new { pool = "es", cause = "cost", before = _playerEnergyShield + shield,
                after = _playerEnergyShield, maximum = _maximumEnergyShield, cost = shield }, skillId);
            pools.AddRange(TellCost(InstanceCombatPoe2.EnergyShieldPool, shield));
        }
        if (mana > 0)
        {
            mana = Math.Min(mana, _playerMana);      // short of it only under Atmospheric Mana
            _playerMana -= mana;
            SpentMana(mana, observationTime);
            GainManaEnergy(mana, skillId, observationTime);
            RechargeAfterMana(mana, observationTime);
            if (_novaAt is not null) _novaMana += mana;
            measure?.Emit("pool", observationTime, PlayerId, PlayerId, new { pool = "mana", cause = "cost", before = _playerMana + mana,
                after = _playerMana, maximum = _maximumMana, cost = mana }, skillId);
            pools.AddRange(TellCost(InstanceCombatPoe2.ManaPool, mana));
            PainOfCosts(skillId, mana, observationTime);
            pools.AddRange(GainFuel(mana));
            pools.AddRange(ArchonOnMana(mana, observationTime));
            pools.AddRange(SpentOnArcaneSurge(skillId, mana, observationTime));
        }
        SpentInTempest(skillId, inTempest);
        sent = [.. pools];
        return true;
    }

    // What uses have cost and the client is not told yet. Left: the messages of the call that took the cost, the action among them, are out.
    private sealed class UntoldCost(byte pool, int amount)
    {
        public byte Pool { get; } = pool;
        public int Amount { get; } = amount;
        public bool Left;
    }

    private readonly List<UntoldCost> _untold = [];

    // The client reads a whole server frame before it starts the frame's actions, and asks then whether the player can pay (1.0.1: 0x141c24f50;
    // it drops the action without a word, 0x1422202da). So the frame that carries an action must not carry its cost: with it, the last swing
    // the mana pays for hit and cost without being played. The Gateway ends a frame after the messages of every call (Poe2FrameClock), so the
    // cost goes first in the next call that sends, a tick at the latest.
    private byte[][] TellCost(byte pool, int amount)
    {
        _untold.Add(new(pool, amount));
        return [];
    }

    // The costs whose action has left, before what this call sends; or by its own messages of the pool (the regeneration's come some thirty times
    // a second), which leave out only what is not told yet. A death goes out as it is.
    private IReadOnlyList<byte[]> TellingCosts(IReadOnlyList<byte[]> sent)
    {
        if (_untold.Count == 0) return sent;
        if (!InWorld || LeavingTo is not null) { _untold.Clear(); return sent; }
        int Owed(byte pool) => _untold.Where(c => c.Pool == pool).Sum(c => c.Amount);
        var own = sent.Select(InstanceCombatPoe2.ReadLifeUpdate).Where(u => u?.ObjectId == PlayerId).Select(u => u!.Value.Pool).ToHashSet();
        var told = _untold.Where(c => c.Left && !own.Contains(c.Pool)).Select(c => c.Pool).Distinct().ToList();
        _untold.RemoveAll(c => c.Left);
        var left = _playerLife > 0 ? told.Select(pool => InstanceCombatPoe2.LifeUpdate(PlayerId, Owed(pool) + pool switch
        {
            InstanceCombatPoe2.ManaPool => _playerMana, InstanceCombatPoe2.EnergyShieldPool => _playerEnergyShield, _ => _playerLife,
        }, pool)) : [];
        return [.. left, .. sent.Select(m => InstanceCombatPoe2.ReadLifeUpdate(m) is { Current: > 0 } u && u.ObjectId == PlayerId && Owed(u.Pool) is > 0 and var owed
            ? InstanceCombatPoe2.LifeUpdate(PlayerId, u.Current + owed, u.Pool, u.Reason, u.Fraction) : m)];
    }

    // The call's messages leave now, unless some still wait behind a start (InstanceSessionPoe2.NamedTargets.cs): the costs wait with them.
    private void CostsLeft()
    {
        if (_heldBack.Count > 0) return;
        foreach (var cost in _untold) cost.Left = true;
        foreach (var held in _glory.Values) if (held.Owed > 0) held.OwedLeft = true;
    }

    // The mana's regeneration since the last tick, in whole points.
    private IEnumerable<byte[]> ManaTick(double now)
    {
        // Game_POE2_TOWN_REFILL=1 only: in a town the pools and the flasks are kept full (waves 87 and earlier). The client
        // data names the well, not the town, as what does that: ClientStrings 7528 TutorialHealingWellDescription "Wells are
        // used to replenish your Life, Mana, and refill your equipped Flasks", 888 / 889 (the flask's and the charm's
        // description) "Refill at Wells or by killing monsters". So by default the camp's well does it
        // (InstanceSessionPoe2.Wells.cs).
        if (TownRefill && _area is { Town: true } && _playerLife > 0)
        {
            if (_playerLife < LifeKept()) { _playerLife = LifeKept(); yield return InstanceCombatPoe2.LifeUpdate(PlayerId, _playerLife); }
            if (_playerMana < _maximumMana) { _playerMana = _maximumMana; yield return InstanceCombatPoe2.LifeUpdate(PlayerId, _playerMana, InstanceCombatPoe2.ManaPool); }
            if (_playerEnergyShield < _maximumEnergyShield)
            {
                _playerEnergyShield = _maximumEnergyShield;
                yield return InstanceCombatPoe2.LifeUpdate(PlayerId, _playerEnergyShield, InstanceCombatPoe2.EnergyShieldPool);
            }
            // And the flasks' charges (wave 87).
            foreach (var change in RefillFlaskCharges()) yield return change;
        }
        double elapsed = Math.Max(0, now - _manaRegenFrom);
        _manaRegenFrom = now;
        if (_siphon is not null && _playerLife > 0) { foreach (var m in SiphonMana(elapsed)) yield return m; yield break; }
        if (_playerLife <= 0 || _playerMana >= _maximumMana) { _manaFraction = 0; yield break; }
        _manaFraction += elapsed * ManaRegenBase() * ManaRegenFactor(now);   // wave 104: mana_regeneration_rate_+%
        int gain = (int)_manaFraction;
        if (gain <= 0) yield break;
        _manaFraction -= gain;
        int before = _playerMana;
        _playerMana = Math.Min(_maximumMana, _playerMana + gain);
        measure?.Emit("pool", now, PlayerId, PlayerId, new { pool = "mana", cause = "regeneration", before, after = _playerMana, maximum = _maximumMana, gain });
        yield return InstanceCombatPoe2.LifeUpdate(PlayerId, _playerMana, InstanceCombatPoe2.ManaPool);
    }

    // C→S 0x70: the flask spends a use's charges (0xde with the flask again) and its recovery starts; a flask without
    // the charges, a dead player or an unknown item change nothing.
    private IReadOnlyList<byte[]> UseFlask(InstanceFlasksPoe2.UseFlask use, double now)
    {
        if (use.InventoryId != _flasks.InventoryId || _flasks.Find(use.ItemId) is not { } entry || _playerLife <= 0) return [];
        if (_itemTypesByHash.GetValueOrDefault(entry.Item.TypeHash) is not { Flask: { } flask } type) return [];
        // Wave 95: with the flask's mods and the player's stats (InstanceSessionPoe2.FlaskRules.cs).
        return UseFlaskWithRules(entry, type, flask, now);
    }

    // The recoveries' due amounts since the last tick go into the pools (capped at the maximums): a life update (0x1cf)
    // per pool that moved.
    private IEnumerable<byte[]> FlaskTick(double now)
    {
        // Wave 95: charge generation, the death and stun watch (charges, charms).
        foreach (var m in FlaskRulesTick(now)) yield return m;
        AlwaysDrink(now);
        if (_recoveries.Count == 0) yield break;
        bool life = false, mana = false;
        foreach (var r in _recoveries)
        {
            if (!RecoveryRuns(r) || r.Start is not double start) continue;
            foreach (var m in ShowFlaskEffect(r, now)) yield return m;
            int due = (int)Math.Min(r.Amount, Math.Max(0, r.Amount * (now - start) / r.Seconds));
            int give = due - r.Applied;
            if (give <= 0) continue;
            r.Applied = due;
            foreach (var m in FlaskHealsAllies(r.Pool, give, r.ToMinions, now)) yield return m;
            if (r.Queues && due >= r.Amount) _recoveryQueueFree[r.Pool] = start + r.Seconds;
            int before = r.Pool == InstanceCombatPoe2.LifePool ? _playerLife : _playerMana;
            if (r.ToWard) { foreach (var m in RecoverWard(give, now, "flask")) yield return m; continue; }
            if (r.Pool == InstanceCombatPoe2.LifePool && _playerLife > 0 && !LifeHeld && LifeRoom(FlaskLifeOverflows) is var room && _playerLife < room)
                life |= FillLife(give, room) > 0;
            else if (r.Pool == InstanceCombatPoe2.ManaPool && !OnlyRegeneratesMana && _siphon is null && _playerMana < _maximumMana * 3 / 2 && _recoveries.Any(o => o.Overflows && o.Start is not null))
            {
                _playerMana = Math.Min(_maximumMana * 3 / 2, _playerMana + give);
                (_manaOverflows, mana) = (_playerMana > _maximumMana, true);
            }
            else if (r.Pool == InstanceCombatPoe2.ManaPool && _playerMana < _maximumMana && !OnlyRegeneratesMana && _siphon is null)
                (_playerMana, mana) = (Math.Min(_maximumMana, _playerMana + give), true);
            bool isLife = r.Pool == InstanceCombatPoe2.LifePool;
            foreach (var m in FlaskAlsoRecovers(r.Pool, give, CombatStatsLocked(now))) yield return m;
            if (isLife) foreach (var m in RecoverWard(give * S(CombatStatsLocked(now), "life_recovery_from_flasks_also_recovers_ward_%") / 100.0, now, "flask")) yield return m;
            if (isLife) foreach (var m in FlaskLifeToShield(give, now)) yield return m;
            int after = isLife ? _playerLife : _playerMana;
            measure?.Emit("pool", now, PlayerId, PlayerId, new { pool = isLife ? "life" : "mana", cause = "flask", before, after,
                maximum = isLife ? _maximumLife : _maximumMana, due = give, cap_loss = isLife && _playerLife <= 0 ? (int?)null : give - (after - before) }, parent: r.Trace);
        }
        var were = _recoveries.ToList();
        _recoveries.RemoveAll(r => r.Applied >= r.Amount || _playerLife <= 0);
        EndFullRecoveries(now);   // wave 95: at full life (mana) the flask's effect ends
        foreach (var r in were.Except(_recoveries))
            foreach (var m in WardWhenFlaskEnds(r, now).Concat(LifeFlaskEnded(r, now)).Concat(ManaFlaskEnded(r, now))) yield return m;
        foreach (var m in FlaskChangesWindow()) yield return m;
        if (life) yield return InstanceCombatPoe2.LifeUpdate(PlayerId, _playerLife);
        if (mana) yield return InstanceCombatPoe2.LifeUpdate(PlayerId, _playerMana, InstanceCombatPoe2.ManaPool);
    }

    // Resurrecting refills the flasks and the mana, as a town visit does.
    private IEnumerable<byte[]> RefillFlasks()
    {
        _playerMana = _maximumMana;
        _recoveries.Clear();
        return RefillFlaskCharges();
    }

    // Every flask not full back to its most charges (0xde per flask refilled).
    private IEnumerable<byte[]> RefillFlaskCharges()
    {
        foreach (var entry in _flasks.Items.ToList())
        {
            if (_itemTypesByHash.GetValueOrDefault(entry.Item.TypeHash) is not { Flask: { } flask } type) continue;
            int max = FlaskMaxCharges(entry.Item, type, flask);   // with its mods (wave 95)
            if (entry.Item.Charges >= max) continue;
            if (_flasks.Replace(entry.Id, entry.Item with { Charges = max }) is { } change) yield return change;
        }
    }

    /// <summary>The flask bar's first charm cell (Inventories row 11 "Flask1": the life flask at x 0, the mana flask at
    /// x 1, charms from x 2).</summary>
    public const int FirstCharmSlot = 2;

    // ---- The flask bar as a move target (wave 92) --------------------------------------------------------------------

    // The flask bar as an inventory the player moves items into and out of.
    private Poe2Inventory? FlaskBarOf(uint id) => id == _flasks.InventoryId ? _flasks : null;

    /// <summary>The most charm cells the client draws: it cuts virtual_num_charm_slots at 6 (0x142798440, the panels
    /// 0x14048b4e2 and 0x140a2dd3e) and its flask bar is 8 wide.</summary>
    public const int MaximumCharmSlots = 6;

    /// <summary>The open charm cells, by the client's own rules: a belt gives its local_charm_slots, 1 without the stat,
    /// and its local_additional_charm_slots (0x142b9dd30); to it num_charm_slots and, from 100 tribute on,
    /// num_charm_slots_+_if_you_have_at_least_100_tribute (0x142798440) of the worn items, passives and quests.</summary>
    private int CharmSlots()
    {
        int slots = 0, tribute = 0, withTribute = 0;
        void Count(string id, int value)
        {
            if (id == "num_charm_slots") slots += value;
            else if (id == "tribute") tribute += value;
            else if (id == "num_charm_slots_+_if_you_have_at_least_100_tribute") withTribute += value;
        }
        foreach (byte row in ActiveRows)
            foreach (var worn in Equipment[row].Items)
                if (_itemTypesByHash.GetValueOrDefault(worn.Item.TypeHash) is { } t)
                {
                    var stats = Poe2ItemProperties.Stats(worn.Item, t, _modTable, Poe2Uniques.Current, _itemTypesByHash).ToList();
                    if (stats.Count == 0)
                        stats = [.. (t.Implicits ?? []).SelectMany(m => m.Stats.Select(s => (s.Id, s.Max)))];
                    foreach (var (id, value) in stats) Count(id, value);
                    if (t.ClassName != "Belt") continue;
                    int local = stats.Where(s => s.Id == "local_charm_slots").Sum(s => s.Value);
                    slots += (local != 0 ? local : 1) + stats.Where(s => s.Id == "local_additional_charm_slots").Sum(s => s.Value);
                }
        foreach (var (id, _, value) in PassiveModifiers().Concat(_quests.RewardStats(_questFlags))) Count(id, value);
        if (tribute >= 100) slots += withTribute;
        return Math.Clamp(slots, 0, MaximumCharmSlots);
    }

    // The slots as the stat the client's flask bar unlocks its charm cells with: a virtual one, so the total is sent.
    private IEnumerable<(string Id, uint Key, int Value)> CharmSlotModifier() =>
        CharmSlots() is > 0 and var slots ? [("virtual_num_charm_slots", Poe2CharacterStats.CharmSlots, slots)] : [];

    // An item as it leaves an inventory for another: off the flask bar it has no charges (KeywordPopups row 132 Flask:
    // "Flasks can only hold charges while in a Flask slot"; ClientStrings 885 and 886 say it of flasks and charms).
    private Item OffFlaskBar(Poe2Inventory from, Poe2Inventory.Entry entry)
    {
        if (from != _flasks) return entry.Item.Original ?? entry.Item;   // gloves worn as Fists of Stone are themselves again
        _flaskChargeFraction.Remove((entry.X, entry.Y));
        return entry.Item with { Charges = 0 };
    }

    // What the flask bar takes at a cell: a life flask at x 0, a mana flask at x 1, a charm at the open charm cells; row 0.
    internal bool FlaskBarAccepts(Poe2Items.ItemType? type, uint x, uint y)
    {
        if (type?.Flask is not { } f || y != 0) return false;
        return f.Type switch
        {
            1 => x == 0 || x == 1 && EitherFlaskSlot,
            2 => x == 1 || x == 0 && EitherFlaskSlot,
            Poe2Items.CharmFlaskType => x >= FirstCharmSlot && x < FirstCharmSlot + CharmSlots(),
            _ => false,
        };
    }
}
