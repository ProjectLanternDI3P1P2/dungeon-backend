using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using Dungeon.Application.Features.DungeonRunUseCase.GetDungeonRunById;
using Dungeon.Application.Features.DungeonRunUseCase.GetDungeonRunHeroes;
using Dungeon.Application.Models;
using Dungeon.Contracts.V1;
using Dungeon.Domain.Entities;
using Dungeon.Domain.Enums;
using Dungeon.Domain.Mobs;
using Dungeon.Domain.ValueObjects;
using Dungeon.Infrastructure;
using Dungeon.Infrastructure.Persistence;
using Dungeon.Test.TestSupport;
using FluentAssertions;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using Grpc.Net.Client;
using Leaderboard.Contracts.Collection.V1;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Progression.Combat.V1;
using RabbitMQ.Client;
using CombatOutcome = Dungeon.Contracts.V1.CombatOutcome;
using HeroFinalState = Dungeon.Contracts.V1.HeroFinalState;

namespace Dungeon.Test.Integration.Dungeons;

/// <summary>Player starts the run of a game session through the internal gRPC contract.</summary>
public sealed class DungeonRunGrpcServiceIntegrationTests : IAsyncLifetime
{
    private TestDatabase? database;
    private DungeonWebApplicationFactory? factory;
    private GrpcChannel? channel;
    private DungeonRunService.DungeonRunServiceClient? client;

    public async ValueTask InitializeAsync()
    {
        database = await TestDatabase.CreateAsync($"dungeon_test_run_grpc_{Guid.NewGuid():N}");
        factory = new DungeonWebApplicationFactory(database.ConnectionString);
        TestServer server = factory.Server;
        channel = GrpcChannel.ForAddress(
            "http://localhost",
            new GrpcChannelOptions { HttpHandler = server.CreateHandler() }
        );
        client = new DungeonRunService.DungeonRunServiceClient(channel);
    }

    [Fact]
    public async Task CreateDungeonRun_NewSession_StartsARunReadableThroughRest()
    {
        // Arrange
        CreateDungeonRunRequest request = Request(Guid.NewGuid(), Guid.NewGuid());

        // Act
        CreateDungeonRunResponse response = await Client.CreateDungeonRunAsync(
            request,
            cancellationToken: TestContext.Current.CancellationToken
        );
        HttpResponseMessage rest = await factory!
            .CreateClient()
            .GetAsync(
                $"/api/v1/dungeon-runs/{response.RunId}",
                TestContext.Current.CancellationToken
            );
        var run = await rest.Content.ReadFromJsonAsync<GetDungeonRunByIdResult>(
            TestContext.Current.CancellationToken
        );

        // Assert
        response.RunId.Should().Be(request.CommandId);
        response.Seed.Should().HaveLength(13);
        rest.StatusCode.Should().Be(HttpStatusCode.OK);
        run!.GameSessionId.Should().Be(Guid.Parse(request.GameSessionId));
        run.Seed.Should().Be(response.Seed);
        response.DungeonLevel.Should().Be(1);
        run.DungeonLevel.Should().Be(1);
        run.Status.Should().Be("active");

        await using var scope = factory.Services.CreateAsyncScope();
        // Every gRPC party names its players: the start is published for Leaderboard.
        var db = scope.ServiceProvider.GetRequiredService<DungeonDbContext>();
        (await db.OutboxMessages.AnyAsync(TestContext.Current.CancellationToken)).Should().BeTrue();
    }

