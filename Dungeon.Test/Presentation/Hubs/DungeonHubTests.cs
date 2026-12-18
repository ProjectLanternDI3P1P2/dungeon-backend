using Dungeon.Application.Features.DungeonRunUseCase.AuthorizeDungeonRunAccess;
using Dungeon.Application.Features.DungeonRunUseCase.DrinkPotion;
using Dungeon.Application.Features.DungeonRunUseCase.GetDungeonRunById;
using Dungeon.Application.Features.DungeonRunUseCase.MoveHero;
using Dungeon.Application.Features.DungeonRunUseCase.SpawnMob;
using Dungeon.Application.Models;
using Dungeon.Application.Ports;
using Dungeon.Application.Services;
using Dungeon.Domain.Exceptions;
using Dungeon.Domain.ValueObjects;
using Dungeon.Presentation.Hubs;
using FluentAssertions;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Connections.Features;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Moq;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace Dungeon.Test.Presentation.Hubs;

public class DungeonHubTests
{
    private readonly Mock<IRunPresenceTracker> _presenceMock = new();
    private const string ConnectionId = "connection-1";
    private static readonly Guid DungeonId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid SessionId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private readonly Mock<IMediator> _mediatorMock = new();
    private readonly Mock<IDungeonClient> _groupMock = new();
    private readonly Mock<IGroupManager> _groupsMock = new();
    private readonly Mock<IHostEnvironment> _environmentMock = new();
    private readonly GetDungeonRunByIdResult _snapshot = new()
    {
        Id = DungeonId,
        GameSessionId = SessionId,
        Turn = 1,
    };
    private readonly List<LogEvent> _logs = [];
    private readonly FeatureCollection _features = new();
    private readonly DungeonHub _hub;

    private readonly Mock<Dungeon.Application.Services.IEncounterCombatStarter> _encounterStarterMock =
        new();

