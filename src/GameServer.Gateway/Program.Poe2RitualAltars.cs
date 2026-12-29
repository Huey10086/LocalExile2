using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

partial class Program
{
    // The guards of Freythorn's altars (Poe2RitualAltars.Guards). Where round the altar they stand is ours.
    internal static IReadOnlyList<Poe2Monster> Poe2RitualGuards(string remote, IReadOnlyList<Poe2Areas.PlacedObject> placed, byte level,
        Func<int, int, bool>? walkable, Random random, List<string> notes)
    {
        var altars = placed.Where(o => Poe2RitualAltars.Is(o.Type)).ToList();
        if (!Poe2RitualAltars.Enabled || altars.Count == 0) return [];
        var sets = Poe2RitualAltars.Guards.OrderBy(_ => random.Next()).ToList();
        var made = new List<Poe2Monster>();
        int next = 0;
        foreach (var altar in altars)
        {
            var cells = new List<Poe2Areas.PlacedObject>();
            var set = Poe2RitualAltars.IsBoss(altar.Type) ? Poe2RitualAltars.BossGuards : sets[next++ % sets.Count];
            foreach (string kind in set)
                for (int tries = 0; tries < 60; tries++)
                {
                    double angle = random.NextDouble() * Math.Tau, far = 15 + random.NextDouble() * 25;
                    int x = altar.X + (int)Math.Round(Math.Cos(angle) * far), y = altar.Y + (int)Math.Round(Math.Sin(angle) * far);
                    if (walkable?.Invoke(x, y) == false) continue;
                    cells.Add(new(kind, null, null, x, y, 0));
                    break;
                }
            var guards = Poe2Monsters.InArea(cells, Poe2Varieties.Value, level, Poe2MonsterLevels.Value, notes);
            made.AddRange(guards);
            // The Pitiful Fabrications its ritual makes wait unseen.
            if (set == Poe2RitualAltars.Guards[^1])
                made.AddRange(Poe2Monsters.InArea([.. Poe2RitualAltars.Fabrications.Select(kind => new Poe2Areas.PlacedObject(kind, null, null, altar.X, altar.Y, 0))],
                    Poe2Varieties.Value, level, Poe2MonsterLevels.Value, notes).Select(m => m with { Dormant = true }));
            Console.WriteLine($"[gateway] {remote} ritual altar ({altar.X}, {altar.Y}): {guards.Count} guards");
        }
        return made;
    }
}
