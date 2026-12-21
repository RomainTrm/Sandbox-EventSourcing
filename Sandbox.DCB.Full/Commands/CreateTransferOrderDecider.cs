using System.Collections.Immutable;
using System.Text.Json.Serialization;
using Sandbox.Common;
using Sandbox.Common.Commands;
using Sandbox.Common.Dsl;

namespace Sandbox.DCB.Full.Commands;

/// <summary>
/// Store <c>To</c> orders items from store <c>From</c>: the order is created in <c>To</c>, and each item is reserved
/// in <c>From</c> for that order. The query spans both stores, so both are decided and appended under one append condition.
/// </summary>
public class CreateTransferOrderDecider(CreateTransferOrder command) : IDecider<CreateTransferOrderDecider.Event, CreateTransferOrderDecider.State>
{
    /// <summary>The events this decision reads: what creates the transfer order, and what makes an item be in a store or be reserved.</summary>
    [JsonUnion(TypeClassifier = typeof(JsonUnionTypeStructuralClassifier))]
    public union Event(TransferOrderCreated, ItemBought, ItemReserved, ItemReleased, ItemSold, ItemReceived) : IEvent;

    public enum ItemStatus { InTransit, Available, Reserved }

    public sealed record ItemState(string Description, decimal Price, ItemStatus Status);

    /// <summary>
    /// The order only has to be new, so its creation is the only event read through its tag.
    /// Items are keyed by the store each event carries. A sold item has no entry: it left its store.
    /// </summary>
    public sealed record State(bool OrderExists, ImmutableDictionary<(StoreId Store, ItemId Item), ItemState> Items) : IDeciderState<State, Event>
    {
        public static State InitialState => new(false, ImmutableDictionary<(StoreId, ItemId), ItemState>.Empty);

        public State ApplyEvent(Event evt) => evt switch
        {
            TransferOrderCreated => this with { OrderExists = true },
            ItemBought bought => this with
            {
                Items = Items.SetItem((bought.StoreId, bought.ItemId), new ItemState(bought.Description, bought.Price, ItemStatus.InTransit)),
            },
            ItemReserved reserved => WithStatus(reserved.StoreId, reserved.ItemId, ItemStatus.Reserved),
            ItemReleased released => WithStatus(released.StoreId, released.ItemId, ItemStatus.Available),
            ItemSold sold => this with { Items = Items.Remove((sold.StoreId, sold.ItemId)) },
            ItemReceived received => WithStatus(received.StoreId, received.ItemId, ItemStatus.Available),
        };

        // Items are only read through their own tag, which brings their whole life, so the ItemBought was applied before.
        private State WithStatus(StoreId storeId, ItemId itemId, ItemStatus status) =>
            this with { Items = Items.SetItem((storeId, itemId), Items[(storeId, itemId)] with { Status = status }) };
    }

    public IReadOnlyList<EventStore.QueryItem> BuildQuery() =>
    [
        new([Tags.TransferOrder(command.To, command.OrderId)], [typeof(TransferOrderCreated)]),
        ..command.Items.Select(itemId => new EventStore.QueryItem(
            [Tags.Item(command.From, itemId)],
            [typeof(ItemBought), typeof(ItemReserved), typeof(ItemReleased), typeof(ItemSold), typeof(ItemReceived)])),
    ];

    public IEnumerable<EventStore.EventToSave<IEvent>> Decide(State state)
    {
        if (command.From == command.To)
            throw new InvalidOperationException($"Store {command.To.Value} can't order items from itself.");

        if (state.OrderExists)
            throw new InvalidOperationException($"Transfer order {command.OrderId.Value} already exists in store {command.To.Value}.");

        if (command.Items.Distinct().Count() != command.Items.Count)
            throw new InvalidOperationException($"Transfer order {command.OrderId.Value} of store {command.To.Value} lists the same item several times.");

        var missing = command.Items.Where(itemId => state.Items.GetValueOrDefault((command.From, itemId)) is null or { Status: ItemStatus.InTransit }).ToList();
        if (missing.Count > 0)
            throw new InvalidOperationException($"Items {Join(missing)} are not in store {command.From.Value}.");

        var reserved = command.Items.Where(itemId => state.Items[(command.From, itemId)].Status == ItemStatus.Reserved).ToList();
        if (reserved.Count > 0)
            throw new InvalidOperationException($"Items {Join(reserved)} of store {command.From.Value} are already reserved.");

        var orderTag = Tags.TransferOrder(command.To, command.OrderId);
        return
        [
            new(new TransferOrderCreated(command.To, command.OrderId, command.From, command.Items), [orderTag]),
            ..command.Items.Select(itemId => ReserveItem(itemId, state.Items[(command.From, itemId)], orderTag)),
        ];
    }

    private EventStore.EventToSave<IEvent> ReserveItem(ItemId itemId, ItemState item, EventStore.Tag orderTag) => new(
        new ItemReserved(command.From, itemId, command.To, command.OrderId, item.Description, item.Price),
        [Tags.Item(command.From, itemId), orderTag]);

    private static string Join(IEnumerable<ItemId> itemIds) => string.Join(", ", itemIds.Select(itemId => itemId.Value));
}
