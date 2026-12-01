using Ubiquitous.Data;
using Ubiquitous.Game;
using Ubiquitous.Server;

namespace Ubiquitous.Integration.Tests;

public sealed class ServerOptionsTests
{
    [Fact]
    public void ConfigurationPrecedence_IsDefaultsThenFileThenEnvironmentThenArguments()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ubiquitous-config-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, """
            {
              "bindAddress": "0.0.0.0",
              "webSocketPort": 9000,
              "dataDirectory": "from-file",
              "logLevel": "Debug"
            }
            """);

        try
        {
            var environment = new Dictionary<string, string?>
            {
                ["UBIQUITOUS_WEBSOCKET_PORT"] = "9001",
                ["UBIQUITOUS_DATA_DIRECTORY"] = "from-environment",
            };

            var options = ServerOptions.Load(
                ["--config", path, "--data-dir", "from-arguments"], environment);

            Assert.Equal("0.0.0.0", options.BindAddress);
            Assert.Equal(9001, options.WebSocketPort);
            Assert.Equal("from-arguments", options.DataDirectory);
            Assert.Equal("Debug", options.LogLevel);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void PostgresPasswordFile_FillsThePasswordIntoTheConnectionString()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ubiquitous-pg-{Guid.NewGuid():N}");
        File.WriteAllText(path, "s3cret\n");
        try
        {
            var options = ServerOptions.Load([], new Dictionary<string, string?>
            {
                ["UBIQUITOUS_POSTGRES_CONNECTION_STRING"] = "Host=db;Username=ubiquitous;Database=ubiquitous",
                ["UBIQUITOUS_POSTGRES_PASSWORD_FILE"] = path,
            });

            var builder = new Npgsql.NpgsqlConnectionStringBuilder(options.PostgresConnectionString);
            Assert.Equal("s3cret", builder.Password);
            Assert.Equal("db", builder.Host);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void PostgresPasswordFile_WithoutAConnectionString_StaysFileBacked()
    {
        var options = ServerOptions.Load([], new Dictionary<string, string?>
        {
            ["UBIQUITOUS_POSTGRES_PASSWORD_FILE"] = "/does/not/matter",
        });

        Assert.Null(options.PostgresConnectionString);
    }

    [Fact]
    public void PostgresPasswordFile_ThatIsMissing_IsRejected()
    {
        Assert.Throws<InvalidDataException>(() => ServerOptions.Load([], new Dictionary<string, string?>
        {
            ["UBIQUITOUS_POSTGRES_CONNECTION_STRING"] = "Host=db",
            ["UBIQUITOUS_POSTGRES_PASSWORD_FILE"] = Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}"),
        }));
    }

    [Fact]
    public void DotEnvBesideTheServer_IsRead_ButTheEnvironmentWins()
    {
        var directory = Directory.CreateTempSubdirectory("ubiquitous-dotenv-").FullName;
        File.WriteAllText(Path.Combine(directory, ".env"), """
            # comment
            UBIQUITOUS_DEVELOPMENT_ENTRY="true"
            export UBIQUITOUS_LOG_LEVEL=Debug
            UBIQUITOUS_WEBSOCKET_PORT=9002
            """);
        try
        {
            var options = ServerOptions.Load([], new Dictionary<string, string?>
            {
                ["UBIQUITOUS_WEBSOCKET_PORT"] = "9003",
            }, directory);

            Assert.True(options.DevelopmentEntry);
            Assert.Equal("Debug", options.LogLevel);
            Assert.Equal(9003, options.WebSocketPort);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void ServerJsonBesideTheServer_IsRead_UnlessAnotherIsNamed()
    {
        var directory = Directory.CreateTempSubdirectory("ubiquitous-server-json-").FullName;
        File.WriteAllText(Path.Combine(directory, "server.json"), "{ \"webSocketPort\": 9004 }");
        var other = Path.Combine(directory, "other.json");
        File.WriteAllText(other, "{ \"webSocketPort\": 9005 }");
        try
        {
            var empty = new Dictionary<string, string?>();
            Assert.Equal(9004, ServerOptions.Load([], empty, directory).WebSocketPort);
            Assert.Equal(9005, ServerOptions.Load(["--config", other], empty, directory).WebSocketPort);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void RepeatedArgument_TakesTheLastOne()
    {
        var options = ServerOptions.Load(
            ["--port", "8781", "--port", "9100"], new Dictionary<string, string?>());

        Assert.Equal(9100, options.WebSocketPort);
    }

    [Fact]
    public void InvalidEnvironmentPort_IsRejected()
    {
        var environment = new Dictionary<string, string?>
        {
            ["UBIQUITOUS_WEBSOCKET_PORT"] = "70000",
        };

        Assert.Throws<InvalidDataException>(() => ServerOptions.Load([], environment));
    }

    [Fact]
    public void FestivalOptions_LoadFromFileEnvironmentAndArguments()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ubiquitous-config-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, """
            {
              "festivalContentEnabled": false,
              "festivalStaticEntries": [288, 145]
            }
            """);

        try
        {
            var environment = new Dictionary<string, string?>
            {
                ["UBIQUITOUS_FESTIVAL_STATIC_ENTRIES"] = "288,146",
            };

            var options = ServerOptions.Load(
                ["--config", path, "--festival-content", "true", "--festival-static-entries", "288"], environment);

            Assert.True(options.FestivalContentEnabled);
            Assert.Equal([288u], options.FestivalStaticEntries);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Rates_LoadFromFileEnvironmentAndArguments()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ubiquitous-config-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, """
            {
              "xpRate": 1.5,
              "exhaustionLimit": 150,
              "playerDamageRate": 2,
              "creatureDamageRate": "0.5",
              "creatureHealthRate": 3
            }
            """);

        try
        {
            var environment = new Dictionary<string, string?>
            {
                ["UBIQUITOUS_CREATURE_DAMAGE_RATE"] = "0.75",
                ["UBIQUITOUS_CREATURE_HEALTH_RATE"] = "4",
            };

            var options = ServerOptions.Load(["--config", path, "--creature-health-rate", "1.25"], environment);

            Assert.Equal(new GameRates(
                Xp: 1.5, ExhaustionLimit: 150, PlayerDamage: 2, CreatureDamage: 0.75, CreatureHealth: 1.25),
                options.ResolvedRates);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Rates_DefaultToTheGameAsItPlays()
    {
        var options = ServerOptions.Load([], new Dictionary<string, string?>());

        Assert.Equal(GameRates.Normal, options.ResolvedRates);
        Assert.Equal(new GameRates(1.0, 100, 1.0, 1.0, 1.0), options.ResolvedRates);
    }

    [Theory]
    [InlineData("UBIQUITOUS_XP_RATE", "-1")]
    [InlineData("UBIQUITOUS_XP_RATE", "lots")]
    [InlineData("UBIQUITOUS_PLAYER_DAMAGE_RATE", "NaN")]
    [InlineData("UBIQUITOUS_CREATURE_HEALTH_RATE", "0")]
    [InlineData("UBIQUITOUS_EXHAUSTION_LIMIT", "0")]
    [InlineData("UBIQUITOUS_EXHAUSTION_LIMIT", "1.5")]
    public void InvalidRates_AreRejected(string variable, string value)
    {
        var environment = new Dictionary<string, string?> { [variable] = value };

        Assert.Throws<InvalidDataException>(() => ServerOptions.Load([], environment));
    }

    [Fact]
    public void FestivalOptions_DefaultToDisabledWithNoEntries()
    {
        var options = ServerOptions.Load([], new Dictionary<string, string?>());

        Assert.False(options.FestivalContentEnabled);
        Assert.Null(options.FestivalStaticEntries);
    }

    [Theory]
    [InlineData("maybe")]
    [InlineData("2")]
    public void InvalidFestivalFlag_IsRejected(string value)
    {
        var environment = new Dictionary<string, string?>
        {
            ["UBIQUITOUS_FESTIVAL_CONTENT_ENABLED"] = value,
        };

        Assert.Throws<InvalidDataException>(() => ServerOptions.Load([], environment));
    }

    [Theory]
    [InlineData("288,x")]
    [InlineData("99999999999")]
    public void InvalidFestivalEntries_AreRejected(string value)
    {
        var environment = new Dictionary<string, string?>
        {
            ["UBIQUITOUS_FESTIVAL_STATIC_ENTRIES"] = value,
        };

        Assert.Throws<InvalidDataException>(() => ServerOptions.Load([], environment));
    }

    [Fact]
    public void FilterFestiveSpawns_HidesOnlyTheHiddenEntries()
    {
        var spawns = new[]
        {
            new StaticObjectSpawnDefinition(1, 13, 288, 0, 0, 0, 0),
            new StaticObjectSpawnDefinition(2, 13, 52, 0, 0, 0, 0),
        };

        var shown = ServerContentLoader.FilterFestiveSpawns(spawns, new HashSet<uint> { 288 });

        Assert.Equal(52u, Assert.Single(shown).EntryId);
        Assert.Equal(2, ServerContentLoader.FilterFestiveSpawns(spawns, new HashSet<uint>()).Count);
    }

    [Fact]
    public void FilterFestiveCreatures_HidesEverySpawnOfAHiddenEntry()
    {
        var spawns = new[]
        {
            new CreatureSpawnDefinition(1, 13, 3012, 0, 0, 0, 0),
            new CreatureSpawnDefinition(2, 1, 3012, 0, 0, 0, 0),
            new CreatureSpawnDefinition(3, 13, 726, 0, 0, 0, 0),
        };

        Assert.Equal(726u, Assert.Single(ServerContentLoader.FilterFestiveCreatures(spawns, new HashSet<uint> { 3012 })).CreatureEntryId);
    }

    // Entries 10 and 11 are Halloween's (12), 20 Easter's (9), 30 an expansion's (3), 40 no festival's.
    private static readonly (uint Entry, uint Festival)[] Named = [(10, 12), (11, 12), (20, 9), (30, 3), (40, 0)];

    [Fact]
    public void OnlyTheFestivalsSwitchedOn_AreShown()
    {
        HashSet<uint> Hidden(string festivals) => [.. ServerContentLoader.HiddenFestiveEntries(
            FestivalSelection.Parse(festivals, "festivals"), null, Named, [])];

        Assert.Equal([10u, 11u, 20u], Hidden("none").Order());
        Assert.Equal([20u], Hidden("12").Order());
        Assert.Equal([10u, 11u], Hidden("9").Order());
        Assert.Empty(Hidden("9,12"));
        Assert.Empty(Hidden("all"));
    }

    [Fact]
    public void AnEntryListOrTheBuiltInLists_AreShownOnlyWhenEveryFestivalIs()
    {
        Assert.Equal([5u], ServerContentLoader.HiddenFestiveEntries(FestivalSelection.Parse("12", "f"), [5], Named, []));
        Assert.Empty(ServerContentLoader.HiddenFestiveEntries(FestivalSelection.All, [5], Named, []));
        Assert.Equal([7u], ServerContentLoader.HiddenFestiveEntries(FestivalSelection.Parse("12", "f"), null, [(40u, 0u)], [7]));
        Assert.Empty(ServerContentLoader.HiddenFestiveEntries(FestivalSelection.All, null, null, [7]));
    }

    [Theory]
    [InlineData(null, null, "none")]
    [InlineData("true", null, "all")]
    [InlineData("true", "12", "12")]
    [InlineData(null, " 9, 12 ", "9,12")]
    [InlineData(null, "ALL", "all")]
    [InlineData("true", "none", "none")]
    public void UbiquitousFestivals_NamesEachFestivalOn_AndWinsOverTheOlderSwitch(string? content, string? festivals, string shown)
    {
        var options = ServerOptions.Load([], new Dictionary<string, string?>
        {
            ["UBIQUITOUS_FESTIVAL_CONTENT_ENABLED"] = content,
            ["UBIQUITOUS_FESTIVALS"] = festivals,
        });

        Assert.Equal(shown, options.FestivalsShown.ToString());
    }

    [Theory]
    [InlineData("halloween")]
    [InlineData("12,x")]
    [InlineData("0")]
    public void UbiquitousFestivals_RefusesAnythingButIds(string festivals)
    {
        Assert.Throws<InvalidDataException>(() => ServerOptions.Load([], new Dictionary<string, string?> { ["UBIQUITOUS_FESTIVALS"] = festivals }));
    }

    [Fact]
    public void UbiquitousFestivals_IsReadFromTheCommandLine()
    {
        Assert.Equal("7,12", ServerOptions.Load(["--festivals", "12,7"], new Dictionary<string, string?>()).FestivalsShown.ToString());
    }

    [Fact]
    public void ADeployedServerCanBeToldItMustHaveImportedData()
    {
        Assert.False(ServerOptions.Load([], new Dictionary<string, string?>()).RequireDataPackage);
        Assert.True(ServerOptions.Load([], new Dictionary<string, string?>
        {
            ["UBIQUITOUS_REQUIRE_DATA_PACKAGE"] = "true",
        }).RequireDataPackage);
    }

    [Fact]
    public async Task WithNoImportedDataAServerThatRequiresItStopsBeforeServing()
    {
        var empty = Directory.CreateTempSubdirectory("ubiquitous-no-data-");
        try
        {
            var exit = await Ubiquitous.Server.Program.Main(
                ["--data-dir", empty.FullName, "--require-data-package", "true", "--log-level", "None"]);
            Assert.Equal(1, exit);
        }
        finally
        {
            empty.Delete(recursive: true);
        }
    }

    [Fact]
    public void TurningTheFestivalOff_NeedsNothingElseSaid()
    {
        var off = ServerOptions.Load(["--festival-content", "false"], new Dictionary<string, string?>());

        Assert.False(off.FestivalContentEnabled);
        Assert.Null(off.FestivalStaticEntries);
        Assert.Null(off.FestivalCreatureEntries);

        Assert.NotEmpty(FestivalContent.StaticObjectEntries);
        Assert.NotEmpty(FestivalContent.CreatureEntries);

        Assert.True(FestivalContent.StaticObjectEntries.Count > 40,
            "the scenery list should cover the event, not one prop");

        Assert.Contains(3014u, FestivalContent.CreatureEntries);
        Assert.Contains(2802u, FestivalContent.CreatureEntries);
        Assert.True(FestivalContent.CreatureEntries.Count > 15,
            "the creature list should cover both events, not one of them");

        Assert.False(FestivalIds.IsSeasonal(FestivalIds.Expansion1));
        Assert.True(FestivalIds.IsSeasonal(FestivalIds.WinterSolstice));
        Assert.True(FestivalIds.IsSeasonal(FestivalIds.Anniversary));

        var scenery = new[] { new StaticObjectSpawnDefinition(1, 13, FestivalContent.StaticObjectEntries[0], 0, 0, 0, 0) };
        var creatures = new[] { new CreatureSpawnDefinition(1, 13, FestivalContent.CreatureEntries[0], 0, 0, 0, 0) };

        Assert.Empty(ServerContentLoader.FilterFestiveSpawns(scenery, ServerContentLoader.HiddenFestiveEntries(
            off.FestivalsShown, null, null, FestivalContent.StaticObjectEntries)));
        Assert.Empty(ServerContentLoader.FilterFestiveCreatures(creatures, ServerContentLoader.HiddenFestiveEntries(
            off.FestivalsShown, null, null, FestivalContent.CreatureEntries)));
    }

    [Fact]
    public void FestivalCreatureEntries_AreReadFromTheCommandLineAndTheEnvironment()
    {
        var fromArgs = ServerOptions.Load(["--festival-creature-entries", "3012,2781"], new Dictionary<string, string?>());
        Assert.Equal([3012u, 2781u], fromArgs.FestivalCreatureEntries);

        var fromEnvironment = ServerOptions.Load([], new Dictionary<string, string?>
        {
            ["UBIQUITOUS_FESTIVAL_CREATURE_ENTRIES"] = "3012",
        });
        Assert.Equal([3012u], fromEnvironment.FestivalCreatureEntries);
    }

    [Fact]
    public void DevelopmentEntry_IsOffUnlessExplicitlyEnabled()
    {
        Assert.False(ServerOptions.Load([], new Dictionary<string, string?>()).DevelopmentEntry);
        Assert.True(ServerOptions.Load([], new Dictionary<string, string?>
        {
            ["UBIQUITOUS_DEVELOPMENT_ENTRY"] = "true",
        }).DevelopmentEntry);
    }

    [Fact]
    public void StateDirectory_DefaultsToTheDataDirectory()
    {
        var options = ServerOptions.Load(["--data-dir", "package"], new Dictionary<string, string?>());

        Assert.Equal("package", options.ResolvedStateDirectory);
    }

    [Fact]
    public void StateDirectory_IsReadFromTheEnvironmentAndOverriddenByTheArgument()
    {
        var environment = new Dictionary<string, string?> { ["UBIQUITOUS_STATE_DIRECTORY"] = "from-environment" };

        Assert.Equal("from-environment", ServerOptions.Load([], environment).ResolvedStateDirectory);
        Assert.Equal("from-arguments", ServerOptions.Load(["--state-dir", "from-arguments"], environment).ResolvedStateDirectory);
    }

    [Fact]
    public void GatewayLimits_HaveDefaultsAndReadFromTheEnvironmentAndArguments()
    {
        var defaults = ServerOptions.Load([], new Dictionary<string, string?>());
        Assert.Equal(500, defaults.MaxConnections);
        Assert.Equal(30, defaults.MaxMessagesPerSecond);
        Assert.Null(defaults.AllowedOrigins);

        var environment = new Dictionary<string, string?>
        {
            ["UBIQUITOUS_MAX_CONNECTIONS"] = "40",
            ["UBIQUITOUS_ALLOWED_ORIGINS"] = "https://a.example, https://b.example",
        };
        var loaded = ServerOptions.Load(["--max-messages-per-second", "12"], environment);
        Assert.Equal(40, loaded.MaxConnections);
        Assert.Equal(12, loaded.MaxMessagesPerSecond);
        Assert.Equal(["https://a.example", "https://b.example"], loaded.AllowedOrigins);
    }

    [Fact]
    public void GatewayLimits_RefuseANonPositiveNumber()
    {
        Assert.Throws<InvalidDataException>(() =>
            ServerOptions.Load([], new Dictionary<string, string?> { ["UBIQUITOUS_MAX_CONNECTIONS"] = "0" }));
    }

    [Fact]
    public void ConfigPath_IsReadFromTheEnvironmentWhenNoFlagIsGiven()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ubiquitous-config-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, """
            {
              "webSocketPort": 9002
            }
            """);

        try
        {
            var environment = new Dictionary<string, string?> { ["UBIQUITOUS_CONFIG"] = path };
            Assert.Equal(9002, ServerOptions.Load([], environment).WebSocketPort);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void ConfigFlag_WinsOverTheEnvironmentConfigPath()
    {
        var fromEnvironment = Path.Combine(Path.GetTempPath(), $"ubiquitous-config-{Guid.NewGuid():N}.json");
        var fromArguments = Path.Combine(Path.GetTempPath(), $"ubiquitous-config-{Guid.NewGuid():N}.json");
        File.WriteAllText(fromEnvironment, """{ "webSocketPort": 9003 }""");
        File.WriteAllText(fromArguments, """{ "webSocketPort": 9004 }""");

        try
        {
            var environment = new Dictionary<string, string?> { ["UBIQUITOUS_CONFIG"] = fromEnvironment };
            var options = ServerOptions.Load(["--config", fromArguments], environment);
            Assert.Equal(9004, options.WebSocketPort);
        }
        finally
        {
            File.Delete(fromEnvironment);
            File.Delete(fromArguments);
        }
    }

    [Fact]
    public void ConfigFile_AllowsCommentsAndModuleSettings()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ubiquitous-config-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, """
            {
              // Bots and seasonal content live beside the other settings.
              "festivalContentEnabled": false,
              "modules": {
                "playerbots": {
                  "enabled": true,
                  "randomBotCount": 3
                }
              }
            }
            """);

        try
        {
            var options = ServerOptions.Load(["--config", path], new Dictionary<string, string?>());
            Assert.False(options.FestivalContentEnabled);
            Assert.Equal("true", options.ModuleSettings("playerbots")["enabled"]);
            Assert.Equal("3", options.ModuleSettings("playerbots")["randombotcount"]);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void MendelIsClosedOn114UnlessTheHostOpensIt()
    {
        var empty = Directory.CreateTempSubdirectory("ubiquitous-options-");
        try
        {
            var unset = ServerOptions.Load([], new Dictionary<string, string?>(), empty.FullName);
            var leftBlank = ServerOptions.Load([], new Dictionary<string, string?> { ["UBIQUITOUS_DISABLED_RACES"] = "" }, empty.FullName);
            var opened = ServerOptions.Load([], new Dictionary<string, string?> { ["UBIQUITOUS_DISABLED_RACES"] = "none" }, empty.FullName);

            Assert.Equal([PlayerRaceIds.Mendel], unset.DisabledRacesFor(DataManifest.TargetGameVersion));
            Assert.Equal([PlayerRaceIds.Mendel], leftBlank.DisabledRacesFor(DataManifest.TargetGameVersion));
            Assert.Empty(opened.DisabledRacesFor(DataManifest.TargetGameVersion));
            Assert.Empty(unset.DisabledRacesFor("4.2.21"));
            Assert.Empty(unset.DisabledRacesFor("2.2.0"));
            Assert.Equal([PlayerRaceIds.Mendel], unset.DisabledRacesFor("1.1.5"));
            Assert.Equal([PlayerRaceIds.Mendel], unset.DisabledRacesFor("unknown"));
            Assert.Equal(LevelingService.SeenMaxLevel,
                new DataManifest("test", DataManifest.UnknownGameVersion, "hash", DateTimeOffset.UnixEpoch, [], LevelCap: 99)
                    .PlayerLevelCap(LevelingService.SeenMaxLevel));
            Assert.Equal(75,
                new DataManifest("test", "4.2.21", "hash", DateTimeOffset.UnixEpoch, [], LevelCap: 75)
                    .PlayerLevelCap(LevelingService.SeenMaxLevel));
            Assert.Equal([PlayerRaceIds.Mendel], unset.DisabledRacesFor(null));
        }
        finally
        {
            empty.Delete(recursive: true);
        }
    }

    [Fact]
    public void TheEnvFileCanLiveElsewhereAndRealVariablesStillWinOverIt()
    {
        var folder = Directory.CreateTempSubdirectory("ubiquitous-options-");
        try
        {
            var envFile = Path.Combine(folder.FullName, "host.env");
            File.WriteAllText(envFile, "UBIQUITOUS_XP_RATE=2\nUBIQUITOUS_DATA_DIRECTORY=/somewhere-else\n");

            var options = ServerOptions.Load([], new Dictionary<string, string?>
            {
                ["UBIQUITOUS_ENV_FILE"] = envFile,
                ["UBIQUITOUS_DATA_DIRECTORY"] = "/data/generated",
            }, folder.FullName);

            Assert.Equal(2.0, options.ResolvedRates.Xp);
            Assert.Equal("/data/generated", options.DataDirectory);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }
}
