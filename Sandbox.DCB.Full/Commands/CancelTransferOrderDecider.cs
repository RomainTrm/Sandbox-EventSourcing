using System.Text.Json.Serialization;
using Sandbox.Common;
using Sandbox.Common.Commands;
using Sandbox.Common.Dsl;

namespace Sandbox.DCB.Full.Commands;

/// <summary>
/// Cancels a transfer order and releases the items it reserved. The decision only reads the order's tag: its
/// <see cref="TransferOrderCreated"/> names the source store and the items. The releases are also tagged on the items,
/// so later decisions on those items see them, but the item tags don't need to be part of this query.
/// </summary>
public class CancelTransferOrderDecider(CancelTransferOrder command) : IDecider<CancelTransferOrderDecider.Event, CancelTransferOrderDecider.State>
{
    /// <summary>The events this decision reads: the transfer order's creation, cancellation and acceptance.</summary>
    [JsonUnion(TypeClassifier = typeof(JsonUnionTypeStructuralClassifier))]
    public union Event(TransferOrderCreated, TransferOrderCancelled, TransferOrderAccepted) : IEvent;

    /// <param name="Transfer">The source store and items of the transfer order, or null when there is none.</param>
    public sealed record State((StoreId From, List<ItemId> ItemIds)? Transfer, bool Cancelled, bool Accepted) : IDeciderState<State, Event>
    {
        public static State InitialState => new(null, false, false);

        public State ApplyEvent(Event evt) => evt switch
        {
            TransferOrderCreated created => this with { Transfer = (created.From, created.ItemIds) },
            TransferOrderCancelled => this with { Cancelled = true },
            TransferOrderAccepted => this with { Accepted = true },
        };
    }

    public IReadOnlyList<EventStore.QueryItem> BuildQuery() =>
    [
        new(
            [Tags.TransferOrder(command.StoreId, command.OrderId)],
            [typeof(TransferOrderCreated), typeof(TransferOrderCancelled), typeof(TransferOrderAccepted)]),
    ];

    public IEnumerable<EventStore.EventToSave<IEvent>> Decide(State state)
    {
        if (state.Transfer is not var (from, itemIds))
            throw new InvalidOperationException($"Transfer order {command.OrderId.Value} doesn't exist in store {command.StoreId.Value}.");
        if (state.Cancelled)
            throw new InvalidOperationException($"Transfer order {command.OrderId.Value} of store {command.StoreId.Value} is already cancelled.");
        if (state.Accepted)
            throw new InvalidOperationException($"Transfer order {command.OrderId.Value} of store {command.StoreId.Value} is already accepted.");

        var orderTag = Tags.TransferOrder(command.StoreId, command.OrderId);
        return
        [
            new(new TransferOrderCancelled(command.StoreId, command.OrderId), [orderTag]),
            ..itemIds.Select(itemId => new EventStore.EventToSave<IEvent>(
                new ItemReleased(from, itemId, command.OrderId),
                [Tags.Item(from, itemId), orderTag])),
        ];
    }
}
