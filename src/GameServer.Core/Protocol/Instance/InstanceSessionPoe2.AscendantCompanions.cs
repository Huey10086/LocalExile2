using GameServer.Core.World;
using Element = GameServer.Core.World.Poe2SkillKinds.Element;
using Cell = (int X, int Y);

namespace GameServer.Core.Protocol.Instance;

public sealed partial class InstanceSessionPoe2
{
    // 1.0.1 MonsterVarieties and .ot chains. The spelling "Samd" is the variety id.
    // PlayerClass actors require an explicit compatible link before spawning.
    private const string WaterSpirit = "SummonWaterDjinnPlayer", FireSpirit = "SummonFireDjinnPlayer",
        SandSpirit = "SummonSandDjinnPlayer", Beetles = "CorpseBeetlesPlayer",
        Ancestors = "AncestralSpiritsPlayer", BearSpirit = "WildProtectorPlayer", Forged = "ManifestWeaponPlayer";
    private static readonly Dictionary<string, string[]> CompanionPaths = new()
    {
        [WaterSpirit] = ["Metadata/Monsters/MarakethWaterDjinn/WaterDjinn"],
        [FireSpirit] = ["Metadata/Monsters/MarakethTimeDjinn/FireDjinn"],
        [SandSpirit] = ["Metadata/Monsters/MarakethSamdDjinn/SandDjinn"],
        [Beetles] = ["Metadata/Monsters/Monsters/CorpseBeetlePlayerSummoned"],
        [Magus] = ["Metadata/Monsters/Companions/DemonMagusPlayerSummoned"],
        [Squire] = ["Metadata/Monsters/Companions/SquirePlayerSummoned"],
        [Keeper] = ["Metadata/Monsters/SummonedChayulaClone"],
        [BearSpirit] = ["Metadata/Monsters/CompanionBear/CompanionBearPlayerSummoned"],
        [Forged] = ["Metadata/Monsters/AnimatedItem/AnimatedWeaponPlayerSummoned"],
        [Ancestors] = [
            "Metadata/Monsters/LeagueAncestral/AncestralJadeHulkTotemSpirit",
            "Metadata/Monsters/LeagueAncestral/AncestralSpiritCasterTotemSpirit",
            "Metadata/Monsters/LeagueAncestral/AncestralTurtleTotemSpirit",
            "Metadata/Monsters/LeagueAncestral/AncestralKaruiHornTotemSpirit"]
    };

    private readonly Dictionary<uint, double> _companionReady = [];
    private readonly HashSet<uint> _spiritTotems = [];
    private readonly Dictionary<uint, uint> _ancestorOwners = [];
    private readonly Dictionary<uint, double> _companionAttacks = [];
    private double _nextBeetle;
    private int _ancestor;
    private static bool CompanionAutomatic(string effect) => CompanionPaths.ContainsKey(effect) ||
        effect is "VoidIllusionPlayer" or "QueensProcessionReservationPlayer";
    private static bool CompanionManual(string effect) => DjinnCommands.ContainsKey(effect) || effect is "TemperWeaponPlayer" or Chariot or SwapKeeper;
    private static bool DjinnActor(Minion m) => m.SkillId is AscendantSkillBase + 583 or AscendantSkillBase + 586
        or AscendantSkillBase + 590 or AscendantSkillBase + 593;
    private static bool CompanionActor(Minion m) => DjinnActor(m) || LinkedCompanionActor(m) || m.SkillId is AscendantSkillBase + 607
        or AscendantSkillBase + 612 or AscendantSkillBase + 625;

    // Register in the initial monster list, including potential allocations in this area.
    private IEnumerable<(string Variety, int Level)> CompanionTypes()
    {
        if (!Poe2Build.Is101 || MinionOf is null || !_ascendancyOn || !_passiveRules) yield break;
        foreach (var g in _gemTable.Gems)
        {
            if (!CompanionPaths.TryGetValue(g.Effect.Id, out var paths)) continue;
            byte owner = g.Effect.Id switch { Magus => 1, Squire => 3, Keeper => 10, BearSpirit => 8, Forged or Ancestors => 6, _ => 7 };
            if (_player.ClassRow != owner) continue;
            int first = Math.Clamp(_level - (g.Effect.Id == Squire ? 1 : 0), 1, 100);
            var levels = g.Effect.Id is Ancestors or Squire ? Enumerable.Range(first, 101 - first) : g.Levels.Where(r => r.GemLevel is >= 1 and <= 20 && r.Combat is not null)
                .Select(r => MinionLevelOf(r.Combat!)).Distinct();
            foreach (var path in paths)
                foreach (int level in levels) yield return (path, level);
        }
    }

    private bool CompanionTemplateReady(AscendantGrant grant)
    {
        string effect = grant.Gem.Effect.Id;
        if (!CompanionAutomatic(effect) && !CompanionManual(effect)) return true;
        if (!Poe2Build.Is101) return false;
        if (!CompanionPaths.TryGetValue(effect, out var paths)) return true;
        return paths.Any(p => CompanionTemplate(p, grant) is not null);
    }

