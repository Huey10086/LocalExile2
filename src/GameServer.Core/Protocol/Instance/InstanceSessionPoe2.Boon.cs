using Effect = GameServer.Core.World.Poe2Relics.Effect;
using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

public sealed partial class InstanceSessionPoe2
{
    // The effects and magnitudes are from SanctumPersistentEffects. These pairings and
    // the single chat choice are local, not the client's random shrine or merchant offers.
    private static readonly string[] SekhemasOffers =
    [
        "1 Ornate Dagger: +50% damage. Honed Claws: enemies hit 30% harder.",
        "2 Fright Mask: enemy hits -20%. Blunt Sword: your damage -40%.",
        "3 Orbala Statuette: +25% maximum honour. Suspected Sympathiser: -50% restoration.",
        "4 Garukhan's Favour: ignore the first hit per room. Weakened Flesh: -25% maximum honour.",
        "5 Sekhema's Cloak: revive once at full honour. Branded Balbalakh: no restoration.",
        "6 Honoured Challenger: +50% restoration. Dishonoured Tattoo: enemy hits +100% at low life.",
        "7 Pledge to the Powerful: half honour damage in boss rooms, double in other rooms.",
        "8 Orbala's Leathers: revive once at half maximum honour. Honed Claws: enemy hits +30%.",
        "9 Adrenaline Vial: restore 30% honour at the boss. Blunt Sword: your damage -40%.",
        "10 Pledge to the Guileful: one keyless chest per room costs physical damage.",
        "11 Pledge to the Deserted: half merchant prices, no Sacred Water from monsters.",
        "12 Pledge to the Afflicted: a key on affliction, 10% reduced honour restored."
    ];

    private static readonly (int Benefit, int Penalty)[] SekhemasPairs =
        [(64, 0), (1, 5), (78, 26), (33, 98), (47, 25), (27, 54), (113, -1), (45, 0), (76, 5), (112, -1), (114, -1), (115, -1)];

    internal int SekhemasMaximumHonour => _sekhemas?.Maximum ?? 0;

    private int HonourResistance() =>
        Math.Min(RelicStat(Effect.Resistance), Math.Min(90, 75 + RelicStat(Effect.MaximumResistance)));

    private string BoonStatus(SekhemasRun run) =>
        $"Honour resistance {HonourResistance()}%. " + (run.Choice == 0
            ? "Use /sekhemas boon or /sekhemas boon N. /sekhemas pact for a local major bargain. /sekhemas effects."
            : $"Pact {run.Choice}." + (run.Avoided ? " Affliction avoided." : "") + (run.Revived ? " Revive spent." : ""));

    private IReadOnlyList<byte[]> PickSekhemasBoon(SekhemasRun run, string action)
    {
        if (run.Choice != 0) return [HonourLine(run, BoonStatus(run))];
        if (!action.StartsWith("boon ", StringComparison.Ordinal) || !int.TryParse(action.AsSpan(5), out int choice)
            || choice < 1 || choice > SekhemasOffers.Length)
            return [.. SekhemasOffers.Select(s => InstanceShopPoe2.ChatLine("/sekhemas boon " + s))];
        if (choice == 9 && !SekhemasApproaching)
            return [HonourLine(run, "Choose Adrenaline Vial before entering the boss room.")];
        var (benefit, penalty) = SekhemasPairs[choice - 1];
        if (!GrantSekhemasEffect(benefit)) return [HonourLine(run, "Effect already present or unavailable.")];
        run.Choice = choice;
        run.Avoided = penalty >= 0 && !GrantSekhemasEffect(penalty);
        return [.. TrialEffectMessages(run), HonourLine(run, SekhemasOffers[choice - 1] +
            (run.Avoided ? " No new affliction." : ""))];
    }

    private int RestoreHonour(SekhemasRun run, long basis)
    {
        if (basis <= 0 || UniqueTrialEffect(Seasons) || HasSekhemasEffect(25) || HasSekhemasEffect(58)) return 0;
        int bonus = RelicStat(Effect.Restoration) + (HasSekhemasEffect(27) ? 50 : 0) -
            (HasSekhemasEffect(26) ? 50 : 0) - (HasSekhemasEffect(115) ? 10 : 0);
        int amount = (int)Math.Min(run.Maximum - run.Honour, basis * (100 + bonus) / 100);
        run.Honour += amount;
        return amount;
    }

    private IReadOnlyList<byte[]> CompleteSekhemasRoom()
    {
        if (_sekhemas is not { Relics: { } relics, Honour: > 0 } run || run.Stage == SekhemasStage.Won) return [];
        var sent = new List<byte[]>();
        int hazard = HasSekhemasEffect(51) ? 30 : 0;
        if (HasSekhemasEffect(14) && --run.Active.Toll <= 0)
        {
            RemoveSekhemasEffect(14);
            hazard += 250;
        }
        if (hazard > 0)
        {
            // These two display values are our local basis, not a verified level curve.
            int loss = CombatRules ? MitigatePart(Poe2DamageType.Physical, hazard, observationTime) : hazard;
            sent.AddRange(GroundDamagePlayer(loss, observationTime));
            if (_sekhemas != run || _playerLife <= 0) return sent;
        }
        RemoveSekhemasEffect(50);
        if (HasSekhemasEffect(42) && --run.Active.Scythe <= 0) RemoveSekhemasEffect(42);
        if (HasSekhemasEffect(33)) run.ProtectedHits++;
        // The table's scaled honour value uses a local percentage conversion here.
        long basis = RelicStat(Effect.Room) + (HasSekhemasEffect(35) ? run.Maximum * 7L / 100 : 0);
        if (RestoreHonour(run, basis) > 0) sent.Add(HonourLine(run, "Room completion restored honour."));
        sent.AddRange(TrialEffectMessages(run));
        return sent;
    }

