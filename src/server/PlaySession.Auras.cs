using System.Text.Json;
using Ubiquitous.Data;
using Ubiquitous.Game;
using Ubiquitous.Persistence;
using Ubiquitous.Protocol.Web;

namespace Ubiquitous.Server;

public sealed partial class PlaySession
{
    private HashSet<uint> ClearEffectsOn(string unitId) => [.. _effects.Clear(unitId).Select(effect => effect.SpellId)];

    private IReadOnlyList<string> ResolveAuraApply(
        WebNetworkId casterId, string targetId, uint spellId, SpellDefinition spell, DateTimeOffset now)
    {
        bool isHeal = spell.AuraPeriodicHeal is not null;
        int perTick = isHeal ? spell.AuraPeriodicHeal!.Value : spell.AuraPeriodicDamage!.Value;
        _auras.Apply(targetId, spellId, perTick, isHeal, now, casterId.Text, spell.DurationMs);

        var target = WebNetworkId.FromString(targetId);
        int durationMs = checked((int)AuraService.LastsFor(spell.DurationMs).TotalMilliseconds);
        var responses = new List<string>
        {
            Reply(WebMessageTypes.SpellReleased, new SpellReleasedPayload(spellId, casterId, [target], [], spell.Speed, Aimed: false)),
            Reply(WebMessageTypes.AuraApplied, new AuraAppliedPayload(spellId, target, casterId, Harmful: isHeal ? 0 : 1, MaxDuration: durationMs, Remaining: durationMs)),
        };
        if (spell.CooldownMs > 0)
            responses.Add(Reply(WebMessageTypes.SpellCooldownStarted, new SpellCooldownStartedPayload(spellId, spell.CooldownMs)));
        return responses;
    }

    private IReadOnlyList<string> ResolveControlEffect(
        WebNetworkId casterId, string targetId, uint spellId, SpellDefinition spell, DateTimeOffset now)
    {
        _control.Apply(targetId, spellId, spell.DurationMs, now, casterId.Text);
        var target = WebNetworkId.FromString(targetId);
        int durationMs = spell.DurationMs > 0
            ? spell.DurationMs
            : checked((int)ControlEffectService.DefaultDuration.TotalMilliseconds);
        var responses = new List<string>
        {
            Reply(WebMessageTypes.SpellReleased, new SpellReleasedPayload(spellId, casterId, [target], [], spell.Speed, Aimed: false)),
            Reply(WebMessageTypes.AuraApplied, new AuraAppliedPayload(spellId, target, casterId, Harmful: 1, MaxDuration: durationMs, Remaining: durationMs)),
        };
        if (spell.CooldownMs > 0)
            responses.Add(Reply(WebMessageTypes.SpellCooldownStarted, new SpellCooldownStartedPayload(spellId, spell.CooldownMs)));
        return responses;
    }

    private IReadOnlyList<string> TickControlEffects(DateTimeOffset now)
    {
        if (_character is null) return [];
        var responses = new List<string>();
        foreach (var expired in _control.TickExpired(now))
        {
            responses.Add(AuraEnded(expired.CasterId, expired.TargetId, expired.SpellId));
        }
        return responses;
    }

    private IReadOnlyList<string> ResolveSilenceEffect(
        WebNetworkId casterId, string targetId, uint spellId, SpellDefinition spell, DateTimeOffset now)
    {
        _silence.Apply(targetId, spellId, spell.DurationMs, now, casterId.Text);
        var target = WebNetworkId.FromString(targetId);
        int durationMs = spell.DurationMs > 0
            ? spell.DurationMs
            : checked((int)ControlEffectService.DefaultDuration.TotalMilliseconds);
        var responses = new List<string>
        {
            Reply(WebMessageTypes.SpellReleased, new SpellReleasedPayload(spellId, casterId, [target], [], spell.Speed, Aimed: false)),
            Reply(WebMessageTypes.AuraApplied, new AuraAppliedPayload(spellId, target, casterId, Harmful: 1, MaxDuration: durationMs, Remaining: durationMs)),
        };
        if (spell.CooldownMs > 0)
            responses.Add(Reply(WebMessageTypes.SpellCooldownStarted, new SpellCooldownStartedPayload(spellId, spell.CooldownMs)));
        return responses;
    }