    private int CompanionLevel(AscendantGrant grant) => grant.Gem.Effect.Id == Squire
        ? Math.Clamp(_level - 1, 1, 100) : MinionLevelOf(grant.Combat);

    private Poe2Monster? CompanionTemplate(string path, AscendantGrant grant)
    {
        int level = CompanionLevel(grant);
        var combat = grant.Combat with { MinionLevel = level };
        var t = InWorld ? SkillMinionType(path, combat) : MinionOf?.Invoke(path, (byte)level);
        if (t is not { Object.Life: > 0 } || t.VarietyId != path || t.Level != level ||
            !MonsterObjectPoe2.CanSerialize(t.Object.Components, t.Object.SharedTimers)) return null;
        if (CompanionLink(grant.Gem.Effect.Id))
            return t is { LevelStats: not null, Variety: not null } && t.Object.Components.Contains("PlayerClass") ? t : null;
        return t is { Attack: not null, Object.Skills.Count: > 0 } ? t : null;
    }

    private bool CompanionEligible(AscendantGrant grant, IReadOnlyCollection<AscendantGrant> eligible)
    {
        string effect = grant.Gem.Effect.Id;
        string? required = effect == SwapKeeper ? Keeper : effect == Beetles ? SandSpirit : DjinnCommands.GetValueOrDefault(effect)?.Owner;
        return required is null || eligible.Any(g => g.Gem.Effect.Id == required);
    }

    private AscendantGrant? CompanionGrant(string effect) =>
        _ascendantGrants.Values.FirstOrDefault(g => g.Gem.Effect.Id == effect);
    private Minion? CompanionOf(string effect) => CompanionGrant(effect) is { } grant ?
        _minions.FirstOrDefault(m => m.SkillId == grant.Id && m.Life > 0) : null;
    private bool CanUseCompanion(AscendantGrant grant, double now)
    {
        if (now < _companionReady.GetValueOrDefault(grant.Id)) return false;
        if (grant.Gem.Effect.Id == Chariot) return CanCharge(grant);
        if (grant.Gem.Effect.Id == SwapKeeper)
            return CompanionOf(Keeper) is { } keeper && Grant(Keeper) is { } owner && LinkedSkill(owner, now) != null &&
                _playerWalkable?.Invoke(MinionCell(keeper, now).X, MinionCell(keeper, now).Y) != false &&
                ShotLineClear(Walk.Cell(now), MinionCell(keeper, now));
        if (grant.Gem.Effect.Id == "TemperWeaponPlayer") return TemperableWeapon() is not null && _playerMana >= ChannelCost(grant, 1.125);
        if (grant.Gem.SkillGemsRow is 584 or 1111 && !OnIce(now)) return false;
        if (grant.Gem.SkillGemsRow == 592 && _playerMana < ChannelCost(grant, .5)) return false;
        if (!DjinnCommands.TryGetValue(grant.Gem.Effect.Id, out var order) ||
            CompanionOf(order.Owner) is not { } m || now < m.FreeAt) return false;
        return order.Owner != WaterSpirit || grant.Gem.SkillGemsRow != 585 || _maximumEnergyShield > 0;
    }

    private IEnumerable<byte[]> RetireCompanion(Minion m, double now)
    {
        _ancestorOwners.Remove(m.Id);
        _companionAttacks.Remove(m.Id);
        int index = _minions.IndexOf(m);
        return index < 0 ? [] : Unsummon(index, now);
    }

    private IEnumerable<byte[]> RemoveCompanion(AscendantGrant grant, double now)
    {
        if (!CompanionAutomatic(grant.Gem.Effect.Id) && !CompanionManual(grant.Gem.Effect.Id)) yield break;
        foreach (var m in _minions.Where(m => m.SkillId == grant.Id).ToArray())
            foreach (var msg in RetireCompanion(m, now)) yield return msg;
        switch (grant.Gem.Effect.Id)
        {
            case Chariot:
                ResetChariot();
                foreach (var msg in BannerMovement(0, now)) yield return msg;
                break;
            case WaterSpirit: _chilledUntil = _bubbleUntil = _oasisUntil = _wellUntil = _waveUntil = 0; break;
            case "CommandWaterDjinnOasisPlayer": _oasisUntil = 0; break;
            case "CommandWaterDjinnESRechargePlayer": _wellUntil = 0; break;
            case "CommandFireDjinnFireRunesPlayer": _runes.Clear(); break;
            case "CommandSandDjinnExplosiveTeleportPlayer": _sandEcho = null; break;
            case SandSpirit: _sandEcho = null; break;
            case FireSpirit: _runes.Clear(); break;
            case Ancestors: _spiritTotems.Clear(); break;
            case "TemperWeaponPlayer": _tempered = 0; break;
            case "VoidIllusionPlayer":
                foreach (var copy in _voidCopies) yield return RemoveWorldObject(copy.Id);
                _voidCopies.Clear();
                break;
            case "QueensProcessionReservationPlayer": _locusts = 0; break;
        }
    }

