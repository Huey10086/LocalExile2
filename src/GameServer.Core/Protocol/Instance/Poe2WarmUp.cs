using System.Diagnostics;
using GameServer.Core.Accounts;
using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Plays a pack's death in a session of its own before anyone does (PORTING-POE2.md, "The pause when a pack dies"): the first one
/// after a start of the server otherwise waits for the runtime to compile what a kill runs. The session has no callbacks, so
/// nothing is saved, and generators of its own, so no player's session draws other numbers for it.
/// </summary>
public static class Poe2WarmUp
{
    const string Arrow = "Metadata/Items/Gems/SkillGemLightningArrow", Monster = "Metadata/Monsters/Zombies/Lumberjack/LumberingDrownedUnarmed",
        Archer = "Metadata/Monsters/Skeletons/Basic/GraveSkeletonBow";
    const byte Level = 80;
    const int Pack = 12, Hunters = 2, Side = 400;
    // Two of the arrow's supports, so that the hits read a supported skill.
    static readonly string[] Supports = ["Metadata/Items/Gems/SupportGemScattershotTwo", "Metadata/Items/Gems/SupportGemLightningInfusion"];

    /// <summary>The tables a player's session gets, and what else is set on one (buffs, uniques, the passive rules).
    /// <paramref name="Skilled"/> gives a monster its skills.</summary>
    public sealed record Tables(IReadOnlyDictionary<string, Poe2Items.ItemType> Items, Poe2Gems Gems, Poe2ModTable Mods, Poe2Passives Passives,
        IReadOnlyDictionary<string, Poe2Monsters.Variety> Varieties, IReadOnlyList<Poe2Monsters.LevelStats> Levels, IReadOnlyList<uint> LevelStarts,
        Action<InstanceSessionPoe2>? SetUp = null, Func<Poe2Monster, Poe2Monster>? Skilled = null);

    /// <summary>Kills <paramref name="rounds"/> packs and returns how many monsters died; <paramref name="sent"/> gets every tick's messages,
    /// <paramref name="used"/> what each skill use took the session in milliseconds, and how often it made the sheet.</summary>
    public static int Run(Tables tables, int rounds = 2, Action<IReadOnlyList<byte[]>>? sent = null, Action<double, int>? used = null)
    {
        int died = 0;
        for (int round = 0; round < rounds; round++) died += KillPack(tables, new Random(round), sent, used);
        return died;
    }

