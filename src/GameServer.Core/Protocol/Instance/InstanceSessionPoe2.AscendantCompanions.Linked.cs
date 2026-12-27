using GameServer.Core.World;
using Cell = (int X, int Y);
using Element = GameServer.Core.World.Poe2SkillKinds.Element;

namespace GameServer.Core.Protocol.Instance;

public sealed partial class InstanceSessionPoe2
{
    private const string Squire = "SquireCompanionPlayer", Magus = "DemonMagusPlayer", Keeper = "ChayulaClonePlayer", SwapKeeper = "ChayulaCloneBodySwapPlayer";
    private static bool CompanionLink(string effect) => effect is Magus or Keeper or Squire;
    private bool CompanionAccepts(AscendantGrant g, SkillCastPoe2 cast) => g.Gem.Effect.Id switch
    {
        Magus => cast.Is("Spell") && BehaviourOf(cast.SkillId) != null && cast.SpellDamage().Max > 0 &&
            !cast.Is("Conditional") && !cast.Is("RequiresCorpse"),
        Squire => cast.Is("Attack") && cast.Is("Melee") && !cast.Is("Conditional") &&
            cast.Weapon != null && !AttackRefused(cast.SkillId) && cast.AttackDamage().Max > 0,
        Keeper => cast.Is("Attack") && cast.Is("Melee") && !cast.Is("Conditional") &&
            cast.Gem?.Effect.Weapon == 19 && cast.Weapon != null && !AttackRefused(cast.SkillId),
        _ => false
    };

    private IEnumerable<byte[]> CompanionLinkChanged(AscendantGrant g, double now)
    {
        if (!CompanionLink(g.Gem.Effect.Id)) yield break;
        foreach (var actor in _minions.Where(m => m.SkillId == g.Id).ToArray())
            foreach (var msg in RetireCompanion(actor, now)) yield return msg;
    }

    private static bool LinkedCompanionActor(Minion m) =>
        m.SkillId is AscendantSkillBase + 206 or AscendantSkillBase + 1284 or AscendantSkillBase + 1340;

    private static Poe2SkillKinds.Element LinkedElement(SkillCastPoe2 cast) =>
        cast.Is("Fire") ? Element.Fire : cast.Is("Cold") ? Element.Cold : cast.Is("Lightning") ? Element.Lightning :
        cast.Is("Chaos") ? Element.Chaos : Element.Physical;

