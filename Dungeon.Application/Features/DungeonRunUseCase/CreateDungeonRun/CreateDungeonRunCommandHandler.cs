using Dungeon.Application.Models;
using Dungeon.Application.Ports;
using Dungeon.Domain.Entities;
using Dungeon.Domain.Exceptions;
using Dungeon.Domain.Repositories;
using Dungeon.Domain.Services;
using Dungeon.Domain.Services.Generation;
using Dungeon.Domain.ValueObjects;
using FluentValidation;
using FluentValidation.Results;
using MediatR;

namespace Dungeon.Application.Features.DungeonRunUseCase.CreateDungeonRun;

public sealed class CreateDungeonRunCommandHandler(
    IDungeonRunRepository dungeonRunRepository,
    IDungeonProvider dungeonProvider,
    ISeedGenerator seedGenerator,
    DungeonSettings dungeonSettings,
    RunReservationPolicy reservationPolicy,
    IClock clock
) : IRequestHandler<CreateDungeonRunCommand>
{
    private const int MaximumSeedDraws = 5;

    public async Task Handle(CreateDungeonRunCommand request, CancellationToken cancellationToken)
    {
        // Only the creator of the game session starts it. Player checks it first; Dungeon
        // refuses it again so that no other caller can start a run on someone's behalf.
        if (
            request.RequestedByPlayerId is { } requestedBy
            && request.CreatorPlayerId is { } creator
            && requestedBy != creator
        )
        {
            throw new NotSessionCreatorException(request.GameSessionId, requestedBy);
        }

        await dungeonRunRepository.LockGameSessionAsync(request.GameSessionId, cancellationToken);
        if (await IsAlreadyStartedAsync(request, cancellationToken))
        {
            return;
        }

        // Checked after the replays above: a retry must not trip over its own heroes.
        IReadOnlyList<PartyMember> participants = request.Participants ?? [];
        await EnsureHeroesAreFreeAsync(participants, cancellationToken);

        (Seed seed, DungeonSettings settings, int generatorVersion) = request.Seed is null
            ? (
                await DrawUnusedSeedAsync(cancellationToken),
                dungeonSettings,
                DungeonGenerator.CurrentVersion
            )
            : await GetReplaySetupAsync(Seed.Parse(request.Seed), cancellationToken);

        // Generating here also proves the dungeon is valid before the run is stored.
        GeneratedDungeon dungeon = dungeonProvider.Get(seed, settings, generatorVersion);

        // A replay of a custom map must not grant a dungeon victory before floor four.
        if (participants.Count > 0 && dungeon.Floors.Count != DungeonSettings.DefaultFloorCount)
        {
            throw new ValidationException([
                new ValidationFailure(
                    nameof(request.Seed),
                    "Player runs require a four-floor dungeon."
                ),
            ]);
        }

        DateTimeOffset startedAt = clock.UtcNow;
        DungeonRun run = DungeonRun.Start(
            request.RunId,
            request.GameSessionId,
            dungeon,
            startedAt,
            participants,
            request.SandboxHeroIds,
            request.DungeonLevel
        );
        if (reservationPolicy.DeadlineFor(startedAt) is { } deadline)
        {
            run.Reserve(deadline);
        }

        await dungeonRunRepository.AddAsync(run, cancellationToken);

        // A locked party names the player of every hero; sandbox runs are not attributed. A
        // reserved run is announced when its party confirms it by joining, not before.
        if (run.HasRoster && !run.IsAwaitingConfirmation)
        {
            Dictionary<Guid, Guid> owners = participants.ToDictionary(
                member => member.HeroId,
                member => member.PlayerId
            );
            dungeonRunRepository.AddOutboxMessage(DungeonRunStartedMessage.Create(run, owners));
        }
    }

    /// <summary>
    /// Whether this start replays one already handled: the same run, or another run of the same
    /// game session. Refused when the run belongs to another session, or when Player retries a
    /// run whose reservation expired.
    /// </summary>
    private async Task<bool> IsAlreadyStartedAsync(
        CreateDungeonRunCommand request,
        CancellationToken cancellationToken
    )
    {
        DungeonRun? existing = await dungeonRunRepository.GetByIdAsync(
            request.RunId,
            cancellationToken
        );
        if (existing is not null)
        {
            if (existing.GameSessionId != request.GameSessionId)
            {
                throw new DungeonRunAlreadyExistsException(request.RunId);
            }

            // Player must not commit a session on a run whose party is already released.
            if (existing.HasReservationExpired)
            {
                throw new DungeonRunReservationExpiredException(existing.Id);
            }

            // Player calls this synchronously and may retry: the same request is a no-op.
            return true;
        }

        // A game session explores one dungeon (ADR-GLOB-011). Player may start it again
        // under another idempotency key, after losing the answer to the first call: the
        // run already started is kept, and the caller reads it back by game session.
        // A run whose reservation expired is not kept: the session gets a new run.
        return await dungeonRunRepository.FindByGameSessionIdAsync(
            request.GameSessionId,
            cancellationToken
        )
            is { HasReservationExpired: false };
    }

    /// <summary>A hero explores one active run at a time (ADR-GLOB-011).</summary>
    private async Task EnsureHeroesAreFreeAsync(
        IReadOnlyList<PartyMember> participants,
        CancellationToken cancellationToken
    )
    {
        if (participants.Count == 0)
        {
            return;
        }

        IReadOnlyList<Guid> busyHeroes = await dungeonRunRepository.FindHeroesInActiveRunAsync(
            [.. participants.Select(participant => participant.HeroId)],
            cancellationToken
        );
        if (busyHeroes.Count > 0)
        {
            throw new HeroAlreadyInActiveRunException(busyHeroes);
        }
    }

    /// <summary>
    /// Every new exploration gets a seed no run has used (US-DUNGEON-01). With 64 random bits a
    /// collision is already negligible; checking makes the rule hold by construction.
    /// </summary>
    private async Task<Seed> DrawUnusedSeedAsync(CancellationToken cancellationToken)
    {
        for (int draw = 0; draw < MaximumSeedDraws; draw++)
        {
            Seed candidate = seedGenerator.NewSeed();
            if (
                await dungeonRunRepository.FindLatestBySeedAsync(candidate, cancellationToken)
                is null
            )
            {
                return candidate;
            }
        }

        throw new InvalidOperationException(
            $"No unused seed found after {MaximumSeedDraws} draws: the seed generator is broken."
        );
    }

    /// <summary>A replayed seed reuses the settings and version of its first run, so it is the same dungeon.</summary>
    private async Task<(Seed, DungeonSettings, int)> GetReplaySetupAsync(
        Seed seed,
        CancellationToken cancellationToken
    )
    {
        DungeonRun? original = await dungeonRunRepository.FindLatestBySeedAsync(
            seed,
            cancellationToken
        );

        return original is null
            ? (seed, dungeonSettings, DungeonGenerator.CurrentVersion)
            : (seed, original.Settings, original.GeneratorVersion);
    }
}