    private IReadOnlyList<byte[]> BeginSekhemasGuardianRoom(double now)
    {
        if (_sekhemas is not { Relics: not null, Honour: > 0, EnteredGuardian: false } run ||
            run.Stage == SekhemasStage.Won) return [];
        run.EnteredGuardian = true;
        run.Started = now;
        // The table gives a scaled stat, not raw points. The wiki describes the 30% recovery.
        if (HasSekhemasEffect(76)) RestoreHonour(run, run.Maximum * 30L / 100);
        if (!FirstFloorChallenge)
        {
            run.Stage = SekhemasStage.Guardian;
            return [HonourLine(run, "Defeat the guardians. /sekhemas ward or /sekhemas spring.")];
        }
        run.Stage = SekhemasStage.Choose;
        return GuardianChoices(run);
    }

    private bool SekhemasBossIndex(int i) => _trialGuardian == i || _higherGuardians?.Contains(i) == true;

    private static int TrialHit(int value, int increased, int more) =>
        (int)Math.Clamp(Math.Round((decimal)value * (100 + increased) * (100 + more) / 10000,
            MidpointRounding.AwayFromZero), 0, int.MaxValue);

    private int SekhemasDamageToMonster(int i, int damage, bool nonHit = false)
    {
        if (damage <= 0 || _sekhemas is not { Relics: { } relics } run || run.Stage == SekhemasStage.Won) return damage;
        if (!nonHit && IsRoomEnemy(i) && !SekhemasBossIndex(i) && _monsterLife[i] > 0 &&
            HasSekhemasEffect(65) && run.Active.Blade > 0)
        {
            if (--run.Active.Blade == 0) RemoveSekhemasEffect(65);
            return _monsterLife[i];
        }
        int increased = RelicStat(Effect.MonsterTaken) +
            (SekhemasBossIndex(i) ? RelicStat(Effect.BossTaken) : IsRoomEnemy(i) ? RelicStat(Effect.GuardTaken) : 0);
        int hit = TrialHit(damage, increased, HasSekhemasEffect(64) ? 50 : 0);
        if (UniqueTrialEffect(Alliance) && SekhemasBossIndex(i)) hit = TrialHit(hit, 0, -75);
        if (HasSekhemasEffect(5)) hit = TrialHit(hit, 0, -40);
        return HasSekhemasEffect(96) ? TrialHit(hit, 0, -20) : hit;
    }

    private int SekhemasDamageToPlayer(int monster, int damage, double now)
    {
        if (monster < 0 || damage <= 0 || _sekhemas is not { Relics: not null } run || run.Stage == SekhemasStage.Won)
            return damage;
        if (SekhemasImmune(now)) return 0;
        if (run.ProtectedHits > 0)
        {
            run.ProtectedHits--;
            return 0;
        }
        int hit = TrialHit(damage, RelicStat(Effect.MonsterDealt), HasSekhemasEffect(0) ? 30 : 0);
        if (UniqueTrialEffect(Alliance) && SekhemasBossIndex(monster)) hit = TrialHit(hit, 0, 100);
        if (HasSekhemasEffect(1)) hit = TrialHit(hit, 0, -20);
        return HasSekhemasEffect(54) && PlayerOnLowLife ? TrialHit(hit, 0, 100) : hit;
    }

    // Honour only. Use exact fractions across hits, including DoT ticks that would round to zero.
    // KeywordPopups.Honour: 35% less inside 2 metres, full at 5. Linear between those endpoints.
    private long ExpeditionHonourLoss(SekhemasRun run, int damage, double now, int monster)
    {
        decimal loss = damage;
        if (monster >= 0 && monster < _monsters.Count)
        {
            double metres = Distance(MonsterCell(monster, now), Walk.Cell(now)) / (10 * CellsPerAreaUnit);
            loss *= 1m - 0.35m * Math.Clamp((5 - (decimal)metres) / 3, 0m, 1m);
            int change = SekhemasBossIndex(monster) ? RelicStat(Effect.BossHonour) : IsRoomEnemy(monster) ? RelicStat(Effect.GuardHonour) : 0;
            loss *= (100 + change) / 100m;
        }
        if (HasSekhemasEffect(113)) loss *= SekhemasApproaching ? 2m : 0.5m;
        if (!SekhemasApproaching && run.Stage == SekhemasStage.Endure) loss *= 1.25m;
        loss = loss * (100 - HonourResistance()) / 100m + run.Fraction;
        run.Fraction = loss - (long)loss;
        return (long)loss;
    }

    private IReadOnlyList<byte[]> HonourDepleted(SekhemasRun run)
    {
        if (run.Relics is { } relics)
        {
            if (RelicStat(Effect.PreventZero) is > 0 and var chance && _random.Next(100) < chance)
            {
                run.Honour = 1;
                return [HonourLine(run, "Relic prevented honour loss at zero.")];
            }
            if (!UniqueTrialEffect(Seasons) && (HasSekhemasEffect(47) || HasSekhemasEffect(45)))
            {
                run.Revived = true;
                if (!RemoveSekhemasEffect(47))
                {
                    RemoveSekhemasEffect(45);
                    run.Active.Rows.Add(46);
                    run.Maximum = Math.Max(1, run.Maximum / 2);
                }
                run.Honour = run.Maximum;
                return [HonourLine(run, "Revived once.")];
            }
        }
        return SekhemasFailed("Honour depleted.");
    }
}
