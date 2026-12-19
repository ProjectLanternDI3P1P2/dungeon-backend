using System.Security.Cryptography;
using System.Text;

namespace Dungeon.Application.Features.DungeonRunUseCase.OpenChest;

/// <summary>
/// The idempotency key Rewards receives for a chest: a name-based UUID (RFC 9562 v8, SHA-256) of
/// run, floor and chest. Every attempt to open one chest of one run sends the same key, and
/// two runs of the same seed never share one.
/// </summary>
public static class ChestRewardCause
{
    private static readonly Guid Namespace = Guid.Parse("6f1c2a7e-3b9d-4c55-9a0e-d1e5c0b7a842");

    public static Guid For(Guid runId, int floor, Guid chestId)
    {
        byte[] name = Encoding.UTF8.GetBytes($"{runId:D}/{floor}/{chestId:D}");
        byte[] input = [.. Namespace.ToByteArray(bigEndian: true), .. name];
        byte[] hash = SHA256.HashData(input);

        byte[] bytes = hash[..16];
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x80);
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
        return new Guid(bytes, bigEndian: true);
    }
}