    private IReadOnlyList<string> TickSilenceEffects(DateTimeOffset now)
    {
        if (_character is null) return [];
        var responses = new List<string>();
        foreach (var expired in _silence.TickExpired(now))
        {
            responses.Add(AuraEnded(expired.CasterId, expired.TargetId, expired.SpellId));
        }
        return responses;
    }

    private IReadOnlyList<string> ResolveSlowEffectApply(
        WebNetworkId casterId, string targetId, uint spellId, SpellDefinition spell, DateTimeOffset now)
    {
        int percent = spell.AuraSlowPercent!.Value;
        _slow.Apply(targetId, spellId, percent, spell.DurationMs, now, casterId.Text);

        var target = WebNetworkId.FromString(targetId);
        int durationMs = spell.DurationMs > 0
            ? spell.DurationMs
            : checked((int)SlowEffectService.DefaultDuration.TotalMilliseconds);
        var responses = new List<string>
        {
            Reply(WebMessageTypes.SpellReleased, new SpellReleasedPayload(spellId, casterId, [target], [], spell.Speed, Aimed: false)),
            Reply(WebMessageTypes.AuraApplied, new AuraAppliedPayload(spellId, target, casterId, Harmful: 1, MaxDuration: durationMs, Remaining: durationMs)),
        };
        if (spell.CooldownMs > 0)
            responses.Add(Reply(WebMessageTypes.SpellCooldownStarted, new SpellCooldownStartedPayload(spellId, spell.CooldownMs)));
        return responses;
    }

    private IReadOnlyList<string> TickSlowEffects(DateTimeOffset now)
    {
        if (_character is null) return [];
        var responses = new List<string>();
        foreach (var expired in _slow.TickExpired(now))
        {
            responses.Add(AuraEnded(expired.CasterId, expired.TargetId, expired.SpellId));
        }
        return responses;
    }

    private IReadOnlyList<string> ResolveSpeedupEffectApply(
        WebNetworkId casterId, string targetId, uint spellId, SpellDefinition spell, DateTimeOffset now)
    {
        int percent = spell.AuraSpeedupPercent!.Value;
        _speedup.Apply(targetId, spellId, percent, spell.DurationMs, now, casterId.Text);

        var target = WebNetworkId.FromString(targetId);
        int durationMs = EffectLength.ShownMs(spell.DurationMs);
        var responses = new List<string>
        {
            Reply(WebMessageTypes.SpellReleased, new SpellReleasedPayload(spellId, casterId, [target], [], spell.Speed, Aimed: false)),
            Reply(WebMessageTypes.AuraApplied, new AuraAppliedPayload(spellId, target, casterId, Harmful: percent < 0 ? 1 : 0, MaxDuration: durationMs, Remaining: durationMs)),
        };
        if (spell.CooldownMs > 0)
            responses.Add(Reply(WebMessageTypes.SpellCooldownStarted, new SpellCooldownStartedPayload(spellId, spell.CooldownMs)));
        return responses;
    }

    private IReadOnlyList<string> TickSpeedupEffects(DateTimeOffset now)
    {
        if (_character is null) return [];
        var responses = new List<string>();
        foreach (var expired in _speedup.TickExpired(now))
        {
            responses.Add(AuraEnded(expired.CasterId, expired.TargetId, expired.SpellId));
        }
        return responses;
    }

