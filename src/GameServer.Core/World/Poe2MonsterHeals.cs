using System.Text.Json;
using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.World;

/// <summary>The skills that let monsters regenerate life (data/poe2/monster-heals.json, scripts/re/poe2/monster_heals.py:
/// ExecuteGEAL's scripts), and the Healing Nova of MonsterHealingNova1.</summary>
public sealed class Poe2MonsterHeals(IReadOnlyDictionary<string, Poe2MonsterHeals.Heal> heals, IReadOnlyDictionary<string, string> after, Poe2MonsterHeals.HealingNova? nova)
{
    public const string DefaultPath = "data/poe2/monster-heals.json";

    public sealed record Amount(double Seconds, int PerMinute);

    /// <summary>What a skill gives the caster's side within <paramref name="Radius"/> (game units): life_regeneration_rate_per_minute_%
    /// for some seconds. <paramref name="Self"/>: the caster too. <paramref name="Cures"/>: the buffs it removes.</summary>
    public sealed record Heal(string Buff, int Radius, double Seconds, int PerMinute, bool Self, Amount? Unique, string[] Cures)
    {
        public Amount For(MonsterRarity rarity) => rarity == MonsterRarity.Unique && Unique is { } own ? own : new(Seconds, PerMinute);
    }

    public sealed record NovaDebuff(string Buff, int Radius, double Seconds, string Stat, int Value);
    public sealed record HealingNova(string Mod, string Heal, NovaDebuff Debuff, int CastMs, int CooldownMs);

    sealed record File_(Dictionary<string, Heal>? Heals, Dictionary<string, string>? After, HealingNova? Nova);

    public static readonly Poe2MonsterHeals Empty = new(new Dictionary<string, Heal>(), new Dictionary<string, string>(), null);

    public HealingNova? Nova => nova;

    /// <summary>What a skill (GrantedEffects Id) heals, its own or by what it triggers; null: nothing.</summary>
    public Heal? Of(string effect) => heals.GetValueOrDefault(after.GetValueOrDefault(effect, effect));

    static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };

    public static Poe2MonsterHeals Parse(string json) =>
        JsonSerializer.Deserialize<File_>(json, Options) is { Heals: { } heals } f ? new(heals, f.After ?? [], f.Nova) : Empty;

    public static Poe2MonsterHeals Load(string path = DefaultPath) => File.Exists(path) ? Parse(File.ReadAllText(path)) : Empty;

    static readonly Lazy<Poe2MonsterHeals> Shared = new(() => Load());

    /// <summary>The table at <see cref="DefaultPath"/>, loaded once.</summary>
    public static Poe2MonsterHeals Default => Shared.Value;
}
