using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

public sealed partial class InstanceSessionPoe2
{
    // Only grants whose behaviour needs a real cast record. A regular gem with
    // a similar name or a different level row is not a substitute for the item.
    private Poe2Gems.Gem? _weaponUtility;
    private Poe2Gems.Gem? WeaponUtility(Poe2Items.ItemType? main)
    {
        if (main?.Grants is not { Id: "WitherPlayer" or "FeastOfFleshPlayer" or "ManaDrainPlayer",
            Levels: [var first, ..] } grant || first.Length < 5 || first[0] != 1) return null;
        return _gemTable.Gems.FirstOrDefault(g => g.Effect.Id == grant.Id
            && g.At(1) is { Combat: not null, StatSetRows: [var row, ..] } level
            && level.EffectsPerLevelRow == first[1] && row == first[2]);
    }

    private IEnumerable<byte[]> CastWeaponUtility(SkillCastPoe2 cast)
    {
        if (cast.Gem is null) return [];
        bool granted = cast.SkillId == Poe2StartingSkills.WeaponGrantedSkillId;
        var item = granted ? MainHandInventory.Items.FirstOrDefault()?.Item : null;
        Schedule(cast.Start + cast.Seconds, now =>
        {
            if (_playerLife <= 0 || (granted && (item is null ||
                !ReferenceEquals(MainHandInventory.Items.FirstOrDefault()?.Item, item)))) return [];
            if (cast.Effect?.Id == "FeastOfFleshPlayer") return FeastOfFlesh(cast, now);
            if (cast.Effect?.Id != "ManaDrainPlayer" || cast.Monster is not int i ||
                !MonsterAlive(i) || BossUntargetable(i, now)) return [];
            int mana = cast.Stat("mana_drain_base_mana_leech_amount");
            double rate = 1 + cast.Stat("base_mana_leech_rate_+%") / 100d;
            if (mana > 0 && rate > 0 && _playerMana < _maximumMana)
                _leech.Add(new LeechInstance { Pool = InstanceCombatPoe2.ManaPool, Start = now, Left = mana, Rate = rate });
            return [];
        }, cancellable: true);
        return [];
    }

    private readonly record struct Recoup(double Life, double Mana, double Last, double End);
    private readonly List<Recoup> _recoup = [];

    private IEnumerable<byte[]> RecoupTick(double now)
    {
        if (_playerLife == 0) _recoup.Clear();
        double life = 0, mana = 0;
        for (int i = _recoup.Count - 1; i >= 0; i--)
        {
            var r = _recoup[i];
            if (now <= r.Last) continue;
            double elapsed = Math.Min(now, r.End) - r.Last;
            life += r.Life * elapsed;
            mana += r.Mana * elapsed;
            if (now >= r.End) _recoup.RemoveAt(i);
            else _recoup[i] = r with { Last = now };
        }
        if (life > 0) foreach (var m in RecoverPlayer(InstanceCombatPoe2.LifePool, life)) yield return m;
        if (mana > 0) foreach (var m in RecoverPlayer(InstanceCombatPoe2.ManaPool, mana)) yield return m;
    }

    private IEnumerable<byte[]> FeastOfFlesh(SkillCastPoe2 cast, double now)
    {
        int limit = cast.Stat("feast_of_flesh_number_of_corpses");
        int life = cast.Stat("feast_of_flesh_recover_X_life_per_corpse_consumed");
        int mana = cast.Stat("feast_of_flesh_recover_X_mana_per_corpse_consumed");
        double seconds = cast.Stat("feast_of_flesh_recovery_duration") / 1000d;
        double radius = cast.RadiusCells();
        if (limit <= 0 || seconds <= 0 || radius <= 0 || (life <= 0 && mana <= 0)) return [];
        var centre = Walk.Cell(now);
        var corpses = AvailableCorpses(now).Where(c => Distance(centre, c.Cell) <= radius)
            .OrderBy(c => Distance(centre, c.Cell)).Take(limit).ToArray();
        if (corpses.Length == 0) return [];
        _recoup.Add(new(life * corpses.Length / seconds, mana * corpses.Length / seconds, now, now + seconds));
        return corpses.Select(UseCorpse).ToArray();
    }
}