    private IReadOnlyList<string> ResolveMeleeAttackSpeedEffectApply(
        WebNetworkId casterId, string targetId, uint spellId, SpellDefinition spell, DateTimeOffset now)
    {
        int percent = spell.AuraMeleeAttackSpeedPercent!.Value;
        _meleeAttackSpeed.Apply(targetId, spellId, percent, spell.DurationMs, now, casterId.Text);

        var target = WebNetworkId.FromString(targetId);
        int durationMs = EffectLength.ShownMs(spell.DurationMs);
        var responses = new List<string>
        {
            Reply(WebMessageTypes.SpellReleased, new SpellReleasedPayload(spellId, casterId, [target], [], spell.Speed, Aimed: false)),
            Reply(WebMessageTypes.AuraApplied, new AuraAppliedPayload(spellId, target, casterId, Harmful: percent < 0 ? 1 : 0, MaxDuration: durationMs, Remaining: durationMs)),
        };
        if (spell.CooldownMs > 0)
            responses.Add(Reply(WebMessageTypes.SpellCooldownStarted, new SpellCooldownStartedPayload(spellId, spell.CooldownMs)));
        return responses;
    }

    private IReadOnlyList<string> TickMeleeAttackSpeedEffects(DateTimeOffset now)
    {
        if (_character is null) return [];
        var responses = new List<string>();
        foreach (var expired in _meleeAttackSpeed.TickExpired(now))
        {
            responses.Add(AuraEnded(expired.CasterId, expired.TargetId, expired.SpellId));
        }
        return responses;
    }

    private IReadOnlyList<string> ResolveRangeAttackSpeedEffectApply(
        WebNetworkId casterId, string targetId, uint spellId, SpellDefinition spell, DateTimeOffset now)
    {
        int percent = spell.AuraRangeAttackSpeedPercent!.Value;
        _rangeAttackSpeed.Apply(targetId, spellId, percent, spell.DurationMs, now, casterId.Text);

        var target = WebNetworkId.FromString(targetId);
        int durationMs = EffectLength.ShownMs(spell.DurationMs);
        var responses = new List<string>
        {
            Reply(WebMessageTypes.SpellReleased, new SpellReleasedPayload(spellId, casterId, [target], [], spell.Speed, Aimed: false)),
            Reply(WebMessageTypes.AuraApplied, new AuraAppliedPayload(spellId, target, casterId, Harmful: percent < 0 ? 1 : 0, MaxDuration: durationMs, Remaining: durationMs)),
        };
        if (spell.CooldownMs > 0)
            responses.Add(Reply(WebMessageTypes.SpellCooldownStarted, new SpellCooldownStartedPayload(spellId, spell.CooldownMs)));
        return responses;
    }

    private IReadOnlyList<string> TickRangeAttackSpeedEffects(DateTimeOffset now)
    {
        if (_character is null) return [];
        var casterId = WebNetworkId.FromString(PlayerUnitId);
        var responses = new List<string>();
        foreach (var expired in _rangeAttackSpeed.TickExpired(now))
        {
            responses.Add(Reply(WebMessageTypes.AuraEnded, new AuraEndedPayload(expired.SpellId, WebNetworkId.FromString(expired.TargetId),
                casterId)));
        }
        return responses;
    }

    private IReadOnlyList<string> ResolveChillEffectApply(
        WebNetworkId casterId, string targetId, uint spellId, SpellDefinition spell, DateTimeOffset now)
    {
        var target = WebNetworkId.FromString(targetId);
        var responses = new List<string>
        {
            Reply(WebMessageTypes.SpellReleased, new SpellReleasedPayload(spellId, casterId, [target], [], spell.Speed, Aimed: false)),
            ApplyChill(casterId, targetId, spellId, spell, now),
        };
        if (spell.CooldownMs > 0)
            responses.Add(Reply(WebMessageTypes.SpellCooldownStarted, new SpellCooldownStartedPayload(spellId, spell.CooldownMs)));
        return responses;
    }

    private string ApplyChill(WebNetworkId casterId, string targetId, uint spellId, SpellDefinition spell, DateTimeOffset now)
    {
        _chill.Apply(targetId, spellId, spell.DurationMs, now, casterId.Text);
        int durationMs = spell.DurationMs > 0
            ? spell.DurationMs
            : checked((int)ChillEffectService.DefaultDuration.TotalMilliseconds);
        return Reply(WebMessageTypes.AuraApplied, new AuraAppliedPayload(spellId, WebNetworkId.FromString(targetId), casterId, Harmful: 1, MaxDuration: durationMs, Remaining: durationMs));
    }