    static int KillPack(Tables tables, Random random, Action<IReadOnlyList<byte[]>>? sent, Action<double, int>? used)
    {
        var row = Poe2Classes.Of(CharacterClass.Ranger);
        var bow = Poe2Items.StartingWeapon(tables.Items, row.Index);
        var gem = tables.Gems.Gems.FirstOrDefault(g => g.Id == Arrow);
        IReadOnlyList<SavedGem> gems = gem is null ? [] : [new(gem.Hash, 1, 0),   // the first level asks for no attribute (Poe2GemRequirements)
            .. tables.Gems.Gems.Where(g => Supports.Contains(g.Id)).Select((g, socket) => new SavedGem(g.Hash, 1, 0, socket))];
        var sheet = Poe2CharacterStats.For(row, Level, []);
        var player = new PlayerObjectPoe2(200, 200, Life: (uint)sheet.MaximumLife, Mana: (uint)sheet.MaximumMana, EnergyShield: (uint)sheet.MaximumEnergyShield,
            Stats: sheet.Stats, ClassRow: row.Index, Experience: tables.LevelStarts.ElementAtOrDefault(Level - 1),
            Skills: [.. Poe2StartingSkills.For(row, bow, gems: tables.Gems),
                .. InstanceGemsPoe2.Skills(tables.Gems, Poe2SavedGems.ToRows(tables.Gems, gems, out _), InstanceGemsPoe2.HandOf(Poe2StartingSkills.For(row, bow)))]);
        var monsters = Enumerable.Range(0, Pack)
            .SelectMany(k => Poe2Monsters.InArea([new(Monster, null, null, 215 + k % 4 * 2, 197 + k / 4 * 2, 0)], tables.Varieties, Level, tables.Levels, []))
            .Select((m, k) => m with { Object = m.Object with { Life = 1, Rarity = k % 4 == 0 ? MonsterRarity.Rare : MonsterRarity.Normal } })
            // And some that live, behind a wall: they find a way round it, strike and shoot.
            .Concat((((string Type, int X)[])[(Monster, 182), (Archer, 165)]).SelectMany(h => Enumerable.Range(0, Hunters)
                .SelectMany(k => Poe2Monsters.InArea([new(h.Type, null, null, h.X, 198 + 4 * k, 0)], tables.Varieties, Level, tables.Levels, [])))
                .Select(m => m with { Object = m.Object with { Life = 1_000_000_000 } }))
            .Select(m => tables.Skilled?.Invoke(m) ?? m).ToList();
        double now = 0.1;
        var ground = new byte[Side * Side];
        for (int y = 0; y < Side; y++) for (int x = 0; x < Side; x++) ground[y * Side + x] = (byte)(x == 188 && y is > 194 and < 206 ? 0 : 9);
        var session = new InstanceSessionPoe2(player, objectType: row.ObjectType, monsters: monsters, random: random, levelStarts: tables.LevelStarts,
            walkable: (x, y) => (uint)x < Side && (uint)y < Side && ground[y * Side + x] > 0,
            itemTypes: tables.Items, passives: Nodes(tables.Passives), passiveNodes: tables.Passives, savedGems: gems, gemTable: tables.Gems, items: Worn(tables, bow, random), mods: tables.Mods)
        { MysteryBoxRandom = random, WalkArea = Poe2Pathfinder.Area.FromGrid(ground, Side, Side) };
        tables.SetUp?.Invoke(session);
        void Say(IReadOnlyList<byte[]> messages) => sent?.Invoke(messages);
        void Play(double seconds)
        {
            for (double end = now + seconds; now < end; now += InstanceSessionPoe2.FrameMs / 1000.0)
            {
                if (session.PlayerDueAt(now) is double due && due < now + InstanceSessionPoe2.FrameMs / 1000.0) Say(session.DueTick(due));
                Say(session.Tick(now));
            }
        }

        Say(session.Handle(Convert.FromHexString("009A000000000000000000"), 0));
        // The gem's skill first, then the bow's own attack for what is left.
        foreach (uint skill in (uint[])[InstanceGemsPoe2.GemSkillId(0), Poe2StartingSkills.WeaponAttackId])
            for (int use = 0; use < 6; use++)
            {
                int target = Enumerable.Range(0, Pack).FirstOrDefault(i => session.MonsterLife(i) > 0, -1);
                if (target < 0) break;
                var at = monsters[target].Object;
                byte[] message = Convert.FromHexString($"01A500{skill:X8}0400FF08{session.MonsterId(target):X8}{at.GridX:X8}{at.GridY:X8}");
                int sheets = session.SheetsMade;
                long start = Stopwatch.GetTimestamp();
                var answers = session.Answer(message, now);
                used?.Invoke(Stopwatch.GetElapsedTime(start).TotalMilliseconds, session.SheetsMade - sheets);
                Say(answers);
                Say(session.Handle([0x01, 0xbe, 0x00], now));
                Play(1);
            }
        // Until the living ones have come and struck.
        Play(4);
        return monsters.Count == 0 ? 0 : Enumerable.Range(0, Pack).Count(i => session.MonsterLife(i) <= 0);
    }

    // Some hundred nodes, as many as a character of that level has: whichever come first.
    static IEnumerable<int> Nodes(Poe2Passives passives) =>
        Enumerable.Range(Poe2Passives.FirstGraphId, ushort.MaxValue - Poe2Passives.FirstGraphId).Where(id => passives.Find((ushort)id) is not null).Take(100);

    // The bow and a rare item in each other row, so that the sheet and the hits read mods.
    static List<SavedItem> Worn(Tables tables, Poe2Items.ItemType? bow, Random random)
    {
        var worn = new List<SavedItem>();
        if (bow is not null) worn.Add(new(InstanceInventoriesPoe2.InventoryId(Poe2Equipment.Weapon1Row), 0, 0, bow.Hash, 1));
        foreach (byte row in (byte[])[Poe2Equipment.BodyArmourRow, Poe2Equipment.HelmRow, Poe2Equipment.GlovesRow, Poe2Equipment.BootsRow,
            Poe2Equipment.AmuletRow, Poe2Equipment.Ring1Row, Poe2Equipment.Ring2Row, Poe2Equipment.BeltRow])
        {
            if (Poe2Drops.GearBases(tables.Items, Level).FirstOrDefault(t => Poe2Equipment.Fits(t, row)) is not { } type) continue;
            var item = Poe2Items.Create(type, 1, random) with { ItemLevel = Level };
            if (tables.Mods.Count > 0) item = Poe2Currency.RollDropRarity(item, type, tables.Mods, random, 0, ItemRarity.Rare);
            worn.Add(new(InstanceInventoriesPoe2.InventoryId(row), 0, 0, type.Hash, 1, Level, (byte)item.Rarity,
                Mods: [.. item.Mods.Where(m => m.Section == ModSection.Explicit).Select(m => new SavedMod(m.Hash, [.. m.Values], m.Flags))]));
        }
        return worn;
    }
}
