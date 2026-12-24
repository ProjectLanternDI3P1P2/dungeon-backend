using Dungeon.Application.Features.DungeonRunUseCase.DrinkPotion;
using Dungeon.Application.Ports;
using Dungeon.Domain.Entities;
using Dungeon.Domain.Enums;
using Dungeon.Domain.Exceptions;
using Dungeon.Domain.Mobs;
using Dungeon.Domain.Repositories;
using Dungeon.Domain.Services;
using Dungeon.Domain.ValueObjects;
using Dungeon.Test.TestSupport;
using FluentAssertions;
using Moq;

namespace Dungeon.Test.Features.DungeonRunUseCase.DrinkPotion;

public sealed class DrinkPotionCommandHandlerTests
{
    private const string Subject = "second";
    private static readonly Guid PlayerId = Guid.NewGuid();
    private static readonly Guid HeroId = Guid.NewGuid();
    private static readonly Guid LeaderHeroId = Guid.NewGuid();
    private static readonly Guid PotionId = Guid.NewGuid();

    private readonly Mock<IDungeonRunRepository> _repository = new();
    private readonly Mock<IPlayerIdentityClient> _identity = new();
    private readonly Mock<IHeroMaximumsClient> _maximums = new();
    private readonly Mock<IRewardClient> _rewards = new();
    private readonly GeneratedDungeon _dungeon = DungeonTestData.Arena(
        ["####", "#Hz#", "####"],
        new RoomBounds(1, 1, 2, 1)
    );
    private readonly DrinkPotionCommandHandler _handler;