    private void ApplyDamageRiders(
        WebNetworkId casterId, string targetId, uint spellId, SpellDefinition spell, DateTimeOffset now, bool atOtherPlayer,
        List<string> responses)
    {
        if (!spell.AuraChill && spell.AuraSlowPercent is null) return;
        if (atOtherPlayer)
        {
            _blows.Send(new PlayerBlow(casterId.Text!, targetId, 0, StrikeResult.Hit, PlayerBlowKind.Harm, SpellId: spellId));
            return;
        }
        if (spell.AuraSlowPercent is int percent)
            _slow.Apply(targetId, spellId, percent, spell.DurationMs, now, casterId.Text);
        if (spell.AuraChill)
        {
            responses.Add(ApplyChill(casterId, targetId, spellId, spell, now));
            return;
        }
        int durationMs = spell.DurationMs > 0
            ? spell.DurationMs
            : checked((int)SlowEffectService.DefaultDuration.TotalMilliseconds);
        responses.Add(Reply(WebMessageTypes.AuraApplied, new AuraAppliedPayload(spellId, WebNetworkId.FromString(targetId), casterId, Harmful: 1, MaxDuration: durationMs, Remaining: durationMs)));
    }

    // Deaths are decided in many places; the board hears of them from the message that says so.
    private void ReportDeathToAuraBoard(object payload)
    {
        if (payload is UnitDiedPayload died) _shared?.Auras.Died(IdText(died.NetworkId));
    }

    private void ReportToAuraBoard(UnitEffect effect, bool applied)
    {
        if (_shared is null || !EffectKinds.Shown(effect.Kind)) return;
        if (applied) Show(effect);
        // A spell that both slows and chills is one aura on the board until both are gone.
        else if (!_effects.On(effect.TargetId).Any(other => other.SpellId == effect.SpellId && EffectKinds.Shown(other.Kind)))
            _shared.Auras.Ended(this, effect.TargetId, effect.SpellId);
    }

    private void Show(UnitEffect effect) => _shared?.Auras.Applied(this, effect.Held(effect.AppliedAt), effect.AppliedAt);

    private IReadOnlyList<HeldAura> WornByHero() =>
        _character is null
            ? []
            : [.. _effects.On(PlayerUnitId).Where(effect => EffectKinds.Shown(effect.Kind)).Select(effect => effect.Held(Now))];

    private static string IdText(WebNetworkId id) => id.Text ?? id.Number.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private IReadOnlyList<HeldAuraPayload>? AurasWornBy(string unitId) =>
        HeldAuraPayloads(_shared?.Auras.On(unitId, Now) ?? []);

    private static IReadOnlyList<HeldAuraPayload>? HeldAuraPayloads(IReadOnlyList<HeldAura> worn) =>
        worn.Count == 0
            ? null
            : [.. worn.Select(aura => new HeldAuraPayload(
                aura.SpellId, WebNetworkId.FromString(aura.CasterId), aura.Harmful ? 1 : 0,
                aura.MaxDurationMs, aura.RemainingMs))];

    // Onto the new map's board, so whoever is there sees what the hero brought.
    private IReadOnlyList<PersistedAura>? AurasToSave()
    {
        if (_character is null) return null;
        var now = Now;
        var kept = _effects.On(PlayerUnitId)
            .Where(effect => SavedAuras.Kept(effect) && effect.Held(now).RemainingMs > 0)
            .GroupBy(effect => effect.SpellId)
            .Select(worn => new PersistedAura(worn.Key, (int)(now - worn.Max(effect => effect.AppliedAt)).TotalMilliseconds))
            .ToList();
        return kept.Count == 0 ? null : kept;
    }

