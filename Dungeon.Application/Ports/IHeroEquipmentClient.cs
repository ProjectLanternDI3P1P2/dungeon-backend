namespace Dungeon.Application.Ports;

public sealed record HeroEquipmentItem(string Type, string Name, string Rarity)
{
    public string VisualKey { get; init; } = string.Empty;
}

public interface IHeroEquipmentClient
{
    Task<IReadOnlyList<HeroEquipmentItem>?> GetEquipmentAsync(
        Guid heroId,
        CancellationToken cancellationToken
    );
}
