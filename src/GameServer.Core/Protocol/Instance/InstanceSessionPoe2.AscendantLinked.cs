using GameServer.Core.Accounts;
using GameServer.Core.World;
using Cell = (int X, int Y);

namespace GameServer.Core.Protocol.Instance;

public sealed partial class InstanceSessionPoe2
{
    // The native panel cannot yet socket a skill in a passive grant. Bind an existing
    // equipped slot and revalidate the effect and compatibility on every activation.
    private readonly Dictionary<uint, (uint Id, string Effect)> _ascendantLinks = [];
    private Action<IReadOnlyList<SavedAscendantLink>>? _saveAscendantLinks;

    /// <summary>Load after the passive tree establishes ownership and before the first frame.</summary>
    public void SetUpAscendantLinks(IEnumerable<SavedAscendantLink>? links, Action<IReadOnlyList<SavedAscendantLink>> save)
    {
        lock (_lock)
        {
            if (InWorld || !AscendancySkillsOn) return;
            _saveAscendantLinks = save;
            _ascendantLinks.Clear();
            foreach (var link in links ?? [])
            {
                if (link is null || string.IsNullOrEmpty(link.Owner) || !MetaLink(link.Owner) ||
                    Grant(link.Owner) is not { } owner || link.Slot >= InstanceGemsPoe2.SkillSlotCount ||
                    !_gems.TryGetValue(link.Slot, out var equipped) || equipped.Gem.Effect.Id != link.Effect) continue;
                _ascendantLinks.TryAdd(owner.Id, (InstanceGemsPoe2.FirstGemSkillId + link.Slot, link.Effect));
            }
        }
    }

    private void SaveAscendantLinks() => _saveAscendantLinks?.Invoke(
        [.. _ascendantLinks.OrderBy(pair => pair.Key).Select(pair => new SavedAscendantLink(
            _ascendantGrants[pair.Key].Gem.Effect.Id, (byte)(pair.Value.Id - InstanceGemsPoe2.FirstGemSkillId), pair.Value.Effect))]);
    private static bool MetaLink(string effect) => CompanionLink(effect) || effect is "MetaCastFireSpellOnHitPlayer" or
        "MetaDeadeyeMarksPlayer" or "MetaMirageDeadeyePlayer" or "MetaHollowFormPlayer";