    // Before the hero enters the world, so the world-entered message already lists them with their time left.
    private void RestoreAuras(IReadOnlyList<PersistedAura>? saved)
    {
        if (saved is null || _character is null) return;
        var self = PlayerUnitId;
        var wearer = WebNetworkId.FromString(self);
        var now = Now;
        foreach (var aura in saved)
        {
            if (aura.ElapsedMs < 0 || !_content.Spells.TryGetValue(aura.SpellId, out var spell)) continue;
            var appliedAt = now - TimeSpan.FromMilliseconds(aura.ElapsedMs);
            foreach (var part in SavedAuras.RestoredParts(spell))
                ResolvePrimarySpellEffect(wearer, self, aura.SpellId, part, appliedAt);
        }
        _effects.RemoveWhere(effect => string.Equals(effect.TargetId, self, StringComparison.Ordinal)
            && effect.Lasts is { } lasts && effect.AppliedAt + lasts <= now);
    }

    private void CarryAuras()
    {
        if (_character is null) return;
        foreach (var effect in _effects.On(PlayerUnitId).Where(effect => EffectKinds.Shown(effect.Kind))) Show(effect);
    }

    public void ForgetReportedAuras() => _shared?.Auras.Forget(this);

    private static IEnumerable<string> OnceEach(IEnumerable<string> messages)
    {
        var seen = new HashSet<(string?, string?, uint)>();
        foreach (var message in messages)
        {
            var root = JsonDocument.Parse(message).RootElement;
            if (root.GetProperty("type").GetString() == WebMessageTypes.AuraEnded)
            {
                var payload = root.GetProperty("payload");
                var key = (payload.GetProperty("casterId").GetString(), payload.GetProperty("unitId").GetString(),
                    payload.GetProperty("spellId").GetUInt32());
                if (!seen.Add(key)) continue;
            }
            yield return message;
        }
    }

    private string AuraEnded(string? casterId, string unitId, uint spellId) =>
        Reply(WebMessageTypes.AuraEnded, new AuraEndedPayload(
            spellId, WebNetworkId.FromString(unitId), WebNetworkId.FromString(casterId ?? PlayerUnitId)));

    private IReadOnlyList<string> ResolveAbsorbEffectApply(
        WebNetworkId casterId, uint spellId, SpellDefinition spell, DateTimeOffset now)
    {
        _absorb.Apply(casterId.Text!, spellId, spell.AuraAbsorbAmount!.Value, spell.AuraAbsorbPercent ?? 100,
            spell.DurationMs, now);
        int durationMs = EffectLength.ShownMs(spell.DurationMs);
        var responses = new List<string>
        {
            Reply(WebMessageTypes.SpellReleased, new SpellReleasedPayload(spellId, casterId, [casterId], [], spell.Speed, Aimed: false)),
            Reply(WebMessageTypes.AuraApplied, new AuraAppliedPayload(spellId, casterId, casterId, Harmful: 0, MaxDuration: durationMs, Remaining: durationMs)),
        };
        if (spell.CooldownMs > 0)
            responses.Add(Reply(WebMessageTypes.SpellCooldownStarted, new SpellCooldownStartedPayload(spellId, spell.CooldownMs)));
        return responses;
    }

    // A shape with a duration is refreshed by casting it again; one with none (a spirit form) comes off the second
    // time. Casting another shape replaces the first.
    private IReadOnlyList<string> ResolveAvatarApply(
        WebNetworkId casterId, uint spellId, SpellDefinition spell, DateTimeOffset now)
    {
        var self = casterId.Text!;
        var responses = new List<string>();
        if (spell.DurationMs <= 0 && _avatar.ActiveOn(self) == spellId)
        {
            _avatar.Clear(self);
            responses.Add(AuraEnded(self, self, spellId));
            return responses;
        }

        Dismount(now, responses);
        if (_avatar.Apply(self, spellId, spell.DurationMs, now) is uint replaced)
            responses.Add(AuraEnded(self, self, replaced));
        responses.Add(Reply(WebMessageTypes.SpellReleased, new SpellReleasedPayload(spellId, casterId, [casterId], [], spell.Speed, Aimed: false)));
        responses.Add(Reply(WebMessageTypes.AuraApplied, new AuraAppliedPayload(
            spellId, casterId, casterId, Harmful: 0, MaxDuration: spell.DurationMs, Remaining: spell.DurationMs)));
        if (spell.CooldownMs > 0)
            responses.Add(Reply(WebMessageTypes.SpellCooldownStarted, new SpellCooldownStartedPayload(spellId, spell.CooldownMs)));
        return responses;
    }

