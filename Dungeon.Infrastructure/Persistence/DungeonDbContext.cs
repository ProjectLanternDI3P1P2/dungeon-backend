using Dungeon.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Dungeon.Infrastructure.Persistence;

public class DungeonDbContext(DbContextOptions<DungeonDbContext> options) : DbContext(options)
{
    public virtual DbSet<Player> Players { get; set; }

    public virtual DbSet<DungeonRun> DungeonRuns { get; set; }

    public DbSet<DungeonCommandReceipt> DungeonCommandReceipts => Set<DungeonCommandReceipt>();

    public DbSet<RunObservation> RunObservations => Set<RunObservation>();

    public virtual DbSet<OpenedChest> OpenedChests { get; set; }

    public virtual DbSet<OutboxMessage> OutboxMessages { get; set; }

    public DbSet<Presence.RunConnection> RunConnections => Set<Presence.RunConnection>();

    public DbSet<Presence.RunPresence> RunPresence => Set<Presence.RunPresence>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Applique toutes les configurations d'entités automatiquement
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(DungeonDbContext).Assembly);
        base.OnModelCreating(modelBuilder);
    }
}
