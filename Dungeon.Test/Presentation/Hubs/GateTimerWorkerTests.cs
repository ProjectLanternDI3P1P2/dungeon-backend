using Dungeon.Application.Features.DungeonRunUseCase.CloseGate;
using Dungeon.Application.Features.DungeonRunUseCase.GetDungeonRunById;
using Dungeon.Domain.Repositories;
using Dungeon.Domain.Services;
using Dungeon.Presentation.Hubs;
using FluentAssertions;
using MediatR;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Serilog.Core;

namespace Dungeon.Test.Presentation.Hubs;

public sealed class GateTimerWorkerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);
    private readonly CancellationToken _token = TestContext.Current.CancellationToken;
    private readonly Mock<IDungeonRunRepository> _repository = new();
    private readonly Mock<ISender> _sender = new();
    private readonly Mock<IDungeonClient> _group = new();
    private readonly Mock<IHubClients<IDungeonClient>> _clients = new();
    private readonly GateTimerWorker _worker;

    public GateTimerWorkerTests()
    {
        ServiceProvider services = new ServiceCollection()
            .AddSingleton(_repository.Object)
            .AddSingleton(_sender.Object)
            .AddSingleton(Mock.Of<IClock>(clock => clock.UtcNow == Now))
            .BuildServiceProvider();
        var hub = new Mock<IHubContext<DungeonHub, IDungeonClient>>();
        hub.SetupGet(value => value.Clients).Returns(_clients.Object);
        _worker = new GateTimerWorker(
            services.GetRequiredService<IServiceScopeFactory>(),
            hub.Object,
            Logger.None
        );
    }

    [Fact]
    public async Task ADueGate_TakesThePartyDownAndTheGroupHearsIt()
    {
        Guid runId = Guid.NewGuid();
        Due(runId);
        var snapshot = new GetDungeonRunByIdResult { Id = runId, CurrentFloor = 1 };
        _sender
            .Setup(sender =>
                sender.Send(It.IsAny<CloseGateCommand>(), It.IsAny<CancellationToken>())
            )
            .ReturnsAsync(true);
        _sender
            .Setup(sender =>
                sender.Send(It.IsAny<GetDungeonRunByIdQuery>(), It.IsAny<CancellationToken>())
            )
            .ReturnsAsync(snapshot);
        _clients
            .Setup(clients => clients.Group(DungeonHub.GroupName(runId)))
            .Returns(_group.Object);

        int closed = await _worker.CloseDueGatesAsync(_token);

        closed.Should().Be(1);
        _group.Verify(group => group.DungeonStateChanged(snapshot), Times.Once);
    }

    [Fact]
    public async Task AGateAnotherInstanceAlreadyClosed_IsLeftAlone()
    {
        Due(Guid.NewGuid());
        _sender
            .Setup(sender =>
                sender.Send(It.IsAny<CloseGateCommand>(), It.IsAny<CancellationToken>())
            )
            .ReturnsAsync(false);

        (await _worker.CloseDueGatesAsync(_token)).Should().Be(0);

        _clients.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task AConcurrentUpdate_IsSkippedNotFatal()
    {
        Due(Guid.NewGuid());
        _sender
            .Setup(sender =>
                sender.Send(It.IsAny<CloseGateCommand>(), It.IsAny<CancellationToken>())
            )
            .ThrowsAsync(new DbUpdateConcurrencyException());

        (await _worker.CloseDueGatesAsync(_token)).Should().Be(0);
    }

    [Fact]
    public async Task OneFailingRun_DoesNotStopTheOthers()
    {
        Guid bad = Guid.NewGuid();
        Guid good = Guid.NewGuid();
        Due(bad, good);
        _sender
            .Setup(sender =>
                sender.Send(
                    It.Is<CloseGateCommand>(c => c.RunId == bad),
                    It.IsAny<CancellationToken>()
                )
            )
            .ThrowsAsync(new InvalidOperationException("boom"));
        _sender
            .Setup(sender =>
                sender.Send(
                    It.Is<CloseGateCommand>(c => c.RunId == good),
                    It.IsAny<CancellationToken>()
                )
            )
            .ReturnsAsync(true);
        _sender
            .Setup(sender =>
                sender.Send(It.IsAny<GetDungeonRunByIdQuery>(), It.IsAny<CancellationToken>())
            )
            .ReturnsAsync(new GetDungeonRunByIdResult { Id = good });
        _clients.Setup(clients => clients.Group(DungeonHub.GroupName(good))).Returns(_group.Object);

        (await _worker.CloseDueGatesAsync(_token)).Should().Be(1);
    }

    [Fact]
    public async Task NothingDue_DoesNothing()
    {
        Due();

        (await _worker.CloseDueGatesAsync(_token)).Should().Be(0);

        _sender.VerifyNoOtherCalls();
    }

    private void Due(params Guid[] ids) =>
        _repository
            .Setup(repository =>
                repository.ListGateDueAsync(Now, It.IsAny<int>(), It.IsAny<CancellationToken>())
            )
            .ReturnsAsync(ids);
}
