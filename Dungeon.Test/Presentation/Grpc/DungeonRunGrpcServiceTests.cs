using Dungeon.Application.Features.DungeonRunUseCase.AbandonDungeonRun;
using Dungeon.Application.Features.DungeonRunUseCase.CreateDungeonRun;
using Dungeon.Application.Features.DungeonRunUseCase.GetDungeonRunByGameSessionId;
using Dungeon.Application.Features.DungeonRunUseCase.GetDungeonRunById;
using Dungeon.Contracts.V1;
using Dungeon.Domain.ValueObjects;
using Dungeon.Presentation.Grpc.Services;
using Dungeon.Presentation.Hubs;
using Dungeon.Test.TestSupport;
using FluentAssertions;
using Grpc.Core;
using MediatR;
using Microsoft.AspNetCore.SignalR;
using Moq;
using Serilog.Core;

namespace Dungeon.Test.Presentation.Grpc;

public class DungeonRunGrpcServiceTests
{
    private static readonly Guid CommandId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid SessionId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid HeroId = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly Guid CreatorId = Guid.Parse("44444444-4444-4444-4444-444444444444");
    private static readonly DateTimeOffset StartedAt = new(2026, 11, 25, 14, 0, 0, TimeSpan.Zero);

    private readonly Mock<IMediator> _mediatorMock = new();
    private readonly Mock<IDungeonClient> _party = new();
    private readonly DungeonRunGrpcService _service;

