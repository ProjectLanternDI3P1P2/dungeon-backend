using System.Text.Json.Nodes;
using Dungeon.Domain.Entities;
using Dungeon.Domain.Enums;

namespace Dungeon.Application.Statistics;

/// <summary>
/// Reconstruct authoritative phase changes in locked observation order. An arrival
/// is kept until its D03 transition exists, which also handles forced descents.
/// </summary>
internal sealed class RunActivity
{
    internal const string Policy = "2";
    internal const string GateStream = "D10";
    internal const string IntervalStream = "D13";

    private readonly Dictionary<Guid, HeroActivity> heroes;
    private readonly Dictionary<Guid, RunEncounter> encounters;
    private readonly List<Arrival> arrivals = [];
    private readonly Action<string, JsonObject> emit;
    private bool gatesComplete = true;
    private readonly DateTimeOffset terminal;
    private bool activityComplete;

    internal RunActivity(
        DungeonRun run,
        DateTimeOffset startedAt,
        DateTimeOffset endedAt,
        Action<string, JsonObject> emit
    )
    {
        this.emit = emit;
        terminal = endedAt;
        encounters = run.Encounters.ToDictionary(e => e.Id);
        var policy = encounters.Values.All(e => e.CombatStartVerified is true) ? Policy : "1";
        var departures = run.Departures.ToDictionary(d => d.HeroId, d => d.LeftAt);
        heroes = run.HeroIds.ToDictionary(
            id => id,
            id => new HeroActivity(
                id,
                startedAt,
                departures.GetValueOrDefault(id, endedAt),
                policy,
                emit
            )
        );
        activityComplete =
            departures.Values.All(at => at <= endedAt)
            && run.Participants.Count + departures.Count == heroes.Count;
    }

    internal void Step(JsonObject step)
    {
        if (step["kind"]!.GetValue<string>() != "gate" || step["is_ghost"]!.GetValue<bool>())
            return;
        var id = step["hero_id"]!.GetValue<Guid>();
        if (arrivals.Exists(a => a.Hero == id))
            return;

        var at = step["occurred_at"]!.GetValue<DateTimeOffset>();
        heroes[id].Change(at, ActivityPhase.Gate);
        arrivals.Add(
            new Arrival(
                id,
                at,
                step["floor_number"]!.GetValue<int>(),
                step["party_size"]?.GetValue<int>(),
                step["living_party_size"]?.GetValue<int>()
            )
        );
    }

    internal void Transition(JsonObject transition)
    {
        int floor = transition["from_floor_number"]!.GetValue<int>();
        var id = transition["transition_id"]!.GetValue<Guid>();
        var at = transition["occurred_at"]!.GetValue<DateTimeOffset>();
        var living = transition["participants"]!
            .AsArray()
            .Where(p => !p!["is_ghost"]!.GetValue<bool>())
            .Select(p => p!["hero_id"]!.GetValue<Guid>())
            .ToHashSet();
        int seq = 0;
        // A departure can cancel a countdown. Neither departed heroes nor heroes
        // pulled through the gate by the timer are physical arrivals on this D03.
        foreach (var arrival in arrivals.Where(a => living.Contains(a.Hero)))
        {
            if (
                arrival.Floor != floor
                || arrival.At > at
                || arrival.PartySize is not > 0
                || arrival.LivingPartySize is <= 0
                || arrival.LivingPartySize > arrival.PartySize
            )
            {
                gatesComplete = false;
                continue;
            }
            var row = new JsonObject
            {
                ["occurred_at"] = arrival.At.UtcDateTime,
                ["hero_id"] = arrival.Hero,
                ["floor_number"] = floor,
                ["gate_seq"] = ++seq,
                ["is_ghost"] = false,
                ["transition_id"] = id,
                ["party_size"] = arrival.PartySize.Value,
            };
            if (arrival.LivingPartySize is { } livingCount)
                row["living_party_size"] = livingCount;
            emit(GateStream, row);
            heroes[arrival.Hero].Change(at, ActivityPhase.Exploring);
        }
        gatesComplete &= seq > 0;
        arrivals.Clear();
    }

