using System.Globalization;
using System.Reflection;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The steps that bring about what a skill waits for: a state on a target, a blow on the player, spent mana, a filled count, fixed dice.
/// Each goes through the call the same thing makes in play, so what follows from it is the rules' own.</summary>
internal sealed partial class SceneSetupPoe2
{
    // Null: no step of this file.
    private Answer? DoState(string what, string[] args, double now, List<byte[]> sent)
    {
        string Arg(int i) => i < args.Length ? args[i].Trim() : "";
        int Number(int i) => int.Parse(Arg(i), NumberStyles.Integer, CultureInfo.InvariantCulture);
        switch (what)
        {
            case "ward":      // Runic Ward that does not run dry, for a character that has none
                it._playerWard = Plenty;
                return new(true, what);
            case "free":      // skills cost no mana, and no Runic Ward either
                it._playerWard = Plenty;
                return Do("mana", ["on"], now, sent);
            case "afflict": return Afflict(Arg(0), args.Length > 1 ? Number(1) : 1, now, sent);
            case "hurt": return Hurt(Arg(0), Arg(1), Arg(2), now, sent, Enum.TryParse(Arg(1), ignoreCase: true, out Poe2DamageType type) ? type : null);
            case "fill": return Fill(Arg(0), Arg(1), now, sent);
            case "spend": return Spend(Arg(0), Arg(1), now, sent);
            case "stance": return Stance(Arg(0), now, sent);
            case "charge": return ChargeBlades(now, sent);
            case "shades": return ShadesKill(now, sent);
            case "block": return Block(args.Length > 0 ? Number(0) : 1, now, sent);
            case "step": return Step(Number(0), Number(1), now);
            case "buildup": return Buildup(Arg(0), Arg(1), Arg(2), now);
            case "poison-plant": return Poison(Number(0), Number(1), Number(2), now);
            case "use": return Use(Arg(0), Arg(1), Arg(2), now, sent);
            case "dice": return Dice(Arg(0), Arg(1));
            case "quality": return Quality((byte)Number(0), Number(1), now, sent);
            case "altquality": return OtherQuality(Arg(0));
            default: return null;
        }
    }

    // Chances never or surely come, or by a seed; the numbers of a range are its least, middle or most, or by a seed.
    private Answer Dice(string chance, string range)
    {
        int seed = 0;
        foreach (var p in CaseRandoms) p.SetValue(it, CaseDice.Made(chance, range, seed += 10));
        it._random = CaseDice.Made(chance, range, seed + 10)!;
        return new(true, $"chances {chance}, ranges {range}");
    }

    private Answer Quality(byte slot, int quality, double now, List<byte[]> sent)
    {
        // The quality is the gem item's; a gem that is saved without its item has an entry of the list for it.
        var whole = it.SavedGems.Where(g => g.Slot != slot || g.Socket != Poe2Gems.QualitySocket)
            .Select(g => g.Slot == slot && g.Socket is null && g.Item is { } item ? g with { Item = item with { Craft = (item.Craft ?? new()) with { Quality = (byte)quality } } } : g).ToList();
        if (quality > 0 && whole.First(g => g.Slot == slot && g.Socket is null) is { Item: null } bare) whole.Add(new(bare.TypeHash, quality, slot, Poe2Gems.QualitySocket));
        SetGems(Poe2SavedGems.ToRows(it._gemTable, whole, out _), whole, now, sent);
        return new(true, $"{it._gems[slot].Gem.Name} quality {quality}");
    }

    private static readonly Poe2GemsChanged Changed = new();

    // The gems of this effect have their other quality, those that "gems" gives from now on.
    private Answer OtherQuality(string effect)
    {
        it._gemTable = Changed.With(it._gemTable, it._gemTable.ReadFrom, new HashSet<string>(), new HashSet<string> { effect }, otherQuality: true);
        return new(true, $"the other quality for {effect}");
    }

    // The living monsters nearest to the player.
    private List<int> Nearest(int count, double now)
    {
        var player = it.Walk.Cell(now);
        return [.. Enumerable.Range(0, it._monsters.Count).Where(i => it.MonsterTargetable(i, now)).OrderBy(i => InstanceSessionPoe2.Distance(it.MonsterCell(i, now), player)).Take(count)];
    }

    // A share "N%" of a whole, or a plain number; null: neither.
    private static int? Amount(string text, int whole)
    {
        bool share = text.EndsWith('%');
        if (!int.TryParse(share ? text[..^1] : text, NumberStyles.None, CultureInfo.InvariantCulture, out int n) || n < 1 || share && n > 100) return null;
        return share ? Math.Max(1, (int)((long)whole * n / 100)) : n;
    }

    /// <summary>The states "afflict" lays.</summary>
    internal static readonly IReadOnlyList<string> StateNames =
        ["frozen", "ignited", "shocked", "chilled", "electrocuted", "poisoned", "bleeding", "pinned", "stunned", "armour_broken", "blinded", "maimed", "dazed", "parried", "withered", "exposed"];

    // The nearest living monsters get a state, as from a hit of the player's with a sure chance for it. The ones that go by a hit's size
    // (an ignite, a poison, a bleeding) are those of a hit of one point: they are there, and add next to nothing to what is measured.
    private Answer Afflict(string state, int count, double now, List<byte[]> sent)
    {
        if (!StateNames.Contains(state)) return Fail($"afflict <{string.Join('|', StateNames)}> [<how many>]");
        var on = Nearest(count, now);
        if (on.Count == 0) return Fail("afflict: no living monster here (targets)");
        var took = new List<uint>();
        foreach (int i in on)
        {
            if (state == "armour_broken" && it.MonsterArmour(i, now) <= 0 && !it.MonsterArmourFullyBroken(i, now)) return Fail($"afflict: monster {it.MonsterId(i)} has no armour (targets …,armour)");
            sent.AddRange(it.AsPlayer(() => StateOf(state, i, now).ToList()));
            if (HasState(state, i, now)) took.Add(it.MonsterId(i));
        }
        return took.Count == on.Count ? new(true, $"{took.Count} {state}: {string.Join(", ", took)}", took)
            : Fail($"afflict: only {took.Count} of {on.Count} are {state} (consumed a moment ago, or their kind cannot be)");
    }

