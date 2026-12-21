using Dungeon.Application.Models;
using Dungeon.Application.Ports;
using Dungeon.Domain.Entities;
using Dungeon.Domain.Enums;
using Dungeon.Domain.Mobs;
using Dungeon.Domain.Repositories;
using Dungeon.Domain.Services;
using Dungeon.Domain.ValueObjects;
using FluentValidation;
using FluentValidation.Results;
using MediatR;
using ILogger = Serilog.ILogger;

namespace Dungeon.Application.Features.DungeonRunUseCase.MoveHero;

public sealed class MoveHeroCommandHandler(
    IDungeonRunRepository dungeonRunRepository,
    IDungeonProvider dungeonProvider,
    MobRules mobRules,
    EncounterRules encounterRules,
    IClock clock,
    ILogger logger
) : IRequestHandler<MoveHeroCommand, bool>
{
    public async Task<bool> Handle(MoveHeroCommand request, CancellationToken cancellationToken)
    {
        // The validator has already rejected unknown directions (422). A command that skipped
        // it is refused the same way, instead of moving the hero in the default direction.
        if (!DungeonContract.TryParseDirection(request.Direction, out Direction direction))
        {
            throw new ValidationException([
                new ValidationFailure(
                    nameof(request.Direction),
                    MoveHeroValidator.DirectionMessage
                ),
            ]);
        }

        var receipt = new DungeonCommandReceipt(
            request.RunId,
            request.CommandId,
            $"move:{direction}"
        );
        if (!await dungeonRunRepository.TryRegisterCommandAsync(receipt, cancellationToken))
        {
            return false;
        }

        // Two heroes stepping at once take turns, instead of one step being refused as a conflict.
        await dungeonRunRepository.LockAsync(request.RunId, cancellationToken);
        DungeonRun run = await dungeonRunRepository.GetRequiredAsync(
            request.RunId,
            cancellationToken
        );

        GeneratedDungeon dungeon = dungeonProvider.Get(run);
        DateTimeOffset now = clock.UtcNow;
        // The gate countdown ran out before this step: the party goes down, and the step, meant
        // for the floor above, is not played. The client sees the new floor and moves again.
        if (run.ApplyGateDeadline(now, dungeon))
        {
            return true;
        }

        // The walkability rule lives in the domain: walls, obstacles, the void and anything
        // outside the floor raise InvalidMoveException (409) and leave the run untouched.
        // Then the mobs of the floor take their turn.
        // In Combat mode a contact opens an encounter instead (started in Combat after commit).
        int floorBefore = run.CurrentFloor;
        int? roomBefore = RoomOfHero(run, dungeon, request.PlayerId);
        run.MoveHero(direction, dungeon, mobRules, encounterRules, request.PlayerId, now);

        int? roomAfter = RoomOfHero(run, dungeon, request.PlayerId);
        if (roomAfter is int room && (roomAfter != roomBefore || run.CurrentFloor != floorBefore))
        {
            logger.Information(
                "Hero in dungeon run {DungeonId} entered room {RoomId} of floor {Floor}.",
                run.Id,
                room,
                run.CurrentFloor
            );
        }

        return true;
    }

    private static int? RoomOfHero(DungeonRun run, GeneratedDungeon dungeon, Guid? playerId)
    {
        Position position = playerId is Guid player
            ? run.Participants.FirstOrDefault(hero => hero.PlayerId == player)?.Position
                ?? run.HeroPosition
            : run.HeroPosition;
        return dungeon.Floors[run.CurrentFloor].GetRoomId(position);
    }
}
