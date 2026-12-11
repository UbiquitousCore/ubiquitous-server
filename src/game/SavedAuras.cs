using Ubiquitous.Data;

namespace Ubiquitous.Game;

// Which of the hero's buffs outlive a logout. Only those that hold a steady change come back:
// a shield would return whole, anything that ticks would owe every tick it missed, and a
// borrowed shape is not redrawn from a worn aura.
public static class SavedAuras
{
    private static bool Steady(EffectKind kind) => kind is EffectKind.AttributeModifier or EffectKind.Speedup
        or EffectKind.MeleeAttackSpeed or EffectKind.RangeAttackSpeed;

    public static bool Kept(UnitEffect effect) => !effect.Harmful && effect.Lasts is not null && Steady(effect.Kind);

    // The parts of a spell a restore puts back on its wearer: each one an effect `Kept` would save.
    public static IEnumerable<SpellDefinition> RestoredParts(SpellDefinition spell) =>
        new[] { spell }.Concat(spell.ExtraEffects ?? []).Where(Restorable);

    private static bool Restorable(SpellDefinition part) =>
        part.DurationMs > 0
        && (part.EffectTarget == SpellEffectTargets.Self || SpellEffectTargets.IsFriendly(part.EffectTarget))
        && !MountRules.IsMount(part)
        && part is
        {
            AuraEatPerTick: null, AuraDrinkPerTick: null, EffectSummonCreatureId: null, EffectTeleportStopId: null,
            EffectHeal: null, EffectPowerRestore: null, EffectDamage: null,
            AuraPeriodicDamage: null, AuraPeriodicHeal: null, AuraPeriodicTriggerSpellId: null,
            AuraStun: false, AuraSleep: false, AuraSilence: false, AuraSlowPercent: null, AuraChill: false,
            AuraStealth: false, AuraAbsorbAmount: null, AuraAvatarDisplayId: null,
            EffectMeleeWeaponHit: false, EffectRangedWeaponHit: false,
        }
        && (part.AuraAttributeId is not null || part.AuraSpeedupPercent is not null
            || part.AuraMeleeAttackSpeedPercent is not null || part.AuraRangeAttackSpeedPercent is not null);
}
