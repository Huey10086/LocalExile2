using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>The skill a held item gives by a display implicit: Spear Throw from a spear, and the blocking skills, Raise Shield from a tower or crest shield, Parry from a buckler, a targe
/// or a parrying blade. The base names it by a display implicit without stats (BaseItemTypes Implicit_Mods; no
/// ItemInherentSkills row has a shield), the skill itself is a gem of gems.json that no uncut gem makes. What they
/// block and strike back: InstanceSessionPoe2.HitDebuffs.cs (Parry), InstanceSessionPoe2.WarriorShields.cs (Raise Shield). Their level is that of
/// a base's own skill (InstanceSessionPoe2.WeaponSkillLevel.cs): inferred. The 1.0.0 patch notes (web, poe2db.tw/us/Parry) say only that Parry
/// and Raise Shield have levels 1 to 20 now, with Parry's 65-171% damage, which is what the gem's levels give.</summary>
public sealed partial class InstanceSessionPoe2
{
    // Mods HASH16 of the implicit, the GrantedEffects Id, and whether the item must be in the off hand (the client's
    // local_grants_skill_parry_dagger_if_offhand; ParrySwordPlayer is OnlyGrantedFromOffhand). In a class of its own: the
    // registry's initializer reads it, and the order of a partial class's static fields is not set.
    private static class Blocks
    {
        public static readonly (ushort Implicit, string Effect, bool OffHand)[] Implicits =
        [
            (50721, "ShieldBlockPlayer", true),          // ShieldImplicitDisplayRaiseShield1
            (26869, "ParryPlayer", true),                // BucklerImplicitDisplayParry1
            (30150, "ParrySwordPlayer", true),           // SwordImplicitDisplayOffHandParry1
            (51272, "ParryDaggerPlayer", true),          // DaggerImplicitGrantsOffHandParry1
            (36642, "ParrySwordTwoHandPlayer", false),   // SwordImplicitGrantsTwoHandParry1
        ];
    }

    /// <summary>The level of the blocking skill in use; 1 without one.</summary>
    private int BlockingSkillLevel => BlockingGem is { } gem ? ImplicitSkillLevel(gem, BlockingRow()) : 1;

    // The supports of the blocking skill and what the player's stats change in it.
    private SkillModifiers BlockingModifiers() => GemModifiers(Poe2StartingSkills.BlockingSkillId);

    // SpearImplicitDisplaySpearThrow1, on every spear base: the default gem SkillGemPlayerDefaultSpearThrow.
    private const ushort SpearThrowImplicit = 52433;
    private const string SpearThrowEffect = "SpearThrowPlayer";

    /// <summary>The level of Spear Throw; 1 without a spear.</summary>
    private int ThrowLevel => ThrowGem is { } gem ? ImplicitSkillLevel(gem, Poe2Equipment.MainRow(_weaponSet)) : 1;

    private int ImplicitSkillLevel(Poe2Gems.Gem gem, byte row) =>
        Equipment[row].Items.FirstOrDefault()?.Item is { } item && WornType(row) is { } type ? EquippedLevel(gem, UsableLevel(gem, BaseSkillGemLevel(item, type))) : 1;

    // The hand whose item gives the blocking skill.
    private byte BlockingRow()
    {
        byte off = Poe2Equipment.OffRow(_weaponSet);
        return EffectOf(off, offHand: true) is not null ? off : Poe2Equipment.MainRow(_weaponSet);
    }

    private Item? BlockingItem => Equipment[BlockingRow()].Items.FirstOrDefault()?.Item;

    /// <summary>The gems of the skills that an item grants by its base or an implicit, not by a modifier, each at the level the item gives it.
    /// A blade that parries in the off hand only has Parry here too.</summary>
    internal IReadOnlyList<(Poe2Gems.Gem Gem, int Level)> OwnSkillGems(Item item, Poe2Items.ItemType type)
    {
        int level = BaseSkillGemLevel(item, type);
        var implicits = ImplicitsOf(item, type);
        var effects = new List<string>();
        if (type.Grants is { } grants) effects.Add(grants.Id);
        if (implicits.Contains(SpearThrowImplicit)) effects.Add(SpearThrowEffect);
        effects.AddRange(Blocks.Implicits.Where(b => implicits.Contains(b.Implicit)).Select(b => b.Effect));
        return [.. effects.Select(BaseSkillGem).OfType<Poe2Gems.Gem>().Select(gem => (gem, level))];
    }