    public DrinkPotionCommandHandlerTests()
    {
        RegisteringTheCommandReturns(true);
        _identity
            .Setup(x => x.ResolvePlayerIdAsync(Subject, It.IsAny<CancellationToken>()))
            .ReturnsAsync(PlayerId);
        _identity
            .Setup(x => x.ResolvePlayerIdAsync("outsider", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Guid.NewGuid());
        _maximums
            .Setup(x => x.GetMaximumsAsync(HeroId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new HeroMaximums(100, 60));
        _handler = new DrinkPotionCommandHandler(
            _repository.Object,
            _identity.Object,
            _maximums.Object,
            _rewards.Object,
            Mock.Of<IClock>(c => c.UtcNow == DateTimeOffset.UnixEpoch)
        );
    }

    [Fact]
    public async Task Handle_HurtHero_DrinksForTheCallerWithAKeyOfThisRun()
    {
        // Arrange
        DungeonRun run = PartyRun(hp: 40, mana: 60);
        DrinkPotionCommand command = Command(run);
        _rewards
            .Setup(x =>
                x.UseRunConsumableAsync(
                    HeroId,
                    PotionId,
                    new ConsumableUse(run.Id, command.CommandId, PlayerId),
                    new[] { PotionEffectKind.RestoreHp },
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(
                new ConsumedPotion([new PotionEffect(PotionEffectKind.RestoreHp, true, 25)])
            );

        // Act
        bool applied = await _handler.Handle(command, TestContext.Current.CancellationToken);

        // Assert
        applied.Should().BeTrue();
        run.Participants.Single(x => x.HeroId == HeroId).CurrentHp.Should().Be(65);
        run.Participants.Single(x => x.HeroId == LeaderHeroId).CurrentHp.Should().Be(40);
        _repository.Verify(x =>
            x.TryRegisterCommandAsync(
                new DungeonCommandReceipt(run.Id, command.CommandId, $"drink:{PotionId}"),
                It.IsAny<CancellationToken>()
            )
        );
    }

    [Fact]
    public async Task Handle_Replay_ChangesNothing()
    {
        // Arrange
        DungeonRun run = PartyRun(hp: 40, mana: 60);
        RegisteringTheCommandReturns(false);

        // Act
        bool applied = await _handler.Handle(Command(run), TestContext.Current.CancellationToken);

        // Assert
        applied.Should().BeFalse();
        _rewards.VerifyNoOtherCalls();
    }

    [Fact]
    public Task Handle_GhostCannotReviveWithAPotion() =>
        RefusesBeforeRewardsAsync<GhostCannotInteractException>(Command(PartyRun(hp: 0, mana: 60)));

    [Fact]
    public Task Handle_BothGaugesFull_TakesNoPotion() =>
        RefusesBeforeRewardsAsync<PotionRefusedException>(Command(PartyRun(hp: 100, mana: 60)));

    [Fact]
    public Task Handle_RunOver_TakesNoPotion()
    {
        DungeonRun run = PartyRun(hp: 40, mana: 60);
        run.Abandon();
        return RefusesBeforeRewardsAsync<DungeonRunNotActiveException>(Command(run));
    }

    [Fact]
    public Task Handle_EncounterNotResolved_TakesNoPotion() =>
        RefusesBeforeRewardsAsync<EncounterInProgressException>(Command(FightingRun()));

    [Theory]
    [InlineData(null)]
    [InlineData("outsider")]
    public Task Handle_CallerOutsideTheParty_TakesNoPotion(string? subject) =>
        RefusesBeforeRewardsAsync<NotRunParticipantException>(
            Command(PartyRun(hp: 40, mana: 60)) with
            {
                ExternalUserId = subject,
            }
        );

    [Fact]
    public Task Handle_RunWithoutRoster_TakesNoPotion() =>
        RefusesBeforeRewardsAsync<PotionRefusedException>(
            Command(
                DungeonRun.Start(
                    Guid.NewGuid(),
                    Guid.NewGuid(),
                    _dungeon,
                    DateTimeOffset.UtcNow,
                    sandboxHeroIds: [HeroId]
                )
            )
        );

    [Fact]
    public Task Handle_PlayerUnavailable_TakesNoPotion()
    {
        _maximums
            .Setup(x => x.GetMaximumsAsync(HeroId, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ServiceUnavailableException("Player"));
        return RefusesBeforeRewardsAsync<ServiceUnavailableException>(
            Command(PartyRun(hp: 40, mana: 60))
        );
    }

    [Fact]
    public void Validate_EmptyItem_IsInvalid() =>
        new DrinkPotionValidator()
            .Validate(new DrinkPotionCommand(Guid.NewGuid(), Guid.Empty, Subject, Guid.NewGuid()))
            .Errors.Should()
            .ContainSingle()
            .Which.PropertyName.Should()
            .Be(nameof(DrinkPotionCommand.ItemInstanceId));

    private async Task RefusesBeforeRewardsAsync<TException>(DrinkPotionCommand command)
        where TException : Exception
    {
        Func<Task> act = () => _handler.Handle(command, TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<TException>();
        _rewards.VerifyNoOtherCalls();
    }

    private void RegisteringTheCommandReturns(bool isNew) =>
        _repository
            .Setup(x =>
                x.TryRegisterCommandAsync(
                    It.IsAny<DungeonCommandReceipt>(),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(isNew);

    private DrinkPotionCommand Command(DungeonRun run)
    {
        _repository
            .Setup(x => x.GetByIdAsync(run.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(run);
        return new DrinkPotionCommand(run.Id, PotionId, Subject, Guid.NewGuid());
    }

    /// <summary>A run back from a fight that left both heroes with these gauges.</summary>
    private DungeonRun PartyRun(int hp, int mana)
    {
        DungeonRun run = FightingRun();
        run.ResolveEncounter(
            run.OpenEncounter!.Id,
            Guid.NewGuid(),
            EncounterOutcome.Fled,
            [
                new HeroFinalState(LeaderHeroId, Math.Max(1, hp), mana, false),
                new HeroFinalState(HeroId, hp, mana, false),
            ],
            [],
            _dungeon
        );
        return run;
    }

    private DungeonRun FightingRun()
    {
        DungeonRun run = DungeonRun.Start(
            Guid.NewGuid(),
            Guid.NewGuid(),
            _dungeon,
            DateTimeOffset.UtcNow,
            [new PartyMember(Guid.NewGuid(), LeaderHeroId), new PartyMember(PlayerId, HeroId)]
        );
        run.MoveHero(
            Direction.East,
            _dungeon,
            MobRules.Default,
            new EncounterRules(EncounterMode.Combat, 1, 6)
        );
        return run;
    }
}
