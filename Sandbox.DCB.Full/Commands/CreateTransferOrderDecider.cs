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
    /// <summary>The events this decision reads: what creates an order, and what makes an item exist or be reserved.</summary>
    [JsonUnion(TypeClassifier = typeof(JsonUnionTypeStructuralClassifier))]
    public union Event(BuyingOrderCreated, TransferOrderCreated, ItemBought, ItemReserved, ItemReleased) : IEvent;

    /// <summary>
    /// The order only has to be new: any order event loaded through its tag means it already exists.
    /// An order tag also brings the item events of that order, so items are keyed by the store each event carries,
    /// and an item exists when it has an entry, reserved or not.
    /// </summary>
    public sealed record State(bool OrderExists, ImmutableDictionary<(StoreId Store, ItemId Item), bool> ReservedItems)
        : IDeciderState<State, Event>
    {
        public static State InitialState => new(false, ImmutableDictionary<(StoreId, ItemId), bool>.Empty);

        public State ApplyEvent(Event evt) => evt switch
        {
            BuyingOrderCreated or TransferOrderCreated => this with { OrderExists = true },
            ItemBought bought => this with { ReservedItems = ReservedItems.SetItem((bought.StoreId, bought.ItemId), false) },
            ItemReserved reserved => this with { ReservedItems = ReservedItems.SetItem((reserved.StoreId, reserved.ItemId), true) },
            ItemReleased released => this with { ReservedItems = ReservedItems.SetItem((released.StoreId, released.ItemId), false) },
        };
    }

    public IReadOnlyList<EventStore.Tag> BuildQuery() =>
        [Tags.Order(command.To, command.OrderId), ..command.Items.Select(itemId => Tags.Item(command.From, itemId))];

    public IEnumerable<EventStore.EventToSave<IEvent>> Decide(State state)
    {
        if (command.From == command.To)
            throw new InvalidOperationException($"Store {command.To.Value} can't order items from itself.");

        if (state.OrderExists)
            throw new InvalidOperationException($"Order {command.OrderId.Value} already exists in store {command.To.Value}.");

        var missing = command.Items.Where(itemId => !state.ReservedItems.ContainsKey((command.From, itemId))).ToList();
        if (missing.Count > 0)
            throw new InvalidOperationException($"Items {Join(missing)} don't exist in store {command.From.Value}.");

        var reserved = command.Items.Where(itemId => state.ReservedItems[(command.From, itemId)]).ToList();
        if (reserved.Count > 0)
            throw new InvalidOperationException($"Items {Join(reserved)} of store {command.From.Value} are already reserved.");

        var orderTag = Tags.Order(command.To, command.OrderId);
        return
        [
            new(new TransferOrderCreated(command.To, command.OrderId, command.From, command.Items), [orderTag]),
            ..command.Items.Select(itemId => new EventStore.EventToSave<IEvent>(
                new ItemReserved(command.From, itemId, command.To, command.OrderId),
                [Tags.Item(command.From, itemId), orderTag])),
        ];
    }

    private static string Join(IEnumerable<ItemId> itemIds) => string.Join(", ", itemIds.Select(itemId => itemId.Value));
}
