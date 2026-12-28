using System.Buffers.Binary;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Riding the Rhoa (InstanceSessionPoe2.RhoaRide.cs): off by default and then nothing is different; mounting, dismounting, what
/// ends the ride, and what the Rhoa is meanwhile.</summary>
[Collection(SharedState.Name)]
public sealed class RhoaRidePoe2Tests : IDisposable
{
    readonly bool _extras = MonsterObjectPoe2.AllowNoDataExtras;
    public RhoaRidePoe2Tests() => MonsterObjectPoe2.AllowNoDataExtras = true;
    public void Dispose() => MonsterObjectPoe2.AllowNoDataExtras = _extras;

    const string Rhoa = "RhoaMountPlayer", Bow = "Metadata/Items/Weapons/TwoHandWeapons/Bows/FourBow1",
        Spear = "Metadata/Items/Weapons/OneHandWeapons/OneHandSpears/FourSpear1", Mace = "Metadata/Items/Weapons/OneHandWeapons/OneHandMaces/FourOneHandMace1";
    static uint IsMounted => Protocol.Poe2Build.Stat(0x51c5);
    static uint FromRhoa => Protocol.Poe2Build.Stat(0x56e7);

    static bool Ready => SkillsWestWorldPoe2.Ready;

    static SavedItem Item(string id, byte row) => new(row + 1u, 0, 0, PresetWorldPoe2.Items[id].Hash, 1, 1);