    internal void Encounter(JsonObject contact)
    {
        var at = contact["occurred_at"]!.GetValue<DateTimeOffset>();
        if (
            at > terminal
            || !encounters.TryGetValue(contact["encounter_id"]!.GetValue<Guid>(), out var encounter)
        )
        {
            activityComplete = false;
            return;
        }
        if (
            encounter.Status == EncounterStatus.Resolved
            && (
                encounter.CombatStartedAt is null
                || encounter.ResolvedAt is null
                || encounter.KnockedOutHeroIds is null
            )
        )
            activityComplete = false;

        foreach (var hero in heroes.Values)
            hero.Encounter(at, encounter);
    }

    internal void Finish()
    {
        foreach (var hero in heroes.Values)
            hero.Close();
    }

    internal bool? Complete(string kind) =>
        kind switch
        {
            GateStream => gatesComplete,
            IntervalStream => activityComplete && heroes.Values.All(h => h.IsComplete),
            _ => null,
        };

    private sealed record Arrival(
        Guid Hero,
        DateTimeOffset At,
        int Floor,
        int? PartySize,
        int? LivingPartySize
    );
}

internal sealed record ActivityPhase(string State, string Reason)
{
    internal static readonly ActivityPhase Exploring = new("active", "exploration");
    internal static readonly ActivityPhase Fighting = new("active", "combat");
    internal static readonly ActivityPhase Gate = new("waiting", "gate");
    internal static readonly ActivityPhase CombatStart = new("waiting", "combat_start");
    internal static readonly ActivityPhase Ghost = new("ghost", "knocked_out");
}

/// <summary>Half-open intervals are clipped to individual presence. They never overlap.</summary>
internal sealed class HeroActivity(
    Guid id,
    DateTimeOffset from,
    DateTimeOffset until,
    string policy,
    Action<string, JsonObject> emit
)
{
    private int sequence;
    private ActivityPhase current = ActivityPhase.Exploring;
    private DateTimeOffset start = Microseconds(from);
    internal bool IsComplete { get; private set; } = true;

    // PostgreSQL round-trips the encounter, departure and run timestamps to microseconds.
    private static DateTimeOffset Microseconds(DateTimeOffset value) =>
        new(value.UtcTicks - value.UtcTicks % TimeSpan.TicksPerMicrosecond, TimeSpan.Zero);

    internal void Encounter(DateTimeOffset contact, RunEncounter encounter)
    {
        if (current == ActivityPhase.Ghost || Microseconds(contact) >= Microseconds(until))
            return;
        // Even a hero waiting in the gate fights with the group and may get knocked out.
        var resume = current;
        Change(contact, ActivityPhase.CombatStart);
        if (encounter.CombatStartedAt is { } confirmed)
            Change(confirmed, ActivityPhase.Fighting);
        if (encounter.ResolvedAt is { } ended)
            Change(
                ended,
                encounter.KnockedOutHeroIds?.Contains(id) == true ? ActivityPhase.Ghost : resume
            );
    }

    internal void Change(DateTimeOffset at, ActivityPhase phase)
    {
        if (phase == current)
            return;
        End(at);
        current = phase;
    }

    internal void Close() => End(until);

    private void End(DateTimeOffset at)
    {
        var end = Microseconds(at);
        if (end < start || end > Microseconds(until))
        {
            IsComplete = false;
            return;
        }
        if (end == start)
            return;
        emit(
            RunActivity.IntervalStream,
            new JsonObject
            {
                ["occurred_at"] = end.UtcDateTime,
                ["hero_id"] = id,
                ["interval_seq"] = ++sequence,
                ["started_at"] = start.UtcDateTime,
                ["ended_at"] = end.UtcDateTime,
                ["state"] = current.State,
                ["reason"] = current.Reason,
                ["policy_version"] = policy,
            }
        );
        start = end;
    }
}