    private IReadOnlyList<string> TickAvatarEffects(DateTimeOffset now) =>
        _character is null
            ? []
            : [.. _avatar.TickExpired(now).Select(ended => AuraEnded(ended.TargetId, ended.TargetId, ended.SpellId))];

    private IReadOnlyList<string> TickAbsorbEffects(DateTimeOffset now)
    {
        if (_character is null) return [];
        var casterId = WebNetworkId.FromString(PlayerUnitId);
        var responses = new List<string>();
        foreach (var ended in _absorb.TickExpired(now))
        {
            responses.Add(Reply(WebMessageTypes.AuraEnded, new AuraEndedPayload(ended.Shield.SpellId,
                WebNetworkId.FromString(ended.Shield.TargetId), casterId)));
            if (!ended.Broken) continue;
            if (!_content.Spells.TryGetValue(ended.Shield.SpellId, out var shield)) continue;
            uint? breakSpellId = shield.AuraBreakTriggerSpellId
                ?? shield.ExtraEffects?.FirstOrDefault(extra => extra.AuraTriggerSpellId is not null)?.AuraTriggerSpellId;
            int chance = shield.AuraBreakTriggerChancePercent
                ?? shield.ExtraEffects?.FirstOrDefault(extra => extra.AuraTriggerSpellId is not null)?.AuraTriggerChancePercent
                ?? 100;
            if (breakSpellId is not uint triggeredId) continue;
            if (!_content.Spells.TryGetValue(triggeredId, out var triggered)
                || !SpellService.HasResolvableEffect(triggered)
                || !_spells.RollTriggerChance(chance))
                continue;
            var at = triggered.EffectTarget == SpellEffectTargets.Self ? casterId.Text! : ended.Shield.TargetId;
            responses.AddRange(ResolveSpellEffect(casterId, at, triggeredId, triggered, now));
        }
        return responses;
    }

    private IReadOnlyList<string> ResolveStealthEffectApply(
        WebNetworkId casterId, uint spellId, SpellDefinition spell, DateTimeOffset now)
    {
        var casterText = casterId.Text!;
        _stealth.Apply(casterText, spellId, spell.DurationMs, now);

        int durationMs = EffectLength.ShownMs(spell.DurationMs);
        var responses = new List<string>
        {
            Reply(WebMessageTypes.SpellReleased, new SpellReleasedPayload(spellId, casterId, [casterId], [], spell.Speed, Aimed: false)),
            Reply(WebMessageTypes.AuraApplied, new AuraAppliedPayload(spellId, casterId, casterId, Harmful: 0, MaxDuration: durationMs, Remaining: durationMs)),
        };
        if (spell.CooldownMs > 0)
            responses.Add(Reply(WebMessageTypes.SpellCooldownStarted, new SpellCooldownStartedPayload(spellId, spell.CooldownMs)));
        // A swing of one's own would end the sneak at once.
        if (_combat.HoldFire(casterText))
            responses.Add(Reply(WebMessageTypes.AttackHalted, new AttackHaltedPayload(casterId)));
        return responses;
    }

    private IReadOnlyList<string> TickStealthEffects(DateTimeOffset now)
    {
        if (_character is null) return [];
        var casterId = WebNetworkId.FromString(PlayerUnitId);
        var responses = new List<string>();
        foreach (var expired in _stealth.TickExpired(now))
        {
            responses.Add(Reply(WebMessageTypes.AuraEnded, new AuraEndedPayload(expired.SpellId, WebNetworkId.FromString(expired.TargetId),
                casterId)));
        }
        return responses;
    }

    private IReadOnlyList<string> TickChillEffects(DateTimeOffset now)
    {
        if (_character is null) return [];
        var responses = new List<string>();
        foreach (var expired in _chill.TickExpired(now))
        {
            responses.Add(AuraEnded(expired.CasterId, expired.TargetId, expired.SpellId));
        }
        return responses;
    }

