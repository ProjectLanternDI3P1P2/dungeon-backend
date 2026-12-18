using Dungeon.Application.Models;
using Dungeon.Application.Ports;
using Dungeon.Infrastructure.Persistence;
using Dungeon.Test.TestSupport;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Dungeon.Test.Integration;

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

            // Runs start confirmed, as before the saga, so that the tests of a started run need
            // no join first. Replaced here, not through configuration: Program reads the
            // reservation settings while registering services, before the in-memory values
            // above apply. DungeonRunReservationIntegrationTests reserves its runs itself and
            // checks the saga against PostgreSQL, without a sweeper racing it.
            services.RemoveAll<RunReservationPolicy>();
            services.AddSingleton(RunReservationPolicy.Disabled);
            foreach (
                ServiceDescriptor sweeper in services
                    .Where(descriptor =>
                        descriptor.ServiceType == typeof(IHostedService)
                        && descriptor.ImplementationType?.Name == "DungeonRunReservationSweeper"
                    )
                    .ToList()
            )
            {
                services.Remove(sweeper);
            }
            configureServices?.Invoke(services);
        });
    }
}