    [Fact]
    public async Task CreateDungeonRun_Party_ExposesEachHeroAppearanceThroughRest()
    {
        // Arrange: one hero customized in Player's editor, one Player cannot describe.
        Guid customized = Guid.NewGuid();
        Guid unknown = Guid.NewGuid();
        HeroAppearance chosen = new(5, "dap1", 9, "mage");
        factory!.Services.GetRequiredService<FakeHeroAppearanceClient>().Choose(customized, chosen);
        string creator = Guid.NewGuid().ToString();
        CreateDungeonRunRequest request = new()
        {
            CommandId = Guid.NewGuid().ToString(),
            GameSessionId = Guid.NewGuid().ToString(),
            RequestedByPlayerId = creator,
            CreatorPlayerId = creator,
            Participants =
            {
                new DungeonRunParticipant { HeroId = customized.ToString(), PlayerId = creator },
                new DungeonRunParticipant
                {
                    HeroId = unknown.ToString(),
                    PlayerId = Guid.NewGuid().ToString(),
                },
            },
        };

        // Act
        CreateDungeonRunResponse response = await Client.CreateDungeonRunAsync(
            request,
            cancellationToken: TestContext.Current.CancellationToken
        );
        var heroes = await factory
            .CreateClient()
            .GetFromJsonAsync<GetDungeonRunHeroesResult>(
                $"/api/v1/dungeon-runs/{response.RunId}/heroes",
                TestContext.Current.CancellationToken
            );

        // Assert
        heroes!.RunId.Should().Be(Guid.Parse(response.RunId));
        // Read back from PostgreSQL, where the participants have no order of their own:
        // the endpoint sorts them by hero id.
        RunHeroResult[] expected =
        [
            new(customized, chosen, false),
            new(unknown, HeroAppearance.Default, true),
        ];
        heroes.Heroes.Should().Equal(expected.OrderBy(hero => hero.HeroId));
    }

    [Fact]
    public async Task CreateDungeonRun_SessionStartedAgainUnderAnotherCommand_ReturnsItsFirstRun()
    {
        // Arrange
        Guid sessionId = Guid.NewGuid();
        var request = Request(Guid.NewGuid(), sessionId);
        request.DungeonLevel = 5;
        CreateDungeonRunResponse first = await Client.CreateDungeonRunAsync(
            request,
            cancellationToken: TestContext.Current.CancellationToken
        );

        // Act
        CreateDungeonRunResponse retried = await Client.CreateDungeonRunAsync(
            Request(Guid.NewGuid(), sessionId),
            cancellationToken: TestContext.Current.CancellationToken
        );

        // Assert
        retried.RunId.Should().Be(first.RunId);
        retried.Seed.Should().Be(first.Seed);
        first.DungeonLevel.Should().Be(5);
        retried.DungeonLevel.Should().Be(5);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task CreateDungeonRun_ExplicitNonPositiveLevel_IsAnInvalidArgument(int level)
    {
        var request = Request(Guid.NewGuid(), Guid.NewGuid());
        request.DungeonLevel = level;
        Func<Task> act = async () =>
            await Client.CreateDungeonRunAsync(
                request,
                cancellationToken: TestContext.Current.CancellationToken
            );

        (await act.Should().ThrowAsync<RpcException>())
            .Which.StatusCode.Should()
            .Be(StatusCode.InvalidArgument);
    }

    [Fact]
    public async Task ReportCombatResult_FourBossVictories_PersistEachCombatAndEndTheRunOnce()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        var request = Request(Guid.NewGuid(), Guid.NewGuid());
        request.Seed = DungeonTestData.ReferenceSeed.ToString();
        request.DungeonLevel = 5;
        request.Participants[0].PlayerId = Guid.NewGuid().ToString();
        request.Participants.Add(
            new DungeonRunParticipant
            {
                HeroId = Guid.NewGuid().ToString(),
                PlayerId = Guid.NewGuid().ToString(),
            }
        );
        CreateDungeonRunResponse created = await Client.CreateDungeonRunAsync(
            request,
            cancellationToken: token
        );
        var combat = new DungeonCombatService.DungeonCombatServiceClient(channel!);
        var dungeon = DungeonTestData.Generate(DungeonTestData.ReferenceSeed);

        for (int floor = 1; floor <= 4; floor++)
        {
            await using var scope = factory!.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<DungeonDbContext>();
            var run = await db.DungeonRuns.SingleAsync(token);
            RunEncounter boss = OpenNextBoss(run, dungeon);
            var combatId = Guid.NewGuid();
            run.MarkEncounterCombatStarted(boss.Id, combatId);
            await db.SaveChangesAsync(token);
            var report = new ReportCombatResultRequest
            {
                RunId = created.RunId,
                EncounterId = boss.Id.ToString(),
                CommandId = combatId.ToString(),
                CombatId = combatId.ToString(),
                Outcome = CombatOutcome.Won,
                EndedAt = Timestamp.FromDateTimeOffset(run.StartedAt.AddMinutes(floor)),
                Heroes =
                {
                    new HeroFinalState { HeroId = request.Participants[0].HeroId, CurrentHp = 20 },
                    new HeroFinalState
                    {
                        HeroId = request.Participants[1].HeroId,
                        KnockedOut = true,
                    },
                },
            };
            var result = await combat.ReportCombatResultAsync(report, cancellationToken: token);
            result.RunStatus.Should().Be(floor < 4 ? "active" : "won");
            report.CommandId = Guid.NewGuid().ToString();
            await combat.ReportCombatResultAsync(report, cancellationToken: token);

            var messages = await db.OutboxMessages.AsNoTracking().ToListAsync(token);
            var victories = messages
                .Where(message => message.RoutingKey == "dungeon.combat-resolved.v1")
                .Select(message => CombatResolved.Parser.ParseFrom(message.Body))
                .ToList();
            victories.Should().HaveCount(floor);
            var victory = victories.Single(item => item.CombatId == report.CombatId);
            victory.Floor.Should().Be(floor);
            victory.DungeonLevel.Should().Be(5);
            victory.Won.Should().BeTrue();
            victory.OccurredAt.Should().Be(report.EndedAt);
            victory
                .Participants.Select(hero => (hero.HeroId, hero.PlayerId))
                .Should()
                .BeEquivalentTo(request.Participants.Select(hero => (hero.HeroId, hero.PlayerId)));
            var terminal = messages
                .Where(message => message.RoutingKey == "dungeon.dungeon-run-ended.v1")
                .ToList();
            terminal.Should().HaveCount(floor == 4 ? 1 : 0);
            if (floor == 4)
            {
                var envelope = GameEventEnvelope.Parser.ParseFrom(terminal.Single().Body);
                envelope.OccurredAt.Should().Be(report.EndedAt);
                envelope.DungeonRunEnded.Outcome.Should().Be(RunOutcome.Won);
                envelope.DungeonRunEnded.FinalFloorNumber.Should().Be(4);
                envelope
                    .DungeonRunEnded.Participants.Should()
                    .ContainSingle(hero => hero.HeroId == request.Participants[0].HeroId);
                var finished = await db.DungeonRuns.AsNoTracking().SingleAsync(token);
                finished
                    .Participants.Single(hero =>
                        hero.HeroId == Guid.Parse(request.Participants[1].HeroId)
                    )
                    .CurrentHp.Should()
                    .Be(0);
            }
        }
    }

