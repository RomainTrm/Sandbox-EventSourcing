using System.Text.Json.Serialization;
using Sandbox.Common;
using Sandbox.Common.Commands;
using Sandbox.Common.Dsl;

namespace Sandbox.DCB.Full.Commands;

/// <summary>
/// Completes an accepted transfer order: its items are received in the ordering store. The decision only reads the
/// order's tag: its <see cref="TransferOrderAccepted"/> names the items' new identities.
/// </summary>
public class TransferOrderReceivedDecider(TransferOrderReceived command) : IDecider<TransferOrderReceivedDecider.Event, TransferOrderReceivedDecider.State>
{
    /// <summary>The events this decision reads: the transfer order's acceptance and completion.</summary>
    [JsonUnion(TypeClassifier = typeof(JsonUnionTypeStructuralClassifier))]
    public union Event(TransferOrderAccepted, TransferOrderCompleted) : IEvent;

    /// <param name="NewItemIds">The items to receive, or null when the transfer order is not accepted.</param>
    public sealed record State(List<ItemId>? NewItemIds, bool Completed) : IDeciderState<State, Event>
    {
        public static State InitialState => new(null, false);

        public State ApplyEvent(Event evt) => evt switch
        {
            TransferOrderAccepted accepted => this with { NewItemIds = accepted.NewItemIds },
            TransferOrderCompleted => this with { Completed = true },
        };
    }

    public IReadOnlyList<EventStore.QueryItem> BuildQuery() =>
    [
        new(
            [Tags.TransferOrder(command.StoreId, command.OrderId)],
            [typeof(TransferOrderAccepted), typeof(TransferOrderCompleted)]),
    ];

    public IEnumerable<EventStore.EventToSave<IEvent>> Decide(State state)
    {
        if (state.NewItemIds is null)
            throw new InvalidOperationException($"Transfer order {command.OrderId.Value} is not an accepted order of store {command.StoreId.Value}.");
        if (state.Completed)
            throw new InvalidOperationException($"Transfer order {command.OrderId.Value} of store {command.StoreId.Value} is already received.");

        var orderTag = Tags.TransferOrder(command.StoreId, command.OrderId);
        return
        [
            new(new TransferOrderCompleted(command.StoreId, command.OrderId), [orderTag]),
            ..state.NewItemIds.Select(itemId => new EventStore.EventToSave<IEvent>(
                new ItemReceived(command.StoreId, itemId, command.OrderId),
                [Tags.Item(command.StoreId, itemId), orderTag])),
        ];
    }
}
