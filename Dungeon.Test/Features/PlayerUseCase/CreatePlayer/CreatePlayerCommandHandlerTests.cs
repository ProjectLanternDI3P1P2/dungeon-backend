using Bogus;
using Dungeon.Application.Features.PlayerUseCase.CreatePlayer;
using Dungeon.Application.Messaging;
using Dungeon.Domain.Entities;
using Dungeon.Domain.Repositories;
using FluentAssertions;
using Moq;

namespace Dungeon.Test.Features.PlayerUseCase.CreatePlayer;

public class CreatePlayerCommandHandlerTests
{
    private readonly Mock<IPlayerRepository> _playerRepositoryMock = new();
    private readonly CreatePlayerCommandHandler _handler;
    private readonly Faker _faker = new();

    public CreatePlayerCommandHandlerTests()
    {
        _handler = new CreatePlayerCommandHandler(_playerRepositoryMock.Object);
    }

    [Fact]
    public async Task Handle_ValidCommand_AddsMappedPlayer()
    {
        // Arrange
        var command = new CreatePlayerCommand(
            Guid.NewGuid(),
            _faker.Name.FirstName(),
            _faker.Random.Int(1, 20),
            _faker.Random.Int(1, 100),
            _faker.Random.Int(100, 200)
        );
        Player? capturedPlayer = null;
        OutboxMessage? savedMessage = null;
        _playerRepositoryMock
            .Setup(repository => repository.AddOutboxMessage(It.IsAny<OutboxMessage>()))
            .Callback<OutboxMessage>(message => savedMessage = message);

        _playerRepositoryMock
            .Setup(repository =>
                repository.AddPlayerAsync(It.IsAny<Player>(), It.IsAny<CancellationToken>())
            )
            .Callback<Player, CancellationToken>((player, _) => capturedPlayer = player)
            .Returns(Task.CompletedTask);

        // Act
        await _handler.Handle(command, TestContext.Current.CancellationToken);

        // Assert
        _playerRepositoryMock.Verify(
            repository =>
                repository.AddPlayerAsync(It.IsAny<Player>(), It.IsAny<CancellationToken>()),
            Times.Once
        );
        capturedPlayer.Should().NotBeNull();
        capturedPlayer!.Id.Should().Be(command.Id);
        capturedPlayer.Name.Should().Be(command.Name);
        capturedPlayer.Attack.Should().Be(command.Attack);
        capturedPlayer.Health.Should().Be(command.Health);
        capturedPlayer.MaxHealth.Should().Be(command.MaxHealth);
        // Saved in the outbox with the player: it leaves only once the player is committed.
        savedMessage
            .Should()
            .NotBeNull()
            .And.Subject.As<OutboxMessage>()
            .RoutingKey.Should()
            .Be(
                $"{PlayerCreatedMessageFactory.MessageType}.v{PlayerCreatedMessageFactory.Version}"
            );
    }
}
