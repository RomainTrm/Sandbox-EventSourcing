using System.Text.Json.Serialization;
using Sandbox.Common;
using Sandbox.Common.Dsl;

namespace Sandbox.Aggregates.Aggregates;

public sealed record BuyingOrderCreated(OrderId OrderId, List<ItemId> ItemIds) : IEvent;

/// <summary>Store <see cref="StoreId"/> orders items from store <see cref="From"/>.</summary>
public sealed record TransferOrderCreated(StoreId StoreId, OrderId OrderId, [property: JsonRequired] StoreId From, List<ItemId> ItemIds) : IEvent;

/// <summary>Store <see cref="StoreId"/> cancels its transfer order <see cref="CancelledOrderId"/>.</summary>
public sealed record TransferOrderCancelled(StoreId StoreId, OrderId CancelledOrderId) : IEvent;

[JsonUnion(TypeClassifier = typeof(JsonUnionTypeStructuralClassifier))]
public union OrderEvent(BuyingOrderCreated, TransferOrderCreated, TransferOrderCancelled) : IEvent;

public class OrderAggregate
{
    public const string Name = "order";

    /// <param name="Transfer">The transfer order's source store and items, or null for a buying order or a new order.</param>
    public sealed record State(OrderId Id, bool Exists, (StoreId From, List<ItemId> ItemIds)? Transfer, bool Cancelled)
    {
        public static State Initial(OrderId id) => new(id, false, null, false);

        public State Apply(OrderEvent evt) => evt switch
        {
            BuyingOrderCreated => this with { Exists = true },
            TransferOrderCreated created => this with { Exists = true, Transfer = (created.From, created.ItemIds) },
            TransferOrderCancelled => this with { Cancelled = true },
        };
    }

    private readonly State _state;

    private OrderAggregate(State state) => _state = state;

    public static OrderAggregate Rehydrate(OrderId id, IEnumerable<OrderEvent> events)
        => new(events.Aggregate(State.Initial(id), (state, evt) => state.Apply(evt)));

    /// <summary>The source store and items of a transfer order, for the handler to release them.</summary>
    public (StoreId From, List<ItemId> ItemIds) TransferDetails =>
        _state.Transfer ?? throw new InvalidOperationException($"Order {_state.Id.Value} is not a transfer order.");

    public List<OrderEvent> CreateBuyingOrder(List<ItemId> itemIds)
    {
        EnsureNew();
        return [new BuyingOrderCreated(_state.Id, itemIds)];
    }

    public List<OrderEvent> CreateTransferOrder(StoreId storeId, StoreId from, List<ItemId> itemIds)
    {
        EnsureNew();
        return [new TransferOrderCreated(storeId, _state.Id, from, itemIds)];
    }

    public List<OrderEvent> CancelTransferOrder(StoreId storeId)
    {
        if (_state.Transfer is null) throw new InvalidOperationException($"Order {_state.Id.Value} is not a transfer order of store {storeId.Value}.");
        if (_state.Cancelled) throw new InvalidOperationException($"Order {_state.Id.Value} of store {storeId.Value} is already cancelled.");
        return [new TransferOrderCancelled(storeId, _state.Id)];
    }

    private void EnsureNew()
    {
        if (_state.Exists) throw new InvalidOperationException($"Order {_state.Id.Value} already exists.");
    }
}
