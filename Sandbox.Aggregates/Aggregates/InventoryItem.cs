using System.Text.Json.Serialization;
using Sandbox.Common;
using Sandbox.Common.Dsl;

namespace Sandbox.Aggregates.Aggregates;

public sealed record ItemBought(ItemId ItemId, OrderId OrderId, string Description, decimal Price) : IEvent;

/// <summary>The item of <see cref="StoreId"/> is set aside for the transfer order <see cref="OrderId"/> of store <see cref="ReservedFor"/>.</summary>
public sealed record ItemReserved(StoreId StoreId, ItemId ItemId, StoreId ReservedFor, OrderId OrderId) : IEvent;

/// <summary>The item of <see cref="StoreId"/> is available again because the transfer order <see cref="CancelledOrderId"/> was cancelled.</summary>
public sealed record ItemReleased(StoreId StoreId, [property: JsonRequired] ItemId ItemId, OrderId CancelledOrderId) : IEvent;

[JsonUnion(TypeClassifier = typeof(JsonUnionTypeStructuralClassifier))]
public union ItemEvent(ItemBought, ItemReserved, ItemReleased) : IEvent;

public class ItemAggregate
{
    public const string Name = "item";

    /// <param name="ReservedBy">The store and transfer order holding the item, or null when it is available.</param>
    public sealed record State(ItemId Id, bool Exists, (StoreId Store, OrderId Order)? ReservedBy)
    {
        public static State Initial(ItemId id) => new(id, false, null);

        public State Apply(ItemEvent evt) => evt switch
        {
            ItemBought => this with { Exists = true },
            ItemReserved reserved => this with { ReservedBy = (reserved.ReservedFor, reserved.OrderId) },
            ItemReleased => this with { ReservedBy = null },
        };
    }

    private readonly State _state;

    private ItemAggregate(State state) => _state = state;

    public static ItemAggregate Rehydrate(ItemId id, IEnumerable<ItemEvent> events)
        => new(events.Aggregate(State.Initial(id), (state, evt) => state.Apply(evt)));

    public List<ItemEvent> Buy(OrderId orderId, string description, decimal price)
    {
        if (_state.Exists) throw new InvalidOperationException($"Item {_state.Id.Value} already exists.");
        return [new ItemBought(_state.Id, orderId, description, price)];
    }

    public List<ItemEvent> Reserve(StoreId storeId, StoreId reservedFor, OrderId orderId)
    {
        if (!_state.Exists) throw new InvalidOperationException($"Item {_state.Id.Value} doesn't exist in store {storeId.Value}.");
        if (_state.ReservedBy is not null) throw new InvalidOperationException($"Item {_state.Id.Value} of store {storeId.Value} is already reserved.");
        return [new ItemReserved(storeId, _state.Id, reservedFor, orderId)];
    }

    public List<ItemEvent> Release(StoreId storeId, StoreId reservedFor, OrderId orderId)
    {
        if (_state.ReservedBy != (reservedFor, orderId))
            throw new InvalidOperationException($"Item {_state.Id.Value} of store {storeId.Value} is not reserved by order {orderId.Value} of store {reservedFor.Value}.");
        return [new ItemReleased(storeId, _state.Id, orderId)];
    }
}
