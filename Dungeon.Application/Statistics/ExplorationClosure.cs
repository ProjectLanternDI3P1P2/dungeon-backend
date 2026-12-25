using System.Text.Json;
using System.Text.Json.Nodes;
using Dungeon.Domain.Entities;
using Dungeon.Domain.Enums;
using Dungeon.Domain.Repositories;
using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using Leaderboard.Contracts.Collection.V1;

namespace Dungeon.Application.Statistics;

/// <summary>
/// Close with D02 in the same transaction. The journal's database IDs give a total order
/// under the run lock. Only accepted actions appear, so stream sequences have no retry gaps.
/// </summary>
internal sealed class ExplorationClosure(DungeonRun run, OutboxMessage terminal)
{
    private static readonly JsonSerializerOptions StreamOptions = new()
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };
    private const int StepsPerRecord = 128;
    private const int MaxBatchBytes = 256 * 1024;
    private readonly Dictionary<string, int> counts = new()
    {
        ["D03"] = 0,
        ["D05"] = 0,
        ["D06"] = 0,
        ["D07"] = 0,
        ["D08"] = 0,
        ["D09"] = 0,
        ["D11"] = 0,
    };
    private readonly Dictionary<Guid, int> movement = [];
    private readonly Dictionary<(Guid Hero, int Floor), JsonArray> steps = [];
    private readonly List<EvidenceRecord> records = [];
    private readonly HashSet<Guid> contacts = [];
    private readonly HashSet<(int Floor, Guid Id)> chests = [];
    private readonly HashSet<int> layouts = [];
    private readonly List<OutboxMessage> batches = [];
    private readonly DungeonRunEnded ended = GameEventEnvelope
        .Parser.ParseFrom(terminal.Body)
        .DungeonRunEnded;
    private RunActivity? activity;
    private int bytes;

    public static async Task StoreAsync(
        IDungeonRunRepository repository,
        DungeonRun run,
        OutboxMessage terminal,
        CancellationToken token
    )
    {
        repository.AddOutboxMessage(terminal);
        // The run lock fixes the order. Stream the rows to bound peak memory under that lock.
        ExplorationClosure? closure = null;
        await foreach (var row in repository.ReadObservationsAsync(run.Id).WithCancellation(token))
        {
            closure ??= new ExplorationClosure(run, terminal);
            closure.Accept(JsonNode.Parse(row)!.AsObject());
        }
        // A pre-deployment run without any observations cannot certify zero activity.
        if (closure is null)
            return;
        closure.Finish();
        foreach (var message in closure.batches)
            repository.AddOutboxMessage(message);
    }

    private void Accept(JsonObject record)
    {
        var kind = record["event"]!.GetValue<string>();
        if (kind == "D06")
            layouts.Add(record["floor_number"]!.GetValue<int>());
        switch (kind)
        {
            case "D06"
                when counts[kind] == 0
                    && record["activity_policy_version"]?.GetValue<string>()
                        is "1"
                            or RunActivity.Policy:
                // Runs already in flight at rollout cannot certify either new stream.
                activity = new RunActivity(
                    run,
                    record["occurred_at"]!.GetValue<DateTimeOffset>(),
                    terminal.OccurredAt,
                    Emit
                );
                counts.Add(RunActivity.GateStream, 0);
                counts.Add(RunActivity.IntervalStream, 0);
                break;
            case "D09":
                contacts.Add(record["encounter_id"]!.GetValue<Guid>());
                activity?.Encounter(record);
                break;
            case "D05":
                chests.Add(
                    (record["floor_number"]!.GetValue<int>(), record["chest_id"]!.GetValue<Guid>())
                );
                break;
            case "D08":
                activity?.Step(record);
                Step(record);
                return;
            case "D07":
                record["movement_seq"] = movement.GetValueOrDefault(
                    record["hero_id"]!.GetValue<Guid>()
                );
                break;
            case "D03":
                FlushSteps();
                activity?.Transition(record);
                record["transition_seq"] = counts[kind] + 1;
                break;
            case "D11":
                record["seq"] = counts[kind] + 1;
                break;
        }
        Emit(kind, record);
    }

    private void Step(JsonObject step)
    {
        Guid hero = step["hero_id"]!.GetValue<Guid>();
        int floor = step["floor_number"]!.GetValue<int>();
        movement[hero] = movement.GetValueOrDefault(hero) + 1;
        step["seq"] = movement[hero];
        step.Remove("hero_id");
        step.Remove("floor_number");
        step.Remove("event");
        step.Remove("living_party_size");
        var key = (hero, floor);
        if (!steps.TryGetValue(key, out JsonArray? group))
            steps.Add(key, group = []);
        group.Add(step);

        if (group.Count == StepsPerRecord)
        {
            EmitSteps(hero, floor, group);
            steps.Remove(key);
        }
    }

    private void EmitSteps(Guid hero, int floor, JsonArray group) =>
        Emit(
            "D08",
            new JsonObject
            {
                ["hero_id"] = hero,
                ["floor_number"] = floor,
                ["occurred_at"] = group[0]!["occurred_at"]!.GetValue<string>(),
                ["steps"] = group,
            }
        );

    private void FlushSteps()
    {
        foreach (var (key, group) in steps)
            EmitSteps(key.Hero, key.Floor, group);
        steps.Clear();
    }

    private void Finish()
    {
        FlushSteps();

        activity?.Finish();
        var combats = run
            .Encounters.Where(e => e.Status == EncounterStatus.Resolved && e.CombatId.HasValue)
            .OrderBy(e => e.ResolvedOnTurn)
            .Select(e => e.CombatId!.Value)
            .ToArray();
        bool complete =
            ended.Complete
            && counts["D03"] == run.CurrentFloor
            && counts["D06"] == run.FloorCount
            && layouts.SetEquals(Enumerable.Range(1, run.FloorCount))
            && run.Participants.Count + run.Departures.Count == run.HeroIds.Count
            && counts["D09"] == run.Encounters.Count
            && contacts.SetEquals(run.Encounters.Select(e => e.Id))
            && counts["D05"] == run.OpenedChests.Count
            && chests.SetEquals(run.OpenedChests.Select(c => (c.Floor + 1, c.ElementId)))
            && counts["D11"] == run.ExpectedExplorationEffects
            && combats.Distinct().Count() == run.Encounters.Count;
        var streams = counts
            .Select(pair => new
            {
                kind = pair.Key,
                complete = activity?.Complete(pair.Key),
                count = pair.Value,
                first_seq = pair.Value == 0 ? (int?)null : 1,
                last_seq = pair.Value,
                revision = 1,
            })
            .ToArray();
        var summary = new JsonObject
        {
            ["revision"] = ended.CompletionRevision,
            ["terminal_message_id"] = terminal.MessageId,
            ["coverage_id"] = ended.CoverageId,
            ["complete"] = complete,
            ["occurred_at"] = terminal.OccurredAt.UtcDateTime,
            ["floor_count"] = run.FloorCount,
            ["room_count"] = run.RoomCount,
            ["expected_combat_ids"] = JsonSerializer.SerializeToNode(combats),
            ["streams"] = JsonSerializer.SerializeToNode(streams, StreamOptions),
        };
        if (run.ExpectedExplorationEffects is { } expected)
            summary["expected_effect_count"] = expected;
        if (ended.HasIsSimulated)
            summary["is_simulated"] = ended.IsSimulated;
        Emit("D14", summary);
        Flush();
    }

    private void Emit(string kind, JsonObject record)
    {
        record["event"] = kind;
        record["run_id"] = run.Id;
        record["stream_seq"] = kind == "D14" ? 1 : ++counts[kind];
        var typed = CollectionRecords.ReadEvidence(record.ToJsonString());
        int payload = typed.CalculateSize();
        int size = payload + CodedOutputStream.ComputeLengthSize(payload) + 1;
        if (records.Count > 0 && bytes + size > MaxBatchBytes)
            Flush();
        records.Add(typed);
        bytes += size;
    }

    private void Flush()
    {
        // This pair only anchors the batch. Individual records carry their own attribution.
        Actor anchor = ended.Participants.OrderBy(p => p.HeroId, StringComparer.Ordinal).First();
        Guid id = Guid.NewGuid();
        var envelope = new GameEventEnvelope
        {
            EnvelopeVersion = 1,
            EventType = "dungeon.evidence-batch",
            EventVersion = 1,
            MessageId = id.ToString("D"),
            ProducerSquad = ProducerSquad.Dungeon,
            TransactionId = run.Id.ToString("D"),
            CorrelationId = run.GameSessionId.ToString("D"),
            CausationId = terminal.MessageId.ToString("D"),
            OccurredAt = Timestamp.FromDateTimeOffset(terminal.OccurredAt),
        };
        envelope.TypedEvidence = new TypedEvidenceBatch
        {
            RunId = run.Id.ToString("D"),
            HeroId = anchor.HeroId,
            PlayerId = anchor.PlayerId,
            Records = { records },
        };
        var errors = GameEventContract.Validate(envelope);
        if (errors.Count != 0)
            throw new InvalidOperationException(string.Join(" ", errors));
        batches.Add(
            new OutboxMessage
            {
                MessageId = id,
                RoutingKey = "dungeon.evidence-batch.v1",
                OccurredAt = terminal.OccurredAt,
                Body = envelope.ToByteArray(),
            }
        );
        records.Clear();
        bytes = 0;
    }
}