    private IEnumerable<byte[]> TickCompanions(double now)
    {
        if (_playerLife <= 0 || LeavingTo is not null || _area?.Town == true) yield break;
        foreach (var grant in _ascendantGrants.Values.ToArray())
        {
            string effect = grant.Gem.Effect.Id;
            if (!CompanionPaths.TryGetValue(effect, out var paths)) continue;
            if (CompanionLink(effect))
            {
                foreach (var msg in TickLinkedCompanion(grant, paths[0], now)) yield return msg;
                continue;
            }
            if (effect == Ancestors)
            {
                foreach (var msg in TotemAncestors(grant, paths, now)) yield return msg;
                continue;
            }
            if (effect == Beetles)
            {
                foreach (var msg in HatchBeetles(grant, paths[0], now)) yield return msg;
                continue;
            }
            var actor = _minions.FirstOrDefault(m => m.SkillId == grant.Id);
            if (actor is not null && (actor.Monster.Level != MinionLevelOf(grant.Combat) ||
                effect == Forged && (TemperableWeapon() is not { } weapon || actor.Monster.Attack is not { } copy ||
                    weapon.MinimumDamage != copy.MinimumDamage || weapon.MaximumDamage != copy.MaximumDamage ||
                    weapon.AttackMs != copy.AttackMs || weapon.Range != copy.Reach)))
            {
                foreach (var msg in RetireCompanion(actor, now)) yield return msg;
                actor = null;
            }
            if (actor is null && now >= _companionReady.GetValueOrDefault(grant.Id) &&
                (effect != Forged || TemperableWeapon() is not null) && CompanionTemplate(paths[0], grant) is { } type)
            {
                if (effect == Forged && TemperableWeapon() is { } w && type.Attack is { } baseAttack)
                {
                    var attack = baseAttack with { MinimumDamage = w.MinimumDamage, MaximumDamage = w.MaximumDamage,
                        AttackMs = w.AttackMs, Reach = w.Range };
                    type = type with { Attack = attack, Object = type.Object with { Skills = [Poe2Monsters.Skill(attack)] } };
                }
                foreach (var msg in SpawnMinion(WithCommands(type, effect), BesidePlayer(now), double.PositiveInfinity,
                    grant.Id, 1, now, m =>
                    {
                        m.Persistent = true;
                        m.Untargetable = effect != BearSpirit;
                        m.Elements = effect switch { FireSpirit => Element.Fire, WaterSpirit => Element.Cold, _ => Element.Physical };
                    })) yield return msg;
            }
            if (actor is { Life: > 0 } && DjinnActor(actor))
                foreach (var msg in DjinnPulse(actor, grant, now)) yield return msg;
        }
        foreach (var msg in ChariotTick(now)) yield return msg;
        foreach (var msg in CompanionPulses(now)) yield return msg;
    }

    private IEnumerable<byte[]> TotemAncestors(AscendantGrant grant, string[] paths, double now)
    {
        var totems = _minions.Where(m => m.Life > 0 && m.Expires > now &&
            GemOf(m.SkillId) is { } owner && owner.Gem.Is("Totem")).ToArray();
        _spiritTotems.RemoveWhere(id => !totems.Any(m => m.Id == id));
        foreach (var m in _minions.Where(m => m.SkillId == grant.Id &&
            !_spiritTotems.Contains(_ancestorOwners.GetValueOrDefault(m.Id))).ToArray())
            foreach (var msg in RetireCompanion(m, now)) yield return msg;
        foreach (var totem in totems)
        {
            if (!_spiritTotems.Add(totem.Id)) continue;
            for (int attempt = 0; attempt < paths.Length; ++attempt)
            {
                string path = paths[_ancestor++ % paths.Length];
                if (CompanionTemplate(path, grant) is not { } type) continue;
                foreach (var msg in SpawnMinion(type, MinionCell(totem, now), totem.Expires - now, grant.Id, 0, now,
                    m => _ancestorOwners[m.Id] = totem.Id)) yield return msg;
                break;
            }
        }
    }

    private IEnumerable<byte[]> HatchBeetles(AscendantGrant grant, string path, double now)
    {
        if (now < _nextBeetle || CompanionOf(SandSpirit) is null) yield break;
        _nextBeetle = now + Math.Max(100, grant.Stat("base_cooldown_modifiable_repeat_interval_ms", 1500)) / 1000d;
        int limit = Math.Clamp(grant.Stat("maximum_corpse_beetles_allowed", 4), 1, 32);
        int left = limit - _minions.Count(m => m.SkillId == grant.Id);
        if (left <= 0 || CompanionTemplate(path, grant) is not { } type) yield break;
        var player = Walk.Cell(now);
        var corpse = AvailableCorpses(now).Where(c => c.Index >= 0 && !_dormant[c.Index] &&
            !_removedCorpses.Contains(c.Index) && Distance(player, c.Cell) <= MinionAggro).MinBy(c => Distance(player, c.Cell));
        if (corpse is null) yield break;
        yield return UseCorpse(corpse);
        for (int k = 0; k < Math.Min(2, left); ++k)
            foreach (var msg in SpawnMinion(type, corpse.Cell, 12, grant.Id, limit, now, m => m.Untargetable = true))
                yield return msg;
    }
}
