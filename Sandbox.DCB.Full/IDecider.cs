using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Sandbox.Common;

namespace Sandbox.DCB.Full;

/// <summary>
/// The decision model of a command: what to load, the state built from it, and the events it decides.
/// <typeparamref name="TEvent"/> is a union of the events the decision reads; its cases are the only event types the query can ask for.
/// </summary>
public interface IDecider<in TEvent, in TState> 
    where TEvent : IEvent
    where TState : IDeciderState<TState, TEvent>
{
    /// <summary>
    /// The events the decision depends on, possibly in several tenants: those matching any of the items. It is also the
    /// append condition of the save. An item without types asks for every case of <typeparamref name="TEvent"/>.
    /// </summary>
    IReadOnlyList<EventStore.QueryItem> BuildQuery();

    /// <summary>The events to append. Throws when the command is rejected.</summary>
    IEnumerable<EventStore.EventToSave<IEvent>> Decide(TState state);
}

public static class DeciderExtensions
{
    private static readonly JsonSerializerOptions Metadata = new() { TypeInfoResolver = new DefaultJsonTypeInfoResolver() };

    /// <summary>Runs a decider: load the query, rehydrate, decide, then save under the loaded pointer.</summary>
    public static async Task Process<TEvent, TState>(this IDecider<TEvent, TState> decider, EventStore eventStore)
        where TEvent : IEvent
        where TState : IDeciderState<TState, TEvent>
    {
        var unionCases = UnionCases<TEvent>();
        var query = new EventStore.Query(decider.BuildQuery().Select(item => WithUnionTypes(item, unionCases)).ToList());

        var loaded = await eventStore.LoadEvents<TEvent>(query);
        var state = IDeciderState<TState, TEvent>.Build(loaded.Events);
        var events = decider.Decide(state);

        await eventStore.SaveEvents(query, loaded.Pointer, events);
    }

    /// <summary>Restricts an item to the union's cases, because no other event could be deserialized.</summary>
    private static EventStore.QueryItem WithUnionTypes(EventStore.QueryItem item, List<Type> unionCases)
    {
        if (item.Types.Count == 0) return item with { Types = unionCases };

        var unknown = item.Types.Except(unionCases).ToList();
        return unknown.Count == 0
            ? item
            : throw new InvalidOperationException($"The query asks for {string.Join(", ", unknown.Select(type => type.Name))}, which the decider's union doesn't list.");
    }

    private static List<Type> UnionCases<TEvent>() =>
        Metadata.GetTypeInfo(typeof(TEvent)).UnionCases.Select(unionCase => unionCase.CaseType).ToList()
        ?? throw new InvalidOperationException($"{typeof(TEvent)} must be a union of the events the decider reads.");
}
