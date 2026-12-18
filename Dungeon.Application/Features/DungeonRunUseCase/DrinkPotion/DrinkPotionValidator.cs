using FluentValidation;

namespace Dungeon.Application.Features.DungeonRunUseCase.DrinkPotion;

public sealed class DrinkPotionValidator : AbstractValidator<DrinkPotionCommand>
{
    public DrinkPotionValidator()
    {
        RuleFor(command => command.RunId).NotEmpty().WithMessage("RunId is required.");
        RuleFor(command => command.CommandId).NotEmpty().WithMessage("CommandId is required.");
        RuleFor(command => command.ItemInstanceId)
            .NotEmpty()
            .WithMessage("ItemInstanceId is required.");
    }
}
