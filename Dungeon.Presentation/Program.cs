using Dungeon.Application;
using Dungeon.Infrastructure;
using Dungeon.Infrastructure.Persistence;
using Dungeon.Infrastructure.Persistence.Seeding;
using Dungeon.Presentation.Extensions;
using Dungeon.Presentation.Hubs;
using Microsoft.EntityFrameworkCore;

bool migrateOnly = args.Contains("--migrate", StringComparer.Ordinal);
var builder = WebApplication.CreateBuilder(
    args.Where(argument => argument != "--migrate").ToArray()
);

builder.ConfigureApi();

builder
    .Services.AddInfrastructureServices(builder.Configuration, builder.Environment.IsDevelopment())
    .AddApplicationServices()
    // Needs the presence store of the infrastructure.
    .AddScoped<IRunPresenceTracker, RunPresenceTracker>();

var app = builder.Build();

if (migrateOnly)
{
    await using (AsyncServiceScope scope = app.Services.CreateAsyncScope())
    {
        DungeonDbContext database = scope.ServiceProvider.GetRequiredService<DungeonDbContext>();
        if (!database.Database.GetMigrations().Any())
        {
            throw new InvalidOperationException(
                "No database migrations are packaged in this image."
            );
        }

        await database.Database.MigrateAsync();
    }
    app.Logger.LogInformation("Database migrations completed; exiting without starting the API.");
    await app.DisposeAsync();
    return;
}

app.EnsureRedisBackplaneConfigured();

if (app.Environment.IsDevelopment())
{
    await app.Services.MigrateAndSeedDevelopmentDataAsync();
}

app.ConfigureStart();

await app.RunAsync();
