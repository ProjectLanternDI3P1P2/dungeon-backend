using Dungeon.Application.Features.EncounterUseCase.MarkEncounterCombatStarted;
using Dungeon.Application.Features.EncounterUseCase.MarkEncounterCombatUnavailable;
using Dungeon.Application.Ports;
using Dungeon.Domain.Entities;
using Dungeon.Domain.Enums;
using Dungeon.Domain.Repositories;
using MediatR;
using ILogger = Serilog.ILogger;

namespace Dungeon.Application.Services;

/// <summary>
/// Runs after the command that detected the contact has committed: no network call ever
/// happens inside a transaction. The encounter id is the idempotency key of CreateCombat,
/// so retrying (Hub RetryEncounter, next JoinDungeon) never opens a second fight. A failed
/// call leaves the party blocked in a failed encounter: never a victory by default.
/// </summary>
public sealed class EncounterCombatStarter(
    IDungeonRunRepository repository,
    ICombatGateway combatGateway,
    ISender sender,
    ILogger logger
) : IEncounterCombatStarter
{
    public async Task<bool> StartPendingAsync(Guid runId, CancellationToken cancellationToken)
    {
        DungeonRun? run = await repository.GetByIdAsync(runId, cancellationToken);
        if (
            run?.OpenEncounter is not RunEncounter encounter
            || run.Status != DungeonRunStatus.Active
            || encounter.Status is not (EncounterStatus.Pending or EncounterStatus.Failed)
        )
        {
            return true;
        }

        var request = new CombatEncounterRequest(
            encounter.Id,
            run.Id,
            run.GameSessionId,
            encounter.Floor + 1,
            encounter.RoomId,
            encounter.Trigger == EncounterTrigger.Boss,
            [
                // Every living hero fights, wherever it stands; a ghost only watches.
                .. run
                    .Participants.Where(participant => !participant.IsGhost)
                    .Select(participant => new CombatEncounterHero(
                        participant.HeroId,
                        participant.CurrentHp,
                        participant.CurrentMana,
                        // A run from before the roster stored player ids has none: Combat refuses
                        // the empty id and the encounter waits as failed, like any contract mismatch.
                        participant.PlayerId
                            ?? Guid.Empty
                    )),
            ],
            [
                .. (
                    encounter.BossElementId is Guid boss
                        ? [new CombatEncounterMonster(boss, true)]
                        : Array.Empty<CombatEncounterMonster>()
                ),
                .. encounter.MobElementIds.Select(id => new CombatEncounterMonster(id, false)),
            ],
            run.DungeonLevel,
            [
                .. run
                    .Participants.Where(participant => participant.IsGhost)
                    .Select(participant => participant.PlayerId)
                    .OfType<Guid>(),
            ]
        );

        try
        {
            CombatOpening opened = await combatGateway.CreateCombatAsync(
                request,
                cancellationToken
            );
            Guid combatId = opened.CombatId;
            await sender.Send(
                new MarkEncounterCombatStartedCommand(
                    run.Id,
                    encounter.Id,
                    combatId,
                    opened.StartedAt,
                    opened.IsSimulated
                ),
                cancellationToken
            );
            logger.Information(
                "Encounter {EncounterId} of run {RunId} ({Trigger}, pack of {PackSize}) is combat {CombatId}.",
                encounter.Id,
                run.Id,
                encounter.Trigger,
                request.Monsters.Count,
                combatId
            );
            return true;
        }
        catch (CombatUnavailableException exception)
        {
            logger.Warning(
                exception,
                "Combat could not open the fight of encounter {EncounterId} of run {RunId}: the party waits for a retry.",
                encounter.Id,
                run.Id
            );
            await sender.Send(
                new MarkEncounterCombatUnavailableCommand(run.Id, encounter.Id),
                cancellationToken
            );
            return false;
        }
    }
}
