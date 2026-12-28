using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

// PassiveSkills.GrantedSkill points to SkillGems, not the item's BaseItemTypes row.
// Skills are derived from the current tree. They never occupy a socket, grant an item
// or attach the supports of a weapon. Compact ids survive the existing action bar save.
public sealed partial class InstanceSessionPoe2
{
    public bool AscendancySkillsOn { get; init; }
    private const byte AscendantSlot = 0xfd;
    internal const uint AscendantSkillBase = 0x5000;
    private sealed record AscendantGrant(ushort Node, Poe2Gems.Gem Gem, int Level, Poe2Gems.Combat Combat)
    {
        public uint Id => AscendantSkillBase + (uint)Gem.SkillGemsRow;
        public bool Custom => CompanionManual(Gem.Effect.Id) || AdvancedManual(Gem.Effect.Id) || Gem.Effect.Id is "TemporalRiftPlayer" or "TimeFreezePlayer" or
            "InevitableAgonyPlayer" or "EncaseInJadePlayer" or "MeditatePlayer";
        public bool Automatic => CompanionAutomatic(Gem.Effect.Id) || AdvancedAutomatic(Gem.Effect.Id) || Gem.Effect.Id is "ElementalStormPlayer" or "SummonInfernalHoundPlayer" or "LifeRemnantsPlayer" or "SorceryWardPlayer";
        public bool Concoction => Gem.Is("Attack") && Stats.GetValueOrDefault(FlaskThrowCost) > 0;
        public bool Implemented => Custom || Automatic || Concoction || Gem.Effect.Id is "TimeSnapPlayer" or "ExsanguinatePlayer";
        private IReadOnlyDictionary<string, int> Stats { get; } = SkillCooldownPoe2.SkillStats(Gem, Level);
        public int Stat(string key, int fallback = 0) => Stats.GetValueOrDefault(key, Combat.Stat(key, fallback));
    }

    private readonly Dictionary<uint, AscendantGrant> _ascendantGrants = [];
    private readonly List<string> _pendingAscendant = [];
    private readonly Dictionary<string, int> _ascendantModifiers = [];
    private uint? _ascendantHound;
    private AscendantGrant? _jade, _rift, _remnants, _ward;
    internal int ActiveAscendantGrants => _ascendantGrants.Count;

    private static readonly SkillBehaviourPoe2 AscendantUse =
        new((s, c) => s.CastAscendant(c)) { Held = false };

    internal static int AscendantLevel(Poe2Gems.Gem gem, int playerLevel)
    {
        int target = gem.RequiredLevels.Where(p => p.Character <= playerLevel && p.GemLevel is >= 1 and <= 20)
            .Select(p => p.GemLevel).DefaultIfEmpty(1).Max();
        return gem.At(target)?.GemLevel ?? 0;
    }

    private IEnumerable<AscendantGrant> AllocatedAscendantSkills()
    {
        if (!_passiveRules || !_ascendancyOn || !_questFlags.Contains(Poe2PassiveTree.HaveAscendancyFlag) ||
            _passiveTree.AscendancyOf(_player.ClassRow, _ascendancyClass) is not { } own || !CanBecome(own) ||
            AscendancyPointsTotal() < 2) yield break;
        var allocation = Allocations();
        if (_passiveTree.Spend(allocation).Ascendancy > AscendancyPointsTotal()) yield break;
        var disconnected = _passiveTree.Unconnected(allocation, _player.ClassRow, _ascendancyClass);
        foreach (var (node, choice) in _passives.OrderBy(p => p.Key))
        {
            if (_passiveTree.Find(node)?.Ascendancy != own.Row || disconnected.Contains(node) ||
                _passiveSets.ContainsKey(node) || _passiveNodes.Find(node) is not { } passive) continue;
            // Related notables can modify an existing grant without granting their own skill.
            // Count only connected nodes from this ascendancy. The chosen variant replaces
            // the parent stats, which can include the same bonuses as the variant.
            var source = passive;
            if (choice != 0)
            {
                if (passive.Choices?.Contains(choice) != true || _passiveNodes.Find(choice) is not { } option) continue;
                source = option;
                if (option.GrantedSkill.HasValue) passive = option;
            }
            if (choice != 0 || passive.Choices is not { Count: > 0 })
                foreach (var (id, _, value) in source.Stats)
                    _ascendantModifiers[id] = _ascendantModifiers.GetValueOrDefault(id) + value;
            if (passive.GrantedSkill is not int row || row is < 0 or > 0xfff) continue;
            if (_gemTable.Gems.Where(g => g.SkillGemsRow == row).Take(2).ToArray() is not [var gem] ||
                gem.Kind == "support" || gem.Name.Contains("[DNT", StringComparison.OrdinalIgnoreCase)) continue;
            int level = AscendantLevel(gem, _level);
            if (gem.At(level)?.Combat is { } combat) yield return new(node, gem, level, combat);
        }
    }

    private GrantedSkillPoe2? MakeAscendantSkill(AscendantGrant grant, InstanceGemsPoe2.Hand hand) =>
        InstanceGemsPoe2.Skill(grant.Gem, grant.Level, 0, hand, null, 0, GearCastSpeed, GearCooldownMs) is { } record
            ? record with { Id = grant.Id } : null;

