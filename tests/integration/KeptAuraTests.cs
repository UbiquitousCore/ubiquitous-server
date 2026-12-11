using System.Text.Json;
using Microsoft.Extensions.Time.Testing;
using Ubiquitous.Data;
using Ubiquitous.Game;
using Ubiquitous.Persistence;
using Ubiquitous.Protocol.Web;
using Ubiquitous.Server;

namespace Ubiquitous.Integration.Tests;

public sealed class KeptAuraTests
{
    private const uint Horn = 9701;
    private const uint Haste = 9702;
    private const uint Shield = 9703;
    private const int HourMs = 3_600_000;

    private static readonly GameContent Content = GameContent.Development with
    {
        Creatures = new Dictionary<uint, CreatureDefinition>(GameContent.Development.Creatures)
        {
            [9500] = new(9500, "wolf", 3, 100, MinDamage: 50, MaxDamage: 60, FactionType: UnitFactionTypes.Hostile),
        },
        Maps = new Dictionary<ushort, MapDefinition>
        {
            [13] = new(13, "test", RecallMapId: 13, RecallX: 1, RecallY: 2, RecallZ: 3),
        },
        Graveyards = [],
        Spells = new Dictionary<uint, SpellDefinition>(GameContent.Development.Spells)
        {
            [Horn] = new(Horn, "The Horn of Power", 0, 0, 0f, PowerCost: 0, DurationMs: HourMs, EffectTarget: SpellEffectTargets.Self,
                AuraAttributeId: AttributeIds.Strength, AuraAttributeAmount: 20, AuraAttributeIsPercent: true,
                AuraKeptOnDeath: true),
            [Haste] = new(Haste, "Haste", 0, 0, 0f, PowerCost: 0, DurationMs: HourMs, EffectTarget: SpellEffectTargets.Self,
                AuraSpeedupPercent: 30),
            [Shield] = new(Shield, "Shield", 0, 0, 0f, PowerCost: 0, DurationMs: HourMs, EffectTarget: SpellEffectTargets.Self,
                AuraAbsorbAmount: 50, AuraAbsorbPercent: 100),
        },
    };

    private static CharacterRecord Ayla() =>
        new("char-a", 1, "Ayla", 1, 2, 3, 4, 5, 6, 7, 8, 13, 1, 2, 3, 4, [100, 200])
        {
            LearnedSpells = [Horn, Haste, Shield],
        };

    private static async Task<(PlaySession Session, IReadOnlyList<string> Entered)> EnterAsync(
        ICharacterStore characters, FakeTimeProvider clock, IReadOnlyList<CreatureSpawnDefinition>? spawns = null)
    {
        var session = TestSessions.Create(new InMemoryAccountStore("developer", "dev-secret"), characters,
            spawns, content: Content, combatRollUnit: () => 1.0, wanderRollUnit: () => 0.9, time: clock);
        await SendAsync(session, WebMessageTypes.AccountLogin, 0, new LoginRequest("developer", "dev-secret"));
        var entered = await SendAsync(session, WebMessageTypes.CharactersChoose, 1, new ChooseCharacterRequest("Ayla"));
        return (session, entered);
    }

    private static async Task CastAsync(PlaySession session, FakeTimeProvider clock, uint spellId, int sequence)
    {
        var cast = await SendAsync(session, WebMessageTypes.SpellRequest, sequence, new { spellId });
        Assert.True(cast.Any(message => Is(message, WebMessageTypes.AuraApplied)), string.Join("\n", cast));
        clock.Advance(TimeSpan.FromSeconds(3));
    }

    [Fact]
    public async Task Dying_EndsAnOrdinaryBuff_ButNotOneThatSaysItSurvivesDeath()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var (session, _) = await EnterAsync(new InMemoryCharacterStore([Ayla()]), clock,
            [new CreatureSpawnDefinition(1001, 13, 9500, 2, 2, 4, 0)]);
        await CastAsync(session, clock, Horn, 2);
        await CastAsync(session, clock, Haste, 3);
        await SendAsync(session, WebMessageTypes.AttackEngage, 4, new { targetId = "Creature:1" });

