using System.Collections.Concurrent;
using Grpc.Core;
using Reward.Contracts.V1;

namespace Dungeon.Test.TestSupport;

internal sealed class RunInventoryRecorder : RewardInventoryService.RewardInventoryServiceClient
{
    public ConcurrentQueue<OpenRunInventoryRequest> Openings { get; } = new();
    public ConcurrentQueue<CloseRunInventoryRequest> Closures { get; } = new();
    public bool Unavailable { get; set; }

    public override AsyncUnaryCall<OpenRunInventoryReply> OpenRunInventoryAsync(
        OpenRunInventoryRequest request,
        CallOptions options
    )
    {
        Openings.Enqueue(request);
        return Reply(new OpenRunInventoryReply { Opened = true });
    }

    public override AsyncUnaryCall<CloseRunInventoryReply> CloseRunInventoryAsync(
        CloseRunInventoryRequest request,
        CallOptions options
    )
    {
        Closures.Enqueue(request);
        return Reply(new CloseRunInventoryReply { Closed = true });
    }

    public override AsyncUnaryCall<ActiveEquipmentReply> GetActiveEquipmentAsync(
        GetActiveEquipmentRequest request,
        CallOptions options
    ) => Reply(new ActiveEquipmentReply { HeroId = request.HeroId });

    private AsyncUnaryCall<T> Reply<T>(T response) =>
        new(
            Unavailable
                ? Task.FromException<T>(
                    new RpcException(new Status(StatusCode.Unavailable, "Reward offline"))
                )
                : Task.FromResult(response),
            Task.FromResult(new Metadata()),
            () => Status.DefaultSuccess,
            () => [],
            () => { }
        );
}
