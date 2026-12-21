using System.Collections.Immutable;
using System.Text.Json.Serialization;
using Sandbox.Common;
using Sandbox.Common.Commands;
using Sandbox.Common.Dsl;

namespace Sandbox.DCB.Full.Commands;

/// <summary>
/// Accepts a transfer order: each item is sold and sent by the source store, and bought by the ordering store under a
/// new identity. The command only names the order, so the order's tag provides everything about the source items:
/// their <see cref="ItemReserved"/> is tagged on the order and carries what the new items copy. Only this order's
/// cancellation or acceptance can end those reservations, so the source items' tags don't need to be part of this query.
/// The new identities are generated, so they can't already exist and aren't part of it either.
/// </summary>
public class AcceptTransferOrderDecider(AcceptTransferOrder command, IItemIdFactory itemIdFactory)
    : IDecider<AcceptTransferOrderDecider.Event, AcceptTransferOrderDecider.State>
{
    /// <summary>The events this decision reads: the transfer order's life, and its reserved items.</summary>
    [JsonUnion(TypeClassifier = typeof(JsonUnionTypeStructuralClassifier))]
    public union Event(TransferOrderCreated, TransferOrderCancelled, TransferOrderAccepted, ItemReserved) : IEvent;

    /// <param name="Exists">Whether the transfer order was created.</param>
    /// <param name="Items">The items reserved by the order.</param>
    public sealed record State(bool Exists, bool Cancelled, bool Accepted, ImmutableList<ItemReserved> Items) : IDeciderState<State, Event>
    {
        public static State InitialState => new(false, false, false, []);

        public State ApplyEvent(Event evt) => evt switch
        {
            TransferOrderCreated => this with { Exists = true },
            TransferOrderCancelled => this with { Cancelled = true },
            TransferOrderAccepted => this with { Accepted = true },
            ItemReserved reserved => this with { Items = Items.Add(reserved) },
        };
    }

    public IReadOnlyList<EventStore.QueryItem> BuildQuery() =>
    [
        new(
            [Tags.TransferOrder(command.StoreId, command.OrderId)],
            [typeof(TransferOrderCreated), typeof(TransferOrderCancelled), typeof(TransferOrderAccepted), typeof(ItemReserved)]),
    ];

    public IEnumerable<EventStore.EventToSave<IEvent>> Decide(State state)
    {
        var order = $"Transfer order {command.OrderId.Value} of store {command.StoreId.Value}";
        if (!state.Exists)
            throw new InvalidOperationException($"Transfer order {command.OrderId.Value} doesn't exist in store {command.StoreId.Value}.");
        if (state.Cancelled)
            throw new InvalidOperationException($"{order} is cancelled.");
        if (state.Accepted)
            throw new InvalidOperationException($"{order} is already accepted.");

        var newItemIds = itemIdFactory.Create(command.StoreId, state.Items.Count);
        var orderTag = Tags.TransferOrder(command.StoreId, command.OrderId);
        return
        [
            new(new TransferOrderAccepted(command.StoreId, command.OrderId, newItemIds), [orderTag]),
            ..state.Items.Zip(newItemIds).SelectMany(pair => TransferItem(pair.First, pair.Second, orderTag)),
        ];
    }

    private IEnumerable<EventStore.EventToSave<IEvent>> TransferItem(ItemReserved item, ItemId newItemId, EventStore.Tag orderTag)
    {
        var from = item.StoreId;
        var previousIdentity = new PreviousIdentity(from, item.ItemId);
        return
        [
            new(new ItemSold(from, item.ItemId, command.StoreId, command.OrderId), [Tags.Item(from, item.ItemId), orderTag]),
            new(new ItemSent(from, item.ItemId, command.StoreId, command.OrderId), [Tags.Item(from, item.ItemId), orderTag]),
            new(new ItemBought(command.StoreId, newItemId, command.OrderId, item.Description, item.Price, previousIdentity), [Tags.Item(command.StoreId, newItemId), orderTag]),
        ];
    }
}