    private IReadOnlyList<string> ResolveAttributeModifierApply(
        WebNetworkId casterId, string targetId, uint spellId, SpellDefinition spell, DateTimeOffset now)
    {
        int attributeId = spell.AuraAttributeId!.Value;
        int amount = spell.AuraAttributeAmount ?? 0;
        _attributeModifiers.Apply(targetId, spellId, attributeId, amount, spell.AuraAttributeIsPercent, spell.DurationMs, now, casterId.Text);

        var target = WebNetworkId.FromString(targetId);
        int durationMs = EffectLength.ShownMs(spell.DurationMs);
        var responses = new List<string>
        {
            Reply(WebMessageTypes.SpellReleased, new SpellReleasedPayload(spellId, casterId, [target], [], spell.Speed, Aimed: false)),
            Reply(WebMessageTypes.AuraApplied, new AuraAppliedPayload(spellId, target, casterId, Harmful: amount < 0 ? 1 : 0, MaxDuration: durationMs, Remaining: durationMs)),
        };
        if (spell.CooldownMs > 0)
            responses.Add(Reply(WebMessageTypes.SpellCooldownStarted, new SpellCooldownStartedPayload(spellId, spell.CooldownMs)));
        return responses;
    }

    private IReadOnlyList<string> TickAttributeModifiers(DateTimeOffset now)
    {
        if (_character is null) return [];
        var responses = new List<string>();
        foreach (var expired in _attributeModifiers.TickExpired(now))
        {
            responses.Add(AuraEnded(expired.CasterId, expired.TargetId, expired.SpellId));
        }
        return responses;
    }

    private IReadOnlyList<string> TickAuras(DateTimeOffset now)
    {
        if (_character is null) return [];
        var playerId = PlayerUnitId;
        var casterId = WebNetworkId.FromString(playerId);
        var responses = new List<string>();
        foreach (var tick in _auras.Tick(now))
        {
            if (tick.IsHeal)
            {
                var healingPowerBonus = _attributeModifiers.GetFlatAmount(playerId, AttributeIds.HealingPower, now);
                var healed = _combat.HealPlayer(
                    CombatService.ApplyHealingPowerBonus(tick.PerTick, healingPowerBonus),
                    _attributeModifiers.GetFlatAmount(playerId, AttributeIds.Stamina, now));
                if (healed is not null)
                {
                    var target = WebNetworkId.FromString(tick.TargetId);
                    var healthValues = new Dictionary<string, int> { [WireCodes.UnitValue.Health] = healed.FinalHealth, [WireCodes.UnitValue.MaxHealth] = healed.MaxHealth };
                    responses.Add(Reply(WebMessageTypes.SpellOutcome,
                        new SpellOutcomePayload(
                            WebNetworkId.FromString(tick.CasterId ?? playerId), target, tick.SpellId,
                            WireCodes.Outcome.PeriodicHeal, healed.Applied, healed.FinalHealth)));
                    MarkUnitValues(target.Text!, healthValues, now);
                }
            }
            else if (string.Equals(tick.TargetId, playerId, StringComparison.Ordinal))
            {
                TakeDamageOverTimeTick(tick, now, responses);
            }
            else if (!_combat.IsDead(tick.TargetId) && _sight.Contains(tick.TargetId))
            {
                var target = WebNetworkId.FromString(tick.TargetId);
                var tickSpellPowerBonus = _attributeModifiers.GetFlatAmount(playerId, AttributeIds.SpellPower, now);
                var tickDamage = CombatService.ApplySpellPowerBonus(tick.PerTick, tickSpellPowerBonus);
                var swing = _combat.DamageTarget(PlayerUnitId, tick.TargetId, tickDamage, now);
                AppendCombatEntries(responses);
                responses.Add(Reply(WebMessageTypes.SpellOutcome,
                    new SpellOutcomePayload(
                        casterId, target, tick.SpellId, WireCodes.Outcome.Hit, swing.Damage, swing.FinalHealth)));
                MarkUnitValues(target.Text!, new Dictionary<string, int> { [WireCodes.UnitValue.Health] = swing.FinalHealth, [WireCodes.UnitValue.MaxHealth] = swing.MaxHealth }, now);

                if (swing.Killed)
                {
                    if (_sight.Entries.TryGetValue(tick.TargetId, out var victimEntry))
                    {
                        var creature = _content.Creatures.TryGetValue(victimEntry, out var found) ? found : null;
                        _loot[tick.TargetId] = CorpseLootFor(victimEntry, creature);
                        responses.AddRange(RewardKill(victimEntry, creature, tick.TargetId, now));
                    }

                    var carriesLoot = _loot.TryGetValue(tick.TargetId, out var spoils) && !LootService.IsEmpty(spoils);
                    KillShared(tick.TargetId, now);
                    HoldCorpse(tick.TargetId, now, carriesLoot);
                    LeaveDeadTarget(tick.TargetId, responses);
                    responses.Add(Reply(WebMessageTypes.UnitDied, DeathOf(target)));
                    responses.Add(Reply(WebMessageTypes.EntityLootable, new EntityLootablePayload(target, carriesLoot ? WireCodes.Loot.Lootable : WireCodes.Loot.Emptied)));
                    responses.Add(Reply(WebMessageTypes.AttackHalted, new AttackHaltedPayload(casterId)));
                    responses.Add(VictimLeftCombat(target));
                    responses.Add(Reply(WebMessageTypes.AttackExitCombat, new AttackExitCombatPayload(casterId)));
                    _auras.Clear(tick.TargetId);
                    _periodicTrigger.Clear(tick.TargetId);
                }
            }

            if (tick.Expired) responses.Add(AuraEnded(tick.CasterId, tick.TargetId, tick.SpellId));
        }

        return responses;
    }