    private IEnumerable<byte[]> StateOf(string state, int i, double now, int wound = SmallWound)
    {
        IEnumerable<byte[]> OfHit(Poe2DamageType type, int amount, params string[] flags) => it.ApplyHitAilments(0, _ => 0, flags.Contains, new SkillModifiers(), i, [(type, amount)], now, attack: false);
        switch (state)
        {
            case "frozen": return it.FreezeNow(i, 0, now);
            case "ignited": return OfHit(Poe2DamageType.Fire, wound, "always_ignite");
            case "shocked": return it.ShockWith(i, 0.2, 60, 0, now);
            // As large as the monster's threshold: the greatest chill there is, and by the flag no build-up of a freeze.
            case "chilled": return OfHit(Poe2DamageType.Cold, (int)Math.Clamp(it.MonsterAilmentThreshold(i), 1, int.MaxValue / 4), "never_freeze");
            case "electrocuted": return it.Electrocute(i, now);
            case "poisoned": return OfHit(Poe2DamageType.Physical, wound, "global_poison_on_hit", "cannot_cause_bleeding");
            case "bleeding": return OfHit(Poe2DamageType.Physical, wound, "global_bleed_on_hit");
            case "pinned": return it.PinNow(i, 0, Poe2AilmentConstants.PinSeconds * it.Longer("pin_duration_+%"), new InstanceSessionPoe2.Pinning(0, 0, 0, 0), now);
            // Its bar filled at one blow, as a hit that is large enough does.
            case "stunned": return it.PoiseOf(i).Hit(1, it.MonsterBarThreshold(i), it._monsters[i].Object.Rarity, 0, () => 1, now, canLightStun: false, fills: 1) == StunPoe2.Outcome.Heavy
                ? it.HoldStunned(i, StunPoe2.Outcome.Heavy, now) : [];
            case "armour_broken": return it.MonsterArmourFullyBroken(i, now) ? [] : it.BreakArmour(0, i, it.MonsterArmour(i, now), now, fully: true);
            case "blinded": return it.BlindMonster(i, now);
            case "maimed": return it.MaimFor(i, 0, InstanceSessionPoe2.MaimSeconds, now);
            case "dazed": return it.DazeMonster(i, now);
            case "parried": return it.ParryMonster(i, now);
            case "withered": return it.Wither(i, InstanceSessionPoe2.MinionWitherSeconds, 0, now);
            default: return it.ExposeMonster(i, InstanceSessionPoe2.ExposureSeconds, now);
        }
    }

    // The smallest wound whose poison and bleeding the server keeps.
    private const int SmallWound = 1;

    private bool HasState(string state, int i, double now) => state switch
    {
        "frozen" => it.IsMonsterFrozen(i, now),
        "ignited" => it.MonsterIgnited(i, now),
        "shocked" => now < it.SpellAilmentOf(i).ShockUntil,
        "chilled" => now < it.SpellAilmentOf(i).ChillUntil,
        "electrocuted" => it.MonsterElectrocuted(i, now),
        "poisoned" => it.Poisoned(it.MonsterId(i), now),
        "bleeding" => it.HasBuff(it.MonsterId(i), "bleeding", now),
        "pinned" => it.PinOf(i, now) is not null,
        "stunned" => it.PoiseOf(i).HeavyStunned(now),
        "armour_broken" => it.MonsterArmourFullyBroken(i, now),
        "blinded" => it.MonsterBlinded(i, now),
        "maimed" => it.Maimed(i, now),
        "dazed" => it.HasBuff(it.MonsterId(i), InstanceSessionPoe2.DazeBuff, now),
        "parried" => it.MonsterParried(i, now),
        "withered" => it.MonsterWithered(i, now) > 0,
        _ => it._exposed.Any(e => e.Key.Monster == i && now < e.Value.Until),
    };

    // A blow of the nearest living monster on the player, by the way of every monster's blow (DamagePlayer): her raised shield blocks it, a
    // parry parries it, armour, energy shield and what waits for a hit work; her chances (evasion, block, deflection) do not come into it
    // unless she is blocking, parrying or baiting (Duplicity). A share is of her maximum life and energy shield. "to": her life falls to that share, as from
    // burning ground: no hit.
    private Answer Hurt(string what, string share, string whose, double now, List<byte[]> sent, Poe2DamageType? type = null)
    {
        if (it._playerLife <= 0) return Fail("hurt: the player is dead (heal first)");
        if (it.InScene(now) || it.CannotBeDamaged) return Fail("hurt: nothing hurts the player now");
        bool to = what == "to";
        if (Amount(to ? share : what, to ? it._maximumLife : it._maximumLife + it._maximumEnergyShield) is not { } amount || to && !share.EndsWith('%'))
            return Fail("hurt <damage|N%> [physical|fire|cold|lightning|chaos] [by #<object id>] | hurt to <N%>");
        bool kept = it._playerLife > it._maximumLife;       // "life on": lifted for the blow alone
        if (kept) it._playerLife = it._maximumLife;
        var (life, shield) = (it._playerLife, it._playerEnergyShield);
        try
        {
            if (to)
            {
                if (it._playerLife > amount) sent.AddRange(it.GroundDamagePlayer(it._playerLife - amount, now, pastShield: true));
                return it._playerLife <= amount ? new(true, $"life {life} to {it._playerLife} of {it._maximumLife}") : Fail($"hurt: life {life} to {it._playerLife}: something of hers holds it");
            }
            // "by #<object id>": that monster's blow.
            if ((share == "by" ? Chosen(whose, now) : Nearest(1, now)) is not [var monster]) return Fail("hurt: no living monster here (targets)");
            var (from, player) = (it.MonsterCell(monster, now), it.Walk.Cell(now));
            var blow = new Poe2Monsters.Attack(amount, amount, 1000, 7, 0, 0)
            {
                HitProfile = type is { } only ? new(null, new Dictionary<Poe2DamageType, int> { [only] = 100 }, new Dictionary<string, int>()) : null,
            };
            bool guards = it.Parrying || it._bait is not null || it.ShieldUp(now);
            sent.AddRange(it.MeleeHitOnPlayer(monster, from, player, it.DamagePlayer(blow, now, monster, avoidable: guards)).ToList());
            sent.AddRange(it.StrikeBack(monster, now).ToList());      // her Thorns and Arctic Armour answer it
            return new(true, $"{it.LastDefence}: life {life} to {it._playerLife}, energy shield {shield} to {it._playerEnergyShield}, by monster {it.MonsterId(monster)}",
                new { outcome = it.LastDefence.ToString(), life = life - it._playerLife, energyShield = shield - it._playerEnergyShield, stunBuildup = it.OwnStunBuildup(now), dead = it._playerLife <= 0 });
        }
        finally { if (kept) it._playerLife = Plenty; }
    }

