using System.Buffers.Binary;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Monsters whose own move ends them (World/Poe2SelfEnds.cs), with the real data: which they are over all kits, and that one explodes once.</summary>
[Collection(SharedState.Name)]
public sealed class SelfEndsPoe2Tests : SharedState
{
    public SelfEndsPoe2Tests() => MonsterObjectPoe2.AllowNoDataExtras = true;

    const string Scarab = "EtchedBeetles/MediumEtchedBeetleSummon", Baby = "MamaMonster/MamaBaby", Miner = "DrudgeMiners/DrudgeBedrockBlaster",
        Boar = "KaruiBoar/ExplosivePigOnFire", Wisp = "Wisp/TitanBossWisp", Fanatic = "TerracottaKamikaze/TerracottaKamikaze";
    static readonly Lazy<IReadOnlyDictionary<string, Poe2Monsters.Variety>> Varieties = new(() =>
    {
        var all = new Dictionary<string, Poe2Monsters.Variety>();
        foreach (string file in new[] { "monster-varieties.json", "monster-varieties-later.json", "monster-varieties-strongbox.json", "monster-varieties-endgame.json" })
            foreach (var (id, v) in Poe2Monsters.Load(PresetWorldPoe2.Table(file))) all.TryAdd(id, v);
        return all;
    });
    static readonly Lazy<Poe2MonsterSkills> Kits = new(() => Poe2MonsterSkills.Load(PresetWorldPoe2.Table("monster-skills.json")));
    static readonly Lazy<Poe2AnimationClips> Clips = new(() => Poe2AnimationClips.Load(PresetWorldPoe2.Table("animation-clips.json")));
    static readonly Poe2Monsters.LevelStats Level = new(30, 100_000, 100, 10, 1000, 10, 10);

    static Poe2Monster Made(string id, int x)
    {
        var v = Varieties.Value[id];
        return Kits.Value.Equip(new Poe2Monster(id, v.Row, 30, new MonsterObjectPoe2(x, 200, 100_000, v.Components, SharedStates: v.SharedStates), v, Level,
            Poe2Monsters.AttackOf(v, Level), Poe2Monsters.RangedOf(v, Level)), clips: Clips.Value)!;
    }

    // Each with the moves that end it. The volatiles that have nothing but their explosion were there before.
    [Fact]
    public void Over_all_kits_only_these_end_by_a_move_of_their_own()
    {
        if (!Ready) return;
        var ends = Varieties.Value.Keys.Where(id => Kits.Value.Find(id) is not null).Order(StringComparer.Ordinal).Select(id => (Id: id, Made: Try(id)))
            .Where(m => m.Made?.Kit is { } kit && kit.Moves.Any(x => x.EndsIt))
            .Select(m => $"{m.Id["Metadata/Monsters/".Length..]}: {string.Join(", ", m.Made!.Kit!.Moves.Where(x => x.EndsIt).Select(x => x.Effect))}").ToArray();
        Assert.True(Expected.SequenceEqual(ends), string.Join("\n", ends.Except(Expected).Concat(Expected.Except(ends).Select(e => "not: " + e))));

        static Poe2Monster? Try(string id) { try { return Made(id, 200); } catch (NotSupportedException) { return null; } }
    }

    static readonly string[] Expected =
    [
        "BitterGuy/BitterGuyWifeSurge: BitterGuyWifeSwim",                                     // before
        "CarnivorousPlantEater/OldForest/CarnivorousPlantEaterTreeVolatile__: CarnivorousPlantEaterTreeVolatile",   // before
        "DrudgeMiners/DrudgeBedrockBlaster: MeleeAtAnimationSpeed",                            // the clip's "delete"
        "DrudgeMiners/DrudgeBedrockBlasterStrongbox: MeleeAtAnimationSpeed",
        "EtchedBeetles/MediumEtchedBeetleSummon: GSVolatileScarabExplode",                     // its part plays the death clip
        "KaruiBoar/ExplosivePigOnFire: GSExplodingPigExplode",                                 // its .ot takes the body away at the clip's contact
        "LeagueExpeditionNew/Uhtred/Volatile: UhtredVolatileSuicideExplosion",                 // before
        "MamaMonster/MamaBaby: MeleeAtAnimationSpeed, GSMamaBabyExplode",                      // the clips' "die"
        "MonsterMods/VolatilePlantsVolatile: MonsterModPlantVolatile",                         // before
        "MonsterMods/VolatilePlantsVolatile2: MonsterModPlantVolatile2",                       // before
        "TerracottaKamikaze/TerracottaKamikaze: TerracottaKamikazeSuicideExplode",             // the class SuicideExplosion, as the rest
        "VaalConstructs/Skitterbot/VaalConstructSkitterbotAncientStrongbox: SkitterbotCorneredSuicideExplode",
        "Wisp/TitanBossWisp: TitanGrottoWispSuicideExplode",
        "Wisp/TitanGrottoWisp_: TitanGrottoWispSuicideExplode",
    ];

