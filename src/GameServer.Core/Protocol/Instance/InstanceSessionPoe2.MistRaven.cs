using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

// The Auspex. The item skill, actor and dive action stay behind the client gate.
// This undamageable companion can resolve attacks from its owner's side without an
// object on the wire. It is deliberately absent from _minions, the actor list and
// collision queries. A real companion or the native grant always takes priority.
public sealed partial class InstanceSessionPoe2
{
    private const string AuspexRaven = "SummonMistRavenPlayer";
    private Minion? _mistRaven;
    private double _mistDiveReady;
    private bool _mistPaused;
    private Item? _mistArmour;

    // A take and put-back can reuse an item's reference before the next tick.
    // Invalidate at the actual equipment change, including any pending impact.
    private void ForgetUnequippedCompanions()
    {
        if (_mistRaven is null && _spiritVessel is null) return;
        const byte row = Poe2Equipment.BodyArmourRow;
        var worn = Equipment[row].Items.FirstOrDefault()?.Item;
        if (_mistRaven is not null && (!ReferenceEquals(worn, _mistArmour) || !HasGrant(row, AuspexRaven))) _mistRaven = null;
        if (_spiritVessel is { } v && (!ReferenceEquals(worn, v.Armour) || !HasGrant(row, VesselEffect))) _spiritVessel = null;
    }

    private Minion? MistRavenOf(double now)
    {
        const byte row = Poe2Equipment.BodyArmourRow;
        var armour = Equipment[row].Items.FirstOrDefault()?.Item;
        if (!ReferenceEquals(armour, _mistArmour))
        {
            _mistArmour = armour;
            _mistRaven = null;
        }
        if (armour is not { Identified: true } || _playerLife <= 0 || _mistPaused || !ItemSkillWithheld(AuspexRaven)
            || !armour.Mods.Any(mod => Poe2ModSkills.Current.Of(mod.Hash)?.Effect == AuspexRaven)
            || UnmetRows().Contains(row) || _gemTable.FindEffect(AuspexRaven) is not { } gem
            || CompanionsFull((byte)(FirstModSkillSlot + row), gem)
            || _minions.Any(m => m.Monster.VarietyId == Poe2SkillKinds.Of(AuspexRaven)?.Variety))
            return _mistRaven = null;

        int level = EquippedLevel(gem, UsableLevel(gem, GrantedGemLevel(armour.ItemLevel)));
        // Only use the zero-reservation grant represented in this data. A paid
        // reservation must go through the native persistent skill accountant.
        if (gem.At(level)?.Combat is not { Reservation: 0 } combat ||
            Poe2SkillKinds.Of(AuspexRaven)?.Variety is not { } variety ||
            SkillMinionType(variety, combat) is not { Attack: not null, Kit.Rows: { } rows } type ||
            !rows.Any(r => r.Id == "MistRavenDriveByAttack"))
            return _mistRaven = null;
        var at = Walk.Cell(now);
        if (_mistRaven is { } old && ReferenceEquals(old.Monster, type))
        {
            old.Walk.Place(at, now);
            return old;
        }
        return _mistRaven = new Minion
        {
            Monster = type, Walk = new MonsterWalk(at.X, at.Y, 1), SkillId = ModSkillId(row),
            Life = (int)Math.Max(1, type.Object.Life), Persistent = true, Companion = true,
            OwnTypes = true, Elements = HitElements(type), Untargetable = true, SummonedAt = now,
            FreeAt = now + MinionRiseSeconds, Expires = double.PositiveInfinity,
        };
    }

    private int MistTarget((int X, int Y) at, double reach, double now, bool preferCull = true)
    {
        int best = -1;
        double distance = reach;
        bool culling = false;
        for (int i = 0; i < _monsters.Count; i++)
        {
            if (!MonsterTargetable(i, now)) continue;
            var cell = MonsterCell(i, now);
            double d = Distance(at, cell);
            if (d > reach) continue;
            // 1.0.0: prefer enemies already in their rarity's culling range,
            // then the nearest enemy. Do not shorten the scan on a healthy hit.
            bool cull = preferCull && InCullRange(i);
            if ((culling && !cull) || (cull == culling && d > distance) || !ShotLineClear(at, cell)) continue;
            (best, distance, culling) = (i, d, cull);
        }
        return best;
    }

