using Dungeon.Application.Features.DungeonRunUseCase.AuthorizeDungeonRunAccess;
using Dungeon.Application.Ports;
using Dungeon.Domain.Entities;
using Dungeon.Domain.Exceptions;
using Dungeon.Domain.Repositories;
using Dungeon.Domain.ValueObjects;
using Dungeon.Test.TestSupport;
using FluentAssertions;
using Moq;

namespace Dungeon.Test.Features.DungeonRunUseCase.AuthorizeDungeonRunAccess;

public class AuthorizeDungeonRunAccessQueryHandlerTests
{
    private static readonly Guid Member = Guid.NewGuid();
    private const string MemberSubject = "keycloak-member";

    private readonly Mock<IDungeonRunRepository> _dungeonRunRepositoryMock = new();
    private readonly Mock<IPlayerIdentityClient> _identity = new(MockBehavior.Strict);
    private readonly AuthorizeDungeonRunAccessQueryHandler _handler;

    public AuthorizeDungeonRunAccessQueryHandlerTests()
    {
        _handler = new AuthorizeDungeonRunAccessQueryHandler(
            _dungeonRunRepositoryMock.Object,
            _identity.Object
        );
    }

    [Fact]
    public async Task Handle_PlayerOfTheParty_IsAllowed()
    {
        // Arrange (AC-2.1)
        DungeonRun run = StoreRun([new PartyMember(Member, Guid.NewGuid())]);
        _identity
            .Setup(client =>
                client.ResolvePlayerIdAsync(MemberSubject, It.IsAny<CancellationToken>())
            )
            .ReturnsAsync(Member);

        // Act
        Func<Task> act = () => Authorize(run.Id, MemberSubject, allowRunsWithoutRoster: false);

        // Assert
        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task Handle_PlayerOfTheParty_GetsTheirPlayerIdBack()
    {
        DungeonRun run = StoreRun([new PartyMember(Member, Guid.NewGuid())]);
        _identity
            .Setup(client =>
                client.ResolvePlayerIdAsync(MemberSubject, It.IsAny<CancellationToken>())
            )
            .ReturnsAsync(Member);

        Guid? player = await Authorize(run.Id, MemberSubject, allowRunsWithoutRoster: false);

        player.Should().Be(Member);
    }

    [Fact]
    public async Task Handle_PlayerOutsideTheLockedParty_IsRefused()
    {
        // Arrange (AC-2.4, AC-2.5): a valid identity, but not one of the party.
        DungeonRun run = StoreRun([new PartyMember(Member, Guid.NewGuid())]);
        _identity
            .Setup(client => client.ResolvePlayerIdAsync("outsider", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Guid.NewGuid());

        // Act
        Func<Task> act = () => Authorize(run.Id, "outsider", allowRunsWithoutRoster: true);

        // Assert
        await act.Should().ThrowAsync<NotRunParticipantException>();
    }

    [Fact]
    public async Task Handle_UnmappedSubjectMatchingAnInternalId_IsRefused()
    {
        DungeonRun run = StoreRun([new PartyMember(Member, Guid.NewGuid())]);
        string unmappedSubject = Member.ToString();
        _identity
            .Setup(client =>
                client.ResolvePlayerIdAsync(unmappedSubject, It.IsAny<CancellationToken>())
            )
            .ReturnsAsync((Guid?)null);

        Func<Task> act = () => Authorize(run.Id, unmappedSubject, allowRunsWithoutRoster: false);

        await act.Should().ThrowAsync<NotRunParticipantException>();
    }

    [Fact]
    public async Task Handle_NoPlayerIdentity_IsRefused()
    {
        // Arrange
        DungeonRun run = StoreRun([new PartyMember(Member, Guid.NewGuid())]);

        // Act
        Func<Task> act = () => Authorize(run.Id, null, allowRunsWithoutRoster: true);

        // Assert
        await act.Should().ThrowAsync<NotRunParticipantException>();
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task Handle_RunWithoutRoster_IsOpenOnlyWhenAllowed(bool allowed, bool expectedOpen)
    {
        // Arrange: a run of the REST sandbox.
        DungeonRun run = StoreRun(null);

        // Act
        Func<Task> act = () => Authorize(run.Id, MemberSubject, allowed);

        // Assert
        if (expectedOpen)
        {
            await act.Should().NotThrowAsync();
        }
        else
        {
            await act.Should().ThrowAsync<NotRunParticipantException>();
        }
    }

    [Fact]
    public async Task Handle_UnknownRun_IsNotFound()
    {
        // Act
        Func<Task> act = () =>
            Authorize(Guid.NewGuid(), MemberSubject, allowRunsWithoutRoster: true);

        // Assert
        await act.Should().ThrowAsync<KeyNotFoundException>();
    }

    private Task<Guid?> Authorize(
        Guid runId,
        string? externalUserId,
        bool allowRunsWithoutRoster
    ) =>
        _handler.Handle(
            new AuthorizeDungeonRunAccessQuery(runId, externalUserId, allowRunsWithoutRoster),
            TestContext.Current.CancellationToken
        );

    private DungeonRun StoreRun(IEnumerable<PartyMember>? party)
    {
        DungeonRun run = DungeonRun.Start(
            Guid.NewGuid(),
            Guid.NewGuid(),
            DungeonTestData.Generate(DungeonTestData.ReferenceSeed),
            DateTimeOffset.UtcNow,
            party
        );
        _dungeonRunRepositoryMock
            .Setup(repository => repository.GetByIdAsync(run.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(run);
        return run;
    }
}
