using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>"{0}% increased Spell Damage during any Flask Effect" on a worn ring: the client counts it while a mana flask's effect
/// runs (using_mana_flask, 0x1426bf9c0), against the same character and ring without it.</summary>
public class GearFlaskEffectPoe2Tests
{
    const string Stat = "spell_damage_+%_during_mana_flask_effect";
    const uint FlaskBar = 12;
    static readonly Poe2ModTable Mods = WornStats.Mods(Stat);
    static Poe2Items.ItemType Flask(string id, ushort row, uint hash, Poe2Items.FlaskValues values) => new(id, row, id, hash, 1, 2, 1, 36521,
        ["Base", "Quality", "LocalStats", "Charges", "Mods", "Usable", "Flask"], Flask: values);
    static readonly Poe2Items.ItemType LifeFlask = Flask(Poe2Items.LesserLifeFlask, 2623, 2593649162, new(1, 50, 0, 30, 60, 10));
    static readonly Poe2Items.ItemType ManaFlask = Flask(Poe2Items.LesserManaFlask, 2632, 2132925928, new(2, 0, 50, 20, 60, 10));

    // The spells' increased damage a second after a use of the flask, and once its effect (2 or 3 seconds) is over.
    static (int During, int After) Spells(Poe2Items.ItemType flask, string stat)
    {
        var types = new Dictionary<string, Poe2Items.ItemType>(WornStats.Types) { [LifeFlask.Id] = LifeFlask, [ManaFlask.Id] = ManaFlask };
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 200, Mana: 100), random: new Random(1),
            itemTypes: types, mods: Mods, startingFlasks: false,
            items: [WornStats.RingWith(Mods, (stat, 30)), new SavedItem(FlaskBar, 0, 0, flask.Hash, 1)]);
        session.Handle(WornStats.AreaGenerated, 0);
        session.Tick(0);
        WornStats.Set(session, "_playerLife", 1);
        WornStats.Set(session, "_playerMana", 1);
        session.Handle(Convert.FromHexString("007000" + FlaskBar.ToString("X8") + session.Flasks.Single().Id.ToString("X8")), 0);
        int At(double t) { session.Tick(t); return session.PlayerOffence(null, t)["combined_spell_all_damage_+%"]; }
        Assert.Equal(50, session.Flasks.Single().Item.Charges);
        return (At(1), At(5));
    }

    [Fact]
    public void Spell_damage_during_a_flask_effect_counts_with_a_mana_flask_only()
    {
        Assert.Equal((0, 0), Spells(ManaFlask, WornStats.Other));
        Assert.Equal((30, 0), Spells(ManaFlask, Stat));
        Assert.Equal((0, 0), Spells(LifeFlask, Stat));
    }
}
