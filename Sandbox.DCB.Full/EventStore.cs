using System.Runtime.CompilerServices;
using System.Text.Json;
using Sandbox.Common;
using Sandbox.Common.Database;

namespace Sandbox.DCB.Full;

/// <summary>Thrown when an event matching the query was appended after the pointer the caller loaded.</summary>
public class AppendConditionFailedException(int expectedPointer, int actualPointer)
    : Exception($"Append condition failed: expected pointer {expectedPointer}, but the query now points to {actualPointer}.")
{
    public int ExpectedPointer { get; } = expectedPointer;
    public int ActualPointer { get; } = actualPointer;
}

public class EventStore(INotTransactionConnection connection, EventBus eventBus)
{
    public static async Task<EventStore> Build(IConnectionFactory connectionFactory, EventBus eventBus)
    {
        var connection = await connectionFactory.CreateConnection();
        return new EventStore(connection, eventBus);
    }

    private static readonly JsonSerializerOptions JsonSerializerOptions = new()
    {
        InferClosedTypePolymorphism = true,
        // JSONB doesn't preserve key order, so the type discriminator may not come first.
        AllowOutOfOrderMetadataProperties = true,
    };

    /// <summary>A union is stored and dispatched as its case: <c>event_type</c> and the EventBus both use the exact runtime type.</summary>
    private static IEvent Unwrap(IEvent evt) => evt is IUnion { Value: IEvent value } ? value : evt;

    /// <summary>
    /// <see cref="IEvent"/> carries no type metadata, so such an event is serialized as its runtime type.
    /// A closed hierarchy or a union is serialized through its declared type, which keeps its discriminator or classifier.
    /// </summary>
    private static string Serialize<TEvent>(TEvent evt) where TEvent : IEvent
    {
        if (!typeof(TEvent).IsInterface) return JsonSerializer.Serialize(evt, JsonSerializerOptions);
        var concrete = Unwrap(evt);
        return JsonSerializer.Serialize(concrete, concrete.GetType(), JsonSerializerOptions);
    }

    /// <summary>Identifies an event stream inside a tenant, e.g. ("store1", "item", "42"). A query or an event can span tenants.</summary>
    public record Tag(string Tenant, string Name, string Id);

    /// <summary>Matches events whose type is one of <see cref="Types"/> (any type when empty) and that carry all of <see cref="Tags"/>.</summary>
    public record QueryItem(List<Tag> Tags, List<Type> Types);

    /// <summary>Matches events that match any of <see cref="Items"/>.</summary>
    public record Query(List<QueryItem> Items);

    /// <summary>The matching events ordered by id, and the id of the last one (0 when none match).</summary>
    public record LoadResult<TEvent>(List<TEvent> Events, int Pointer);

    /// <summary>A new event and every tag it belongs to.</summary>
    public record EventToSave<TEvent>(TEvent Event, List<Tag> Tags) where TEvent : IEvent;

    private sealed record Row(int Id, string Data);

    /// <summary>
    /// Filter on <c>dcb_events_full e</c> shared by the load and the append-condition check.
    /// An event matches a query item when it has as many of the item's tags as the item lists: a tag is flagged at most
    /// once per event (unique index), and <see cref="QueryParameters"/> removes an item's duplicated tags.
    /// </summary>
    private const string MatchesQuery = """
        e.id IN (
            SELECT f.event_id
            FROM unnest(@items, @tagCounts, @databases, @names, @ids) AS t(item, tag_count, database, name, id)
            JOIN dcb_flags_full f ON f.database = t.database AND f.aggregate_name = t.name AND f.aggregate_id = t.id
            JOIN dcb_events_full candidate ON candidate.id = f.event_id
            WHERE NOT EXISTS (SELECT 1 FROM unnest(@typeItems) AS i(item) WHERE i.item = t.item)
               OR EXISTS (
                    SELECT 1 FROM unnest(@typeItems, @types) AS i(item, type)
                    WHERE i.item = t.item AND i.type = candidate.event_type
               )
            GROUP BY t.item, t.tag_count, f.event_id
            HAVING COUNT(*) = t.tag_count
        )
        """;

    private static Dictionary<string, object> QueryParameters(Query query)
    {
        if (query.Items.Count == 0)
            throw new ArgumentException("A query needs at least one item.", nameof(query));
        if (query.Items.Any(item => item.Tags.Count == 0))
            throw new ArgumentException("Every query item needs at least one tag: the tenant is stored on the tags.", nameof(query));

        // One row per (item, tag) and one per (item, type). Both refer to an item by its position in the query.
        var tags = query.Items
            .Select((item, index) => (Index: index, Tags: item.Tags.Distinct().ToList()))
            .SelectMany(item => item.Tags.Select(tag => (Item: item.Index, TagCount: item.Tags.Count, Tag: tag)))
            .ToList();
        var types = query.Items
            .SelectMany((item, index) => item.Types.Select(type => (Item: index, Type: type.Name)))
            .ToList();
        return new Dictionary<string, object>
        {
            // Npgsql takes arrays natively, so Dapper sends each one as a single text[] parameter.
            { "items", tags.Select(row => row.Item).ToArray() },
            { "tagCounts", tags.Select(row => row.TagCount).ToArray() },
            { "databases", tags.Select(row => row.Tag.Tenant).ToArray() },
            { "names", tags.Select(row => row.Tag.Name).ToArray() },
            { "ids", tags.Select(row => row.Tag.Id).ToArray() },
            { "typeItems", types.Select(row => row.Item).ToArray() },
            { "types", types.Select(row => row.Type).ToArray() },
        };
    }

