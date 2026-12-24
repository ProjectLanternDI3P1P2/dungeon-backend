using Dungeon.Application.Ports;
using Dungeon.Infrastructure.Persistence;
using Dungeon.Test.TestSupport;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Reward.Contracts.V1;

namespace Dungeon.Test.Integration;

/// <param name="configureServices">Replaces services after the application registered them (fakes).</param>
public sealed class DungeonWebApplicationFactory(
    string connectionString,
    Action<IServiceCollection>? configureServices = null
) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration(configuration =>
            configuration.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["ConnectionStrings:DefaultConnection"] = connectionString,
                    ["RabbitMq:Enabled"] = "false",
                    ["GateTimer:Enabled"] = "false",
                    // The sandbox runs of the tests have no party; runs with one stay locked.
                    ["DungeonHub:AllowRunsWithoutRoster"] = "true",
                }
            )
        );
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<DungeonDbContext>>();
            services.RemoveAll<DungeonDbContext>();
            services.RemoveAll<IOptions<DatabaseOptions>>();
            services.AddSingleton<IOptions<DatabaseOptions>>(
                Options.Create(new DatabaseOptions { DefaultConnection = connectionString })
            );
            services.AddDbContext<DungeonDbContext>(options => options.UseNpgsql(connectionString));

            // Player is not running: the tests choose what it would answer.
            services.RemoveAll<IHeroAppearanceClient>();
            services.AddSingleton<FakeHeroAppearanceClient>();
            services.AddSingleton<IHeroAppearanceClient>(provider =>
                provider.GetRequiredService<FakeHeroAppearanceClient>()
            );
            // A test player connects with its player id as X-User-Id.
            services.RemoveAll<IPlayerIdentityClient>();
            services.AddSingleton<IPlayerIdentityClient, PlayerIdAsUserIdIdentityClient>();
            services.RemoveAll<RewardInventoryService.RewardInventoryServiceClient>();
            services.AddSingleton<
                RewardInventoryService.RewardInventoryServiceClient,
                RunInventoryRecorder
            >();
        });
        if (configureServices is not null)
        {
            builder.ConfigureTestServices(configureServices);
        }
    }
}
