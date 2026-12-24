using Dungeon.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Dungeon.Infrastructure.Persistence.Configurations;

public sealed class RunObservationConfiguration : IEntityTypeConfiguration<RunObservation>
{
    public void Configure(EntityTypeBuilder<RunObservation> builder)
    {
        builder.ToTable("DungeonRunObservations");
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Id).ValueGeneratedOnAdd();
        builder.Property(row => row.Data).HasColumnType("jsonb");
        builder.HasIndex(row => new { row.RunId, row.Id });
        builder
            .HasOne<DungeonRun>()
            .WithMany()
            .HasForeignKey(row => row.RunId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