    // Until the native companion sockets are served, reuse one explicitly linked
    // equipped skill. Never assign a fallback attack to an unlinked companion.
    private IEnumerable<byte[]> TickLinkedCompanion(AscendantGrant g, string path, double now)
    {
        if (now < _companionReady.GetValueOrDefault(g.Id)) yield break;
        var actor = CompanionOf(g.Gem.Effect.Id);
        if (LinkedSkill(g, now) is not { } cast || cast.HitDamage().Max <= 0)
        {
            if (actor is not null)
                foreach (var msg in RetireCompanion(actor, now)) yield return msg;
            yield break;
        }
        if (actor is not null && (actor.Monster.Level != CompanionLevel(g) ||
            actor.Monster.Object.Skills?[0].EffectsPerLevelRow != cast.Skill.EffectsPerLevelRow))
        {
            foreach (var msg in RetireCompanion(actor, now)) yield return msg;
            actor = null;
        }
        if (actor is null)
        {
            if (CompanionTemplate(path, g) is not { } template) yield break;
            var skill = cast.Skill with { Id = ActorSkillsPoe2.FirstSkillId, Source = 0 };
            var obj = template.Object with { Skills = [skill] };
            foreach (var msg in SpawnMinion(template with { Object = obj }, BesidePlayer(now), double.PositiveInfinity,
                g.Id, 1, now, m =>
                {
                    m.Elements = LinkedElement(cast);
                    m.Persistent = true;
                    m.DamageTakenMore *= 1 + g.Stat("active_skill_minion_damage_taken_+%_final") / 100d;
                })) yield return msg;
            yield break;
        }
        if (now < actor.FreeAt || now < actor.NextDecision) yield break;
        actor.NextDecision = now + MinionDecisionSeconds;
        var from = MinionCell(actor, now);
        int i = ClosestCompanionTarget(from, MinionAggro, now);
        if (i < 0)
        {
            // This command already consumed NextDecision, so the normal minion tick cannot follow for us.
            var player = Walk.Cell(now);
            if (Distance(from, player) > MinionLeash)
                foreach (var msg in WalkMinion(actor, from, player, MinionFollow, now)) yield return msg;
            yield break;
        }
        var to = MonsterCell(i, now);
        double reach = cast.Is("Spell") ? MinionRangedReach : Math.Max(6, cast.Weapon?.Range ?? 6);
        if (Distance(from, to) > reach)
        {
            foreach (var msg in WalkMinion(actor, from, to, reach - 1, now)) yield return msg;
            yield break;
        }
        int cost = g.Gem.Effect.Id == Magus ? (int)Math.Ceiling((cast.Combat?.Mana ?? 0) *
            (100 + g.Stat("active_skill_minion_mana_cost_+%_final")) / 100d) : 0;
        if (cost > 0)
        {
            if (!SpendMana(cast.SkillId, cost, out var paid)) yield break;
            foreach (var msg in paid) yield return msg;
        }
        double seconds = Math.Max(.25, cast.Seconds);
        actor.FreeAt = now + Math.Max(seconds, (cast.Combat?.CooldownMs ?? 0) / 1000d);
        yield return InstanceSkillsPoe2.ActionStarted(actor.Id, from.X, from.Y, to.X, to.Y,
            ActorSkillsPoe2.FirstSkillId, MonsterActionFlags, null, NextActionSequence(actor.Id));
        Schedule(now + seconds, t => LinkedCompanionHit(g, actor, cast, i, reach, t));
    }

    // Revalidate the actor, the gem and the target after the wind-up. This local
    // route uses the linked hit's damage, not player-only triggered effects.
    private IEnumerable<byte[]> LinkedCompanionHit(AscendantGrant g, Minion actor, SkillCastPoe2 cast,
        int i, double reach, double now)
    {
        if (!StillCommands(actor, g) || !MonsterAliveInWorld(i) || BossUntargetable(i, now) ||
            LinkedSkill(g, now) is not { AscendantEcho: true } live || cast.SkillId != live.SkillId ||
            live.Skill.EffectsPerLevelRow != cast.Skill.EffectsPerLevelRow ||
            Distance(MinionCell(actor, now), MonsterCell(i, now)) > reach + 3 ||
            !ShotLineClear(MinionCell(actor, now), MonsterCell(i, now))) yield break;
        var range = live.HitDamage();
        if (range.Max <= 0) yield break;
        int damage = (int)Math.Round(_random.Next(range.Min, range.Max + 1) *
            (1 + g.Stat("damage_+%_final_per_skill_socketed_into_minion_gem") / 100d));
        foreach (var msg in MinionDamagesMonster(actor, i, damage, now)) yield return msg;
    }

    private IEnumerable<byte[]> SwapWithKeeper(AscendantGrant g, SkillCastPoe2 cast, double now)
    {
        if (CompanionOf(Keeper) is not { } actor || Grant(Keeper) is not { } keeper ||
            LinkedSkill(keeper, now) is null) yield break;
        Cell from = Walk.Cell(now), to = MinionCell(actor, now);
        if (_playerWalkable?.Invoke(to.X, to.Y) == false || !ShotLineClear(from, to)) yield break;
        foreach (var msg in EndActionsForTeleport(now)) yield return msg;
        foreach (var msg in RetireCompanion(actor, now)) yield return msg;
        _companionReady[keeper.Id] = now + DefaultResummonSeconds;
        Walk.Place(to.X, to.Y, now);
        yield return InstanceMovementPoe2.Teleport(PlayerId, to.X, to.Y);
        var range = cast.SpellDamage();
        foreach (var msg in CompanionWeaponBlast(from, g.Stat("active_skill_base_area_of_effect_radius"),
            _random.Next(range.Min, range.Max + 1), Element.Chaos, now)) yield return msg;
    }
}