    private IReadOnlyList<byte[]> RefreshAscendantGrants(bool initial = false)
    {
        if (!AscendancySkillsOn) return [];
        _pendingAscendant.Clear();
        var active = new Dictionary<uint, AscendantGrant>();
        var records = new List<GrantedSkillPoe2>();
        var hand = InstanceGemsPoe2.HandOf(_player.Skills);
        _ascendantModifiers.Clear();
        var allocated = AllocatedAscendantSkills().ToArray();
        var eligible = allocated.Where(g => g.Implemented && AdvancedDataReady(g) && CompanionTemplateReady(g)).ToArray();
        foreach (var grant in allocated)
        {
            if (active.ContainsKey(grant.Id)) continue;
            if (!eligible.Contains(grant) || !CompanionEligible(grant, eligible) || MakeAscendantSkill(grant, hand) is not { } record)
            {
                _pendingAscendant.Add(grant.Gem.Name);
                continue;
            }
            // Keep in-flight casts valid across unrelated changes of passives.
            active.Add(grant.Id, _ascendantGrants.TryGetValue(grant.Id, out var old) &&
                old.Node == grant.Node && old.Level == grant.Level ? old : grant);
            if (!grant.Automatic) records.Add(record);
        }
        if (active.Count == 0 && _ascendantGrants.Count == 0) return [];
        var sent = new List<byte[]>();
        var removed = _ascendantGrants.Keys.Except(active.Keys).ToList();
        int linksBefore = _ascendantLinks.Count;
        var gone = removed.Where(id => !_ascendantGrants[id].Automatic).ToList();
        var others = (_player.Skills ?? []).Where(s => !_ascendantGrants.ContainsKey(s.Id)).ToArray();
        foreach (var id in removed)
        {
            if (_held?.SkillId == id) _held = null;
            if (_heldCast?.SkillId == id) _heldCast = null;
            if (_queuedUse?.Use.SkillId == id) DropQueuedUse(_queuedUse, observationTime);
            if (_ascendantHound == id && _activePersistent.ContainsKey(AscendantSlot))
                sent.AddRange(Deactivate(AscendantSlot, observationTime));
            sent.AddRange(RemoveCompanion(_ascendantGrants[id], observationTime));
            _ascendantLinks.Remove(id);
            // An active transformation has no running cooldown until it ends. End it
            // before dropping ownership so a refund and reallocation cannot skip it.
            if (_ascendantGrants[id].Gem.Effect.Id == "DemonFormPlayer") EndDemon(observationTime);
            ClearAscendantEffect(_ascendantGrants[id].Gem.Effect.Id);
            _ascendantGrants.Remove(id);
        }
        foreach (var (id, grant) in active) _ascendantGrants[id] = grant;
        if (_ascendantLinks.Count != linksBefore) SaveAscendantLinks();
        AscendantGrant? ByEffect(string key) => active.Values.FirstOrDefault(g => g.Gem.Effect.Id == key);
        _ascendantHound = ByEffect("SummonInfernalHoundPlayer")?.Id;
        _jade = ByEffect("EncaseInJadePlayer");
        _rift = ByEffect("TemporalRiftPlayer");
        _remnants = ByEffect("LifeRemnantsPlayer");
        _ward = ByEffect("SorceryWardPlayer");
        _elementalStorm = ByEffect("ElementalStormPlayer");
        if (ByEffect("DemonFormPlayer") is { } demon && Existing("DemonFormPlayer") is { } form)
            form.Count = Math.Min(form.Count, DemonLimit(demon));
        _granted.Clear();
        foreach (var g in active.Values) _granted[g.Gem.Effect.Id] = g;
        _nextPersistentCheck = 0;
        var changed = records.Where(r => !(_player.Skills ?? []).Any(s => s.Id == r.Id && SameRecord(s, r))).ToArray();
        _player = _player with { Skills = [.. others, .. records] };
        _clientSkills.ExceptWith(gone);
        _clientSkills.UnionWith(records.Select(s => s.Id));
        if (initial || !InWorld || changed.Length == 0 && gone.Count == 0) return sent;
        sent.Add(InstanceGemsPoe2.ActorSkills(PlayerId, changed, gone));
        var stale = _slots.Where(p => gone.Contains(p.Value)).Select(p => p.Key).ToList();
        foreach (var slot in stale) _slots.Remove(slot);
        if (stale.Count > 0) SaveSkillBar();
        sent.Add(FullSkillList(SkillIds));
        return sent;
    }

    private IReadOnlyList<byte[]> AscendantStatus()
    {
        var lines = _ascendantGrants.Values.Select(g => InstanceShopPoe2.ChatLine(
            $"{g.Gem.Name} lv {g.Level} ({(g.Automatic ? "automatic" : "skill bar")})")).ToList();
        foreach (var name in _pendingAscendant) lines.Add(InstanceShopPoe2.ChatLine($"{name}: not implemented."));
        if (lines.Count == 0) lines.Add(InstanceShopPoe2.ChatLine("No allocated ascendancy skill."));
        return lines;
    }
}
