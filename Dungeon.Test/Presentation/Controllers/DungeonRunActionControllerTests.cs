using Dungeon.Application.Features.DungeonRunUseCase.DefeatFloorBoss;
using Dungeon.Application.Features.DungeonRunUseCase.GetDungeonRunById;
using Dungeon.Application.Features.DungeonRunUseCase.OpenChest;
using Dungeon.Application.Models;
using Dungeon.Presentation.Controllers;
using Dungeon.Presentation.DTO;
using Dungeon.Presentation.Hubs;
using FluentAssertions;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Moq;
using Serilog.Core;

namespace Dungeon.Test.Presentation.Controllers;

/// <summary>A REST action answers with the run it changed, and shows it to the party.</summary>
public class DungeonRunActionControllerTests
{
    private static readonly Guid RunId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid ChestId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private readonly GetDungeonRunByIdResult _run = new() { Id = RunId };
    private readonly Mock<IMediator> _mediatorMock = new();
    private readonly Mock<IDungeonClient> _partyMock = new();
    private readonly DungeonRunActionController _controller;

    public DungeonRunActionControllerTests()
    {
        _mediatorMock
            .Setup(mediator =>
                mediator.Send(new GetDungeonRunByIdQuery(RunId), It.IsAny<CancellationToken>())
            )
            .ReturnsAsync(_run);
        var clientsMock = new Mock<IHubClients<IDungeonClient>>();
        clientsMock
            .Setup(clients => clients.Group(DungeonHub.GroupName(RunId)))
            .Returns(_partyMock.Object);
        var hubMock = new Mock<IHubContext<DungeonHub, IDungeonClient>>();
        hubMock.SetupGet(hub => hub.Clients).Returns(clientsMock.Object);
        _controller = new(_mediatorMock.Object, hubMock.Object, Logger.None);
    }

    [Fact]
    public async Task DefeatFloorBoss_DefeatsTheBossThenShowsTheRunToTheParty()
    {
        // Act
        IActionResult answer = await _controller.DefeatFloorBoss(
            RunId,
            TestContext.Current.CancellationToken
        );

        // Assert
        answer.Should().BeOfType<OkObjectResult>().Which.Value.Should().BeSameAs(_run);
        _mediatorMock.Verify(
            mediator =>
                mediator.Send(new DefeatFloorBossCommand(RunId), It.IsAny<CancellationToken>()),
            Times.Once
        );
        _partyMock.Verify(party => party.DungeonStateChanged(_run), Times.Once);
    }

    [Theory]
    [InlineData(" player-1 ", "player-1")]
    [InlineData(null, "")]
    public async Task OpenChest_SendsTheTrimmedCallerThenShowsTheRunToTheParty(
        string? header,
        string caller
    )
    {
        // Arrange
        ChestLoot loot = new(Guid.NewGuid(), RunId, ChestId, 0, "Normal", false, []);
        _mediatorMock
            .Setup(mediator =>
                mediator.Send(
                    new OpenChestCommand(RunId, ChestId, null, caller),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(loot);

        // Act
        IActionResult answer = await _controller.OpenChest(
            RunId,
            ChestId,
            header,
            TestContext.Current.CancellationToken
        );

        // Assert
        answer
            .Should()
            .BeOfType<OkObjectResult>()
            .Which.Value.Should()
            .Be(new OpenChestResponse(_run, loot));
        _partyMock.Verify(party => party.DungeonStateChanged(_run), Times.Once);
    }
}