    private static RunEncounter OpenNextBoss(DungeonRun run, GeneratedDungeon dungeon)
    {
        // Skip incidental fights on the way to each boss. The boss itself runs in Combat mode.
        var floor = dungeon.Floors[run.CurrentFloor];
        if (run.IsFloorBossDefeated)
        {
            Position gate = DungeonTestData.PositionsOf(floor, CellType.Gate).Single();
            DungeonTestData.WalkTo(run, dungeon, gate.Step(Direction.South));
            run.MoveHero(Direction.North, dungeon, MobRules.Default);
            floor = dungeon.Floors[run.CurrentFloor];
        }
        Position boss = floor.Elements.Single(element => element.Type == ElementType.Boss).Position;
        List<Direction> steps = DungeonTestData.FindPath(floor, run.HeroPosition, boss)!;
        foreach (var direction in steps.SkipLast(1))
            run.MoveHero(direction, dungeon, MobRules.Default);
        run.MoveHero(
            steps[^1],
            dungeon,
            MobRules.Default,
            new EncounterRules(EncounterMode.Combat, 1, 6)
        );
        return run.OpenEncounter!;
    }

    [Fact]
    public async Task CreateDungeonRun_CommandReusedForAnotherSession_IsAlreadyExists()
    {
        // Arrange
        Guid commandId = Guid.NewGuid();
        await Client.CreateDungeonRunAsync(
            Request(commandId, Guid.NewGuid()),
            cancellationToken: TestContext.Current.CancellationToken
        );

        // Act
        Func<Task> act = async () =>
            await Client.CreateDungeonRunAsync(
                Request(commandId, Guid.NewGuid()),
                cancellationToken: TestContext.Current.CancellationToken
            );

        // Assert
        (await act.Should().ThrowAsync<RpcException>())
            .Which.StatusCode.Should()
            .Be(StatusCode.AlreadyExists);
    }