    private void MistTick(double now, List<byte[]> sent)
    {
        if (_mistRaven is { } current && now < current.NextDecision) return;
        if (MistRavenOf(now) is not { } m || m.Monster.Attack is not { } attack) return;
        // The raven cannot take damage and has no actor recovery tick.
        m.Leeches.Clear();
        if (now < m.FreeAt) { m.NextDecision = m.FreeAt; return; }
        m.NextDecision = now + MinionDecisionSeconds;
        var at = Walk.Cell(now);
        var row = m.Monster.Kit!.Rows!.First(r => r.Id == "MistRavenDriveByAttack");
        double reach = Math.Min(MinionChase, attack.Reach + row.Stat("attack_maximum_action_distance_+"));
        int best = MistTarget(at, reach, now);
        if (best < 0) return;
        double duration = attack.AttackMs / 1000.0 / MinionSpeedMore(m, now);
        if (duration <= 0 || !double.IsFinite(duration)) return;
        m.FreeAt = now + duration;
        double command = m.CommandAt;
        Schedule(now + duration * ContactPoint, t =>
        {
            if (MistRavenOf(t) != m || command != m.CommandAt || !MonsterTargetable(best, t)) return [];
            var owner = Walk.Cell(t);
            var target = MonsterCell(best, t);
            if (Distance(owner, target) > reach || !ShotLineClear(owner, target)) return [];
            m.HitEffect = row.Id;
            return MinionDamagesMonster(m, best, _random.Next(attack.MinimumDamage, attack.MaximumDamage + 1), t);
        });
    }

    private IReadOnlyList<byte[]> MistOrder(string arg, double now)
    {
        static byte[][] Say(string text) => [InstanceShopPoe2.ChatLine(text)];
        if (arg.Equals("off", StringComparison.OrdinalIgnoreCase))
        {
            _mistPaused = true;
            _mistRaven = null;
            return Say("Mist Raven paused.");
        }
        if (arg.Equals("on", StringComparison.OrdinalIgnoreCase)) _mistPaused = false;
        if (MistRavenOf(now) is not { } m || m.Monster.Kit?.Command is not { } command ||
            command.Skill.Id != "MistRavenCommandDiveBomb")
            return Say("Mist Raven unavailable. Equip The Auspex with a free companion slot or use /raven on.");
        if (!arg.Equals("dive", StringComparison.OrdinalIgnoreCase))
            return Say($"Mist Raven active (server only). /raven dive prioritises visible enemies in culling range. Cooldown {Math.Max(0, _mistDiveReady - now):0.0}s. /raven off pauses.");
        if (now < _mistDiveReady) return Say("Mirror Breaker is on cooldown.");
        var at = Walk.Cell(now);
        int best = MistTarget(at, command.Stat("attack_maximum_action_distance_+"), now);
        if (best < 0) return Say("Mirror Breaker needs a visible enemy.");
        var armour = Equipment[Poe2Equipment.BodyArmourRow].Items.First().Item;
        var order = _gemTable.Triggered("CommandMistRavenPlayer");
        if (order is null || order.At(UsableLevel(order, GrantedGemLevel(armour.ItemLevel)))?.Combat is not { } cost
            || !SpendCost(m.SkillId | FurtherSkill, out var paid, cost))
            return Say("Cannot pay for Mirror Breaker.");
        var aim = MonsterCell(best, now);
        m.CommandAt = _mistDiveReady = now + CommandCooldown(m, command);
        double duration = command.CastSeconds / CommandSpeed(m, now);
        m.FreeAt = now + duration;
        Schedule(now + duration * ContactPoint, t =>
        {
            if (MistRavenOf(t) != m || !ShotLineClear(Walk.Cell(t), aim)) return [];
            var sent = new List<byte[]>();
            double radius = AreaCells(command.Stat("active_skill_base_area_of_effect_radius")) * MinionReach(m);
            m.Walk.Place(aim, t);
            (m.HitEffect, m.Commanded) = (command.Skill.Id, true);
            try
            {
                for (int i = 0; i < _monsters.Count; i++)
                    if (MonsterTargetable(i, t) && InArea(i, aim, radius, t) && ShotLineClear(aim, MonsterCell(i, t)))
                        sent.AddRange(MinionDamagesMonster(m, i, _random.Next(command.Damage.Min, command.Damage.Max + 1), t));
            }
            finally { m.Commanded = false; }
            return sent;
        });
        return [.. paid, .. Say("Mirror Breaker ordered.")];
    }
}