    // The attack a held spear gives beside its stab. Its record is a gem's, as Raise Shield's.
    private Poe2Gems.Gem? ThrowGem => ReflectionGem is null && ImplicitsOf(Poe2Equipment.MainRow(_weaponSet)).Contains(SpearThrowImplicit)
        ? _gemTable.Gems.FirstOrDefault(g => g.Effect.Id == SpearThrowEffect) : null;

    private GrantedSkillPoe2? ThrowGrant(InstanceGemsPoe2.Hand hand) =>
        ThrowGem is { } gem && InstanceGemsPoe2.Skill(gem, ThrowLevel, 0, hand, SupportsOf(byte.MaxValue - 3), playerStats: SkillPlayerStats()) is { } skill
            ? skill with { Id = Poe2StartingSkills.WeaponGrantedSkillId } : null;

    // The effect the hands in use give, the off hand's first; null without one.
    private string? BlockingEffect() =>
        EffectOf(Poe2Equipment.OffRow(_weaponSet), offHand: true) ?? EffectOf(Poe2Equipment.MainRow(_weaponSet), offHand: false);

    private string? EffectOf(byte row, bool offHand)
    {
        var implicits = ImplicitsOf(row);
        return Blocks.Implicits.FirstOrDefault(b => b.OffHand == offHand && implicits.Contains(b.Implicit)).Effect;
    }

    private HashSet<ushort> ImplicitsOf(byte row) =>
        Equipment[row].Items.FirstOrDefault()?.Item is { } item && WornType(row) is { } type ? ImplicitsOf(item, type) : [];

    private static HashSet<ushort> ImplicitsOf(Item item, Poe2Items.ItemType type)
    {
        // A unique can have another implicit than its base; an item saved without its implicits has the base's.
        var implicits = item.Mods.Where(m => m.Section == ModSection.Implicit).Select(m => m.Hash).ToHashSet();
        return implicits.Count > 0 ? implicits : [.. (type.Implicits ?? []).Select(i => i.Hash)];
    }

    private Poe2Gems.Gem? BlockingGem => BlockingEffect() is { } effect ? _gemTable.Gems.FirstOrDefault(g => g.Effect.Id == effect) : null;

    private GrantedSkillPoe2? BlockingGrant(InstanceGemsPoe2.Hand hand) =>
        BlockingGem is { } gem && InstanceGemsPoe2.Skill(gem, BlockingSkillLevel, 0, hand, SupportsOf(byte.MaxValue - 1), playerRecoveryPercent: PlayerCooldownRecovery(), playerStats: SkillPlayerStats()) is { } skill
            ? skill with { Id = Poe2StartingSkills.BlockingSkillId, Source = skill.Source == 0 ? Poe2StartingSkills.WeaponSetOneSource : skill.Source } : null;   // unarmed too: the shield is in the hand record

    private static void RegisterBlockingSkills(SkillRegistryPoe2 registry)
    {
        RegisterRunicReprieve(registry);
        foreach (var (_, effect, _) in Blocks.Implicits)
            registry.Add(effect, new SkillBehaviourPoe2((s, cast) => s.RaiseBlock(cast))
            {
                Echo = false, WhileMoving = true, Release = (s, cast) => s.LowerBlock(cast),
                ReAim = (s, cast) => { if (s._block is { } up) s._block = up with { Aim = cast.Aim }; return []; },
                Seconds = cast => cast.Effect?.Sets is [var main, ..] && main.Stats.GetValueOrDefault("base_minimum_channel_time_ms") is > 0 and var ms
                    ? ms / 1000.0 : ActionSeconds(cast.Effect, cast.Combat, cast.Weapon),
            });
    }

    // The channel that holds the shield up, from its first use to its release.
    private SkillCastPoe2? _block;