    private IReadOnlyList<string> ResolvePeriodicTriggerApply(
        WebNetworkId casterId, string targetId, uint spellId, SpellDefinition spell, DateTimeOffset now)
    {
        var ticks = PeriodicTriggerService.TicksFor(spell.DurationMs);
        _periodicTrigger.Apply(
            targetId, spellId, spell.AuraPeriodicTriggerSpellId!.Value, spell.AuraPeriodicTriggerChancePercent ?? 0, now, ticks,
            casterId.Text);

        var target = WebNetworkId.FromString(targetId);
        int durationMs = spell.DurationMs > 0
            ? checked((int)(AuraService.TickInterval * ticks).TotalMilliseconds)
            : 0;
        var responses = new List<string>
        {
            Reply(WebMessageTypes.SpellReleased, new SpellReleasedPayload(spellId, casterId, [target], [], spell.Speed, Aimed: false)),
            Reply(WebMessageTypes.AuraApplied, new AuraAppliedPayload(spellId, target, casterId, Harmful: 1, MaxDuration: durationMs, Remaining: durationMs)),
        };
        if (spell.CooldownMs > 0)
            responses.Add(Reply(WebMessageTypes.SpellCooldownStarted, new SpellCooldownStartedPayload(spellId, spell.CooldownMs)));
        return responses;
    }

    private IReadOnlyList<string> TickPeriodicTriggers(DateTimeOffset now)
    {
        if (_character is null) return [];
        var casterId = WebNetworkId.FromString(PlayerUnitId);
        var responses = new List<string>();
        foreach (var tick in _periodicTrigger.Tick(now))
        {
            if (tick.TriggerSpellId != 0
                && _spells.RollTriggerChance(tick.ChancePercent)
                && _content.Spells.TryGetValue(tick.TriggerSpellId, out var triggeredSpell))
            {
                responses.AddRange(ResolveSpellEffect(casterId, tick.TargetId, tick.TriggerSpellId, triggeredSpell, now));
            }

            if (tick.Expired)
            {
                responses.Add(Reply(WebMessageTypes.AuraEnded,
                    new AuraEndedPayload(tick.SpellId, WebNetworkId.FromString(tick.TargetId), casterId)));
            }
        }

        return responses;
    }
}
