using Dungeon.Application.Models;
using Dungeon.Application.Ports;
using Dungeon.Domain.Entities;
using Dungeon.Domain.Enums;
using Dungeon.Domain.Mobs;
using Dungeon.Domain.Repositories;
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

        DungeonRun run = await dungeonRunRepository.GetRequiredAsync(
            request.RunId,
            cancellationToken
        );

        // The walkability rule lives in the domain: walls, obstacles, the void and anything
        // outside the floor raise InvalidMoveException (409) and leave the run untouched.
        // Then the mobs of the floor take their turn.
        // In Combat mode a contact opens an encounter instead (started in Combat after commit).
        GeneratedDungeon dungeon = dungeonProvider.Get(run);
        int floorBefore = run.CurrentFloor;
        int? roomBefore = RoomOfTheParty(run, dungeon);
        run.MoveHero(direction, dungeon, mobRules, encounterRules);

        // One shared position: a step through a door takes the whole party into the room.
        int? roomAfter = RoomOfTheParty(run, dungeon);
        if (roomAfter is int room && (roomAfter != roomBefore || run.CurrentFloor != floorBefore))
        {
            logger.Information(
                "Party of dungeon run {DungeonId} entered room {RoomId} of floor {Floor}.",
                run.Id,
                room,
                run.CurrentFloor
            );
        }

        return true;
    }

    /// <summary>The room the party stands in; null in a corridor or on an outer door.</summary>
    private static int? RoomOfTheParty(DungeonRun run, GeneratedDungeon dungeon) =>
        dungeon.Floors[run.CurrentFloor].GetRoomId(run.HeroPosition);
}