    static readonly byte[] Started = BitConverter.GetBytes(BinaryPrimitives.ReverseEndianness(InstanceSkillsPoe2.ActionStartedId));

    [Theory]
    [InlineData(Scarab, "GSVolatileScarabExplode", 206)]
    [InlineData(Scarab, "GSVolatileScarabExplode", 240)]
    [InlineData(Boar, "GSExplodingPigExplode", 225, 60)]     // (its clip runs on 55 cells, past him, and it is gone at its end)
    [InlineData(Baby, null, 206)]
    [InlineData(Miner, null, 206)]
    [InlineData(Wisp, "TitanGrottoWispSuicideExplode", 240)]
    [InlineData(Fanatic, "TerracottaKamikazeSuicideExplode", 206)]
    public void It_explodes_once_and_is_gone(string name, string? explosion, int x, int past = 0)
    {
        if (!Ready) return;
        var monster = Made("Metadata/Monsters/" + name, x);
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 50_000_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: [monster], random: new Random(3)) { AnimationClips = Clips.Value, MonsterSkillsEnabled = true };
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        long experience = s.Experience;
        int explosions = 0, before = s.PlayerLife;
        double end = -1;
        uint? skill = monster.Kit!.Moves.FirstOrDefault(m => m.Effect == explosion)?.SkillId;
        for (double t = 0; t < 40; t += 0.02)
        {
            foreach (var m in s.Tick(t))
                if (m.AsSpan(0, 2).SequenceEqual(Started.AsSpan(0, 2)) && BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) == s.MonsterId(0) && skill is uint id && Has(m, id)) explosions++;
            if (end < 0 && s.MonsterLife(0) <= 0) end = t;
        }
        Assert.True(end > 0, $"{name} never ended, {explosions} explosions, {before - s.PlayerLife} hurt; attack {monster.Attack?.Reach}; {string.Join(" ; ", monster.Kit.Moves)}");
        if (explosion is not null) Assert.Equal(1, explosions);
        Assert.True(s.PlayerLife < before, "it hurt nobody");
        Assert.InRange(s.MonsterCell(0, end).X - 200, -past, 18);         // near him, not from its spell's range
        Assert.Equal(experience, s.Experience);

        static bool Has(byte[] m, uint skill)
        {
            for (int i = 6; i + 4 <= m.Length; i++) if (BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(i)) == skill) return true;
            return false;
        }
    }

    // The scarab has a melee attack beside its explosion (MonsterVarieties GrantedEffects) and keeps it; what comes back from its explosion stays.
    [Fact]
    public void What_the_data_shows_going_on_does_not_end()
    {
        if (!Ready) return;
        Assert.NotNull(Made("Metadata/Monsters/" + Scarab, 200).Attack);
        // A lightning warp of the class SuicideExplosion; an explosion with a cooldown; one after which the .ot empties the bladder to fill again.
        foreach (string id in new[] { "TwilightOrderCultists/TwilightOrderJudge_", "Wraith/WraithSpookyCold", "RumCarrier/PaleCrawler_", "HeadlessIceGoblin/HeadlessIceGoblin" })
            Assert.DoesNotContain(Made("Metadata/Monsters/" + id, 200).Kit!.Moves, m => m.EndsIt);
    }
}
