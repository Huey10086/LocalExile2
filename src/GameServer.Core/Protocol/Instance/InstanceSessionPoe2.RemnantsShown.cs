using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>The kinds of remnants the client draws, by the class id of their task (<see cref="InstanceTasksPoe2.AddRemnants"/>). Those
/// of mana, life and Ward are also the ActionTypes ids of their skills; the others are named by the SkillArtVariations row that
/// their +0x58 loads (siphon_elements, charge_remnants_*, darkness_remnants, parts_scavenger), Grim Feast's by its class.
/// <para>Not known: the kind of Rip's Blood Remnant. Left out, as nothing on the server leaves them: 0x6e74
/// (EnergyShieldRemnantsTaskClient), 0x70cf (art sanguine_revelry) and 0x57c1 (art witch_hunter_mark).</para></summary>
public enum RemnantKindPoe2 : ushort
{
    None = 0, Mana = 0xc1a0, Life = 0xba97, Ward = 0x556f, Darkness = 0xfa69, Parts = 0xd187, Infusion = 0x643b, Charge = 0x279f, GrimFeast = 0x2467,
    /// <summary>Into the Breach's Flames of Chayula (class <c>0x143971670</c>, factory <c>0x141955340</c>): the client draws them only for one
    /// with <c>can_consume_breach_flames</c> (<c>0x141afbe40</c>), in the models of the SkillArtVariations row into_the_breach.</summary>
    Flame = 0xd0fe,
}

/// <summary>How a remnant looks: its kind and what the kind's reader takes besides: an infusion's type, a charge's type, or the
/// object id of the corpse for Grim Feast's, or a flame's place in the art. <paramref name="Reveal"/>: from how near a flame is seen (cells).</summary>
public readonly record struct RemnantLookPoe2(RemnantKindPoe2 Kind, uint Extra = 0, uint Reveal = 0)
{
    /// <summary>The place of the type's globe in the row siphon_elements, from 1 (0x141ac9e70).</summary>
    public static RemnantLookPoe2 Of(InfusionPoe2 type) => new(RemnantKindPoe2.Infusion, type switch
    {
        InfusionPoe2.Cold => 1, InfusionPoe2.Fire => 2, InfusionPoe2.Lightning => 3, InfusionPoe2.Verisium => 4, _ => 5,
    });

    /// <summary>The client's 0x14192fce0: 0 endurance, 1 frenzy, 2 power.</summary>
    public static RemnantLookPoe2 Of(ChargeTypePoe2 type) => new(RemnantKindPoe2.Charge, type switch
    {
        ChargeTypePoe2.Endurance => 0, ChargeTypePoe2.Frenzy => 1, _ => 2,
    });
}

/// <summary>
/// The remnants as the client shows them. <see cref="LeaveRemnant"/> and <see cref="InfusionTick"/> decide what lies about; this
/// compares it once a tick with what the client was told, so that its lists and the server's always have the same order: the
/// index of a remnant is all that names it, and the client checks none.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether the client is told of remnants (env <c>Game_POE2_REMNANTS</c>; on since the real
    /// client laid, took and ended 13 kinds of them on 2026-12-27, "0" turns it off).</summary>
    public bool RemnantsShown { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_REMNANTS") != "0";

    /// <summary>Whether Grim Feast's are shown as well (only with "1"): no real client has been seen with one yet.</summary>
    public bool GrimFeastShown { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_REMNANTS") == "1";

    private readonly Dictionary<RemnantKindPoe2, List<int>> _shownRemnants = [];   // the client's lists: Remnant.Id by index
    private readonly HashSet<int> _collectedRemnants = [];
    private int _lastRemnant;

    private IEnumerable<byte[]> ShowRemnants()
    {
        if (!RemnantsShown) { _collectedRemnants.Clear(); return []; }
        var sent = new List<byte[]>();
        var lie = _remnants.Select(r => r.Id).ToHashSet();
        foreach (var (kind, shown) in _shownRemnants)
            for (int i = shown.Count - 1; i >= 0; i--)
            {
                if (lie.Contains(shown[i])) continue;
                sent.Add(InstanceTasksPoe2.EndRemnant(PlayerId, kind, i, _collectedRemnants.Contains(shown[i])));
                shown[i] = shown[^1];
                shown.RemoveAt(shown.Count - 1);
            }
        _collectedRemnants.Clear();
        var known = _shownRemnants.Values.SelectMany(l => l).ToHashSet();
        foreach (var r in _remnants)
        {
            if (r.Look.Kind == RemnantKindPoe2.None || r.Look.Kind == RemnantKindPoe2.GrimFeast && !GrimFeastShown || known.Contains(r.Id)) continue;
            if (!_shownRemnants.TryGetValue(r.Look.Kind, out var shown))
            {
                _shownRemnants[r.Look.Kind] = shown = [];
                sent.Add(InstanceTasksPoe2.AddRemnants(PlayerId, r.Look.Kind, r.Look.Reveal));
            }
            sent.Add(InstanceTasksPoe2.AddRemnant(PlayerId, r.Look, r.Cell));
            shown.Add(r.Id);
        }
        return sent;
    }
}
