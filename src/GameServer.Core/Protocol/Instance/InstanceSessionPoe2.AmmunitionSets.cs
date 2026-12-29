using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Ammunition per weapon set (client 27491293, static). The client's CrossbowManager holds an active and a previous ammunition for each
/// weapon set, by the low six bits of the skill's id (0x14211e350), and the clips by the whole id: with a record for each set (id | 0x40 |
/// set) a crossbow has its own ammunition and its own clips in each set, and what is left for another ammunition fills up within its set. The
/// lookup by a plain id (0x14229f7c0) picks the record of the set in hand, or of another set when that one cannot be used, and takes a record
/// without a set before any other: so the plain ones are not sent beside them. The skill list's entries stay one per gem (0x142522d20 cuts
/// the low byte). A use then names its set, and the server swaps to it (InstanceSessionPoe2.SkillSets.cs).
/// Within the server every id stays plain; the set is put on where a message goes out and taken off where one comes in. Inferred: that only
/// a set with a crossbow has these records.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether each weapon set has its own ammunition (env <c>Game_POE2_AMMO_PER_SET</c>; on unless "0". Seen wrong in the
    /// real client on 2026-12-27 and repaired since; the repair has not been seen yet).</summary>
    public static bool AmmoPerSet { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_AMMO_PER_SET") != "0";

    private sealed class LoadedAmmo
    {
        public readonly Dictionary<uint, int> Bolts = [];             // the loaded bolts by ammunition; one without an entry was never used here
        public readonly Dictionary<uint, double> ReloadsAt = [];      // the ones left behind: when they are full
        public readonly Dictionary<uint, double> GainsAt = [];        // the ones that reload bolt by bolt: when the next comes
        public readonly Dictionary<uint, int> Emergency = [];         // the bolts Emergency Reload empowered
        public uint Active;
    }

    private readonly LoadedAmmo[] _loaded = [new(), new(), new()];

    private static bool PerSet => AmmoPerSet && InstanceGemsPoe2.LocationSkillIds;
    private LoadedAmmo Loaded => _loaded[PerSet ? _weaponSet : 0];

    // Runs with a weapon set's hands, passives and ammunition.
    private void UnderSet(byte set, Action act)
    {
        if (set == _weaponSet) { act(); return; }
        byte own = _weaponSet;
        _weaponSet = set;
        ForgetCombatStats();
        try { act(); }
        finally
        {
            _weaponSet = own;
            ForgetCombatStats();
        }
    }

    // The sets that hold ammunition of their own; without the switch the one of the character.
    private IEnumerable<byte> AmmoSets() => !PerSet ? [_weaponSet] : Enumerable.Range(0, _loaded.Length).Where(k => k == _weaponSet || _loaded[k].Bolts.Count > 0).Select(k => (byte)k);

    // ---- The ids ----

    private const uint InSet = 0x40;

    // A skill's id without the weapon set of its record.
    private static uint PlainSkill(uint id) => PerSet && (id & 0xe0000000) == 0x80000000 && (id & InSet) != 0 ? id & ~0xffu : id;

    private static byte? SetNamed(uint id) => PlainSkill(id) != id ? (byte)(id & 0x3f) : null;

    // An ammunition's id, or its shot's, as the client knows it.
    private uint WithSet(uint id) => PerSet && IsAmmunition(AmmoOfShot(id)) ? id | InSet | _weaponSet : id;

    private byte? _namedSet;     // the weapon set the last use named, until a message without one

    // ---- The records ----

    // What the client holds of the ammunition gems, by the whole id.
    private readonly Dictionary<uint, GrantedSkillPoe2> _ammoRecords = [];
    private (object? Skills, byte Set, (uint, uint, uint) Weapons, int Passives, int Level) _ammoRecordsOf;

    private Dictionary<uint, GrantedSkillPoe2> AmmoRecordsNow()
    {
        var made = new Dictionary<uint, GrantedSkillPoe2>();
        for (byte set = 0; set < WeaponSetCount; set++)
        {
            byte of = set;
            // As any record's writing: the character's own summed stats stay, with the moment they are renewed at.
            _ = UnderSetOf(set, () =>
            {
                if (MainHandBase?.Wieldable != Poe2Items.CrossbowWieldable) return false;
                var hand = HandNow();
                List<GrantedSkillPoe2> own = [.. _gems.Keys.ToList().Select(slot => InstanceGemsPoe2.GemSkillId(slot)).Where(IsAmmunition).Select(id => GemSkill(id, hand)).OfType<GrantedSkillPoe2>()];
                foreach (var record in AmmunitionRecords(own, hand)) made[record.Id | InSet | of] = record with { Id = record.Id | InSet | of };
                return true;
            });
        }
        return made;
    }

    // The records without a set that the client holds, while each set has its own ammunition.
    private readonly HashSet<uint> _plainRecords = [];

    // An update of the player's skills, without the ammunition's plain records. An ammunition in a slot that held another gem takes
    // that gem's record away: it has the slot's plain id, which the client's lookup takes first, so the key named the old gem (seen on
    // 2026-12-27: a crossbow's key stayed grey over a bow's skill and sent nothing).
    internal byte[] SkillsUpdate(IReadOnlyList<GrantedSkillPoe2> added, IReadOnlyList<uint>? removed = null)
    {
        GloryEmptied(added);
        if (!PerSet) return InstanceGemsPoe2.ActorSkills(PlayerId, added, removed);
        List<GrantedSkillPoe2> plain = [.. added.Where(s => !IsAmmunition(AmmoOfShot(s.Id)))];
        List<uint> gone = [.. (removed ?? []).Union(added.Select(s => s.Id).Where(id => IsAmmunition(AmmoOfShot(id)) && _plainRecords.Contains(id)))];
        _plainRecords.ExceptWith(gone);
        _plainRecords.UnionWith(plain.Select(s => s.Id));
        return InstanceGemsPoe2.ActorSkills(PlayerId, plain, gone);
    }

    // The player as its object is written: the ammunition with a record for each set.
    private PlayerObjectPoe2 ShownPlayer()
    {
        if (!PerSet) return _player;
        _ammoRecords.Clear();
        foreach (var (id, record) in AmmoRecordsNow()) _ammoRecords[id] = record;
        _ammoRecordsOf = AmmoRecordsKey();
        List<GrantedSkillPoe2> plain = [.. (_player.Skills ?? []).Where(s => !IsAmmunition(AmmoOfShot(s.Id)))];
        _plainRecords.Clear();
        _plainRecords.UnionWith(plain.Select(s => s.Id));
        return _player with { Skills = [.. plain, .. _ammoRecords.Values] };
    }

    private (object?, byte, (uint, uint, uint), int, int) AmmoRecordsKey()
    {
        uint Weapon(byte set) => Equipment[Poe2Equipment.MainRow(set)].Items.FirstOrDefault()?.Id ?? 0;
        return (_player.Skills, _weaponSet, (Weapon(0), Weapon(1), Weapon(2)), _passives.Count, _level);
    }

    // The records of all sets follow the gems, the crossbows, the supports and each set's passives.
    private IEnumerable<byte[]> AmmoRecordsTick()
    {
        if (!PerSet || _gems.Count == 0 && _ammoRecords.Count == 0) yield break;
        var key = AmmoRecordsKey();
        if (key.Equals(_ammoRecordsOf)) yield break;
        _ammoRecordsOf = key;
        var now = AmmoRecordsNow();
        List<uint> gone = [.. _ammoRecords.Keys.Where(id => !now.ContainsKey(id))];
        List<GrantedSkillPoe2> changed = [.. now.Values.Where(r => !_ammoRecords.TryGetValue(r.Id, out var old) || !SameRecord(old, r))];
        _ammoRecords.Clear();
        foreach (var (id, record) in now) _ammoRecords[id] = record;
        if (gone.Count + changed.Count > 0) yield return InstanceGemsPoe2.ActorSkills(PlayerId, changed, gone);
    }

    // The skills whose weapon check the client runs again, by the ids it holds.
    private IReadOnlyList<uint> HeldByClient(IEnumerable<uint> skills) => !PerSet ? [.. skills.Order()]
        : [.. skills.Where(id => !IsAmmunition(AmmoOfShot(id))).Concat(_ammoRecords.Keys).Order()];
}
