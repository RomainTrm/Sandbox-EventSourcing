using System.Collections.Immutable;
using System.Text.Json.Serialization;
using Sandbox.Common;
using Sandbox.Common.Commands;
using Sandbox.Common.Dsl;

namespace Sandbox.DCB.Full.Commands;

/// <summary>
/// Accepts a transfer order: each item is sold and sent by the source store, and bought by the ordering store under its
/// new identity. The command doesn't name the source store, so the order's tag provides everything about the source items:
/// their <see cref="ItemReserved"/> is tagged on the order and carries what the new items copy. Only this order's
/// cancellation or acceptance can end those reservations, so the source items' tags don't need to be part of this query.
/// </summary>
public class AcceptTransferOrderDecider(AcceptTransferOrder command) : IDecider<AcceptTransferOrderDecider.Event, AcceptTransferOrderDecider.State>
{
    /// <summary>The events this decision reads: the transfer order's life, its reserved items, and what takes a new identity.</summary>
    [JsonUnion(TypeClassifier = typeof(JsonUnionTypeStructuralClassifier))]
    public union Event(TransferOrderCreated, TransferOrderCancelled, TransferOrderAccepted, ItemReserved, ItemBought) : IEvent;

    /// <param name="Transfer">The source store and items of the transfer order, or null when there is none.</param>
    /// <param name="Reserved">
    /// The description and price of reserved items. The new identities' tags can bring reservations of the ordering store's
    /// own items, so they are keyed by store.
    /// </param>
    /// <param name="ExistingItems">The items that already exist in the ordering store.</param>
    public sealed record State(
        (StoreId From, List<ItemId> ItemIds)? Transfer,
        bool Cancelled,
        bool Accepted,
        ImmutableDictionary<(StoreId Store, ItemId Item), (string Description, decimal Price)> Reserved,
        ImmutableHashSet<ItemId> ExistingItems) : IDeciderState<State, Event>
    {
        public static State InitialState => new(null, false, false, ImmutableDictionary<(StoreId, ItemId), (string, decimal)>.Empty, []);

        // Every loaded ItemBought belongs to the ordering store, because the query only selects tags of that store
        // and an order's purchases are made by the store that owns the order.
        public State ApplyEvent(Event evt) => evt switch
        {
            TransferOrderCreated created => this with { Transfer = (created.From, created.ItemIds) },
            TransferOrderCancelled => this with { Cancelled = true },
            TransferOrderAccepted => this with { Accepted = true },
            ItemReserved reserved => this with { Reserved = Reserved.SetItem((reserved.StoreId, reserved.ItemId), (reserved.Description, reserved.Price)) },
            ItemBought bought => this with { ExistingItems = ExistingItems.Add(bought.ItemId) },
        };
    }

    public IReadOnlyList<EventStore.Tag> BuildQuery() =>
        [Tags.Order(command.StoreId, command.OrderId), ..command.Items.Select(item => Tags.Item(command.StoreId, item.NewId))];

    public IEnumerable<EventStore.EventToSave<IEvent>> Decide(State state)
    {
        var order = $"Order {command.OrderId.Value} of store {command.StoreId.Value}";
        if (state.Transfer is not var (from, itemIds))
            throw new InvalidOperationException($"Order {command.OrderId.Value} is not a transfer order of store {command.StoreId.Value}.");
        if (state.Cancelled)
            throw new InvalidOperationException($"{order} is cancelled.");
        if (state.Accepted)
            throw new InvalidOperationException($"{order} is already accepted.");

        if (command.Items.Count != itemIds.Count || !itemIds.ToHashSet().SetEquals(command.Items.Select(item => item.Id)))
            throw new InvalidOperationException($"{order} doesn't have the same items as the accepted ones.");

        var newItemIds = command.Items.Select(item => item.NewId).ToList();
        if (newItemIds.Distinct().Count() != newItemIds.Count)
            throw new InvalidOperationException($"{order} has several items with the same new identity.");

        var existingItems = newItemIds.Where(state.ExistingItems.Contains).ToList();
        if (existingItems.Count > 0)
            throw new InvalidOperationException($"Items {string.Join(", ", existingItems.Select(itemId => itemId.Value))} already exist in store {command.StoreId.Value}.");

        var orderTag = Tags.Order(command.StoreId, command.OrderId);
        return
        [
            new(new TransferOrderAccepted(command.StoreId, command.OrderId, newItemIds), [orderTag]),
            ..command.Items.SelectMany(item => TransferItem(item, from, state.Reserved[(from, item.Id)], orderTag)),
        ];
    }

    private IEnumerable<EventStore.EventToSave<IEvent>> TransferItem(
        TransferredItem item, StoreId from, (string Description, decimal Price) details, EventStore.Tag orderTag)
    {
        var previousIdentity = new PreviousIdentity(from, item.Id);
        return
        [
            new(new ItemSold(from, item.Id, command.StoreId, command.OrderId), [Tags.Item(from, item.Id), orderTag]),
            new(new ItemSent(from, item.Id, command.StoreId, command.OrderId), [Tags.Item(from, item.Id), orderTag]),
            new(new ItemBought(command.StoreId, item.NewId, command.OrderId, details.Description, details.Price, previousIdentity), [Tags.Item(command.StoreId, item.NewId), orderTag]),
        ];
    }
}