    [Fact]
    public async Task CreateDungeonRun_InvalidSeed_IsAnInvalidArgument()
    {
        // Arrange
        CreateDungeonRunRequest request = Request(Guid.NewGuid(), Guid.NewGuid());
        request.Seed = "not a seed";

        // Act
        Func<Task> act = async () =>
            await Client.CreateDungeonRunAsync(
                request,
                cancellationToken: TestContext.Current.CancellationToken
            );

        // Assert
        (await act.Should().ThrowAsync<RpcException>())
            .Which.StatusCode.Should()
            .Be(StatusCode.InvalidArgument);
    }

    [Fact]
    public async Task CreateDungeonRun_ConcurrentCommandsForOneSession_StoreOneCollectionEvent()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        Guid sessionId = Guid.NewGuid();
        CreateDungeonRunRequest request = Request(Guid.NewGuid(), sessionId);
        request.Participants[0].PlayerId = Guid.NewGuid().ToString();
        request.Participants.Add(
            new DungeonRunParticipant
            {
                HeroId = Guid.NewGuid().ToString(),
                PlayerId = Guid.NewGuid().ToString(),
            }
        );
        CreateDungeonRunRequest retry = request.Clone();
        retry.CommandId = Guid.NewGuid().ToString();

        CreateDungeonRunResponse[] results = await Task.WhenAll(
            Client
                .CreateDungeonRunAsync(request, cancellationToken: cancellationToken)
                .ResponseAsync,
            Client.CreateDungeonRunAsync(retry, cancellationToken: cancellationToken).ResponseAsync
        );
        results[1].RunId.Should().Be(results[0].RunId);