    // Mana paid as a skill's cost is, of no skill, whether or not the switch "mana" makes the skills free.
    private Answer Spend(string what, string share, double now, List<byte[]> sent)
    {
        if (what == "bolts") return SpendBolts();
        bool to = what == "to";
        if (Amount(to ? share : what, it._maximumMana) is not { } amount || to && !share.EndsWith('%')) return Fail("spend <mana|N%> | spend to <N%> | spend bolts");
        int before = it._playerMana, cost = to ? before - amount : amount;
        if (cost > before) return Fail($"spend: she has {before} Mana");
        if (cost > 0)
        {
            if (!it.SpendPools(0, out var paid, new Poe2Gems.Combat(0, 0, [], Mana: cost))) return Fail("spend: she cannot pay it");
            sent.AddRange(paid);
        }
        it.LowManaTick(now);
        return new(true, $"mana {before} to {it._playerMana} of {it._maximumMana}");
    }

    // Every clip empty, as after its last shot; what is loading goes on.
    private Answer SpendBolts()
    {
        int before = it._bolts.Values.Sum();
        foreach (uint ammo in it._bolts.Keys.ToList()) { it._bolts[ammo] = 0; it.TellBolts(ammo); }
        return before > 0 ? new(true, $"{before} bolts gone") : Fail("spend bolts: none is loaded");
    }

    // The player stands in this stance as if the key of its gem were held, with what earns it; it goes with the next use that leaves it.
    private Answer Stance(string name, double now, List<byte[]> sent)
    {
        if (name is not ("ready" or "blood" or "sand" or "both" or "none")) return Fail("stance <ready|blood|sand|both|none>");
        sent.AddRange(it.DropStance(now));
        if (name == "none") return new(true, "out of the stance");
        if (!InstanceSkillsPoe2.UsesSwordStance(it.HandTypes(it._weaponSet))) return Fail("stance: no sword is worn");
        bool blood = name is "blood" or "both", sand = name is "sand" or "both";
        it._stance = new(0, 0, 0, blood, sand);
        sent.AddRange(it.ShowBuff(it.PlayerId, it._stance.Buff, double.PositiveInfinity, now, 0));
        sent.AddRange(it.ChampionsOfStance(blood, sand, now));
        return new(true, $"in {it._stance.Buff}");
    }

    // Every standing blade holds a charge, as after a hit that chains lightning.
    private Answer ChargeBlades(double now, List<byte[]> sent)
    {
        if (it._blades.Count == 0) return Fail("charge blades: no blade stands here");
        foreach (var b in it._blades) sent.AddRange(it.ChargeBlade(b, now));
        return new(true, $"{it._blades.Count} blades are charged");
    }

    private Answer ShadesKill(double now, List<byte[]> sent)
    {
        var shades = it.StandingShades().ToList();
        if (shades.Count == 0) return Fail("shades kill: no Shade stands here");
        foreach (var m in shades)
        {
            m.Life = 0;
            if (it._minions.IndexOf(m) is >= 0 and var k) sent.AddRange(it.Unsummon(k, now));
        }
        return new(true, $"{shades.Count} shades died");
    }

    // The player blocks a blow of the nearest monster that would have done nothing.
    private Answer Block(int times, double now, List<byte[]> sent)
    {
        if (Nearest(1, now) is not [var i]) return Fail("block: no living monster is near");
        for (int k = 0; k < times; k++) sent.AddRange(it.Blocked(i, 0, now));
        return new(true, $"{times} blows blocked");
    }

    // The nearest living monster steps onto this cell.
    private Answer Step(int x, int y, double now)
    {
        if (Nearest(1, now) is not [var i]) return Fail("step: no living monster is near");
        it.Shove(i, (x, y), now, 0.1);
        return new(true, $"monster {it.MonsterId(i)} steps to ({x}, {y})");
    }