        var told = new List<string>();
        for (var i = 0; i < 30 && session.IsAlive; i++)
        {
            clock.Advance(TimeSpan.FromSeconds(2));
            told.AddRange(session.TickCombat(clock.GetUtcNow()));
        }

        Assert.False(session.IsAlive, "expected the wolf to kill the player");
        Assert.Contains(EndedSpells(told), spell => spell == Haste);
        Assert.DoesNotContain(EndedSpells(told), spell => spell == Horn);
    }

    [Fact]
    public async Task ABuff_ComesBackAfterARelog_WithTheTimeItHadLeft_CountingTheTimeAway()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var characters = new InMemoryCharacterStore([Ayla()]);
        var (first, _) = await EnterAsync(characters, clock);
        await CastAsync(first, clock, Haste, 2);
        clock.Advance(TimeSpan.FromMinutes(10));
        await first.SaveCharacterAsync();

        clock.Advance(TimeSpan.FromMinutes(5));
        var (_, entered) = await EnterAsync(characters, clock);

        var aura = Assert.Single(HeroAuras(entered), aura => aura.SpellId == Haste);
        var away = TimeSpan.FromMinutes(15) + TimeSpan.FromSeconds(3);
        Assert.InRange(aura.Remaining, HourMs - (int)away.TotalMilliseconds - 1000, HourMs - (int)away.TotalMilliseconds);
    }

    [Fact]
    public async Task ABuffWhoseTimeRanOutWhileAway_DoesNotComeBack()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var characters = new InMemoryCharacterStore([Ayla()]);
        var (first, _) = await EnterAsync(characters, clock);
        await CastAsync(first, clock, Haste, 2);
        await first.SaveCharacterAsync();

        clock.Advance(TimeSpan.FromHours(2));
        var (_, entered) = await EnterAsync(characters, clock);

        Assert.DoesNotContain(HeroAuras(entered), aura => aura.SpellId == Haste);
    }

    [Fact]
    public async Task AShield_IsNotSaved_SoARelogCannotRefillIt()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var characters = new InMemoryCharacterStore([Ayla()]);
        var (first, _) = await EnterAsync(characters, clock);
        await CastAsync(first, clock, Shield, 2);
        await first.SaveCharacterAsync();

        var (_, entered) = await EnterAsync(characters, clock);

        Assert.DoesNotContain(HeroAuras(entered), aura => aura.SpellId == Shield);
    }

    private static IEnumerable<uint> EndedSpells(IEnumerable<string> messages) =>
        messages.Where(message => Is(message, WebMessageTypes.AuraEnded))
            .Select(message => JsonDocument.Parse(message).RootElement.GetProperty("payload").GetProperty("spellId").GetUInt32());

    private static IReadOnlyList<(uint SpellId, int Remaining)> HeroAuras(IEnumerable<string> messages)
    {
        var entered = messages.Single(message => Is(message, WebMessageTypes.WorldEntered));
        var payload = JsonDocument.Parse(entered).RootElement.GetProperty("payload");
        return payload.TryGetProperty("auras", out var auras) && auras.ValueKind == JsonValueKind.Array
            ? [.. auras.EnumerateArray().Select(aura =>
                (aura.GetProperty("spellId").GetUInt32(), aura.GetProperty("remaining").GetInt32()))]
            : [];
    }

    private static Task<IReadOnlyList<string>> SendAsync(PlaySession session, string type, int sequence, object payload) =>
        session.HandleTextAsync(WebMessageJson.Serialize(WebMessageEnvelope.Create(type, sequence, payload)));

    private static bool Is(string message, string type) => message.Contains($"\"type\":\"{type}\"");
}
