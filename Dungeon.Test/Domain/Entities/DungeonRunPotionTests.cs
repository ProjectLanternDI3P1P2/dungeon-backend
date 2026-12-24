using Dungeon.Domain.Entities;
using Dungeon.Domain.Enums;
using Dungeon.Domain.Exceptions;
using Dungeon.Domain.Mobs;
using Dungeon.Domain.ValueObjects;
using Dungeon.Test.TestSupport;
using FluentAssertions;

namespace Dungeon.Test.Domain.Entities;

/// <summary>A hero drinks a potion out of a fight.</summary>
public sealed class DungeonRunPotionTests
{
    private static readonly Guid HeroId = Guid.Parse("00000000-0000-0000-0000-00000000aaaa");
    private static readonly Guid OtherHeroId = Guid.Parse("00000000-0000-0000-0000-00000000bbbb");
    private static readonly HeroMaximums Maximums = new(99, 60);

    private readonly GeneratedDungeon _dungeon = DungeonTestData.Arena(
        ["#######", "#Hz..z#", "#######"],
        new RoomBounds(1, 1, 5, 1)
    );
    private readonly DungeonRun _run;

    public DungeonRunPotionTests()
    {
        _run = DungeonRun.Start(
            Guid.NewGuid(),
            Guid.NewGuid(),
            _dungeon,
            DateTimeOffset.UtcNow,
            [new PartyMember(Guid.NewGuid(), HeroId), new PartyMember(Guid.NewGuid(), OtherHeroId)]
        );
    }

    [Fact]
    public void DrinkPotion_HealthAndMana_RestoresOnlyThatHeroWithoutATurn()
    {
        // Arrange
        EndAFightWith(hp: 40, mana: 10);
        int turn = _run.Turn;
        var mobs = _run.MobsInOrder()
            .Select(mob => (mob.Position, mob.IsActive, mob.SkipsNextTurn));
        var before = mobs.ToArray();

        // Act
        Drink(
            new PotionEffect(PotionEffectKind.RestoreHp, false, 25),
            new PotionEffect(PotionEffectKind.RestoreMana, true, 50)
        );

        // Assert
        Hero(HeroId).CurrentHp.Should().Be(65);
        Hero(HeroId).CurrentMana.Should().Be(40);
        Hero(OtherHeroId).CurrentHp.Should().Be(40);
        Hero(OtherHeroId).CurrentMana.Should().Be(10);
        _run.Turn.Should().Be(turn);
        mobs.Should().Equal(before);
    }

    [Theory]
    [InlineData(99, true, 25, 25)] // 24.75
    [InlineData(99, true, 50, 50)] // 49.5: the nearest even number, as in Combat
    [InlineData(97, true, 50, 48)] // 48.5
    [InlineData(99, false, 2.5, 2)]
    [InlineData(99, false, -5, 0)]
    [InlineData(99, false, double.NaN, 0)]
    [InlineData(99, false, 1e300, 98)]
    public void DrinkPotion_Amount_IsRoundedAsInCombatAndCappedAtTheMaximum(
        int maximum,
        bool percent,
        double value,
        int expectedGain
    )
    {
        // Arrange
        EndAFightWith(hp: 1, mana: 1);

        // Act
        _run.DrinkPotion(
            HeroId,
            [new PotionEffect(PotionEffectKind.RestoreHp, percent, value)],
            new HeroMaximums(maximum, 60)
        );

        // Assert
        Hero(HeroId).CurrentHp.Should().Be(1 + expectedGain);
    }

    [Fact]
    public void DrinkPotion_GaugeAboveTheMaximum_IsNeverLowered()
    {
        // Arrange
        EndAFightWith(hp: 120, mana: 10);

        // Act
        Drink(
            new PotionEffect(PotionEffectKind.RestoreHp, false, 25),
            new PotionEffect(PotionEffectKind.RestoreMana, false, 25)
        );

        // Assert
        Hero(HeroId).CurrentHp.Should().Be(120);
        Hero(HeroId).CurrentMana.Should().Be(35);
    }

    [Theory]
    [InlineData(99, 60, new PotionEffectKind[0])]
    [InlineData(120, 60, new PotionEffectKind[0])]
    [InlineData(98, 60, new[] { PotionEffectKind.RestoreHp })]
    [InlineData(99, 59, new[] { PotionEffectKind.RestoreMana })]
    [InlineData(1, 0, new[] { PotionEffectKind.RestoreHp, PotionEffectKind.RestoreMana })]
    public void UsefulEffects_AfterAFight_AreThoseOfTheGaugesNotFull(
        int hp,
        int mana,
        PotionEffectKind[] expected
    )
    {
        EndAFightWith(hp, mana);

        Hero(HeroId).UsefulEffects(Maximums).Should().Equal(expected);
    }

    [Fact]
    public void DrinkPotion_HeroWhoNeverFought_IsFullAndStaysSo()
    {
        Hero(HeroId).UsefulEffects(Maximums).Should().BeEmpty();

        Drink(new PotionEffect(PotionEffectKind.RestoreHp, false, 25));

        Hero(HeroId).CurrentHp.Should().BeNull();
    }

    [Fact]
    public void DrinkPotion_DuringAnEncounter_IsRefused()
    {
        StartAFight();

        Action act = () => Drink(new PotionEffect(PotionEffectKind.RestoreHp, false, 25));

        act.Should().Throw<EncounterInProgressException>();
    }

    [Fact]
    public void DrinkPotion_RunOver_IsRefused()
    {
        _run.Abandon();

        Action act = () => Drink(new PotionEffect(PotionEffectKind.RestoreHp, false, 25));

        act.Should().Throw<DungeonRunNotActiveException>();
    }

    private void Drink(params PotionEffect[] effects) =>
        _run.DrinkPotion(HeroId, effects, Maximums);

    private RunParticipant Hero(Guid heroId) =>
        _run.Participants.Single(member => member.HeroId == heroId);

    private void StartAFight() =>
        _run.MoveHero(
            Direction.East,
            _dungeon,
            MobRules.Default,
            new EncounterRules(EncounterMode.Combat, 1, 6)
        );

    private void EndAFightWith(int hp, int mana)
    {
        StartAFight();
        _run.ResolveEncounter(
            _run.OpenEncounter!.Id,
            Guid.NewGuid(),
            EncounterOutcome.Fled,
            [
                new HeroFinalState(HeroId, hp, mana, false),
                new HeroFinalState(OtherHeroId, hp, mana, false),
            ],
            [],
            _dungeon
        );
    }
}
