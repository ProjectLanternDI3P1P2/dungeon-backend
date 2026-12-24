using Dungeon.Domain.Enums;
using FluentValidation;

namespace Dungeon.Application.Features.EncounterUseCase.ResolveEncounter;

public sealed class ResolveEncounterValidator : AbstractValidator<ResolveEncounterCommand>
{
    public ResolveEncounterValidator()
    {
        RuleFor(command => command.RunId).NotEmpty();
        RuleFor(command => command.EncounterId).NotEmpty();
        RuleFor(command => command.CombatId).NotEmpty();
        RuleFor(command => command.Outcome).IsInEnum();
        RuleFor(command => command.StartedAt)
            .Must((command, start) => !start.HasValue || start <= command.EndedAt)
            .WithMessage("A dated combat start requires an end at or after the start.");
        RuleFor(command => command.DefeatedElementIds)
            .Must(elements =>
                !elements.Contains(Guid.Empty) && elements.Distinct().Count() == elements.Count
            )
            .WithMessage("Each defeated element must be identified once.");
        RuleFor(command => command.Heroes)
            .Must(heroes =>
                heroes.All(h =>
                    h.CurrentHp >= 0 && h.CurrentMana >= 0 && h.KnockedOut == (h.CurrentHp == 0)
                )
            )
            .When(command => command.StartedAt.HasValue || command.IsSimulated.HasValue)
            .WithMessage("Reported resources and knockout state must agree.");
        RuleFor(command => command.Heroes)
            .NotEmpty()
            .Must(heroes => heroes.DistinctBy(hero => hero.HeroId).Count() == heroes.Count)
            .WithMessage("A combat report must list each hero once.");
        RuleFor(command => command.Heroes)
            .Must(heroes => heroes.Any(hero => hero.IsStanding))
            .When(command => command.Outcome == EncounterOutcome.Won)
            .WithMessage("A victory requires at least one standing hero.");
    }
}
