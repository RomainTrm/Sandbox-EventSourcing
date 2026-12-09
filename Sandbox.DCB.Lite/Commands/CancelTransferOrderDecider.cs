using Sandbox.Common;
using Sandbox.Common.Commands;
using Sandbox.Common.Dsl;

namespace Sandbox.DCB.Lite.Commands;

/// <summary>
/// Cancels a transfer order and releases the items it reserved. The command only names the order, so the item
/// streams are a follow-up query: the order's <see cref="TransferOrderCreated"/> names the source store and the items.
/// Loading them gives their versions, so the releases are appended with optimistic concurrency on the items too.
/// </summary>
public class CancelTransferOrderDecider(CancelTransferOrder command) : IDecider<CancelTransferOrderDecider.State>
{
    public sealed record Transfer(StoreId From, List<ItemId> ItemIds);

    /// <param name="Transfer">The transfer order's source store and items, or null when there is none.</param>
    /// <param name="ItemsNotReserved">The order's items that the order doesn't hold any more.</param>
    public sealed record State(Transfer? Transfer, bool Cancelled, IReadOnlyList<ItemId> ItemsNotReserved);

    private Stream<OrderEvent> OrderStream => Streams.TransferOrder(command.StoreId, command.OrderId);

    public IReadOnlyList<Stream> BuildQuery() => [OrderStream];

    public IReadOnlyList<Stream> BuildFollowUpQuery(LoadedStreams streams) =>
        FindTransfer(streams) is { } transfer
            ? [..transfer.ItemIds.Select(itemId => Streams.Item(transfer.From, itemId))]
            : [];

    private Transfer? FindTransfer(LoadedStreams streams) =>
        streams.Get(OrderStream)
            .Select(evt => evt switch
            {
                TransferOrderCreated created => new Transfer(created.From, created.ItemIds),
                BuyingOrderCreated or TransferOrderCancelled or ItemBought or ItemReserved or ItemReleased => null,
            })
            .FirstOrDefault(transfer => transfer is not null);

    public State Rehydrate(LoadedStreams streams)
    {
        var cancelled = streams.Get(OrderStream).Any(evt => evt switch
        {
            TransferOrderCancelled => true,
            BuyingOrderCreated or TransferOrderCreated or ItemBought or ItemReserved or ItemReleased => false,
        });

        var transfer = FindTransfer(streams);
        if (transfer is null) return new State(null, cancelled, []);

        var heldByOrder = (command.StoreId, command.OrderId);
        var itemsNotReserved = transfer.ItemIds
            .Where(itemId => streams.Get(Streams.Item(transfer.From, itemId)).Aggregate(
                ((StoreId, TransferOrderId)?)null,
                (reservedBy, evt) => evt switch
                {
                    ItemReserved reserved => (reserved.ReservedFor, reserved.OrderId),
                    ItemReleased => null,
                    ItemBought => reservedBy,
                }) != heldByOrder)
            .ToList();

        return new State(transfer, cancelled, itemsNotReserved);
    }

    public IEnumerable<EventStore.EventToSave<IEvent>> Decide(State state)
    {
        if (state.Transfer is null)
            throw new InvalidOperationException($"Order {command.OrderId.Value} is not a transfer order of store {command.StoreId.Value}.");
        if (state.Cancelled)
            throw new InvalidOperationException($"Order {command.OrderId.Value} of store {command.StoreId.Value} is already cancelled.");
        if (state.ItemsNotReserved.Count > 0)
            throw new InvalidOperationException($"Items {string.Join(", ", state.ItemsNotReserved.Select(itemId => itemId.Value))} of store {state.Transfer.From.Value} are not reserved by order {command.OrderId.Value}.");

        var orderTag = OrderStream.Tag;
        return
        [
            new(new TransferOrderCancelled(command.StoreId, command.OrderId), [orderTag]),
            ..state.Transfer.ItemIds.Select(itemId => new EventStore.EventToSave<IEvent>(
                new ItemReleased(state.Transfer.From, itemId, command.OrderId),
                [Streams.Item(state.Transfer.From, itemId).Tag, orderTag])),
        ];
    }
}