    private static bool CountOf(string text, out int count) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out count) && count >= 1;

    // Null: not one of these (Fill goes on).
    private Answer? FillSome(string what, string count, double now, List<byte[]> sent)
    {
        bool some = CountOf(count, out int n);
        if (count.Length > 0 && !some) return Fail("fill: the count is 1 or more");
        switch (what)
        {
            case "rage" when some:
                sent.AddRange(it.GainRage(n, now));
                return new(true, $"{it._rage} Rage");
            case "darkness" when some:
                sent.AddRange(it.GainDarkness(n, now));
                return it._darkness > 0 ? new(true, FormattableString.Invariant($"{it._darkness:0} Darkness")) : Fail("fill darkness: nothing of the character's has to do with Darkness");
            case "glory" when some:
            {
                var full = it.FillGlory(now);
                foreach (var (effect, required) in full) it._glory[effect] = new() { Amount = Math.Min(n, required), At = now };
                sent.AddRange(it.GloryTick(now));
                return full.Count > 0 ? new(true, $"Glory {n} of {string.Join(", ", full.Select(s => $"{s.Effect} {s.Required}"))}") : Fail("fill glory: no skill of the character needs Glory");
            }
            case "combo" when some:
            {
                var needs = (it._player.Skills ?? []).Select(s => s.Id).Distinct().Where(id => it.ComboMost(id) > 0).ToList();
                foreach (uint id in needs)
                {
                    double seconds = InstanceSessionPoe2.ComboDecayMs(it.GemModifiers(id), it.PassiveStatBag()) / 1000.0;
                    int has = Math.Min(n, it.ComboMost(id));
                    it._combo[id] = (has, now + seconds);
                    if (it.ComboTracker(id) is { } tracker) sent.AddRange(it.ApplyBuff(it.PlayerId, tracker, seconds, now, id, stacks: has));
                }
                return needs.Count > 0 ? new(true, $"Combo {n} for {needs.Count} skills") : Fail("fill combo: no skill of the character needs Combo");
            }
            case "seals":
            {
                var told = new List<string>();
                foreach (uint id in it._gems.Keys.Select(slot => InstanceGemsPoe2.GemSkillId(slot)).ToList())
                {
                    var (most, interval) = it.SealsOf(id);
                    if (most <= 0) continue;
                    if (!it._seals.TryGetValue(id, out var state)) it._seals[id] = state = new();
                    (state.Count, state.Next) = (some ? Math.Min(n, most) : most, now + interval / 1000.0);
                    sent.AddRange(it.ShowSeals(id, state));
                    told.Add($"{state.Count} of {most}");
                }
                return told.Count > 0 ? new(true, $"Seals {string.Join(", ", told)}") : Fail("fill seals: no skill of the character has Seals");
            }
            case "fuel":
            {
                var skills = it.FuelSkills().ToArray();
                if (skills.Length == 0) return Fail("fill fuel: no skill of the character holds fuel");
                foreach (uint id in skills) it._fuel[id] = some ? Math.Min(n, it.FuelOf(id)!.Value.Maximum) : it.FuelOf(id)!.Value.Maximum;
                if (it._fuelHolderSent) sent.Add(it.FuelMessage(skills));
                return new(true, $"fuel {string.Join(", ", skills.Select(id => (int)it._fuel[id]))}");
            }
            case "fury":
            {
                int most = it.StatsWhileOn(InstanceSessionPoe2.SavageFury)?.GetValueOrDefault("wild_beast_maximum_energy") ?? 0;
                if (most <= 0) return Fail("fill fury: Savage Fury is not on");
                it._fury = some ? Math.Min(n, most) : most;
                sent.AddRange(it.ApplyBuff(it.PlayerId, InstanceSessionPoe2.FuryBuff, double.PositiveInfinity, now, stacks: it._fury, inPlace: true));
                return new(true, $"{it._fury} Fury of {most}");
            }
            case "energy":
            {
                // As much as the count, at most what the gem holds; one that triggers by itself when it is full does so.
                var told = new List<string>();
                foreach (uint skill in it._activePersistent.Values.Select(a => a.SkillId).ToList())
                {
                    if (it.GemOf(skill)?.Gem.Effect.Is("Meta") != true) continue;
                    var stats = it.SkillStatBag(skill);
                    long most = it.MostEnergy(skill, it.TriggeredSpells(skill), stats);
                    if (most <= 0) continue;
                    it._energy[skill] = (it.GemOf(skill)!.Value.Gem.Hash, 0);
                    double wanted = some ? Math.Min(most, n * 100.0) : most;
                    if (wanted < most) it._energy[skill] = (it.GemOf(skill)!.Value.Gem.Hash, wanted);
                    else it.AddEnergy(skill, stats, most * 100.0, -1, now);
                    told.Add(FormattableString.Invariant($"{it.EnergyOf(skill):0.##} of {most / 100.0:0.##}"));
                }
                return told.Count > 0 ? new(true, $"Energy {string.Join(", ", told)}") : Fail("fill energy: no Meta gem is on that gathers Energy for a spell in it");
            }
            case "heat":
            {
                var bolts = it._gems.Values.Select(g => (g.Gem, Combat: g.Gem.At(g.Level)?.Combat)).ToList();
                foreach (var (gem, combat) in bolts)
                    for (int k = 0; k < (some ? n : 100); k++) it.HeatUp(gem, combat, now);
                return it.Heat(now) > 0 ? new(true, $"{it.Heat(now)} Heat") : Fail("fill heat: no bolt of the character heats the crossbow");
            }
            case "plague":
                if (it.PlagueMost <= 0) return Fail("fill plague: Plague Bearer is not on");
                it._plague = some ? Math.Min(n, it.PlagueMost) : it.PlagueMost;
                sent.AddRange(it.PlagueBearerTick(now));
                return new(true, $"{it.PlagueStored} of {it.PlagueMost} stored by Plague Bearer");
            case "iron_ward":
                if (it.IronWardMost <= 0) return Fail("fill iron_ward: Iron Ward is not on");
                it._ironWard = some ? Math.Min(n, it.IronWardMost) : it.IronWardMost;
                sent.AddRange(it.IronWardTick(now));
                return new(true, $"{it.IronWardStored} of {it.IronWardMost} stored by Iron Ward");
            case "affinity_fire" or "affinity_cold" or "affinity_lightning":
            {
                if (it.StatsWhileOn(InstanceSessionPoe2.TrinityEffect) is null) return Fail("fill affinity: Trinity is not on");
                int k = Array.IndexOf(InstanceSessionPoe2.AffinityTypes, Enum.Parse<DamageType>(what["affinity_".Length..], ignoreCase: true));
                (it._affinity[k], it._affinityGained[k]) = (some ? Math.Min(n, InstanceSessionPoe2.MaximumAffinity) : InstanceSessionPoe2.MaximumAffinity, now);
                sent.AddRange(it.TrinityTick(now));
                return new(true, $"Affinity {string.Join(", ", InstanceSessionPoe2.AffinityTypes.Zip(it._affinity, (t, a) => $"{t} {(int)a}"))}");
            }
            case "puppet_master":
                sent.AddRange(it.GainPuppets(100 * (some ? n : 1), now));
                return it.PuppetsNow(now) > 0 ? new(true, $"{it.PuppetsNow(now)} Puppet Master") : Fail("fill puppet_master: she can have none");
            default: return null;
        }
    }

    /// <summary>The bars of a target that "buildup" fills in part.</summary>
    internal static readonly IReadOnlyList<string> Bars = ["stun", "freeze", "electrocute", "pin"];

    private Answer Buildup(string bar, string share, string which, double now)
    {
        if (!Bars.Contains(bar) || share != "primed" && share != "0%" && (!share.EndsWith('%') || Amount(share, 100) is null or 100))
            return Fail($"buildup <{string.Join('|', Bars)}> <0% to 99%|primed> [<how many>|#<object id>]");
        if (!it.StunBar) return Fail("buildup: the bars are off (Game_POE2_STUN_BAR)");
        if (Chosen(which, now) is not { Count: > 0 } on) return Fail("buildup: no such living monster");
        foreach (int i in on)
        {
            double part = share == "primed" ? StunPoe2.PrimedShare(it._monsters[i].Object.Rarity) : share == "0%" ? 0 : Amount(share, 100)!.Value / 100.0;
            if (bar == "stun") (it.PoiseOf(i).Buildup, it.PoiseOf(i).LastHit) = (part * it.MonsterStunThreshold(i), now);
            else
            {
                var bars = bar switch { "freeze" => it._freezeBars, "electrocute" => it._electrocuteBars, _ => it._pinBars };
                bars[i] = new InstanceSessionPoe2.Bar { Value = part * (bar == "pin" ? it.PinThreshold(i) : it.MonsterBarThreshold(i)), LastHit = now };
            }
        }
        return new(true, $"{bar} {share}: {string.Join(", ", on.Select(it.MonsterId))}; the client's own bar does not know of it");
    }

    // "" or a number: so many of the nearest; "all"; "#<object id>": that one.
    private List<int> Chosen(string which, double now) =>
        which.StartsWith('#') ? uint.TryParse(which[1..], NumberStyles.None, CultureInfo.InvariantCulture, out uint id) && it.MonsterSlot(id) is { } i && it.MonsterTargetable(i, now) ? [i] : []
        : which == "all" ? Nearest(40, now)
        : Nearest(which.Length == 0 ? 1 : CountOf(which, out int n) ? n : throw new ArgumentException("how many: a number, all, or #<object id>"), now);

    // What a skill needs before it can be used, without the fight that gives it: charges (to the character's maximum and for their
    // usual time), the Glory of every skill, the Combo of every skill that needs one.
    private Answer Fill(string what, string count, double now, List<byte[]> sent)
    {
        if (FillSome(what.ToLowerInvariant(), count, now, sent) is { } some) return some;
        if (what.Equals("glory", StringComparison.OrdinalIgnoreCase))
        {
            // Told at once: a use right after it would else be spent before the client heard of the Glory at all.
            var full = it.FillGlory(now).Select(s => $"{s.Effect} {s.Required}").ToList();
            sent.AddRange(it.GloryTick(now));
            return full.Count > 0 ? new(true, $"Glory: {string.Join(", ", full)}") : Fail("fill glory: no skill of the character needs Glory");
        }
        if (what.Equals("rage", StringComparison.OrdinalIgnoreCase))
        {
            sent.AddRange(it.GainRage(it.MaximumRage, now));
            return new(true, $"{it._rage} Rage");
        }
        if (what.Equals("darkness", StringComparison.OrdinalIgnoreCase))
        {
            sent.AddRange(it.GainDarkness(it.MaximumDarknessLocked(), now));
            return it._darkness > 0 ? new(true, FormattableString.Invariant($"{it._darkness:0} Darkness")) : Fail("fill darkness: nothing of the character's has to do with Darkness");
        }
        if (what.Equals("combo", StringComparison.OrdinalIgnoreCase))
        {
            var needs = (it._player.Skills ?? []).Select(s => s.Id).Distinct().Where(id => it.ComboMost(id) > 0).ToList();
            foreach (uint id in needs)
            {
                double seconds = InstanceSessionPoe2.ComboDecayMs(it.GemModifiers(id), it.PassiveStatBag()) / 1000.0;
                it._combo[id] = (it.ComboMost(id), now + seconds);
                if (it.ComboTracker(id) is { } tracker) sent.AddRange(it.ApplyBuff(it.PlayerId, tracker, seconds, now, id, stacks: it.ComboMost(id)));
            }
            return needs.Count > 0 ? new(true, $"Combo of {needs.Count} skill{(needs.Count == 1 ? "" : "s")} full") : Fail("fill combo: no skill of the character needs Combo");
        }
        const string Infused = "infusion_";
        if (what.StartsWith(Infused, StringComparison.OrdinalIgnoreCase))
        {
            if (!Enum.TryParse(what[Infused.Length..], ignoreCase: true, out InfusionPoe2 infusion) || !Enum.IsDefined(infusion) || int.TryParse(what[Infused.Length..], out _))
                return Fail("fill infusion_<cold|fire|lightning|chaos|verisium> [<count>]");
            int more = 1;
            if (count.Length > 0 && (!int.TryParse(count, NumberStyles.None, CultureInfo.InvariantCulture, out more) || more < 1)) return Fail("fill: the count is 1 or more");
            sent.AddRange(it.GainInfusion(infusion, more, now));
            return it._infusions[(int)infusion] > 0 ? new(true, $"{it._infusions[(int)infusion]} {infusion} Infusions") : Fail($"fill: she can have no {infusion} Infusion");
        }
        if (!Enum.TryParse(what, ignoreCase: true, out ChargeTypePoe2 type) || !Enum.IsDefined(type) || int.TryParse(what, out _))
            return Fail("fill <endurance|frenzy|power> [<count>] | fill infusion_<type> [<count>] | fill glory | fill combo | fill rage | fill darkness");
        int amount = 3;
        if (count.Length > 0 && (!int.TryParse(count, NumberStyles.None, CultureInfo.InvariantCulture, out amount) || amount < 1)) return Fail("fill: the count is 1 or more");
        sent.AddRange(it.GainChargesNow(type, amount, now));
        return new(true, $"{it._charges.Count(type, now)} {type} Charges");
    }

    // "poison-plant <x> <y> <damage a second>": a poison of that strength on the pustules and plants that stand there.
    private Answer Poison(int x, int y, int perSecond, double now)
    {
        var there = it._pustules.Concat<InstanceSessionPoe2.Poisonable>(it._vinePlants).Where(p => InstanceSessionPoe2.Distance(p.Cell, (x, y)) <= InstanceSessionPoe2.PustuleSize).ToList();
        if (there.Count == 0) return Fail($"poison-plant: no pustule or plant at ({x}, {y})");
        foreach (var p in there) p.Poison(perSecond, double.PositiveInfinity, 1, now);
        return new(true, $"{there.Count} poisoned with {perSecond} a second");
    }

    /// <summary>"use": a quest object whose type has this in its name, as a click in reach would (an obelisk). Of several not yet used the farthest from the given cell,
    /// so that the last is the one there.</summary>
    private Answer Use(string part, string x, string y, double now, List<byte[]> sent)
    {
        (int X, int Y) by = int.TryParse(x, out int cx) && int.TryParse(y, out int cy) ? (cx, cy) : it.Walk.Cell(now);
        int i = Enumerable.Range(0, it._objects.Length).Where(k => part.Length > 0 && it._objects[k].TypePath.Contains(part, StringComparison.OrdinalIgnoreCase) && it._objects[k].TransitionState != 2 && k != it._guardedObelisk && !it.ObeliskFightsAt(k))
            .OrderByDescending(k => InstanceSessionPoe2.Distance((it._objects[k].GridX, it._objects[k].GridY), by)).FirstOrDefault(-1);
        if (i < 0) return new(false, $"no unused object with '{part}' in its name");
        sent.AddRange(it.UseQuestObject(i, now));
        return new(true, $"used {it._objects[i].TypePath} at {it._objects[i].GridX},{it._objects[i].GridY}");
    }

    // What lies on the ground or stands as a wall now: the client's object it is, a ground's radius in tenths of a cell or a crystal's life as
    // what is left. The kinds are named as in the record of a gem test case, which lists them itself (GemFilesPoe2): not in EffectsNow.
    private IEnumerable<object> Grounds(double now)
    {
        object Made(string kind, uint on, (double X, double Y) at, double until, double left, (double X, double Y)? end = null, int? serial = null) => new
        {
            kind, on, x = (int)Math.Round(at.X), y = (int)Math.Round(at.Y), seconds = double.IsInfinity(until) ? (double?)null : Math.Round(until - now, 2), left = (int)Math.Ceiling(left),
            endX = (int?)end?.X, endY = (int?)end?.Y, serial,
        };
        // What skills leave standing in lists of their own, by the names GemFilesPoe2 has for them. "serial": the same thing where it has moved on.
        object Stands(string kind, object thing, (double X, double Y) at, double until, uint on = 0, int left = 1) => new
        {
            kind, on, x = (int)Math.Round(at.X), y = (int)Math.Round(at.Y), seconds = double.IsInfinity(until) ? (double?)null : Math.Round(until - now, 2), left,
            serial = System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(thing),
        };
        const double Stays = double.PositiveInfinity;
        foreach (var o in it._blades.Where(o => o.Until > now)) yield return Stands("buried_blade", o, o.Cell, o.Until);
        foreach (var o in it._suns.Where(o => o.Until > now)) yield return Stands("solar_sun", o, o.Walk.Cell(now), o.Until);
        foreach (var o in it._staticShocks.Where(o => o.Until > now)) yield return Stands("static_shock", o, it.MonsterCell(o.Monster, now), o.Until, it.MonsterId(o.Monster));
        foreach (var o in it._spellOrbs.Where(o => !o.Ended)) yield return Stands("spell_orb", o, o.Centre, Stays);
        foreach (var o in it._flameGates.Where(o => o.Until > now && o.Pieces.Count > 0)) yield return Stands("flame_wall", o, o.Pieces[0].Cell, o.Until);
        foreach (var o in it._fractured.Where(o => o.Until > now)) yield return Stands("mimic", o, it.Walk.Cell(now), o.Until);
        foreach (var o in it._crystals) foreach (var at in o.Cells) yield return Made("haemocrystal", 0, at, Stays, 1);
        foreach (var o in it._sandDisks.Where(o => o.Start <= now && o.Until > now)) yield return Stands("sand_disk", o, o.OnPlayer ? it.Walk.Cell(now) : o.At, o.Until, left: (int)Math.Round(o.Radius(now) * 10));
        foreach (var o in it._arrowRains.Where(o => o.Start <= now)) yield return Stands("arrow_rain", o, o.Centre, Stays);
        foreach (var o in it._pustules) yield return Stands("pustule", o, o.Cell, Stays);
        foreach (var o in it._hazards.Where(o => o.Until > now && o.Skill is InstanceSessionPoe2.CaltropEffect or InstanceSessionPoe2.SupportCaltropEffect or InstanceSessionPoe2.BrambleEffect)) yield return Stands(o.Skill == InstanceSessionPoe2.BrambleEffect ? "bramble" : "caltrops", o, o.At, o.Until);
        foreach (var o in it._whirlwinds.Where(o => o.Until > now)) yield return Stands("whirlwind", o, o.Cell, o.Until);
        foreach (var o in it._spears.Where(o => o.Until > now)) yield return Stands("attached_spear", o, o.Cell, o.Until);
        foreach (var o in it._twisters.Where(o => o.Start <= now && o.Until > now)) yield return Stands("twister", o, (o.X, o.Y), o.Until);
        foreach (var o in it._galeTwisters.Where(o => o.Start <= now && o.Until > now)) yield return Stands("twister", o, o.At(now), o.Until);
        foreach (var g in it._grounds) yield return Made("ground:" + g.Spec.Type, g.ObjectId ?? 0, g.Spec.Centre, g.Ends, Math.Round(g.Radius(now) * 10), serial: g.Serial);
        foreach (var g in it._spellGrounds) yield return Made("spell_ground", g.Pieces.FirstOrDefault(), g.A, g.Until, Math.Round(g.RadiusAt(now) * 10), g.B);
        foreach (var o in it._iceWall.Where(o => now >= o.From)) yield return Made("ice_wall", o.Id, o.Cell, o.Until, o.Left);
        foreach (var o in it._standing.Where(o => !o.Bell && !o.Anvil)) yield return Made(o.Wall ? "wall" : "crystal", o.Id, o.Cell, o.Until, o.Left);
        foreach (var o in it._shieldWall.Where(o => now >= o.From)) yield return Made("shield_wall", o.Id, o.Cell, o.Until, o.Left);
        foreach (var z in it._curseZones) yield return Made("curse_zone", z.Curse.Shown, z.Curse.Centre, z.Curse.Debuff.Until, Math.Round(z.Curse.Radius * 10));
        foreach (var g in it._gasClouds.Where(g => now < g.Until)) yield return Made("toxic_cloud", 0, g.Cell, g.Until, Math.Round(g.Radius(now) * 10));
        foreach (var p in it._pieces) yield return Made("fragment", 0, p.Cell, double.PositiveInfinity, 0);      // lies until it detonates
    }

    // What the character's skills have in the world now: kind, where, on which object, the seconds left (null: until it is
    // taken away) and what is left of its count (a rod's chains, a tornado's arrows, a buff's stacks).
    private List<object> EffectsNow(double now)
    {
        var list = new List<object>();
        void Add(string kind, uint on, (int X, int Y) at, double until, int left, (int X, int Y)? end = null, IReadOnlyList<int>? values = null) => list.Add(new
        {
            kind, on, x = at.X, y = at.Y, seconds = double.IsInfinity(until) ? (double?)null : Math.Round(until - now, 2), left, endX = end?.X, endY = end?.Y, values,
        });
        foreach (var r in it._rods) Add("rod", r.Id, r.Cell, r.Until, r.ChainsLeft);
        if (it._mirage is { } mirage) Add("mirage", mirage.Id, mirage.Cell, mirage.Until, mirage.Shots);
        foreach (var t in it._tornados) Add("tornado", t.Id, t.Cell, t.Until, t.HitsLeft);
        foreach (var storm in it._spellStorms) Add(it.GemOf(storm.SkillId)?.Gem.Effect.Id ?? "storm", 0, storm.Centre(now), double.PositiveInfinity, 0);
        // An orb, a spear in the ground, a bell or a crystal: how many stand at once, and how long.
        foreach (var o in it._spellOrbs) Add(it.GemOf(o.SkillId)?.Gem.Effect.Id ?? "orb", 0, o.Centre, o.Zero + o.EndMs / 1000, 0);
        foreach (var o in it._spears) if (o.Until > now) Add(o.Use.Gem.Effect.Id, 0, o.Cell, o.Until, 0);
        foreach (var o in it._standing) if (o.Until > now) Add(o.Use.Gem.Effect.Id, 0, o.Cell, o.Until, 0);
        // A bell and an anvil by what stands there, with the hits or the life it has left (walls and crystals: Grounds).
        foreach (var o in it._standing) if (o.Until > now && (o.Anvil || o.Bell)) Add(o.Anvil ? "anvil" : "bell", 0, o.Cell, o.Until, (int)Math.Round(o.Left));
        foreach (var o in it._volcanoes) Add("volcano", 0, o.Centre, o.Until, o.Stages);
        // A fissure of Entangle: from where to where it grows, the time its last piece has left; 1 if it has become overgrown.
        foreach (var f in it._vineFissures.Where(f => f.Pieces.Count > 0)) Add(it.GemOf(f.Skill)?.Gem.Effect.Id ?? "fissure", f.Index, f.Pieces[0].From, now + f.Pieces.Max(p => p.Left), f.Overgrew ? 1 : 0, f.Pieces[^1].To);
        // A Molten Fissure in the ground: from its start to its end.
        foreach (var f in it._moltenFissures) if (f.Until > now && f.Lines is [var line, ..]) Add("fissure", 0, line.At(0), f.Until, 1, line.At(line.Length));
        foreach (var f in it._forests) Add(InstanceSessionPoe2.ThrashingVinesEffect, 0, f.Centre, double.PositiveInfinity, 0);
        foreach (var r in it._fireRunes) if (now >= r.From) Add("fire_rune", 0, r.At, r.Until, 0);
        foreach (var s in it._sigils) Add("sigil", s.Id, s.Cell, s.Until, s.Stage);
        foreach (var s in it.Shades(now)) Add("shade", s.Id, s.Cell, s.Until, s.Life);
        foreach (var t in it._traps) Add("trap", 0, t.Cell, double.PositiveInfinity, now >= t.ArmedAt ? 1 : 0);      // 1: armed
        foreach (var r in it._remnants) Add($"remnant_{r.Look.Kind}", 0, r.Cell, r.Until, 0);
        foreach (var p in it._pillars) if (p.Until > now) Add("pillar", it.PlayerId, p.At, p.Until, 1);
        // Counts of the player, no effects: what a rotation goes by and the client shows in its own places.
        var here = it.Walk.Cell(now);
        void Count(string kind, int left) { if (left > 0) Add(kind, it.PlayerId, here, double.PositiveInfinity, left); }
        Count("rage", it._rage);
        Count("darkness", (int)(it._darkness + 1e-9));
        for (int k = 0; k < it._affinity.Length; k++) Count($"affinity_{InstanceSessionPoe2.AffinityTypes[k]}".ToLowerInvariant(), (int)it._affinity[k]);
        Count("empowered_attacks", it._empowered);
        if (new[] { Poe2Equipment.MainRow(1), Poe2Equipment.OffRow(1) }.Any(row => it.Equipment[row].Items.Any())) Count("weapon_set", it._weaponSet + 1);
        foreach (var (skill, way) in it._movedSince) Count("cells_to_move:" + it.GemOf(skill)?.Gem.Name, (int)Math.Ceiling(way.Least - (it.MovedBy(now) - way.From)));
        for (int i = 0; i < it._monsters.Count; i++)
            if (it._monsterLife[i] > 0)
            {
                foreach (var d in it.DebuffsOn(i, now)) Add(d.EffectId, it.MonsterId(i), it.MonsterCell(i, now), d.Until, 0);
                // What the player sees as the shine of a primed enemy and as its lying down.
                if (it._electrocutedUntil.TryGetValue(i, out double electrocuted) && now < electrocuted) Add("electrocuted", it.MonsterId(i), it.MonsterCell(i, now), electrocuted, 1);
                if (it.MonsterHeavyStunned(i, now)) Add("heavy_stunned", it.MonsterId(i), it.MonsterCell(i, now), double.PositiveInfinity, 1);
                else if (it.MonsterPrimedForStun(i)) Add("primed_for_stun", it.MonsterId(i), it.MonsterCell(i, now), double.PositiveInfinity, 1);
                if (!it.MonsterHeavyStunned(i, now) && it.PoiseOf(i).Stunned(now)) Add("light_stunned", it.MonsterId(i), it.MonsterCell(i, now), it.PoiseOf(i).StunnedUntil, 1);
            }
        // What clings to a monster and is no buff the server keeps: Entangle's vines, one entry each, and a bomb until it bursts.
        foreach (var v in it._vines) if (!v.Viper && v.Until > now && it._monsterLife[v.Monster] > 0) Add(InstanceSessionPoe2.EntangleVineBuff, it.MonsterId(v.Monster), it.MonsterCell(v.Monster, now), v.Until, 0);
        foreach (var b in it._spellBombs) if (it._monsterLife[b.Monster] > 0) Add(b.Cast.Def.EffectId, it.MonsterId(b.Monster), it.MonsterCell(b.Monster, now), b.Until, 0);
        foreach (var b in it._bombs) if (it._monsterLife[b.Monster] > 0) Add("living_bomb_brand", it.MonsterId(b.Monster), it.MonsterCell(b.Monster, now), b.Until, 0);
        foreach (var ((on, row), b) in it._buffs)
            if (b.Ends > now && (on == it.PlayerId || it.MonsterSlot(on) is int m && it._monsterLife[m] > 0))
                Add(it.Buffs.FindRow(row)?.Id ?? it._unknownBuffs.FirstOrDefault(u => u.Value == row).Key ?? row.ToString(), on, on == it.PlayerId ? it.Walk.Cell(now) : it.MonsterCell(it.MonsterSlot(on)!.Value, now), b.Ends, b.Stacks, values: b.Values);
        // The buffs of the player's living minions (a banner's, Shatter Fang's).
        foreach (var ally in it._minions.Where(a => a.Life > 0))
            foreach (var ((_, row), b) in it._buffs.Where(b => b.Key.Object == ally.Id && b.Value.Ends > now))
                Add(it.Buffs.FindRow(row)?.Id ?? it._unknownBuffs.FirstOrDefault(u => u.Value == row).Key ?? row.ToString(), ally.Id, InstanceSessionPoe2.MinionCell(ally, now), b.Ends, b.Stacks, values: b.Values);
        return list;
    }

    // Every generator of the session a roll of the player's skills can come from.
    private static readonly PropertyInfo[] CaseRandoms = [.. typeof(InstanceSessionPoe2)
        .GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).Where(p => p.PropertyType == typeof(Random) && p.CanWrite && p.CanRead)];

    /// <summary>Dice of a test case: chances never or surely come, or by a seed; the numbers of a range are its least, middle or most, or by a seed.</summary>
    private sealed class CaseDice(double? chance, double? range, int seed) : Random(seed)
    {
        private readonly Random _chance = new(seed), _range = new(seed + 1);

        public static CaseDice? Made(string chance, string range, int more)
        {
            bool chanceSeed = int.TryParse(chance, NumberStyles.None, CultureInfo.InvariantCulture, out int a), rangeSeed = int.TryParse(range, NumberStyles.None, CultureInfo.InvariantCulture, out int b);
            if (chance is not ("never" or "sure") && !chanceSeed || range is not ("low" or "middle" or "high") && !rangeSeed) return null;
            return new(chance switch { "never" => 0.999999, "sure" => 0, _ => null }, range switch { "low" => 0, "middle" => 0.5, "high" => 0.999999, _ => null }, (chanceSeed ? a : rangeSeed ? b : 5) + more);
        }

        public override double NextDouble() => chance ?? _chance.NextDouble();
        protected override double Sample() => NextDouble();
        public override int Next() => Next(0, int.MaxValue);
        public override int Next(int max) => max == 100 ? (int)(NextDouble() * 100) : Next(0, max);      // out of 100: a chance in per cent
        public override int Next(int min, int max) => max <= min ? min : range is double r ? (int)Math.Min(max - 1, min + (long)(r * ((long)max - min))) : _range.Next(min, max);
        // .NET's own draws again until a value fits, which never ends with a fixed one.
        public override long NextInt64() => NextInt64(long.MaxValue);
        public override long NextInt64(long max) => NextInt64(0, max);
        public override long NextInt64(long min, long max) => max <= min ? min : Math.Min(max - 1, min + (long)((range ?? _range.NextDouble()) * (max - min)));
    }
}
