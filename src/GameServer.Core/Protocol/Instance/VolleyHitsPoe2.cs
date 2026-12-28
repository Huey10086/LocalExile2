namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The hit list of one volley: all projectiles of one launch share it, so together they hit a target once. The client's launch
/// (build 27491293, <c>0x141d07710</c>) asks <c>projectiles_can_shotgun</c> (<c>0x141d078b6</c>, vtable +0x9a0 = <c>0x141d0d5b0</c>):
/// without it every projectile takes the same list (<c>0x141d078e7</c>, the projectile's +0x660), with it each has its own
/// (<c>0x141d098cd</c>).
/// <para>What happens to the list after that: a contact with a target in it is no contact, the projectile flies on
/// (<c>0x141cfa56f</c>), and every contact enters its target (<c>0x141d03da6</c>), before any roll. A pierce and a chain keep it (the
/// same projectile), a fork (<c>0x141cf8780</c>, the byte set at <c>0x141d02300</c>) and a split (<c>0x141d02931</c>) launch with the
/// parent's; with the flag, with a copy of it (<c>0x141d098f2</c>). The rings of Tornado Shot and of a mirror begin a new list for the
/// ring (<c>0x141d065c1</c>, <c>0x141d06a90</c>). A returning projectile uses the list's second half, which the volley shares too
/// (+0x6ad, <c>0x141d01f66</c>): it may hit each target once more. Explosions never ask it (no reader among them of
/// <c>0x141d01f50</c>).</para>
/// <para>That the real server does the same is inferred: this code is the client's own simulation of the same projectiles.</para>
/// </summary>
public sealed class VolleyHitsPoe2
{
    /// <summary>Env <c>Game_POE2_VOLLEY_HITS</c>, on unless "0" (then each projectile has its own list, as before 2026-12-26).</summary>
    public static bool Enabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_VOLLEY_HITS") != "0";

    public const string ShotgunFlag = "projectiles_can_shotgun";

    /// <summary>The skills whose projectiles leave one after another, each a launch and so with a list of its own, though they have
    /// no flag: Freezing Shards ("Multiple Projectiles can hit the same enemy", a queue of timed releases,
    /// <c>0x141f6e470</c>), Pestilent Volley (the same queue, <c>0x141f9abe0</c>) and Whirling Blades ("Multiple knives can hit the same
    /// target"; that its knives are launches of their own is inferred from the text).</summary>
    public static readonly IReadOnlySet<string> OneByOne = new HashSet<string> { "FreezingShardsPlayer", "PestilentVolleyPlayer", "WhirlingBladesPlayer" };

    /// <summary>The list of the next projectile's launch: this one, or a new one for a skill that fires them one by one.</summary>
    public VolleyHitsPoe2 Launch(string effectId) => OneByOne.Contains(effectId) ? new() : this;

    /// <summary>The player among the targets of a monster's volley.</summary>
    public const int Player = -1;

    public HashSet<int> Struck { get; } = [];

    private VolleyHitsPoe2? _back;

    /// <summary>The list's second half: whom the volley's projectiles struck on their way back.</summary>
    public VolleyHitsPoe2 Back => _back ??= new();

    /// <summary>Things that are no monsters (a Lightning Rod, a crystal): they are in the client's list by their object ids.</summary>
    public HashSet<object> Objects { get; } = [];

    /// <summary>Whom a projectile of the volley is chaining to (the list's +0x30): another chains there only when it finds no
    /// one else (<c>0x141d02d90</c>).</summary>
    public Dictionary<object, int> Aimed { get; } = [];


    /// <summary>The list for the next projectile of a launch: this one, or one of its own.</summary>
    public VolleyHitsPoe2 For(bool canShotgun) => canShotgun || !Enabled ? new() : this;

    /// <summary>The list of a fork's projectile: this one, or a copy.</summary>
    public VolleyHitsPoe2 Onward(bool canShotgun)
    {
        if (!canShotgun && Enabled) return this;
        var copy = new VolleyHitsPoe2();
        copy.Struck.UnionWith(Struck);
        copy.Objects.UnionWith(Objects);
        return copy;
    }
}