    static InstanceSessionPoe2 With(string weapon, string? second = null, bool on = true, bool arrives = false, IReadOnlyList<Poe2Monster>? monsters = null)
    {
        List<SavedItem> items = [Item(weapon, Poe2Equipment.MainRow(0))];
        if (second is not null) items.Add(Item(second, Poe2Equipment.MainRow(1)));
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Ranger, [new SavedGem(SkillsWestWorldPoe2.Gem(Rhoa).Hash, 20, 0)],
            monsters ?? [SkillsWestWorldPoe2.Still(600, 600)], items: items);
        s.PlayerClips = PresetWorldPoe2.Clips;     // mounting takes the Mount clip's length, and is refused without it
        s.SetUpPassiveRules(PresetWorldPoe2.PassiveTree, true, true, true);     // as the Gateway runs it: a stat that is gone goes out as 0
        (s.RhoaRide, s.ArrivesRiding) = (on, arrives);
        return s;
    }

    static List<byte[]> Run(InstanceSessionPoe2 s, double from, double to)
    {
        List<byte[]> sent = [];
        for (double t = from; t < to; t += 0.05) sent.AddRange(s.Tick(t));
        return sent;
    }

    static ushort Id(byte[] m) => BinaryPrimitives.ReadUInt16BigEndian(m);

    static (int X, int Y) Cell(InstanceSessionPoe2 s, double now) => ((int, int))WornStats.Call(s, "TargetCell", Out(s), now)!;

    static byte[] Click(InstanceSessionPoe2 s, double now) => PresetWorldPoe2.UseOn(InstanceSessionPoe2.MountSkillId, Out(s), Cell(s, now).X, Cell(s, now).Y);

    static byte[] Walks(int dx, int dy)
    {
        var w = new LoginWriter().U16(InstanceMovementPoe2.DirectionMoveId).U8(0);
        foreach (int v in new[] { dx, dy, 0, 0 }) InstanceProtocol.CompactInt(w, v);
        return w.U8(0).ToArray();
    }

    static byte[] Down => PresetWorldPoe2.UseAt(InstanceSessionPoe2.DismountSkillId, 5, 0);

    static uint Out(InstanceSessionPoe2 s) => Assert.Single(s.MinionsOf(InstanceGemsPoe2.GemSkillId(0)));

    static int? Mounted(IEnumerable<byte[]> sent)
    {
        int? value = null;
        foreach (var m in sent.Where(m => Id(m) == InstanceCombatPoe2.StatsUpdateId))
            if (GearSpiritPoe2Tests.StatsOf(m).TryGetValue(IsMounted, out int v)) value = v;
        return value;
    }

    // Stands eleven cells away, walks up and hits for one.
    static Poe2Monster Foe => SkillsWestWorldPoe2.Still(240, 200, 10_000_000) with
    {
        Variety = new Poe2Monsters.Variety("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736,
            [.. MonsterObjectPoe2.BaseComponents], AttackSpeed: 1000, MaximumAttackDistance: 10, MovementSpeed: 30, MaxAgroRange: 60),
        Attack = new Poe2Monsters.Attack(1, 1, 1000, 10, 21391, 26777),
    };

    // From the click to the saddle: the way to 9 cells from it, then the clip's 1.0 s.
    static InstanceSessionPoe2 Riding(string weapon, string? second = null, IReadOnlyList<Poe2Monster>? monsters = null)
    {
        var s = With(weapon, second, monsters: monsters);
        Run(s, 0.05, 6);
        s.Handle(Click(s, 6), 6);
        Run(s, 6.05, 12);
        Assert.Equal(Out(s), s.RiddenRhoa);
        return s;
    }

    [Fact]
    public void Off_a_click_on_it_does_nothing_new_and_its_creation_has_no_rider()
    {
        if (!Ready) return;
        var s = With(Bow, on: false, arrives: true);
        var sent = Run(s, 0.05, 6);
        s.Handle(Click(s, 6), 6);
        sent.AddRange(Run(s, 6.05, 12));
        Assert.Null(s.RiddenRhoa);
        Assert.Null(Mounted(sent));
        // The same messages as with the switch on and nobody mounting, but for whose the Rhoa is.
        List<byte[]> off = Run(With(Bow, on: false), 0.05, 12), on = Run(With(Bow), 0.05, 12);
        Assert.Equal(off.Count, on.Count);
        foreach (var (a, b) in off.Select(Convert.ToHexString).Zip(on.Select(Convert.ToHexString)))
            if (!b.Contains(OwnedByHim)) Assert.Equal(a, b);
            else
            {
                Assert.StartsWith(a[..34], b);      // up to the length of the creation data, which is one to three bytes
                Assert.EndsWith(a[40..], b.Replace(OwnedByHim, "00"));
            }
    }

    // One entry of base data: the key "owner" (0x40f0fc9c) and an object, the player's (0x1000).
    const string OwnedByHim = "019CFCF04000010100100000";

    // The client lets nobody but its owner point at the Rhoa (0x1401ef5a5): without the entry a click on it asked for nothing.
    [Theory]
    [InlineData(true, false, 1)]
    [InlineData(true, true, 1)]
    [InlineData(false, false, 0)]
    public void Its_creation_data_name_its_owner(bool on, bool arrives, int times)
    {
        if (!Ready) return;
        var s = With(Bow, on: on, arrives: arrives);
        var sent = Run(s, 0.05, 6);
        Assert.NotEqual(0u, Out(s));
        Assert.Equal(times, sent.Count(m => Convert.ToHexString(m).Contains(OwnedByHim)));
    }

    [Fact]
    public void Only_a_ridden_ones_creation_data_differ_by_one_flag_and_the_riders_id()
    {
        var plain = new MonsterObjectPoe2(10, 20, 100, MonsterObjectPoe2.BaseComponents);
        byte[] without = plain.Blob(), with = (plain with { Rider = 0x1000 }).Blob();
        Assert.Equal(without, (plain with { Rider = null }).Blob());
        Assert.Equal(without.Length + 4, with.Length);
        // The Actor's last fourteen bytes are 0 in the one, and in the other have the flag; the id is behind them.
        int id = Convert.ToHexString(with).IndexOf("00080000000000000000000000000010", StringComparison.Ordinal) / 2;
        Assert.True(id > 0);
        byte[] back = [.. with[..(id + 1)], 0, .. with[(id + 2)..(id + 14)], .. with[(id + 18)..]];
        Assert.Equal(without, back);
    }

    [Fact]
    public void Without_the_clips_length_he_does_not_mount()
    {
        if (!Ready) return;
        var s = With("Metadata/Items/Weapons/TwoHandWeapons/Bows/FourBow1");
        s.PlayerClips = Poe2PlayerClips.Empty;
        Run(s, 0.05, 6);
        Assert.DoesNotContain(s.Handle(Click(s, 6), 6), m => Id(m) == InstanceSkillsPoe2.ActionStartedId);
        Run(s, 6, 10);
        Assert.Null(s.RiddenRhoa);
    }

    [Theory]
    [InlineData(Bow)]
    [InlineData(Spear)]
    public void He_walks_up_mounts_and_rides_when_the_clip_has_ended(string weapon)
    {
        if (!Ready) return;
        var s = With(weapon);
        Run(s, 0.05, 6);
        var started = s.Handle(Click(s, 6), 6);
        Assert.Contains(started, m => Id(m) == InstanceSkillsPoe2.ActionStartedId);
        var rhoa = Cell(s, 6);
        double rides = 0;
        List<byte[]> sent = [];
        for (double t = 6.05; t < 12 && rides == 0; t += 0.05)
        {
            sent.AddRange(s.Tick(t));
            if (s.RiddenRhoa is not null) rides = t;
            else Assert.Equal(rhoa, Cell(s, t));     // it waits
        }
        Assert.Equal(Out(s), s.RiddenRhoa);
        Assert.InRange(rides, 7, 11);       // no sooner than the clip's 1.0 s
        var on = s.Walk.Cell(rides);        // the clip has carried him from nine cells beside it onto it
        Assert.InRange(Math.Sqrt(Math.Pow(on.X - rhoa.X, 2) + Math.Pow(on.Y - rhoa.Y, 2)), 0, 2.5);
        Assert.Equal(1, Mounted(sent));
        // It goes where he goes.
        var from = s.Walk.Cell(12);
        s.Handle(Walks(180, 0), 12);
        Run(s, 12, 13);
        Assert.True(s.Walk.Cell(12.95).X > from.X + 5);
        Assert.Equal(s.Walk.Cell(12.95), Cell(s, 12.95));
    }

    [Fact]
    public void Without_a_bow_or_a_spear_he_cannot_mount_with_one_in_the_other_set_he_swaps()
    {
        if (!Ready) return;
        var s = With(Mace);
        Run(s, 0.05, 6);
        Assert.Empty(s.Handle(Click(s, 6), 6));
        Run(s, 6.05, 12);
        Assert.Null(s.RiddenRhoa);
        Assert.Equal(1, Riding(Mace, Bow).WeaponSet);
    }

    [Fact]
    public void Dismounting_ends_it_at_once_and_the_Rhoa_goes_on()
    {
        if (!Ready) return;
        var s = Riding(Bow);
        var sent = s.Handle(Down, 12);
        Assert.Contains(sent, m => Id(m) == InstanceSkillsPoe2.ActionStartedId);
        Assert.Equal(0, Mounted(sent));
        Assert.Null(s.RiddenRhoa);
        Assert.Empty(s.Handle(Down, 14));       // not riding
        Assert.True(s.MinionLife(Out(s)) > 0);
    }

    [Fact]
    public void Taking_the_other_set_without_a_bow_or_spear_ends_the_ride()
    {
        if (!Ready) return;
        var s = Riding(Bow, Mace);
        s.Handle(Swap(1), 12);
        var sent = Run(s, 12.05, 12.2);
        Assert.Null(s.RiddenRhoa);
        Assert.Equal(0, Mounted(sent));
    }

    static byte[] Swap(byte set) => Convert.FromHexString("00FE00" + set.ToString("X2"));

    // The client walks by the skill's record: the penalty's key there is the product of the finals, the Rhoa's among them.
    [Fact]
    public void On_its_back_a_skill_does_not_slow_his_walk()
    {
        if (!Ready) return;
        static int? Last(IEnumerable<byte[]> sent) => sent.Where(m => Id(m) == InstanceCombatPoe2.StatsUpdateId)
            .Select(m => GearSpiritPoe2Tests.StatsOf(m).TryGetValue(FromRhoa, out int v) ? v : (int?)null).LastOrDefault(v => v is not null);
        var s = With(Bow);
        Run(s, 0.05, 6);
        s.Handle(Click(s, 6), 6);
        Assert.Equal(-100, Last(Run(s, 6.05, 12)));
        Assert.Equal(-100, Poe2SkillRecordStats.PenaltyChange(name => name == "movement_speed_penalty_+%_final_from_rhoa" ? -100 : 0, ["Attack"]));
        Assert.Equal(0, Poe2SkillRecordStats.PaceChangeWith(-70, -100));
        Assert.Equal(0, Last([.. s.Handle(Down, 12), .. Run(s, 12.05, 13)]));
    }

    [Fact]
    public void A_ridden_one_is_not_attacked_and_does_not_fight()
    {
        if (!Ready) return;
        var monster = Foe;
        var s = Riding(Bow, monsters: [monster]);
        int life = s.MinionLife(Out(s))!.Value, hers = s.MonsterLife(0);
        var sent = Run(s, 12, 22);
        Assert.Equal(life, s.MinionLife(Out(s)));
        Assert.Equal(hers, s.MonsterLife(0));
        Assert.Contains(sent, m => Id(m) == InstanceSkillsPoe2.ActionStartedId && BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) == s.MonsterId(0));   // it turned on the rider
        s.Handle(Down, 22);
        Run(s, 22.05, 32);
        Assert.True(s.MonsterLife(0) < hers, "it does not fight again");
    }

    [Fact]
    public void A_heavy_stun_is_possible_on_its_back_and_throws_him_off_where_he_is()
    {
        if (!Ready) return;
        var s = With(Bow);
        s.StunMessages = true;
        Run(s, 0.05, 6);
        Assert.False(s.PlayerHeavyStunnable(6));
        s.Handle(Click(s, 6), 6);
        Run(s, 6.05, 12);
        Assert.True(s.PlayerHeavyStunnable(12));
        var from = s.Walk.Cell(12);
        int most = s.PlayerLife * 7 / 10;
        WornStats.Call(s, "DamagePlayer", new Poe2Monsters.Attack(most, most, 1000, 7, 21391, 26777), 12.0, 0, true);
        Assert.True(s.PlayerHeavyStunned(12.1));
        Run(s, 12.05, 16);
        Assert.Null(s.RiddenRhoa);
        Assert.False(s.PlayerHeavyStunnable(16));
        Assert.Equal(from, s.Walk.Cell(16));     // recorded twice in the client: not a cell; on foot 13 back or 47 ahead
    }

    [Fact]
    public void A_freeze_ends_the_ride()
    {
        if (!Ready) return;
        var s = Riding(Bow);
        WornStats.Set(s, "_playerFrozenUntil", 13.0);
        Assert.Equal(0, Mounted(Run(s, 12, 12.2)));
        Assert.Null(s.RiddenRhoa);
    }

    [Fact]
    public void A_pause_holds_the_mounting_up()
    {
        if (!Ready) return;
        var s = With(Bow);
        Run(s, 0.05, 6);
        s.Handle(Click(s, 6), 6);
        Run(s, 6.05, 6.1);
        HeldSkillsPoe2TestsLockout.Pause(s, true, 6.1);
        HeldSkillsPoe2TestsLockout.Pause(s, false, 16.1);
        Run(s, 16.1, 16.6);
        Assert.Null(s.RiddenRhoa);
        Run(s, 16.6, 22);
        Assert.Equal(Out(s), s.RiddenRhoa);
    }

    [Fact]
    public void The_riders_death_ends_the_ride()
    {
        if (!Ready) return;
        var s = Riding(Bow);
        WornStats.Call(s, "DamagePlayer", new Poe2Monsters.Attack(1_000_000, 1_000_000, 1000, 7, 21391, 26777), 12.0, 0, false);
        Assert.True(s.PlayerLife <= 0);
        var sent = Run(s, 12, 12.2);
        Assert.Null(s.RiddenRhoa);
        Assert.Equal(0, Mounted(sent));
    }

    [Fact]
    public void Arriving_on_it_is_in_its_creation_data_and_only_the_first_time()
    {
        if (!Ready) return;
        var s = With(Bow, arrives: true);
        var sent = Run(s, 0.05, 3);
        Assert.Equal(Out(s), s.RiddenRhoa);
        Assert.Equal(1, Mounted(sent));
        byte[] rhoa = sent.First(m => Id(m) == InstanceProtocolPoe2.CreateObjectId);
        Assert.Contains("0008000000000000000000000000" + s.PlayerId.ToString("X8"), Convert.ToHexString(rhoa).Replace(Convert.ToHexString(BitConverter.GetBytes(s.PlayerId)), s.PlayerId.ToString("X8")));
        s.Handle(Down, 3);
        Run(s, 3.05, 6);
        Assert.Null(s.RiddenRhoa);
    }
}
