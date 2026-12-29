using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using System.Buffers.Binary;
using System.Reflection;
using Xunit;

namespace GameServer.Core.Tests;

/// <summary>The scenes and measures that the tests of the Spirit gems share (SpiritConfirmPoe2Tests and the classes beside it).</summary>
public abstract class SpiritKitPoe2
{
    // ---- SpiritConfirmPoe2Tests ----

    internal static bool Ready => PresetWorldPoe2.Ready;
    internal static Poe2Gems.Gem Gem(string effect) => PresetWorldPoe2.Gems.Gems.Single(g => g.Effect.Id == effect);
    internal static uint Slot(int slot) => InstanceGemsPoe2.GemSkillId((byte)slot);

    internal static Poe2Monster Still(int x, uint life, MonsterRarity rarity = MonsterRarity.Normal) => new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 60,
        new MonsterObjectPoe2(x, 200, life, MonsterObjectPoe2.BaseComponents) { Rarity = rarity }) { LevelStats = new(60, 1000, 0, 0, 0, 0, 0) };

    // A skill in slot 0 at its level, the Spirit gem (or none) in slot 1, a socketed spell in it, one more skill in slot 2.
    internal static InstanceSessionPoe2 Fight(string skill, int skillLevel, string? spirit, int level, string? socketed = null, string? second = null, params Poe2Monster[] monsters) =>
        Fight(1, skill, skillLevel, spirit, level, socketed, second, monsters);

    // The same with the two spells at a level.
    internal static InstanceSessionPoe2 Fight(int spells, string skill, int skillLevel, string? spirit, int level, string? socketed, string? second, params Poe2Monster[] monsters)
    {
        List<SavedGem> gems = [new(Gem(skill).Hash, skillLevel, 0)];
        if (spirit is not null) gems.Add(new(Gem(spirit).Hash, level, 1));
        if (socketed is not null) gems.Add(new(Gem(socketed).Hash, spells, 1, 0));
        if (second is not null) gems.Add(new(Gem(second).Hash, spells, 2));
        if (spirit is not null) gems.AddRange(QualityOf(spirit, 1));
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Warrior, gems, monsters.Length > 0 ? monsters : [Still(205, 100_000_000)]);
        s.Arrange("wear", 0.01, Mace);
        s.Arrange("mana", 0.01, "on");
        Run(s, 0.1, 1);
        return s;
    }

    internal static string Mace => PresetWorldPoe2.Items.Values.Where(t => t.Wieldable == 5 && Poe2Items.IsGearBase(t)).OrderByDescending(t => t.DropLevel).ThenBy(t => t.Row).First().Id;
    internal static void Run(InstanceSessionPoe2 s, double from, double to) { for (double t = from; t < to; t += 1 / 30.0) s.Tick(t); }

    internal static int Use(InstanceSessionPoe2 s, uint skill, double at, double seconds = 2.4)
    {
        int before = s.MonsterLife(0);
        s.Handle(PresetWorldPoe2.UseOn(skill, s.MonsterId(0), 205, 200), at);
        s.Handle(Convert.FromHexString("01AC00"), at + 0.1);
        Run(s, at + 0.1, at + seconds);
        return before - s.MonsterLife(0);
    }

    internal static void Gain(InstanceSessionPoe2 s, string from, double units, double at) => WornStats.Call(s, "GainEnergy",
        typeof(InstanceSessionPoe2).GetField(from, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetRawConstantValue()!, units, 0u, 0, at, null);

    internal static InstanceSessionPoe2 Blinker(int level)
    {
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Warrior, [new(Gem("BlinkReservationPlayer").Hash, level, 0), .. QualityOf("BlinkReservationPlayer", 0)], [Still(300, 1000)]);
        Run(s, 0.1, 1);
        return s;
    }

    internal static (int X, int Y) Blink(InstanceSessionPoe2 s, int x, int y, double at)
    {
        s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.FurtherSkillId(0), x, y), at);
        s.Handle(Convert.FromHexString("01AC00"), at + 0.05);
        Run(s, at, at + 1);
        return s.Walk.Cell(at + 1);
    }

    internal static void Roll(InstanceSessionPoe2 s, double at, int x = -3) { s.Handle(PresetWorldPoe2.UseAt(Poe2StartingSkills.DodgeRollId, x, 0), at); s.Tick(at + 0.06); }

    // The one value of each 0x1eb with this buff: before the count of its empty list.
    internal static List<int> ShownValues(InstanceSessionPoe2 s, IEnumerable<byte[]> sent, string buff) =>
        [.. sent.Where(m => BinaryPrimitives.ReadUInt16BigEndian(m) == InstanceBuffsPoe2.AddBuffId
            && BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(15)) == s.Buffs.Find(buff)!.Row).Select(m => BinaryPrimitives.ReadInt32BigEndian(m.AsSpan(m.Length - 8)))];

    internal static Poe2Monster Low(int x) => new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 10,
        new MonsterObjectPoe2(x, 200, 100_000_000, MonsterObjectPoe2.BaseComponents)) { LevelStats = new(10, 1000, 0, 0, 0, 0, 0) };

    internal static int Spirits(InstanceSessionPoe2 s) => s.MinionsOf(Slot(1)).Count;

    internal static InstanceSessionPoe2 Warriors(int level, bool on = true, int warriors = 20, string minion = "Skeletal Warrior")
    {
        List<SavedGem> gems = [new(PresetWorldPoe2.Gems.Gems.First(g => g.Name == minion).Hash, warriors, 0)];
        if (on) gems.AddRange([new(Gem("GrimFeastPlayer").Hash, level, 1), .. QualityOf("GrimFeastPlayer", 1)]);
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Witch, gems, [Still(500, 1_000_000)]);
        s.Arrange("mana", 0.01, "on");
        Run(s, 0.1, 2);
        Assert.NotEmpty(s.MinionsOf(Slot(0)));
        return s;
    }

    internal static int LifeOf(InstanceSessionPoe2 s)
    {
        var m = WornStats.Call(s, "FindMinion", s.MinionsOf(Slot(0))[0])!;
        return (int)m.GetType().GetProperty("MaximumLife")!.GetValue(m)!;
    }

    // The first minion dies where the player stands, so that he is in reach of what it leaves.
    internal static void Dies(InstanceSessionPoe2 s, double at)
    {
        var first = ((System.Collections.IList)SkillsEastWorldPoe2.Field(s, "_minions")!)[0]!;
        var walk = (MonsterWalk)first.GetType().GetField("Walk")!.GetValue(first)!;
        walk.Place((201, 200), at);
        _ = ((IEnumerable<byte[]>)WornStats.Call(s, "Unsummon", 0, at)!).Count();
    }

    internal static bool Resurrects(InstanceSessionPoe2 s, double at)
    {
        bool used = s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.FurtherSkillId(1), -3, 0), at).Any(m => m[0] == 1 && m[1] == 0xc8);
        s.Handle(Convert.FromHexString("01AC00"), at + 0.05);
        return used;
    }

    // ---- ActiveBlockPoe2Tests ----

    internal const ushort RaisesShield = 50721, Parries = 26869;   // ShieldImplicitDisplayRaiseShield1, BucklerImplicitDisplayParry1

    internal static Poe2Items.ItemType OffHandOf(ushort @implicit) => PresetWorldPoe2.Items.Values.Where(t => (t.Implicits ?? []).Any(i => i.Hash == @implicit) && !t.Id.Contains("Unique") && Item.CanSerialize(t.Components))
        .OrderByDescending(t => t.DropLevel).ThenBy(t => t.Row).First();

    internal static void WearOffHand(InstanceSessionPoe2 s, ushort @implicit)
    {
        var type = OffHandOf(@implicit);
        Assert.True(SceneSetup.PutOn(s, Poe2Items.Create(type), type, Poe2Equipment.OffRow(0), []));
        SceneSetup.Dressed(s, []);
    }

    // The skill of the off hand held towards a cell beside the player's (200, 200).
    internal static void HoldBlock(InstanceSessionPoe2 s, int dx, int dy, double now)
    {
        s.Handle(PresetWorldPoe2.UseAt(Poe2StartingSkills.BlockingSkillId, dx, dy), now);
        Run(s, now, now + 0.2);
    }

    // The life and energy shield a hit of the i-th monster takes.
    internal static int Struck(InstanceSessionPoe2 s, int i, double now, int damage = 60, int reach = 6, Poe2Monsters.ShotProjectile? shot = null)
    {
        int before = s.PlayerLife + s.PlayerEnergyShield;
        WornStats.Call(s, "DamagePlayer", new Poe2Monsters.Attack(damage, damage, 1500, reach, 0, 0, Projectile: shot), now, i, true);
        return before - s.PlayerLife - s.PlayerEnergyShield;
    }

    // ---- BriarpatchPoe2Tests ----

    internal static void DealtPhysical(InstanceSessionPoe2 s, int dealt, double now, double share = 1) => WornStats.Call(s, "LeechFromHit", null, 0, dealt, share, now);

    // ---- CorruptedBloodPoe2Tests ----

    // The life the i-th monster loses to `damage`.
    internal static int Hurt(InstanceSessionPoe2 s, int i, int damage, double at, bool hit = true, bool lifeLoss = false, bool keepsBlood = false)
    {
        int before = s.MonsterLife(i);
        All<byte[]>(WornStats.Call(s, "DamageMonster", i, damage, at, 0, true, hit, lifeLoss, keepsBlood));
        return before - s.MonsterLife(i);
    }

    // ---- HandOfChayulaPoe2Tests ----

    internal static int Strike(InstanceSessionPoe2 s, double at, int x = 230)
    {
        int before = s.MonsterLife(0);
        s.Handle(PresetWorldPoe2.UseOn(Slot(1), s.MonsterId(0), x, 200), at);
        s.Handle(Convert.FromHexString("01AC00"), at + 0.1);
        Run(s, at + 0.1, at + 2);
        return before - s.MonsterLife(0);
    }

    // ---- HollowFormPoe2Tests ----

    internal static bool Is(byte[] m, ushort id) => m.Length >= 2 && (m[0] << 8 | m[1]) == id;

    // ---- LingeringIllusionPoe2Tests ----

    internal static InstanceSessionPoe2 Illusionist(int level, bool on = true) =>
        Fight("ArmourBreakerPlayer", 1, on ? "LingeringIllusionPlayer" : null, level, null, null, Still(300, 1_000_000));

    // The monster's hit of `damage` chaos on the illusion, wherever it stands.
    internal static void HitIllusion(InstanceSessionPoe2 s, uint id, int damage, double at)
    {
        const BindingFlags hidden = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic;
        var hit = new Poe2HitTypes.Hit(null, new Dictionary<Poe2DamageType, int> { [Poe2DamageType.Chaos] = 100 }, new Dictionary<string, int>());
        s.HitTypes = new([], new Dictionary<string, Poe2HitTypes.VarietyHits> { ["Metadata/Monsters/Zombies/CourtGuardZombieUnarmed"] = new(hit, hit) });
        object state = ((System.Collections.IList)typeof(InstanceSessionPoe2).GetField("_monsterStates", hidden)!.GetValue(s)!)[0]!;
        state.GetType().GetField("SwingFrom")!.SetValue(state, typeof(InstanceSessionPoe2).GetMethod("MinionCell", hidden)!.Invoke(null, [WornStats.Call(s, "FindMinion", id), at]));
        WornStats.Call(s, "MonsterHitMinion", 0, new Poe2Monsters.Attack(damage, damage, 1000, 10, 0, 0), id, at);
    }

    // ---- MetaTotemsPoe2Tests ----

    // Always the middle of every range: no critical hits, no luck.
    internal sealed class Middle() : Random(1)
    {
        public override int Next(int low, int high) => (int)(((long)low + high - 1) / 2);
        public override double NextDouble() => 0.5;
    }

    internal static void Even(InstanceSessionPoe2 s)
    {
        WornStats.Set(s, "_random", new Middle());
        s.CombatRandom = new Middle();
    }

    // ---- NodeSpiritGemsPoe2Tests ----

    internal static object Field(InstanceSessionPoe2 s, string name) => typeof(InstanceSessionPoe2).GetField(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(s)!;
    internal static T[] All<T>(object? sent) => [.. (IEnumerable<T>)sent!];

    // A hit of `damage` on the player that nothing evades, all of one type.
    internal static void Struck(InstanceSessionPoe2 s, int damage, Poe2DamageType type, double at)
    {
        s.HitTypes = new([(30, 15)], new Dictionary<string, Poe2HitTypes.VarietyHits>
        {
            ["Metadata/Monsters/Zombies/CourtGuardZombieUnarmed"] = new(new(null, new Dictionary<Poe2DamageType, int> { [type] = 100 }, new Dictionary<string, int>()), null),
        });
        All<byte[]>(WornStats.Call(s, "DamagePlayer", new Poe2Monsters.Attack(damage, damage, 2000, 7, 21391, 26777), at, 0, false));
    }

    // ---- OrdnancePoe2Tests ----

    internal static void Gain(InstanceSessionPoe2 s, int scraps, double at) { for (int n = 0; n < scraps; n++) WornStats.Call(s, "GainScrap", at); }

    // ---- RemnantsShownPoe2Tests ----

    /// <summary>The client's lists: one a task, an entry that goes is replaced by the last. An index past the end, a task it does
    /// not have or data left over, which the client does not check, fail here.</summary>
    internal sealed class RemnantClient(uint player)
    {
        public readonly Dictionary<ushort, List<(int X, int Y, uint Extra)>> Tasks = [];
        public int Collected, Gone;
        public uint Reveal;

        public IEnumerable<(int X, int Y)> All => Tasks.Values.SelectMany(l => l).Select(r => (r.X, r.Y));

        static readonly HashSet<ushort> Kinds = [.. Enum.GetValues<RemnantKindPoe2>().Select(k => (ushort)k)];

        public void Read(IEnumerable<byte[]> sent)
        {
            foreach (byte[] m in sent)
            {
                // u16 message, u32 object, u32, u8, u16; the task's u16; a u16 length.
                if (m.Length < 17) continue;
                ushort id = BinaryPrimitives.ReadUInt16BigEndian(m), kind = BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(13));
                if (id is not (0x2ff or 0x300) || !Kinds.Contains(kind)) continue;
                Assert.Equal(player, BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)));
                var data = new TaskData(m);
                if (id == 0x2ff)
                {
                    Assert.True(Tasks.TryAdd(kind, []), "the task is there already: the client would throw its list away");
                    // 0x14193cef0, 0x14193d660, 0x141acd840
                    for (uint left = data.U32(); left > 0; left--) Tasks[kind].Add(Entry(data, kind));
                    if (kind == 0xd0fe) Reveal = data.U32();     // 0x1419553ef
                    data.End();
                    continue;
                }
                // 0x14193caf0, 0x14193d260, 0x141acd410: a u8 below 6 by the jump table 0x14193ced0, 0x14193d648 or 0x141acd828.
                var list = Tasks[kind];
                switch (data.U8())
                {
                    case 0 or 1: list.Add(Entry(data, kind)); break;
                    case 2: Collected++; Take(list, data.U16()); break;
                    case 3: Gone++; Take(list, data.U16()); break;
                    case 4: int at = data.U16(); data.U32(); data.U32(); data.U16(); Collected++; Take(list, at); break;
                    case 5: break;
                    default: Assert.Fail("the client knows no such update"); break;
                }
                data.End();
            }
        }

        // The cell and the art variation, then the kind's own part (vtable +0x58).
        static (int X, int Y, uint Extra) Entry(TaskData data, ushort kind)
        {
            int x = (int)data.U32(), y = (int)data.U32();
            Assert.Equal(0, data.U16());
            uint extra = kind switch { 0x643b or 0x279f => data.U8(), 0x2467 or 0xd0fe => data.U32(), _ => 0 };
            if (kind == 0xd0fe) Assert.Equal(0u, data.U32());      // the collector: the player
            return (x, y, extra);
        }

        static void Take(List<(int X, int Y, uint Extra)> list, int at)
        {
            Assert.InRange(at, 0, list.Count - 1);
            list[at] = list[^1];
            list.RemoveAt(list.Count - 1);
        }
    }

    /// <summary>The data of a task's message as the client's reader takes it: raw and little-endian; a read past the end is its
    /// "Buffer Underflow", which ends the client, and what is left over is a field we have and it has not.</summary>
    internal sealed class TaskData
    {
        private readonly byte[] _data;
        private int _at;

        public TaskData(byte[] message)
        {
            _data = message[17..];
            Assert.Equal(_data.Length, BinaryPrimitives.ReadUInt16BigEndian(message.AsSpan(15)));
        }

        private ReadOnlySpan<byte> Next(int n)
        {
            Assert.True(_at + n <= _data.Length, $"Buffer Underflow: {n} bytes at {_at} of {Convert.ToHexString(_data)}");
            _at += n;
            return _data.AsSpan(_at - n, n);
        }

        public byte U8() => Next(1)[0];
        public ushort U16() => BinaryPrimitives.ReadUInt16LittleEndian(Next(2));
        public uint U32() => BinaryPrimitives.ReadUInt32LittleEndian(Next(4));
        public void End() => Assert.True(_at == _data.Length, $"{_data.Length - _at} bytes left over of {Convert.ToHexString(_data)}");
    }

    // ---- SacrificePoe2Tests ----

    internal static InstanceSessionPoe2 Sacrifices(int? level, string user = "DetonateDeadPlayer")
    {
        List<SavedGem> gems = [new(PresetWorldPoe2.Gems.Gems.First(g => g.Name == "Skeletal Warrior").Hash, 1, 0), new(Gem(user).Hash, 1, 2)];
        if (level is { } l) gems.AddRange([new(Gem("SacrificePlayer").Hash, l, 1), .. QualityOf("SacrificePlayer", 1)]);
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Witch, gems, [Still(212, 1_000_000)]);
        s.Arrange("mana", 0.01, "on");
        Run(s, 0.1, 2);
        Assert.NotEmpty(s.MinionsOf(Slot(0)));
        return s;
    }

    // ---- SpiritAmountsPoe2Tests ----

    internal const double Unit = 1;                                                     // cells

    // ---- SpiritGapsPoe2Tests ----

    internal static Poe2Monster Hard(int x, uint life, int armour, int evasion) => Still(x, life) with { LevelStats = new(60, 1000, 0, 0, 0, evasion, armour) };

    internal static InstanceSessionPoe2 With(InstanceSessionPoe2 s, params (string Stat, int Value)[] stats)
    {
        foreach (var (stat, value) in stats) s.BonusPlayerStats[stat] = value;
        return s;
    }

    internal static T Field<T>(InstanceSessionPoe2 s, string name) =>
        (T)typeof(InstanceSessionPoe2).GetField(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(s)!;

    // ---- SpiritQualityPoe2Tests ----

    [ThreadStatic] internal static int _quality;

    /// <summary>The save's row for the quality of a gem in a slot, while <see cref="At"/> asks for one.</summary>
    internal static IEnumerable<SavedGem> QualityOf(string gem, int slot) => _quality > 0 ? [new(Gem(gem).Hash, _quality, slot, Poe2Gems.QualitySocket)] : [];

    internal static T At<T>(int quality, Func<T> make)
    {
        _quality = quality;
        try { return make(); }
        finally { _quality = 0; }
    }

    internal static void Each(object? messages) { if (messages is IEnumerable<byte[]> m) foreach (var _ in m) { } }

    // ---- StandardsPoe2Tests ----

    internal static int Stat(InstanceSessionPoe2 s, string stat, double at) => s.CombatStats(at).GetValueOrDefault(stat);

    // Body armour, helmet, gloves and boots with most of a defence; what the worn pieces have together.
    internal static int Dressed(InstanceSessionPoe2 s, bool evasion, double at)
    {
        var pieces = new List<(string Id, byte Row)>();
        foreach (var (kind, row) in new[] { (Poe2Equipment.Kind.BodyArmour, Poe2Equipment.BodyArmourRow), (Poe2Equipment.Kind.Helmet, Poe2Equipment.HelmRow),
            (Poe2Equipment.Kind.Gloves, Poe2Equipment.GlovesRow), (Poe2Equipment.Kind.Boots, Poe2Equipment.BootsRow) })
        {
            var best = PresetWorldPoe2.Items.Values.Where(t => Poe2Items.IsGearBase(t) && Poe2Equipment.KindOf(t) == kind)
                .OrderByDescending(t => evasion ? t.Armour?.Evasion : t.Armour?.Armour).ThenBy(t => t.Row).First();
            pieces.Add((best.Id, row));
        }
        Assert.True(s.Arrange("wear", at, string.Join(" + ", pieces.Select(p => p.Id).Prepend(Mace))).Result.Ok);      // exactly these are worn
        int sum = 0;
        foreach (var (_, row) in pieces)
        {
            var (armour, evade, _) = ((int, int, int))WornStats.Call(s, "WornDefences", row)!;
            sum += evasion ? evade : armour;
        }
        Assert.True(sum > 100, $"{sum}");
        return sum;
    }
}