    private IReadOnlyList<byte[]> AscendantCommand(string command, double now)
    {
        var tokens = command.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length == 3 && tokens[1].Equals("order", StringComparison.OrdinalIgnoreCase) && int.TryParse(tokens[2], out int djinn))
            return DjinnBaseOrder(djinn, now);
        if (tokens.Length == 1)
        {
            var lines = AscendantStatus().ToList();
            foreach (var g in _granted.Values)
            {
                if (DjinnCost.ContainsKey(g.Gem.SkillGemsRow))
                    lines.Add(InstanceShopPoe2.ChatLine($"{g.Gem.Name}: /ascskills order {g.Gem.SkillGemsRow}"));
                if (Existing(g.Gem.Effect.Id) is not { } state) continue;
                if (state.Count > 0 || state.Until > now || state.Objects.Count > 0)
                    lines.Add(InstanceShopPoe2.ChatLine($"{g.Gem.Name}: {state.Count} stored, {state.Objects.Count} nearby" +
                        (state.Until > now ? ", active" : "")));
            }
            foreach (var g in _granted.Values.Where(g => MetaLink(g.Gem.Effect.Id)))
                lines.Add(InstanceShopPoe2.ChatLine(LinkedSkill(g, now) is { } linked
                    ? $"{g.Gem.Name} -> {linked.Gem?.Name}"
                    : $"/ascskills link {g.Gem.SkillGemsRow} <equipped slot 1-15>"));
            return lines;
        }
        if (tokens.Length != 4 || !tokens[1].Equals("link", StringComparison.OrdinalIgnoreCase) ||
            !int.TryParse(tokens[2], out int row) || !int.TryParse(tokens[3], out int slot) ||
            slot < 0 || slot > InstanceGemsPoe2.SkillSlotCount ||
            _granted.Values.FirstOrDefault(g => g.Gem.SkillGemsRow == row && MetaLink(g.Gem.Effect.Id)) is not { } owner)
            return [InstanceShopPoe2.ChatLine("Use /ascskills link <owned skill row> <slot 1-15, 0 clears>.")];
        if (slot == 0)
        {
            if (_ascendantLinks.Remove(owner.Id)) SaveAscendantLinks();
            return [.. CompanionLinkChanged(owner, now), InstanceShopPoe2.ChatLine("Link cleared.")];
        }
        uint id = InstanceGemsPoe2.FirstGemSkillId + (uint)(slot - 1);
        if (EligibleLink(owner, id, now) is not { Gem: { } gem })
            return [InstanceShopPoe2.ChatLine("This socket is empty or the skill is incompatible.")];
        if (_ascendantLinks.TryGetValue(owner.Id, out var old) && old == (id, gem.Effect.Id))
            return [InstanceShopPoe2.ChatLine($"{owner.Gem.Name} -> {gem.Name}")];
        _ascendantLinks[owner.Id] = (id, gem.Effect.Id);
        SaveAscendantLinks();
        State(owner).Fraction = 0;
        return [.. CompanionLinkChanged(owner, now), InstanceShopPoe2.ChatLine($"{owner.Gem.Name} -> {gem.Name}")];
    }

    private SkillCastPoe2? EligibleLink(AscendantGrant g, uint id, double now)
    {
        if (IsGrantedCast(id) || GemOf(id) is not { } entry || _player.Skills?.FirstOrDefault(s => s.Id == id) is not { } skill) return null;
        var gem = entry.Gem;
        if (gem.Is("Channel") || gem.Is("Triggered") || gem.Is("Meta") || (gem.Is("Buff") && !gem.Is("Mark")) || gem.Is("Persistent") || gem.Is("Minion")) return null;
        var route = BehaviourOf(id);
        var cast = CastOf(skill, gem.Effect.Id, 0, null, default, now, false, route?.Behaviour, Walk.Cell(now));
        bool spell = gem.Is("Spell") && route != null && cast.SpellDamage().Max > 0;
        bool attack = gem.Is("Attack") && cast.Weapon != null && !AttackRefused(id);
        bool valid = g.Gem.Effect.Id switch
        {
            "AlignFatePlayer" => spell && cast.Combat?.CooldownMs == 0,
            "MetaCastFireSpellOnHitPlayer" => spell && gem.Is("Fire"),
            "MetaHollowFormPlayer" => attack && gem.Is("Melee") && !gem.Is("Conditional"),
            "MetaMirageDeadeyePlayer" => attack && gem.Is("Projectile") && !gem.Is("Melee"),
            "MetaDeadeyeMarksPlayer" => Poe2SkillKinds.Of(gem.Effect.Id)?.Kind == Poe2SkillKinds.Kind.Mark,
            _ => CompanionLink(g.Gem.Effect.Id) && CompanionAccepts(g, cast)
        };
        return valid ? cast with { AscendantEcho = true } : null;
    }
    private SkillCastPoe2? LinkedSkill(AscendantGrant g, double now)
    {
        if (g.Gem.Effect.Id == "AlignFatePlayer")
        {
            foreach (var slot in _gems.Keys.Order())
                if (EligibleLink(g, InstanceGemsPoe2.FirstGemSkillId + slot, now) is { } spell) return spell;
            return null;
        }
        if (!_ascendantLinks.TryGetValue(g.Id, out var link) || EligibleLink(g, link.Id, now) is not { } cast ||
            cast.Gem?.Effect.Id != link.Effect) return null;
        return cast;
    }

    private bool EchoAt(SkillCastPoe2 linked, int monster, double now, List<byte[]> sent, int costPercent = 100)
    {
        uint id = linked.SkillId;
        if (!MonsterAliveInWorld(monster) || !CooldownReady(linked, now)) return false;
        Cell to = MonsterCell(monster, now);
        var cast = linked with { Monster = monster, Target = MonsterId(monster), Aim = (to.X - linked.From.X, to.Y - linked.From.Y) };
        if (!SpendMana(id, (linked.Combat?.Mana ?? 0) * costPercent / 100, out var cost)) return false;
        sent.AddRange(cost);
        sent.AddRange(StartCooldown(cast));
        if (Poe2SkillKinds.Of(cast.Key) is { Kind: Poe2SkillKinds.Kind.Mark } mark && cast.Combat is { } combat)
            sent.AddRange(Curse(cast.Key, mark, combat, to, MonsterId(monster), now));
        else if (cast.Is("Attack")) sent.AddRange(HitMonster(cast, monster, Roll(cast.AttackDamage()), now));
        else if (BehaviourOf(id) is { } route) sent.AddRange(route.Behaviour.Use(this, cast));
        return true;
    }

    private void TickLinked(AscendantGrant g, AscendantState s, double now, List<byte[]> sent)
    {
        if (s.Next > now) return;
        bool fate = g.Gem.Effect.Id == "AlignFatePlayer";
        double interval = fate ? g.Stat("base_cooldown_modifiable_repeat_interval_ms") / (1000 + 10d * g.Stat("spellflux_frequency_+%_final_per_socketed_valid_spell")) : 3;
        if (s.Next == 0) { s.Next = now + interval; return; }
        s.Next = now + .5;
        if (fate) s.Target = -1;
        if (LinkedSkill(g, now) is not { } cast) return;
        int target = AscendantTargets(cast.From, g.Stat("active_skill_base_area_of_effect_radius", 100), now)
            .FirstOrDefault(i => fate || !_debuffs.TryGetValue(i, out var list) || !list.Any(d => d.Kind == Poe2SkillKinds.Kind.Mark && d.Until > now), -1);
        if (target < 0 || !EchoAt(cast, target, now, sent)) return;
        if (fate) s.Target = (int)cast.SkillId;
        s.Next = now + interval;
    }

    private void UseHollowForm(AscendantGrant g, SkillCastPoe2 cast, double now, List<byte[]> sent)
    {
        if (LinkedSkill(g, now) is not { } melee) return;
        int target = AscendantTargets(cast.AimCell, g.Stat("active_skill_base_area_of_effect_radius"), now)
            .OrderBy(i => Distance(cast.AimCell, MonsterCell(i, now))).FirstOrDefault(-1);
        if (target < 0 || !EchoAt(melee, target, now, sent, g.Stat("mantra_of_illusions_cloned_skill_mana_cost_%"))) return;
        sent.AddRange(ConsumeCharges(ChargeTypePoe2.Power, 1, now, out int took));
        for (int j = 1; j <= took * g.Stat("mantra_of_illusions_bonus_illusions_when_consuming_power_charge"); j++)
            Later(g, now + j * .1, (t, list) =>
            {
                if (LinkedSkill(g, t)?.SkillId == melee.SkillId && MonsterAliveInWorld(target))
                    list.AddRange(HitMonster(melee, target, Roll(melee.AttackDamage()), t));
            });
    }
    private void Mirage(AscendantGrant g, SkillCastPoe2 cast, double now)
    {
        var s = State(g);
        if (s.Next > now || LinkedSkill(g, now) is not { } linked) return;
        s.Next = now + 10;
        double duration = (Part(g, "MirageDeadeyeSpawnPlayer")?.Stats.GetValueOrDefault("base_skill_effect_duration") ?? 0) / 1000d;
        for (double dt = .1; dt < duration; dt += Math.Max(.25, linked.Seconds))
            Later(g, now + dt, (t, list) =>
            {
                if (LinkedSkill(g, t) is not { } attack || linked.SkillId != attack.SkillId) return;
                int i = AscendantTargets(cast.AimCell, 60, t).FirstOrDefault(-1);
                if (i >= 0) EchoAt(attack with { DamageMore = attack.DamageMore * .5 }, i, t, list);
            });
    }
    private void FireEnergy(AscendantGrant g, int i, int hit, double now, List<byte[]> sent)
    {
        if (LinkedSkill(g, now) is not { } spell) return;
        var s = State(g);
        double cap = Math.Max(10, spell.Seconds * 100);
        double fraction = Math.Min(1, 10d * hit / Math.Max(1, _monsters[i].Object.Life));
        s.Fraction = Math.Min(cap, s.Fraction + fraction * Poe2SkillKinds.Power(_monsters[i].Object.Rarity) *
            g.Stat("cast_fire_spell_on_hit_gain_X_centienergy_per_monster_power_on_hit") / 100d);
        if (s.Fraction < cap) return;
        int target = MonsterAliveInWorld(i) ? i : AscendantTargets(MonsterCell(i, now), 50, now).FirstOrDefault(-1);
        if (target >= 0 && EchoAt(spell, target, now, sent)) s.Fraction = 0;
    }
}