    private IEnumerable<byte[]> RaiseBlock(SkillCastPoe2 cast)
    {
        if (cast.Repeat && _block is { } up)
        {
            _block = up with { Aim = cast.Aim };
            return [];
        }
        _block = cast;
        NoteClientAction(cast.SkillId, _attackFreeAt);
        var aim = cast.AimCell;
        return [StartPlayerAction(cast.From.X, cast.From.Y, aim.X, aim.Y, cast.SkillId, cast.Flags,
            cast.Monster is null ? null : cast.Target), .. OnShieldRaised(cast, cast.Now)];
    }

    // A stun or a freeze cancels the client's action, a channel too: InterruptActionsForDuration (0x142223250) asks the action's +0x2b8
    // (0x141c1d720), which refuses only with skill_cannot_be_interrupted, and no gem has it. The button is still held and the client sends
    // no new press, so the hold's next repeat starts the action anew (as Incinerate's, CutFuelChannel).
    private void CutHeldChannel() => (_block, _spin) = (null, null);

    // Whether the action of a held channel was cut, so that its next repeat gets a new one.
    private bool HeldChannelCut(string key, uint skillId) =>
        IsCyclone(key) ? _spin is null : _block is null && RaisesBlock(key);

    private static bool RaisesBlock(string key) => key == "RunicReprievePlayer" || Blocks.Implicits.Any(b => b.Effect == key);

    // Let go: the channel ends, at the earliest after its shortest time (as Cyclone's StopSpin). A stun or a freeze until then does
    // not take the message back, for the button is up and the client may still hold the shield; a later action does.
    private IEnumerable<byte[]> LowerBlock(SkillCastPoe2 cast)
    {
        if (_block is not { } first || first.SkillId != cast.SkillId) return [];
        _block = null;
        ShieldBash(first, Math.Max(cast.Now, first.Start + first.Seconds), cast.Now);
        double end = first.Start + first.Seconds;
        CloseBlockWindow(first, Math.Max(end, cast.Now));
        if (cast.Now >= end)
        {
            if (_paceOpen) EndPace(cast.Now);
            return [InstanceSkillsPoe2.FinishChannel(PlayerId, _clientSequence)];
        }
        ushort sequence = _clientSequence;
        if (first.Effect?.Id == RaiseShieldEffect) _shieldLowers = (first, sequence, end);   // InstanceSessionPoe2.RaiseShield.cs
        Schedule(end, _ =>
        {
            if (_block is not null || _clientActionSkill != first.SkillId || _clientSequence != sequence) return [];
            if (_paceOpen) EndPace(end);
            return [InstanceSkillsPoe2.FinishChannel(PlayerId, sequence)];
        });
        return [];
    }

    private void CloseBlockWindow(SkillCastPoe2 raised, double end)
    {
        if (_heavyStunWindow is not { } window || window.SkillId != raised.SkillId) return;
        _heavyStunWindow = null;
        if (_decayHold is { } hold) _decayHold = (end, hold.Delay, true);
        _playerPoise.NoDecayUntil = DecayHeldUntil();
    }

    // Whether what is raised is still held: by its button (or in its shortest time) and by the item in the hand that gives it.
    private bool BlockStands(SkillCastPoe2 up, double now) => _playerLife > 0
        && (up.SkillId != Poe2StartingSkills.BlockingSkillId || BlockingEffect() == up.Effect?.Id)
        && (_held is { } held ? held.SkillId == up.SkillId : now < up.Start + up.Seconds);

    // The block ends without its button let go: another skill took the hold, the item left the hand (taken off, the other weapon
    // set), the player died or was moved. No Shield Bash: its text wants the release.
    private IEnumerable<byte[]> BlockTick(double now)
    {
        if (_block is not { } up || BlockStands(up, now)) return [];
        _block = null;
        CloseBlockWindow(up, now);
        if (_held?.SkillId == up.SkillId) _held = null;
        if (_heldCast?.SkillId == up.SkillId) _heldCast = null;
        if (_paceOpen && _clientActionSkill == up.SkillId) EndPace(now);
        return _playerLife > 0 && _clientActionSkill == up.SkillId ? [InstanceSkillsPoe2.FinishChannel(PlayerId, _clientSequence)] : [];
    }
}