        await using var scope = factory!.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<DungeonDbContext>();
        var run = await db.DungeonRuns.SingleAsync(cancellationToken);
        var message = await db.OutboxMessages.SingleAsync(cancellationToken);
        var envelope = GameEventEnvelope.Parser.ParseFrom(message.Body);
        GameEventContract.Validate(envelope).Should().BeEmpty();
        message.RoutingKey.Should().Be("dungeon.dungeon-run-started.v1");
        envelope.MessageId.Should().Be(message.MessageId.ToString());
        envelope.TransactionId.Should().Be(run.Id.ToString());
        envelope.CausationId.Should().Be(run.Id.ToString());
        envelope.CorrelationId.Should().Be(sessionId.ToString());
        envelope
            .OccurredAt.ToDateTimeOffset()
            .Should()
            .BeCloseTo(run.StartedAt, TimeSpan.FromMicroseconds(1));
        envelope.DungeonRunStarted.DungeonId.Should().Be(run.Id.ToString());
        envelope.DungeonRunStarted.GameSessionId.Should().Be(sessionId.ToString());
        envelope.DungeonRunStarted.InitialFloorNumber.Should().Be(1);
        envelope
            .DungeonRunStarted.Participants.Select(actor => (actor.HeroId, actor.PlayerId))
            .Should()
            .BeEquivalentTo(
                request.Participants.Select(participant =>
                    (participant.HeroId, participant.PlayerId)
                )
            );
    }

    private async Task RecordBossVictoryAsync(CancellationToken token)
    {
        Guid hero = Guid.NewGuid();
        var dungeon = DungeonTestData.Generate(DungeonTestData.ReferenceSeed);
        var run = DungeonRun.Start(
            Guid.NewGuid(),
            Guid.NewGuid(),
            dungeon,
            DateTimeOffset.UtcNow,
            [new PartyMember(Guid.NewGuid(), hero)]
        );
        var encounter = OpenNextBoss(run, dungeon);
        await using var scope = factory!.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<DungeonDbContext>();
        db.DungeonRuns.Add(run);
        await db.SaveChangesAsync(token);

        var combat = new DungeonCombatService.DungeonCombatServiceClient(channel!);
        var result = new ReportCombatResultRequest
        {
            RunId = run.Id.ToString(),
            EncounterId = encounter.Id.ToString(),
            CommandId = Guid.NewGuid().ToString(),
            CombatId = Guid.NewGuid().ToString(),
            Outcome = CombatOutcome.Won,
            Heroes =
            {
                new HeroFinalState { HeroId = hero.ToString(), CurrentHp = 30 },
            },
        };
        await combat.ReportCombatResultAsync(result, cancellationToken: token);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OutboxWorker_WhenRouteIsMissing_RetriesTheSameProtobufMessage(bool combat)
    {
        string? uri = Environment.GetEnvironmentVariable("DUNGEON_TEST_RABBITMQ_URI");
        Assert.SkipWhen(
            string.IsNullOrEmpty(uri),
            "DUNGEON_TEST_RABBITMQ_URI is required for the broker test."
        );
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(
            TestContext.Current.CancellationToken
        );
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        CancellationToken cancellationToken = timeout.Token;
        var broker = new ConnectionFactory { Uri = new Uri(uri!) };
        string exchange = $"dungeon.test.{Guid.NewGuid():N}";
        await using IConnection connection = await broker.CreateConnectionAsync(cancellationToken);
        await using IChannel channel = await connection.CreateChannelAsync(
            cancellationToken: cancellationToken
        );

        if (combat)
        {
            await RecordBossVictoryAsync(cancellationToken);
        }
        else
        {
            var request = Request(Guid.NewGuid(), Guid.NewGuid());
            request.Participants[0].PlayerId = Guid.NewGuid().ToString();
            await Client.CreateDungeonRunAsync(request, cancellationToken: cancellationToken);
        }

        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = database!.ConnectionString,
                ["RabbitMq:Enabled"] = "true",
                [combat ? "RabbitMq:ProgressionExchangeName" : "RabbitMq:ExchangeName"] = exchange,
                ["RabbitMq:HostName"] = broker.HostName,
                ["RabbitMq:Port"] = broker.Port.ToString(CultureInfo.InvariantCulture),
                ["RabbitMq:VirtualHost"] = broker.VirtualHost,
                ["RabbitMq:UserName"] = broker.UserName,
                ["RabbitMq:Password"] = broker.Password,
            }
        );
        builder.Services.AddInfrastructureServices(builder.Configuration);
        using IHost workerHost = builder.Build();
        try
        {
            await workerHost.StartAsync(cancellationToken);
            await using var scope = workerHost.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<DungeonDbContext>();
            OutboxMessage pending = await WaitForOutboxAsync(
                db,
                message => message.Attempts > 0,
                cancellationToken
            );
            pending.PublishedAt.Should().BeNull();
            pending
                .RoutingKey.Should()
                .Be(combat ? "dungeon.combat-resolved.v1" : "dungeon.dungeon-run-started.v1");

            QueueDeclareOk queue = await channel.QueueDeclareAsync(
                cancellationToken: cancellationToken
            );
            await channel.QueueBindAsync(
                queue.QueueName,
                exchange,
                pending.RoutingKey,
                cancellationToken: cancellationToken
            );
            OutboxMessage published = await WaitForOutboxAsync(
                db,
                message => message.PublishedAt.HasValue,
                cancellationToken
            );
            published.Attempts.Should().BeGreaterThan(pending.Attempts);

            BasicGetResult? receipt = await channel.BasicGetAsync(
                queue.QueueName,
                autoAck: true,
                cancellationToken
            );
            receipt.Should().NotBeNull();
            receipt!.Exchange.Should().Be(exchange);
            receipt.BasicProperties.MessageId.Should().Be(pending.MessageId.ToString());
            receipt.BasicProperties.Persistent.Should().BeTrue();
            receipt.BasicProperties.ContentType.Should().Be("application/x-protobuf");
            receipt.Body.ToArray().Should().Equal(pending.Body);
        }
        finally
        {
            await workerHost.StopAsync(TestContext.Current.CancellationToken);
            await channel.ExchangeDeleteAsync(
                exchange,
                cancellationToken: TestContext.Current.CancellationToken
            );
        }
    }

    private static async Task<OutboxMessage> WaitForOutboxAsync(
        DungeonDbContext db,
        Func<OutboxMessage, bool> condition,
        CancellationToken cancellationToken
    )
    {
        while (true)
        {
            var message = await db.OutboxMessages.AsNoTracking().SingleAsync(cancellationToken);
            if (condition(message))
                return message;

            await Task.Delay(TimeSpan.FromMilliseconds(100), cancellationToken);
        }
    }

    private DungeonRunService.DungeonRunServiceClient Client =>
        client ?? throw new InvalidOperationException("Fixture not initialized.");

    [Fact]
    public async Task CreateDungeonRun_MultiplayerParty_StoresTheRosterAndReturnsTheSnapshot()
    {
        // Arrange (AC-1.1)
        Guid[] party = [Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()];
        CreateDungeonRunRequest request = Request(Guid.NewGuid(), Guid.NewGuid(), party);

        // Act
        CreateDungeonRunResponse response = await Client.CreateDungeonRunAsync(
            request,
            cancellationToken: TestContext.Current.CancellationToken
        );
        var run = await factory!
            .CreateClient()
            .GetFromJsonAsync<GetDungeonRunByIdResult>(
                $"/api/v1/dungeon-runs/{response.RunId}",
                TestContext.Current.CancellationToken
            );

        // Assert
        response.Snapshot.RunId.Should().Be(response.RunId);
        response.Snapshot.GameSessionId.Should().Be(request.GameSessionId);
        response.Snapshot.Status.Should().Be("active");
        response.Snapshot.HeroIds.Should().Equal(party.Select(hero => hero.ToString()));
        run!.HeroIds.Should().Equal(party);
    }

    [Fact]
    public async Task CreateDungeonRun_HeroAlreadyInAnActiveRun_IsAFailedPrecondition()
    {
        // Arrange (AC-1.5)
        Guid sharedHero = Guid.NewGuid();
        await Client.CreateDungeonRunAsync(
            Request(Guid.NewGuid(), Guid.NewGuid(), [sharedHero, Guid.NewGuid()]),
            cancellationToken: TestContext.Current.CancellationToken
        );

        // Act
        Func<Task> act = async () =>
            await Client.CreateDungeonRunAsync(
                Request(Guid.NewGuid(), Guid.NewGuid(), [Guid.NewGuid(), sharedHero]),
                cancellationToken: TestContext.Current.CancellationToken
            );

        // Assert
        RpcException exception = (await act.Should().ThrowAsync<RpcException>()).Which;
        exception.StatusCode.Should().Be(StatusCode.FailedPrecondition);
        exception.Status.Detail.Should().Contain(sharedHero.ToString());
    }

    [Fact]
    public async Task LeaveThenAbandon_StoresOneOriginalPartyAndOneTerminalPartyAcrossRetries()
    {
        var token = TestContext.Current.CancellationToken;
        var start = Request(
            Guid.NewGuid(),
            Guid.NewGuid(),
            [Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()]
        );
        start.Participants[0].PlayerId = start.CreatorPlayerId;
        var created = await Client.CreateDungeonRunAsync(start, cancellationToken: token);
        var leave = new LeaveDungeonRunRequest
        {
            GameSessionId = start.GameSessionId,
            RunId = created.RunId,
            PlayerId = start.Participants[2].PlayerId,
        };
        var abandon = new AbandonDungeonRunRequest
        {
            GameSessionId = start.GameSessionId,
            RunId = created.RunId,
        };

        await Client.LeaveDungeonRunAsync(leave, cancellationToken: token);
        await Client.CreateDungeonRunAsync(start, cancellationToken: token);
        await Client.AbandonDungeonRunAsync(abandon, cancellationToken: token);
        await Client.AbandonDungeonRunAsync(abandon, cancellationToken: token);

        await using var scope = factory!.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<DungeonDbContext>();
        var run = await db.DungeonRuns.SingleAsync(token);
        run.HeroIds.Should().HaveCount(3);
        run.Participants.Should().HaveCount(2);
        var messages = await db.OutboxMessages.ToListAsync(token);
        messages.Should().HaveCount(2);
        var events = messages.Select(m => GameEventEnvelope.Parser.ParseFrom(m.Body)).ToList();
        events.Select(e => e.MessageId).Should().OnlyHaveUniqueItems();
        foreach (var fact in events)
        {
            GameEventContract.Validate(fact).Should().BeEmpty();
            fact.TransactionId.Should().Be(created.RunId);
            fact.CorrelationId.Should().Be(start.GameSessionId);
        }

        var opened = events.Single(e => e.DungeonRunStarted is not null);
        opened
            .OccurredAt.ToDateTimeOffset()
            .Should()
            .BeCloseTo(run.StartedAt, TimeSpan.FromMicroseconds(1));
        opened
            .DungeonRunStarted.Participants.Select(p => (p.HeroId, p.PlayerId))
            .Should()
            .BeEquivalentTo(start.Participants.Select(p => (p.HeroId, p.PlayerId)));
        var closed = events.Single(e => e.DungeonRunEnded is not null);
        closed.DungeonRunEnded.Outcome.Should().Be(RunOutcome.Abandoned);
        closed
            .DungeonRunEnded.Participants.Select(p => (p.HeroId, p.PlayerId))
            .Should()
            .BeEquivalentTo(start.Participants.Take(2).Select(p => (p.HeroId, p.PlayerId)));
    }

    [Fact]
    public async Task AbandonDungeonRun_Replayed_EndsTheRunOnceAndFreesTheHero()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        Guid heroId = Guid.NewGuid();
        CreateDungeonRunRequest start = Request(Guid.NewGuid(), Guid.NewGuid(), [heroId]);
        CreateDungeonRunResponse run = await Client.CreateDungeonRunAsync(
            start,
            cancellationToken: token
        );
        AbandonDungeonRunRequest abandon = new()
        {
            GameSessionId = start.GameSessionId,
            RunId = run.RunId,
        };

        (await Client.AbandonDungeonRunAsync(abandon, cancellationToken: token))
            .Abandoned.Should()
            .BeTrue();
        (await Client.AbandonDungeonRunAsync(abandon, cancellationToken: token))
            .Abandoned.Should()
            .BeTrue();
        CreateDungeonRunResponse next = await Client.CreateDungeonRunAsync(
            Request(Guid.NewGuid(), Guid.NewGuid(), [heroId]),
            cancellationToken: token
        );
        next.RunId.Should().NotBe(run.RunId);

        await using var scope = factory!.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<DungeonDbContext>();
        var ended = await db.OutboxMessages.SingleAsync(
            message => message.RoutingKey == "dungeon.dungeon-run-ended.v1",
            token
        );
        DungeonRunEnded result = GameEventEnvelope.Parser.ParseFrom(ended.Body).DungeonRunEnded;
        result.Outcome.Should().Be(RunOutcome.Abandoned);
        result.Participants.Should().ContainSingle().Which.HeroId.Should().Be(heroId.ToString());
    }

    [Fact]
    public async Task CreateDungeonRun_MissingStartIdentities_StoresNeitherRunNorEvent()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        CreateDungeonRunRequest request = Request(Guid.NewGuid(), Guid.NewGuid());
        request.RequestedByPlayerId = string.Empty;
        request.CreatorPlayerId = string.Empty;

        Func<Task> act = () =>
            Client.CreateDungeonRunAsync(request, cancellationToken: token).ResponseAsync;

        (await act.Should().ThrowAsync<RpcException>())
            .Which.StatusCode.Should()
            .Be(StatusCode.InvalidArgument);
        await using var scope = factory!.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<DungeonDbContext>();
        (await db.DungeonRuns.AnyAsync(token)).Should().BeFalse();
        (await db.OutboxMessages.AnyAsync(token)).Should().BeFalse();
    }

    [Fact]
    public async Task CreateDungeonRun_RequestNotFromTheCreator_IsPermissionDeniedWithoutARun()
    {
        // Arrange (AC-1.6)
        Guid sessionId = Guid.NewGuid();
        CreateDungeonRunRequest request = Request(Guid.NewGuid(), sessionId);
        request.RequestedByPlayerId = Guid.NewGuid().ToString();

        // Act
        Func<Task> act = async () =>
            await Client.CreateDungeonRunAsync(
                request,
                cancellationToken: TestContext.Current.CancellationToken
            );

        // Assert
        (await act.Should().ThrowAsync<RpcException>())
            .Which.StatusCode.Should()
            .Be(StatusCode.PermissionDenied);
        HttpResponseMessage rest = await factory!
            .CreateClient()
            .GetAsync(
                $"/api/v1/dungeon-runs/{request.CommandId}",
                TestContext.Current.CancellationToken
            );
        rest.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    private static CreateDungeonRunRequest Request(
        Guid commandId,
        Guid sessionId,
        IEnumerable<Guid>? heroIds = null
    )
    {
        string creator = Guid.NewGuid().ToString();
        CreateDungeonRunRequest request = new()
        {
            CommandId = commandId.ToString(),
            GameSessionId = sessionId.ToString(),
            RequestedByPlayerId = creator,
            CreatorPlayerId = creator,
        };
        request.Participants.AddRange(
            (heroIds ?? [Guid.NewGuid()]).Select(hero => new DungeonRunParticipant
            {
                HeroId = hero.ToString(),
                PlayerId = Guid.NewGuid().ToString(),
            })
        );

        return request;
    }

    public async ValueTask DisposeAsync()
    {
        channel?.Dispose();
        factory?.Dispose();
        if (database is not null)
            await database.DisposeAsync();
    }
}
