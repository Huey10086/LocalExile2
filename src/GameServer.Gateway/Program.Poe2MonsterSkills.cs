using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

// The regular monsters' skill sets (PORTING-POE2.md, wave 96; InstanceSessionPoe2.MonsterSkills.cs), only with
// Game_POE2_MONSTER_SKILLS=1: each monster data/poe2/monster-skills.json knows gets every skill of its variety in its Actor
// list (ids 0x102 + k, its melee's and projectile's ids moved with them) and its kit; a summoner's children are placed
// dormant at its cell, SummonCastsKept casts' worth, for its summon to wake.
partial class Program
{
    static readonly Lazy<Poe2MonsterSkills> Poe2MonsterSkillTable = new(() => Poe2MonsterSkills.Load());

    /// <summary>The most summoned children kept back in one area.</summary>
    const int Poe2SummonsPerArea = 60;

    static IReadOnlyList<Poe2Monster> Poe2SkilledMonsters(string remote, string area, IReadOnlyList<Poe2Monster> monsters, CharacterClass? @class = null)
    {
        if (!Poe2MonsterSkills.Enabled || monsters.Count == 0) return [.. monsters.Select(Playable)];
        var table = Poe2MonsterSkillTable.Value;
        if (table.Count == 0)
        {
            Console.WriteLine($"[gateway] {remote} {area}: no {Poe2MonsterSkills.DefaultPath} (scripts/re/poe2/monster_skills.py): " +
                              "monsters keep their melee and one projectile");
            return [.. monsters.Select(Playable)];
        }
        var result = new List<Poe2Monster>(monsters.Count);
        var children = new List<Poe2Monster>();
        int kits = 0, immobile = 0;
        foreach (var placed in monsters)
        {
            var m = placed.Rolled is null ? placed : placed with { Warners = Poe2ModHelper.WarnersOf(placed.Rolled, placed.Level, Poe2Varieties.Value, table) };
            bool boss = Poe2Bosses.Enabled && Poe2BossTable.Value.Find(m.VarietyId) is not null;
            if (boss || WithKit(m, table) is not { } made) { result.Add(boss ? m : Playable(m)); continue; }
            var helpers = Poe2ModHelper.Of(made.Rolled, made.Level, Poe2Varieties.Value, table);
            if (made.EssenceMods.Count > 0) helpers = [.. helpers, .. Poe2ModHelper.OfEssences(made.EssenceMods, made.Level, Poe2Varieties.Value, table)];
            result.Add(made with { Helpers = helpers });
            kits++;
            if (made.Kit!.Immobile) immobile++;
            var kept = made.Kit.Moves.Where(x => x.Kind == MonsterMoveKind.Summon && x.SummonVariety is not null)
                .Select(x => (Variety: x.SummonVariety!, Count: x.SummonCount * Poe2MonsterSkills.SummonCastsKept, Ends: (string?)null))
                .Concat(helpers.Where(h => h.Fires?.Plant is not null).Select(h => (h.Fires!.Plant!.Variety, h.Fires.Trigger.Waves * Poe2ModHelper.PlantUsesKept, (string?)null)))
                .Concat(helpers.Where(h => h.Clones is not null && @class is not null).Select(h => (Poe2ModHelper.CloneVariety(@class.ToString()!, Poe2Varieties.Value), h.Clones!.Most, (string?)h.Clones.Skill))
                    .Where(c => c.Item1 is not null).Select(c => (c.Item1!, c.Most, c.Item3)));
            foreach (var (variety, count, ends) in kept)
                for (int n = 0; n < count && children.Count < Poe2SummonsPerArea; n++)
                {
                    var notes = new List<string>();
                    var child = Poe2Monsters.InArea([new(variety, null, null, m.Object.GridX, m.Object.GridY, 0)],
                        Poe2Varieties.Value, m.Level, Poe2MonsterLevels.Value, notes).FirstOrDefault();
                    if (child is null) { Console.WriteLine($"[gateway] {remote} {area}: {variety} cannot be summoned ({string.Join("; ", notes)})"); break; }
                    children.Add((table.Equip(child, ends: ends) ?? Playable(child)) with { Dormant = true });
                }
        }
        Console.WriteLine($"[gateway] {remote} {area}: {kits} monsters fight with their skill sets ({immobile} immobile), " +
                          $"{children.Count} summoned children kept back");
        return [.. result, .. children];
    }

    /// <summary>A monster without a skill set, without the swing or shot the client has no animation for.</summary>
    static Poe2Monster Playable(Poe2Monster m)
    {
        if (Poe2Bosses.Enabled && Poe2BossTable.Value.Find(m.VarietyId) is not null) return m;     // its script is checked in the session
        var (playable, dropped) = Poe2ActionStart.Of(Poe2AnimationClips.Shared, m);
        Poe2ActionStart.Note(m.VarietyId, dropped.Select(d => $"{d.Effect} ({d.Why})"));
        return playable;
    }

    static Poe2Monster? WithKit(Poe2Monster m, Poe2MonsterSkills table) => table.Equip(m);
}