    /// <summary>Loads every event matching the query, and the pointer to pass back to <see cref="SaveEvents{TEvent}"/>.</summary>
    public async Task<LoadResult<TEvent>> LoadEvents<TEvent>(Query query)
        where TEvent : IEvent
    {
        var rows = await connection.QueryAll<Row>($"""
                SELECT e.id AS Id, e.data::text AS Data
                FROM dcb_events_full e
                WHERE {MatchesQuery}
                ORDER BY e.id
            """,
            QueryParameters(query));

        return new LoadResult<TEvent>(
            rows.Select(row => JsonSerializer.Deserialize<TEvent>(row.Data, JsonSerializerOptions)!).ToList(),
            rows.Count == 0 ? 0 : rows[^1].Id);
    }

    /// <summary>
    /// Appends the events if no event matching <paramref name="query"/> was appended after <paramref name="pointer"/>,
    /// otherwise throws <see cref="AppendConditionFailedException"/>. Saves touching a tenant are serialized by an advisory lock.
    /// </summary>
    public async Task SaveEvents<TEvent>(Query query, int pointer, IEnumerable<EventToSave<TEvent>> eventsToSave)
        where TEvent : IEvent
    {
        var queryParameters = QueryParameters(query);
        var events = eventsToSave
            .Select(evt => evt with { Tags = evt.Tags.Distinct().ToList() })
            .ToList();
        if (events.Any(evt => evt.Tags.Count == 0))
            throw new ArgumentException("Every event needs at least one tag: the tenant is stored on the tags.", nameof(eventsToSave));
        if (events.Count == 0) return;

        // One row per (event, tag). Events are referenced by their 1-based position in the "data" array.
        var flags = events
            .SelectMany((evt, index) => evt.Tags.Select(tag => (EventPosition: index + 1, Tag: tag)))
            .ToList();

        // Every tenant the query reads or the events are written to, in a fixed order so two saves can't deadlock.
        var tenants = query.Items.SelectMany(item => item.Tags).Concat(events.SelectMany(evt => evt.Tags))
            .Select(tag => tag.Tenant)
            .Distinct()
            .Order(StringComparer.Ordinal)
            .ToList();

        await using var transaction = await connection.BeginTransaction();

        // Held until commit or rollback: the check below and the insert can't interleave with another save touching one of these tenants.
        // Under READ COMMITTED, the check runs after the locks are granted, so it sees what the previous holder committed.
        foreach (var tenant in tenants)
            await transaction.Execute(
                "SELECT pg_advisory_xact_lock(hashtext(@database))",
                new Dictionary<string, object> { { "database", tenant } });

        var currentPointer = await transaction.QueryFirst<int>(
            $"SELECT COALESCE(MAX(e.id), 0) FROM dcb_events_full e WHERE {MatchesQuery}",
            queryParameters);
        if (currentPointer != pointer)
            throw new AppendConditionFailedException(pointer, currentPointer);

        // Event ids are drawn from the identity sequence up front so each flag can be joined to its event by position:
        // RETURNING doesn't guarantee row order. The CTE calls nextval (volatile), so Postgres evaluates it once.
        await transaction.Execute("""
                WITH new_events AS (
                    SELECT nextval(pg_get_serial_sequence('dcb_events_full', 'id'))::int AS id, event_type, data, position
                    FROM unnest(@eventTypes, @data) WITH ORDINALITY AS t(event_type, data, position)
                    ORDER BY position
                )
                , inserted AS (
                    INSERT INTO dcb_events_full (id, event_type, data)
                    SELECT id, event_type, data::jsonb FROM new_events
                )
                INSERT INTO dcb_flags_full (database, aggregate_name, aggregate_id, event_id)
                SELECT f.database, f.name, f.id, e.id
                FROM unnest(@eventPositions, @databases, @names, @ids) AS f(event_position, database, name, id)
                JOIN new_events e ON e.position = f.event_position
            """,
            new Dictionary<string, object>
            {
                { "eventTypes", events.Select(evt => Unwrap(evt.Event).GetType().Name).ToArray() },
                { "data", events.Select(evt => Serialize(evt.Event)).ToArray() },
                { "eventPositions", flags.Select(flag => flag.EventPosition).ToArray() },
                { "databases", flags.Select(flag => flag.Tag.Tenant).ToArray() },
                { "names", flags.Select(flag => flag.Tag.Name).ToArray() },
                { "ids", flags.Select(flag => flag.Tag.Id).ToArray() },
            });

        await transaction.Commit();

        // Dispatch only once the save is committed: a failed append condition throws above and reaches no handler.
        foreach (var evt in events)
        foreach (var tag in evt.Tags)
            await eventBus.Dispatch(tag.Tenant, tag.Id, Unwrap(evt.Event));
    }
}
