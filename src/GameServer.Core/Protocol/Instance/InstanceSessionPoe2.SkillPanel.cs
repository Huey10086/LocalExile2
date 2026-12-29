using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>What the client's skill panel needs of the server beyond the skills' own records (build 27491293).</summary>
public sealed partial class InstanceSessionPoe2
{
    private object? _socketedSkillsSeen;                               // the player's skills the records were made for
    private readonly Dictionary<uint, GrantedSkillPoe2> _socketedSkills = [];

    // The skills socketed in the meta gems, each under the id of its place (InstanceGemsPoe2.SocketedSkillId). A meta gem that
    // is off is marked "Missing socketed skill" (reason 5 of 0x140bfd240) and cannot be switched on until the Actor has another
    // skill of its slot; for Mirage Deadeye and Projected Mirage it must suit the weapon in hand too (0x140bfd960). They are for
    // the panel only: not among the player's skills, so nothing here uses them and the bar does not offer them.
    private IEnumerable<byte[]> SocketedSkillsTick()
    {
        if (ReferenceEquals(_socketedSkillsSeen, _player.Skills) || !InstanceGemsPoe2.LocationSkillIds) yield break;
        _socketedSkillsSeen = _player.Skills;
        var hand = HandOf(_player.Skills);
        var now = new Dictionary<uint, GrantedSkillPoe2>();
        void Add(uint meta, int slot, IReadOnlyDictionary<int, (Poe2Gems.Gem Gem, int Level)> sockets)
        {
            List<(Poe2Gems.Gem Gem, int Level)> supports = [.. sockets.Values.Where(s => s.Gem.Kind == Poe2Gems.SupportKind)];
            foreach (var (socket, inner) in sockets.Where(s => s.Value.Gem.Kind != Poe2Gems.SupportKind))
                if (InstanceGemsPoe2.Skill(inner.Gem, EquippedLevel(inner.Gem, inner.Level, supports), slot, hand, supports,
                        playerRecoveryPercent: PlayerCooldownRecovery(), playerStats: SkillPlayerStats()) is { } record)
                    now[InstanceGemsPoe2.SocketedIn(meta, socket)] = record with { Id = InstanceGemsPoe2.SocketedIn(meta, socket) };
        }
        foreach (var (slot, meta) in _gems)
            if (meta.Gem.Effect.Is("Meta") && _supports.TryGetValue(slot, out var sockets)) Add(InstanceGemsPoe2.GemSkillId(slot), slot, sockets);
        // The client composes the id of one in an item's meta skill in the same way (build 27643583: 0x1422ebaf0).
        foreach (byte place in ModSkillPlaces)
            if (ModSkillOf(place) is { } own && own.Gem.Effect.Is("Meta")) Add(ModSkillId(place), 0, NestedGems(own.Nested));
        var had = new Dictionary<uint, GrantedSkillPoe2>(_socketedSkills);
        _socketedSkills.Clear();
        foreach (var (id, record) in now) _socketedSkills[id] = record;
        foreach (var (id, record) in now) _socketedSkills[id] = WithPanelDamage(record);   // it finds the gem by the ids above
        List<uint> gone = [.. had.Keys.Where(id => !now.ContainsKey(id))];
        List<GrantedSkillPoe2> changed = [.. _socketedSkills.Values.Where(r => !had.TryGetValue(r.Id, out var old) || !SameRecord(old, r))];
        if (gone.Count == 0 && changed.Count == 0) yield break;
        yield return SkillsUpdate(changed, gone);
    }

    // A switched skill's record once more, before its buff comes or goes. The panel writes "Right Click to activate" or
    // "... to deactivate" only when the skill's object is another one than before (0x140be1008), and an added record makes a
    // new one; without it the text stays as it was when the row was first drawn. Whether the official server sends it is not
    // known.
    private IEnumerable<byte[]> SwitchedSkillRecord(uint skillId)
    {
        if (_player.Skills?.FirstOrDefault(s => s.Id == skillId) is not { } record) yield break;
        foreach (var held in _glory.Values) held.Told = null;   // an added record may set the client's amount to 0
        yield return SkillsUpdate([record]);
    }
}
