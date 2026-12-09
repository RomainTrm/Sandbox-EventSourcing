using System.Text.Json.Serialization;
using Sandbox.Common;
using Sandbox.Common.Dsl;

namespace Sandbox.Aggregates.Aggregates;

/// <summary>Store <see cref="StoreId"/> bought the item from a customer through <see cref="PurchaseOrderId"/>: it is in the store at once.</summary>
public sealed record ItemPurchased(StoreId StoreId, ItemId ItemId, PurchaseOrderId PurchaseOrderId, string Description, decimal Price) : IEvent;

/// <summary>The item now belongs to the store through a transfer order, but it is in transit until its <see cref="ItemReceived"/>.</summary>
/// <param name="PreviousIdentity">The item's identity in the store it was transferred from.</param>
public sealed record ItemBought(ItemId ItemId, TransferOrderId OrderId, string Description, decimal Price, PreviousIdentity PreviousIdentity) : IEvent;

public sealed record PreviousIdentity(StoreId StoreId, ItemId ItemId);

/// <summary>The item of <see cref="StoreId"/> is set aside for the transfer order <see cref="OrderId"/> of store <see cref="ReservedFor"/>.</summary>
public sealed record ItemReserved(StoreId StoreId, ItemId ItemId, StoreId ReservedFor, TransferOrderId OrderId) : IEvent;

/// <summary>The item of <see cref="StoreId"/> is available again because the transfer order <see cref="CancelledOrderId"/> was cancelled.</summary>
public sealed record ItemReleased(StoreId StoreId, [property: JsonRequired] ItemId ItemId, TransferOrderId CancelledOrderId) : IEvent;

/// <summary>
/// The item of <see cref="StoreId"/> now belongs to store <see cref="SoldTo"/> as <see cref="NewItemId"/>, through its
/// transfer order <see cref="OrderId"/>.
/// </summary>
public sealed record ItemSold(StoreId StoreId, ItemId ItemId, StoreId SoldTo, ItemId NewItemId, TransferOrderId OrderId) : IEvent;

/// <summary>The item left <see cref="StoreId"/> for store <see cref="SentTo"/>.</summary>
public sealed record ItemSent(StoreId StoreId, ItemId ItemId, StoreId SentTo, TransferOrderId OrderId) : IEvent;

/// <summary>The item bought through the transfer order <see cref="ReceivedOrderId"/> arrived in <see cref="StoreId"/>.</summary>
public sealed record ItemReceived(StoreId StoreId, ItemId ItemId, TransferOrderId ReceivedOrderId) : IEvent;

[JsonUnion(TypeClassifier = typeof(JsonUnionTypeStructuralClassifier))]
public union ItemEvent(ItemPurchased, ItemBought, ItemReserved, ItemReleased, ItemSold, ItemSent, ItemReceived) : IEvent;

public class ItemAggregate
{
    public const string Name = "item";

    public enum Status { New, InTransit, InStore, Sold }

    /// <param name="Details">The item's description and price, or null when it was never bought.</param>
    /// <param name="ReservedBy">The store and transfer order holding the item, or null when it is available.</param>
    public sealed record State(ItemId Id, Status Status, (string Description, decimal Price)? Details, (StoreId Store, TransferOrderId Order)? ReservedBy)
    {
        public static State Initial(ItemId id) => new(id, Status.New, null, null);

        public State Apply(ItemEvent evt) => evt switch
        {
            ItemPurchased purchased => this with
            {
                Status = Status.InStore,
                Details = (purchased.Description, purchased.Price),
            },
            ItemBought bought => this with
            {
                Status = Status.InTransit,
                Details = (bought.Description, bought.Price),
            },
            ItemReserved reserved => this with { ReservedBy = (reserved.ReservedFor, reserved.OrderId) },
            ItemReleased => this with { ReservedBy = null },
            ItemSold => this with { Status = Status.Sold, ReservedBy = null },
            ItemSent => this,
            ItemReceived => this with { Status = Status.InStore },
        };
    }

    private readonly State _state;

    private ItemAggregate(State state) => _state = state;

    public static ItemAggregate Rehydrate(ItemId id, IEnumerable<ItemEvent> events)
        => new(events.Aggregate(State.Initial(id), (state, evt) => state.Apply(evt)));

    /// <summary>The item's description and price, for the handler to copy them to the item's new identity.</summary>
    public (string Description, decimal Price) Details =>
        _state.Details ?? throw new InvalidOperationException($"Item {_state.Id.Value} doesn't exist.");

    /// <summary>Buys the item from a customer: it is in the store at once.</summary>
    public List<ItemEvent> BuyFromCustomer(StoreId storeId, PurchaseOrderId orderId, string description, decimal price)
    {
        EnsureNew();
        return [new ItemPurchased(storeId, _state.Id, orderId, description, price)];
    }

    /// <summary>Buys the item from another store: it is in transit until <see cref="Receive"/>.</summary>
    public List<ItemEvent> BuyFromStore(TransferOrderId orderId, string description, decimal price, PreviousIdentity previousIdentity)
    {
        EnsureNew();
        return [new ItemBought(_state.Id, orderId, description, price, previousIdentity)];
    }

    public List<ItemEvent> Reserve(StoreId storeId, StoreId reservedFor, TransferOrderId orderId)
    {
        if (_state.Status != Status.InStore) throw new InvalidOperationException($"Item {_state.Id.Value} is not in store {storeId.Value}.");
        if (_state.ReservedBy is not null) throw new InvalidOperationException($"Item {_state.Id.Value} of store {storeId.Value} is already reserved.");
        return [new ItemReserved(storeId, _state.Id, reservedFor, orderId)];
    }

    public List<ItemEvent> Release(StoreId storeId, StoreId reservedFor, TransferOrderId orderId)
    {
        EnsureReservedBy(storeId, reservedFor, orderId);
        return [new ItemReleased(storeId, _state.Id, orderId)];
    }

    /// <summary>Sells the item to the store that reserved it, where it becomes <paramref name="newItemId"/>, and sends it there.</summary>
    public List<ItemEvent> Sell(StoreId storeId, StoreId soldTo, ItemId newItemId, TransferOrderId orderId)
    {
        EnsureReservedBy(storeId, soldTo, orderId);
        return [new ItemSold(storeId, _state.Id, soldTo, newItemId, orderId), new ItemSent(storeId, _state.Id, soldTo, orderId)];
    }

    public List<ItemEvent> Receive(StoreId storeId, TransferOrderId orderId)
    {
        if (_state.Status != Status.InTransit) throw new InvalidOperationException($"Item {_state.Id.Value} is not in transit to store {storeId.Value}.");
        return [new ItemReceived(storeId, _state.Id, orderId)];
    }

    private void EnsureNew()
    {
        if (_state.Status != Status.New) throw new InvalidOperationException($"Item {_state.Id.Value} already exists.");
    }

    private void EnsureReservedBy(StoreId storeId, StoreId reservedFor, TransferOrderId orderId)
    {
        if (_state.ReservedBy != (reservedFor, orderId))
            throw new InvalidOperationException($"Item {_state.Id.Value} of store {storeId.Value} is not reserved by order {orderId.Value} of store {reservedFor.Value}.");
    }
}
