using Dungeon.Domain.Entities;
using Dungeon.Infrastructure.Persistence.Presence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Dungeon.Infrastructure.Persistence.Configurations;

public sealed class RunConnectionConfiguration : IEntityTypeConfiguration<RunConnection>
{
    public void Configure(EntityTypeBuilder<RunConnection> builder)
    {
        builder.ToTable("DungeonRunConnections");
        builder.HasKey(connection => new { connection.RunId, connection.ConnectionId });
        builder.Property(connection => connection.ConnectionId).HasMaxLength(128);
        builder.HasIndex(connection => new { connection.RunId, connection.PlayerId });
        builder
            .HasOne<DungeonRun>()
            .WithMany()
            .HasForeignKey(connection => connection.RunId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class RunPresenceConfiguration : IEntityTypeConfiguration<RunPresence>
{
    public void Configure(EntityTypeBuilder<RunPresence> builder)
    {
        builder.ToTable("DungeonRunPresence");
        builder.HasKey(presence => new { presence.RunId, presence.PlayerId });
        builder
            .HasOne<DungeonRun>()
            .WithMany()
            .HasForeignKey(presence => presence.RunId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
