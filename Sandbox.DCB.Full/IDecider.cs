using Sandbox.Common;

namespace Sandbox.DCB.Full;

/// <summary>
/// The decision model of a command: what to load, the state built from it, and the events it decides.
/// <typeparamref name="TEvent"/> is a union of the events the decision reads: the loaded events are deserialized into it.
/// </summary>
public interface IDecider<in TEvent, in TState> 
    where TEvent : IEvent
    where TState : IDeciderState<TState, TEvent>
{
    /// <summary>
    /// The events the decision depends on, possibly in several tenants: those matching any of the items. It is also the
    /// append condition of the save. Each item lists its event types, which must be cases of <typeparamref name="TEvent"/>.
    /// </summary>
    IReadOnlyList<EventStore.QueryItem> BuildQuery();

    /// <summary>The events to append. Throws when the command is rejected.</summary>
    IEnumerable<EventStore.EventToSave<IEvent>> Decide(TState state);
}

public static class DeciderExtensions
{
    /// <summary>Runs a decider: load the query, rehydrate, decide, then save under the loaded pointer.</summary>
    public static async Task Process<TEvent, TState>(this IDecider<TEvent, TState> decider, EventStore eventStore)
        where TEvent : IEvent
        where TState : IDeciderState<TState, TEvent>
    {
        var query = new EventStore.Query([..decider.BuildQuery()]);

        var loaded = await eventStore.LoadEvents<TEvent>(query);
        var state = IDeciderState<TState, TEvent>.Build(loaded.Events);
        var events = decider.Decide(state);

        await eventStore.SaveEvents(query, loaded.Pointer, events);
    }
}