    public DungeonHubTests()
    {
        _mediatorMock
            .Setup(mediator =>
                mediator.Send(It.IsAny<GetDungeonRunByIdQuery>(), It.IsAny<CancellationToken>())
            )
            .ReturnsAsync(_snapshot);
        _mediatorMock
            .Setup(mediator =>
                mediator.Send(It.IsAny<MoveHeroCommand>(), It.IsAny<CancellationToken>())
            )
            .ReturnsAsync(true);
        _mediatorMock
            .Setup(mediator =>
                mediator.Send(It.IsAny<SpawnMobCommand>(), It.IsAny<CancellationToken>())
            )
            .ReturnsAsync(true);

        var clientsMock = new Mock<IHubCallerClients<IDungeonClient>>();
        clientsMock
            .Setup(clients => clients.Group(DungeonHub.GroupName(DungeonId)))
            .Returns(_groupMock.Object);

        var contextMock = new Mock<HubCallerContext>();
        contextMock.SetupGet(context => context.ConnectionId).Returns(ConnectionId);
        contextMock.SetupGet(context => context.ConnectionAborted).Returns(CancellationToken.None);
        contextMock.SetupGet(context => context.Items).Returns(new Dictionary<object, object?>());
        contextMock.SetupGet(context => context.Features).Returns(_features);

        RunIn(Environments.Production);

        _encounterStarterMock
            .Setup(starter =>
                starter.StartPendingAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())
            )
            .ReturnsAsync(true);
        // Already connected: presence changes are covered by the hub integration tests.
        _presenceMock
            .Setup(presence =>
                presence.ConnectAsync(
                    It.IsAny<Guid>(),
                    It.IsAny<Guid>(),
                    It.IsAny<string>(),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(PartyPresence.Connected);
        _hub = new DungeonHub(
            _mediatorMock.Object,
            _encounterStarterMock.Object,
            _environmentMock.Object,
            Options.Create(new DungeonHubOptions()),
            new LoggerConfiguration()
                .Enrich.FromLogContext()
                .WriteTo.Sink(new ListSink(_logs))
                .CreateLogger(),
            _presenceMock.Object
        )
        {
            Clients = clientsMock.Object,
            Context = contextMock.Object,
            Groups = _groupsMock.Object,
        };
    }

    [Fact]
    public async Task JoinDungeon_KnownRun_AddsTheConnectionToTheRunGroupAndReturnsTheSnapshot()
    {
        // Act
        DungeonCommandResult result = await _hub.JoinDungeon(new JoinDungeonRequest(DungeonId));

        // Assert
        result.Accepted.Should().BeTrue();
        result.Snapshot.Should().BeSameAs(_snapshot);
        _groupsMock.Verify(groups =>
            groups.AddToGroupAsync(
                ConnectionId,
                "dungeon:" + DungeonId,
                It.IsAny<CancellationToken>()
            )
        );
    }

    [Fact]
    public async Task JoinDungeon_UnknownRun_IsRefusedWithoutJoiningAGroup()
    {
        // Arrange
        _mediatorMock
            .Setup(mediator =>
                mediator.Send(It.IsAny<GetDungeonRunByIdQuery>(), It.IsAny<CancellationToken>())
            )
            .ThrowsAsync(new KeyNotFoundException("Dungeon run not found."));

        // Act
        DungeonCommandResult result = await _hub.JoinDungeon(new JoinDungeonRequest(DungeonId));

        // Assert
        result.Accepted.Should().BeFalse();
        result.Error!.Code.Should().Be(DungeonCommandErrorCodes.NotFound);
        _groupsMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task MoveHero_Accepted_BroadcastsTheSnapshotToTheRunGroup()
    {
        // Arrange
        await JoinAsync();

        // Act
        MoveHeroRequest request = Move(Guid.NewGuid());
        DungeonCommandResult result = await _hub.MoveHero(request);

        // Assert
        result.Accepted.Should().BeTrue();
        result.Snapshot.Should().BeSameAs(_snapshot);
        _mediatorMock.Verify(mediator =>
            mediator.Send(
                new MoveHeroCommand(DungeonId, "east", request.CommandId),
                It.IsAny<CancellationToken>()
            )
        );
        _groupMock.Verify(group => group.DungeonStateChanged(_snapshot), Times.Once);
    }

    [Fact]
    public async Task MoveHero_ActsForThePlayerWhoJoinedNotForAnotherOne()
    {
        // Arrange: the connection joined as a player of the party.
        Guid player = Guid.NewGuid();
        _mediatorMock
            .Setup(mediator =>
                mediator.Send(
                    It.IsAny<Dungeon.Application.Features.DungeonRunUseCase.AuthorizeDungeonRunAccess.AuthorizeDungeonRunAccessQuery>(),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync((Guid?)player);
        await JoinAsync();

        // Act
        MoveHeroRequest request = Move(Guid.NewGuid());
        await _hub.MoveHero(request);

        // Assert
        _mediatorMock.Verify(mediator =>
            mediator.Send(
                new MoveHeroCommand(DungeonId, "east", request.CommandId, player),
                It.IsAny<CancellationToken>()
            )
        );
    }

    [Fact]
    public async Task MoveHero_Replayed_ReturnsCurrentSnapshotWithoutBroadcasting()
    {
        // Arrange
        await JoinAsync();
        _mediatorMock
            .Setup(mediator =>
                mediator.Send(It.IsAny<MoveHeroCommand>(), It.IsAny<CancellationToken>())
            )
            .ReturnsAsync(false);

        // Act
        DungeonCommandResult retried = await _hub.MoveHero(Move(Guid.NewGuid()));

        // Assert
        retried.Accepted.Should().BeTrue();
        retried.Snapshot.Should().BeSameAs(_snapshot);
        _groupMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task MoveHero_RefusedByAGameRule_ReturnsTheReasonAndBroadcastsNothing()
    {
        // Arrange
        await JoinAsync();
        _mediatorMock
            .Setup(mediator =>
                mediator.Send(It.IsAny<MoveHeroCommand>(), It.IsAny<CancellationToken>())
            )
            .ThrowsAsync(
                new InvalidMoveException(new Position(1, 0), "a Wall tile is not walkable")
            );

        // Act
        DungeonCommandResult result = await _hub.MoveHero(Move(Guid.NewGuid()));

        // Assert
        result.Accepted.Should().BeFalse();
        result.Error!.Code.Should().Be(DungeonCommandErrorCodes.Refused);
        _groupMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task MoveHero_RefusedThenRetriedWithTheSameCommandId_IsEvaluatedAgain()
    {
        // Arrange
        await JoinAsync();
        Guid commandId = Guid.NewGuid();
        _mediatorMock
            .SetupSequence(mediator =>
                mediator.Send(It.IsAny<MoveHeroCommand>(), It.IsAny<CancellationToken>())
            )
            .ThrowsAsync(
                new InvalidMoveException(new Position(1, 0), "a Wall tile is not walkable")
            )
            .ReturnsAsync(true);

        // Act
        await _hub.MoveHero(Move(commandId));
        DungeonCommandResult retried = await _hub.MoveHero(Move(commandId));

        // Assert
        retried.Accepted.Should().BeTrue();
    }

    [Fact]
    public async Task MoveHero_WithoutCommandId_IsRefusedAsInvalid()
    {
        // Act
        DungeonCommandResult result = await _hub.MoveHero(Move(Guid.Empty));

        // Assert
        result.Accepted.Should().BeFalse();
        result.Error!.Code.Should().Be(DungeonCommandErrorCodes.Validation);
        _mediatorMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task MoveHero_WhileAFightIsInProgress_IsRefusedAsInCombat()
    {
        // Arrange
        await JoinAsync();
        _mediatorMock
            .Setup(mediator =>
                mediator.Send(It.IsAny<MoveHeroCommand>(), It.IsAny<CancellationToken>())
            )
            .ThrowsAsync(new EncounterInProgressException(DungeonId, Guid.NewGuid()));

        // Act
        DungeonCommandResult result = await _hub.MoveHero(Move(Guid.NewGuid()));

        // Assert
        result.Accepted.Should().BeFalse();
        result.Error!.Code.Should().Be(DungeonCommandErrorCodes.InCombat);
        _groupMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task MoveHero_NoFightWaiting_ReadsTheRunOnceAndNeverCallsCombat()
    {
        // Arrange
        await JoinAsync();

        // Act
        await _hub.MoveHero(Move(Guid.NewGuid()));

        // Assert
        VerifySnapshotReads(Times.Once());
        VerifyCombatStarts(Times.Never());
    }

    [Theory]
    [InlineData("pending")]
    [InlineData("failed")]
    public async Task MoveHero_ContactLeftAFightWaiting_OpensItAndBroadcastsTheRefreshedSnapshot(
        string status
    )
    {
        // Arrange
        await JoinAsync();
        GetDungeonRunByIdResult refreshed = new() { Id = DungeonId, Turn = 2 };
        ReadSnapshots(Waiting(status), refreshed);

        // Act
        DungeonCommandResult result = await _hub.MoveHero(Move(Guid.NewGuid()));

        // Assert
        result.Accepted.Should().BeTrue();
        result.Snapshot.Should().BeSameAs(refreshed);
        VerifyCombatStarts(Times.Once());
        VerifySnapshotReads(Times.Exactly(2));
        _groupMock.Verify(group => group.DungeonStateChanged(refreshed), Times.Once);
    }

    [Theory]
    [InlineData("active")]
    [InlineData("resolved")]
    public async Task MoveHero_FightAlreadyOpenOrSettled_DoesNotCallCombat(string status)
    {
        // Arrange
        await JoinAsync();
        ReadSnapshots(Waiting(status));

        // Act
        await _hub.MoveHero(Move(Guid.NewGuid()));

        // Assert
        VerifyCombatStarts(Times.Never());
        VerifySnapshotReads(Times.Once());
    }

    [Fact]
    public async Task RetryEncounter_FailedEncounter_AsksCombatAgainAndReturnsTheRefreshedSnapshot()
    {
        // Arrange
        await JoinAsync();
        GetDungeonRunByIdResult refreshed = new() { Id = DungeonId, Turn = 2 };
        ReadSnapshots(Waiting("failed"), refreshed);

        // Act
        DungeonCommandResult result = await _hub.RetryEncounter(
            new RetryEncounterRequest(Guid.NewGuid(), DungeonId)
        );

        // Assert
        result.Accepted.Should().BeTrue();
        result.Snapshot.Should().BeSameAs(refreshed);
        VerifyCombatStarts(Times.Once());
        _mediatorMock.Verify(
            mediator => mediator.Send(It.IsAny<MoveHeroCommand>(), It.IsAny<CancellationToken>()),
            Times.Never
        );
        _groupMock.Verify(group => group.DungeonStateChanged(refreshed), Times.Once);
    }

    [Fact]
    public async Task RetryEncounter_NothingWaiting_DoesNotCallCombat()
    {
        // Arrange
        await JoinAsync();

        // Act
        DungeonCommandResult result = await _hub.RetryEncounter(
            new RetryEncounterRequest(Guid.NewGuid(), DungeonId)
        );

        // Assert
        result.Accepted.Should().BeTrue();
        result.Snapshot.Should().BeSameAs(_snapshot);
        VerifyCombatStarts(Times.Never());
        VerifySnapshotReads(Times.Once());
    }

    [Theory]
    [InlineData("pending")]
    [InlineData("failed")]
    public async Task JoinDungeon_FightWaiting_AsksCombatToOpenItThenJoins(string status)
    {
        // Arrange
        GetDungeonRunByIdResult refreshed = new() { Id = DungeonId, Turn = 2 };
        ReadSnapshots(Waiting(status), refreshed);

        // Act
        DungeonCommandResult result = await _hub.JoinDungeon(new JoinDungeonRequest(DungeonId));

        // Assert
        result.Accepted.Should().BeTrue();
        result.Snapshot.Should().BeSameAs(refreshed);
        VerifyCombatStarts(Times.Once());
        _groupsMock.Verify(groups =>
            groups.AddToGroupAsync(
                ConnectionId,
                DungeonHub.GroupName(DungeonId),
                It.IsAny<CancellationToken>()
            )
        );
    }

    [Fact]
    public async Task JoinDungeon_NoFightWaiting_DoesNotCallCombatAndReadsTheRunOnce()
    {
        // Act
        await _hub.JoinDungeon(new JoinDungeonRequest(DungeonId));

        // Assert
        VerifyCombatStarts(Times.Never());
        VerifySnapshotReads(Times.Once());
    }

    [Fact]
    public async Task DrinkPotion_Accepted_SendsThePlayerOfTheConnectionAndBroadcasts()
    {
        // Arrange
        const string userId = "keycloak-subject";
        ConnectAs(userId);
        await JoinAsync();
        DrinkPotionRequest request = new(Guid.NewGuid(), DungeonId, Guid.NewGuid());
        DrinkPotionCommand command = new(
            DungeonId,
            request.ItemInstanceId,
            userId,
            request.CommandId
        );
        _mediatorMock
            .Setup(mediator => mediator.Send(command, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        // Act
        DungeonCommandResult result = await _hub.DrinkPotion(request);

        // Assert
        result.Accepted.Should().BeTrue();
        result.Snapshot.Should().BeSameAs(_snapshot);
        _groupMock.Verify(group => group.DungeonStateChanged(_snapshot), Times.Once);
    }

    [Fact]
    public async Task DrinkPotion_WithoutJoiningTheRun_IsForbiddenAndNotApplied()
    {
        // Act
        DungeonCommandResult result = await _hub.DrinkPotion(
            new DrinkPotionRequest(Guid.NewGuid(), DungeonId, Guid.NewGuid())
        );

        // Assert
        result.Error!.Code.Should().Be(DungeonCommandErrorCodes.Forbidden);
        _mediatorMock.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(true, DungeonCommandErrorCodes.Unavailable)]
    [InlineData(false, DungeonCommandErrorCodes.Refused)]
    public async Task DrinkPotion_NotDrunk_ReturnsTheReasonAndBroadcastsNothing(
        bool serviceDown,
        string code
    )
    {
        // Arrange
        await JoinAsync();
        Exception exception = serviceDown
            ? new ServiceUnavailableException("Rewards")
            : new PotionRefusedException("This item would have no effect now.");
        _mediatorMock
            .Setup(mediator =>
                mediator.Send(It.IsAny<DrinkPotionCommand>(), It.IsAny<CancellationToken>())
            )
            .ThrowsAsync(exception);

        // Act
        DungeonCommandResult result = await _hub.DrinkPotion(
            new DrinkPotionRequest(Guid.NewGuid(), DungeonId, Guid.NewGuid())
        );

        // Assert
        result.Accepted.Should().BeFalse();
        result.Error.Should().Be(new DungeonCommandError(code, exception.Message));
        _groupMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task SpawnMob_InDevelopment_SendsTheCommand()
    {
        // Arrange
        RunIn(Environments.Development);
        await JoinAsync();

        // Act
        SpawnMobRequest request = Spawn();
        DungeonCommandResult result = await _hub.SpawnMob(request);

        // Assert
        result.Accepted.Should().BeTrue();
        _mediatorMock.Verify(mediator =>
            mediator.Send(
                new SpawnMobCommand(DungeonId, "zombie", 3, 4, request.CommandId),
                It.IsAny<CancellationToken>()
            )
        );
    }

    [Fact]
    public async Task SpawnMob_OutsideDevelopment_IsRefusedWithoutSendingAnything()
    {
        // Act
        DungeonCommandResult result = await _hub.SpawnMob(Spawn());

        // Assert
        result.Accepted.Should().BeFalse();
        result.Error!.Code.Should().Be(DungeonCommandErrorCodes.Refused);
        _mediatorMock.VerifyNoOtherCalls();
    }

    private static GetDungeonRunByIdResult Waiting(string status) =>
        new()
        {
            Id = DungeonId,
            Turn = 1,
            Encounter = new EncounterResult(
                Guid.NewGuid(),
                status,
                "collision",
                null,
                [Guid.NewGuid()],
                null,
                null
            ),
        };

    /// <summary>The successive answers of the run query: the last one repeats.</summary>
    private void ReadSnapshots(params GetDungeonRunByIdResult[] snapshots)
    {
        var sequence = _mediatorMock.SetupSequence(mediator =>
            mediator.Send(It.IsAny<GetDungeonRunByIdQuery>(), It.IsAny<CancellationToken>())
        );
        foreach (GetDungeonRunByIdResult snapshot in snapshots)
        {
            sequence = sequence.ReturnsAsync(snapshot);
        }

        sequence.ReturnsAsync(snapshots[^1]);
    }

    private void VerifySnapshotReads(Times times) =>
        _mediatorMock.Verify(
            mediator =>
                mediator.Send(It.IsAny<GetDungeonRunByIdQuery>(), It.IsAny<CancellationToken>()),
            times
        );

    private void VerifyCombatStarts(Times times) =>
        _encounterStarterMock.Verify(
            starter => starter.StartPendingAsync(DungeonId, It.IsAny<CancellationToken>()),
            times
        );

    [Fact]
    public async Task JoinDungeon_SendsThePlayerOfTheConnectionToTheRosterCheck()
    {
        // Arrange (AC-2.1): the Gateway identifies the player.
        const string userId = "keycloak-subject";
        ConnectAs(userId);

        // Act
        await _hub.JoinDungeon(new JoinDungeonRequest(DungeonId));

        // Assert
        _mediatorMock.Verify(mediator =>
            mediator.Send(
                new AuthorizeDungeonRunAccessQuery(DungeonId, userId, false),
                It.IsAny<CancellationToken>()
            )
        );
    }

    [Fact]
    public async Task JoinDungeon_PlayerOutsideTheParty_IsForbiddenWithoutStateOrGroup()
    {
        // Arrange (AC-2.4, AC-2.5)
        ConnectAs(Guid.NewGuid().ToString());
        _mediatorMock
            .Setup(mediator =>
                mediator.Send(
                    It.IsAny<AuthorizeDungeonRunAccessQuery>(),
                    It.IsAny<CancellationToken>()
                )
            )
            .ThrowsAsync(new NotRunParticipantException(DungeonId));

        // Act
        DungeonCommandResult result = await _hub.JoinDungeon(new JoinDungeonRequest(DungeonId));

        // Assert
        result.Accepted.Should().BeFalse();
        result.Error!.Code.Should().Be(DungeonCommandErrorCodes.Forbidden);
        result.Snapshot.Should().BeNull();
        _groupsMock.VerifyNoOtherCalls();
        _mediatorMock.Verify(
            mediator =>
                mediator.Send(It.IsAny<GetDungeonRunByIdQuery>(), It.IsAny<CancellationToken>()),
            Times.Never
        );
    }

    [Fact]
    public async Task MoveHero_WithoutJoiningTheRun_IsForbiddenAndNotApplied()
    {
        // Act (AC-2.3, AC-2.4): the client names a run it never joined.
        DungeonCommandResult result = await _hub.MoveHero(Move(Guid.NewGuid()));

        // Assert
        result.Accepted.Should().BeFalse();
        result.Error!.Code.Should().Be(DungeonCommandErrorCodes.Forbidden);
        result.Snapshot.Should().BeNull();
        _mediatorMock.VerifyNoOtherCalls();
        _groupMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task MoveHero_OnAnotherRunThanTheJoinedOne_IsForbidden()
    {
        // Arrange (AC-2.3)
        await JoinAsync();
        Guid otherRun = Guid.NewGuid();

        // Act
        DungeonCommandResult result = await _hub.MoveHero(
            new MoveHeroRequest(Guid.NewGuid(), otherRun, "east")
        );

        // Assert
        result.Error!.Code.Should().Be(DungeonCommandErrorCodes.Forbidden);
        _mediatorMock.Verify(
            mediator => mediator.Send(It.IsAny<MoveHeroCommand>(), It.IsAny<CancellationToken>()),
            Times.Never
        );
    }

    [Fact]
    public async Task MoveHero_RefusedAfterJoining_LogsTheCorrelationCausationAndGameSession()
    {
        // Arrange (DoD): the Gateway forwards the correlation id on the connection request.
        ConnectAs(Guid.NewGuid().ToString(), correlationId: "correlation-42");
        await JoinAsync();
        Guid commandId = Guid.NewGuid();
        _mediatorMock
            .Setup(mediator =>
                mediator.Send(It.IsAny<MoveHeroCommand>(), It.IsAny<CancellationToken>())
            )
            .ThrowsAsync(
                new InvalidMoveException(new Position(1, 0), "a Wall tile is not walkable")
            );

        // Act
        await _hub.MoveHero(Move(commandId));

        // Assert
        LogEvent refusal = _logs.Single(log => log.Level == LogEventLevel.Warning);
        PropertyOf(refusal, "CorrelationId").Should().Be("correlation-42");
        PropertyOf(refusal, "CausationId").Should().Be(commandId.ToString());
        PropertyOf(refusal, "CommandId").Should().Be(commandId.ToString());
        PropertyOf(refusal, "GameSessionId").Should().Be(SessionId.ToString());
        PropertyOf(refusal, "DungeonId").Should().Be(DungeonId.ToString());
    }

    [Fact]
    public async Task Commands_WithoutAForwardedCorrelationId_ShareOneGeneratedForTheConnection()
    {
        // Arrange
        await JoinAsync();
        _mediatorMock
            .Setup(mediator =>
                mediator.Send(It.IsAny<MoveHeroCommand>(), It.IsAny<CancellationToken>())
            )
            .ThrowsAsync(
                new InvalidMoveException(new Position(1, 0), "a Wall tile is not walkable")
            );

        // Act
        await _hub.MoveHero(Move(Guid.NewGuid()));
        await _hub.MoveHero(Move(Guid.NewGuid()));

        // Assert
        string?[] correlations =
        [
            .. _logs
                .Where(log => log.Level == LogEventLevel.Warning)
                .Select(log => PropertyOf(log, "CorrelationId")),
        ];
        correlations.Should().HaveCount(2);
        correlations.Should().OnlyContain(id => IsGuid(id));
        correlations.Distinct().Should().ContainSingle();
    }

    /// <summary>Joins the run, then forgets the calls it made: a test counts those of its command.</summary>
    private async Task JoinAsync()
    {
        await _hub.JoinDungeon(new JoinDungeonRequest(DungeonId));
        _mediatorMock.Invocations.Clear();
    }

    private void ConnectAs(string userId, string? correlationId = null)
    {
        DefaultHttpContext httpContext = new();
        httpContext.Request.Headers[DungeonHub.UserIdHeader] = userId;
        if (correlationId is not null)
        {
            httpContext.Request.Headers[DungeonHub.CorrelationIdHeader] = correlationId;
        }

        _features.Set<IHttpContextFeature>(new HttpContextFeature(httpContext));
    }

    private sealed class ListSink(List<LogEvent> events) : ILogEventSink
    {
        public void Emit(LogEvent logEvent) => events.Add(logEvent);
    }

    private static bool IsGuid(string? value) => Guid.TryParse(value, out _);

    private static string? PropertyOf(LogEvent logEvent, string name) =>
        logEvent.Properties.TryGetValue(name, out LogEventPropertyValue? value)
            ? value.ToString().Trim('"')
            : null;

    private sealed class HttpContextFeature(HttpContext httpContext) : IHttpContextFeature
    {
        public HttpContext? HttpContext { get; set; } = httpContext;
    }

    private void RunIn(string environmentName) =>
        _environmentMock
            .SetupGet(environment => environment.EnvironmentName)
            .Returns(environmentName);

    private static SpawnMobRequest Spawn() => new(Guid.NewGuid(), DungeonId, "zombie", 3, 4);

    private static MoveHeroRequest Move(Guid commandId) => new(commandId, DungeonId, "east");
}