    public DungeonRunGrpcServiceTests()
    {
        _mediatorMock
            .Setup(mediator =>
                mediator.Send(
                    It.IsAny<GetDungeonRunByGameSessionIdQuery>(),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(
                new GetDungeonRunByIdResult
                {
                    Id = CommandId,
                    GameSessionId = SessionId,
                    Seed = "0KX4M2T9QZ7PA",
                    Status = "active",
                    HeroIds = [HeroId],
                    CurrentRoomId = 0,
                    StartedAt = StartedAt,
                }
            );

        var clients = new Mock<IHubClients<IDungeonClient>>();
        clients.Setup(all => all.Group(DungeonHub.GroupName(CommandId))).Returns(_party.Object);
        var hub = new Mock<IHubContext<DungeonHub, IDungeonClient>>();
        hub.SetupGet(context => context.Clients).Returns(clients.Object);
        _service = new DungeonRunGrpcService(_mediatorMock.Object, hub.Object, Logger.None);
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public async Task AbandonDungeonRun_TellsThePartyOnlyWhenTheRunIsAbandoned(
        bool abandoned,
        int pushes
    )
    {
        _mediatorMock
            .Setup(mediator =>
                mediator.Send(It.IsAny<AbandonDungeonRunCommand>(), It.IsAny<CancellationToken>())
            )
            .ReturnsAsync(abandoned);
        _mediatorMock
            .Setup(mediator =>
                mediator.Send(It.IsAny<GetDungeonRunByIdQuery>(), It.IsAny<CancellationToken>())
            )
            .ReturnsAsync(new GetDungeonRunByIdResult { Id = CommandId, Status = "abandoned" });

        await _service.AbandonDungeonRun(
            new AbandonDungeonRunRequest
            {
                GameSessionId = SessionId.ToString(),
                RunId = CommandId.ToString(),
            },
            new FakeServerCallContext(TestContext.Current.CancellationToken)
        );

        _party.Verify(
            party => party.DungeonStateChanged(It.IsAny<GetDungeonRunByIdResult>()),
            Times.Exactly(pushes)
        );
    }

    [Fact]
    public async Task CreateDungeonRun_ValidRequest_StartsTheRunAndReturnsItsIdAndSeed()
    {
        // Act
        CreateDungeonRunResponse response = await _service.CreateDungeonRun(
            Request(),
            new FakeServerCallContext(TestContext.Current.CancellationToken)
        );

        // Assert
        response.RunId.Should().Be(CommandId.ToString());
        response.Seed.Should().Be("0KX4M2T9QZ7PA");
        _mediatorMock.Verify(mediator =>
            mediator.Send(
                It.Is<CreateDungeonRunCommand>(command =>
                    command.RunId == CommandId
                    && command.GameSessionId == SessionId
                    && command.Seed == null
                    && command.Participants!.SequenceEqual(
                        new[] { new PartyMember(CreatorId, HeroId) }
                    )
                    && command.RequestedByPlayerId == CreatorId
                    && command.CreatorPlayerId == CreatorId
                ),
                It.IsAny<CancellationToken>()
            )
        );
        _mediatorMock.Verify(mediator =>
            mediator.Send(
                new GetDungeonRunByGameSessionIdQuery(SessionId),
                It.IsAny<CancellationToken>()
            )
        );
    }

    [Fact]
    public void CreateDungeonRun_StartIdentities_KeepTheirContractFieldNumbers()
    {
        CreateDungeonRunRequest.RequestedByPlayerIdFieldNumber.Should().Be(6);
        CreateDungeonRunRequest.CreatorPlayerIdFieldNumber.Should().Be(7);
    }

    [Fact]
    public async Task CreateDungeonRun_MapsRequesterAndCreatorIndependently()
    {
        Guid requester = Guid.NewGuid();
        CreateDungeonRunRequest request = Request();
        request.RequestedByPlayerId = requester.ToString();

        await _service.CreateDungeonRun(
            request,
            new FakeServerCallContext(TestContext.Current.CancellationToken)
        );

        _mediatorMock.Verify(mediator =>
            mediator.Send(
                It.Is<CreateDungeonRunCommand>(command =>
                    command.RequestedByPlayerId == requester && command.CreatorPlayerId == CreatorId
                ),
                It.IsAny<CancellationToken>()
            )
        );
    }

    [Fact]
    public async Task CreateDungeonRun_WithASeed_ReplaysThatDungeon()
    {
        // Arrange
        CreateDungeonRunRequest request = Request();
        request.Seed = "0KX4M2T9QZ7PA";

        // Act
        await _service.CreateDungeonRun(
            request,
            new FakeServerCallContext(TestContext.Current.CancellationToken)
        );

        // Assert
        _mediatorMock.Verify(mediator =>
            mediator.Send(
                It.Is<CreateDungeonRunCommand>(command =>
                    command.RunId == CommandId
                    && command.GameSessionId == SessionId
                    && command.Seed == "0KX4M2T9QZ7PA"
                ),
                It.IsAny<CancellationToken>()
            )
        );
    }

    [Fact]
    public async Task CreateDungeonRun_ValidRequest_ReturnsTheInitialSnapshot()
    {
        // Act (AC-1.1)
        CreateDungeonRunResponse response = await _service.CreateDungeonRun(
            Request(),
            new FakeServerCallContext(TestContext.Current.CancellationToken)
        );

        // Assert
        DungeonRunSnapshot snapshot = response.Snapshot;
        snapshot.RunId.Should().Be(CommandId.ToString());
        snapshot.GameSessionId.Should().Be(SessionId.ToString());
        snapshot.Status.Should().Be("active");
        snapshot.Turn.Should().Be(0);
        snapshot.HeroIds.Should().Equal(HeroId.ToString());
        snapshot.CurrentRoomId.Should().Be(0);
        snapshot.StartedAt.Should().Be("2026-11-25T14:00:00.0000000Z");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public async Task CreateDungeonRun_SoloOrFullParty_IsAccepted(int partySize)
    {
        // Arrange
        CreateDungeonRunRequest request = Request();
        AddHeroes(request, partySize - 1);

        // Act
        await _service.CreateDungeonRun(
            request,
            new FakeServerCallContext(TestContext.Current.CancellationToken)
        );

        // Assert
        _mediatorMock.Verify(mediator =>
            mediator.Send(
                It.Is<CreateDungeonRunCommand>(command => command.Participants!.Count == partySize),
                It.IsAny<CancellationToken>()
            )
        );
    }

    [Fact]
    public async Task CreateDungeonRun_MoreThanFourHeroes_IsAnInvalidArgument()
    {
        // Arrange (AC-1.3)
        CreateDungeonRunRequest request = Request();
        AddHeroes(request, 4);

        // Act & Assert
        await ShouldBeAnInvalidArgumentAsync(request);
    }

    private static void AddHeroes(CreateDungeonRunRequest request, int count)
    {
        for (int index = 0; index < count; index++)
        {
            request.Participants.Add(
                new DungeonRunParticipant
                {
                    HeroId = Guid.NewGuid().ToString(),
                    PlayerId = Guid.NewGuid().ToString(),
                }
            );
        }
    }

    public static TheoryData<string, string> MalformedIds() =>
        new()
        {
            { "command_id", "not-a-uuid" },
            { "command_id", Guid.Empty.ToString() },
            { "game_session_id", "" },
            { "hero_id", "42" },
            { "player_id", "" },
            { "requested_by_player_id", "" },
            { "creator_player_id", "" },
            { "creator_player_id", "not-a-uuid" },
        };

    [Theory]
    [MemberData(nameof(MalformedIds))]
    public async Task CreateDungeonRun_MalformedId_IsAnInvalidArgument(string field, string value)
    {
        // Arrange
        CreateDungeonRunRequest request = Request();
        switch (field)
        {
            case "command_id":
                request.CommandId = value;
                break;
            case "game_session_id":
                request.GameSessionId = value;
                break;
            case "requested_by_player_id":
                request.RequestedByPlayerId = value;
                break;
            case "creator_player_id":
                request.CreatorPlayerId = value;
                break;
            case "player_id":
                request.Participants[0].PlayerId = value;
                break;
            default:
                request.Participants[0].HeroId = value;
                break;
        }

        // Act & Assert
        await ShouldBeAnInvalidArgumentAsync(request);
    }

    [Fact]
    public async Task CreateDungeonRun_NoParticipant_IsAnInvalidArgument()
    {
        // Arrange
        CreateDungeonRunRequest request = Request();
        request.Participants.Clear();

        // Act & Assert
        await ShouldBeAnInvalidArgumentAsync(request);
    }

    [Fact]
    public async Task CreateDungeonRun_HeroListedTwice_IsAnInvalidArgument()
    {
        // Arrange
        CreateDungeonRunRequest request = Request();
        request.Participants.Add(
            new DungeonRunParticipant
            {
                HeroId = HeroId.ToString(),
                PlayerId = Guid.NewGuid().ToString(),
            }
        );

        // Act & Assert
        await ShouldBeAnInvalidArgumentAsync(request);
    }

    private async Task ShouldBeAnInvalidArgumentAsync(CreateDungeonRunRequest request)
    {
        // Act
        Func<Task> act = () =>
            _service.CreateDungeonRun(
                request,
                new FakeServerCallContext(TestContext.Current.CancellationToken)
            );

        // Assert
        (await act.Should().ThrowAsync<RpcException>())
            .Which.StatusCode.Should()
            .Be(StatusCode.InvalidArgument);
        _mediatorMock.Verify(
            mediator =>
                mediator.Send(It.IsAny<CreateDungeonRunCommand>(), It.IsAny<CancellationToken>()),
            Times.Never
        );
    }

    private static CreateDungeonRunRequest Request() =>
        new()
        {
            CommandId = CommandId.ToString(),
            GameSessionId = SessionId.ToString(),
            Participants =
            {
                new DungeonRunParticipant
                {
                    HeroId = HeroId.ToString(),
                    PlayerId = CreatorId.ToString(),
                },
            },
            RequestedByPlayerId = CreatorId.ToString(),
            CreatorPlayerId = CreatorId.ToString(),
        };
}
