using System.Text.Json.Serialization;
using Sandbox.Common;
using Sandbox.Common.Commands;
using Sandbox.Common.Dsl;

namespace Sandbox.Aggregates.Aggregates;

public sealed record BuyingOrderCreated(OrderId OrderId, List<ItemId> ItemIds) : IEvent;

/// <summary>Store <see cref="StoreId"/> orders items from store <see cref="From"/>.</summary>
public sealed record TransferOrderCreated(StoreId StoreId, OrderId OrderId, [property: JsonRequired] StoreId From, List<ItemId> ItemIds) : IEvent;

/// <summary>Store <see cref="StoreId"/> cancels its transfer order <see cref="CancelledOrderId"/>.</summary>
public sealed record TransferOrderCancelled(StoreId StoreId, OrderId CancelledOrderId) : IEvent;

/// <summary>The transfer order of store <see cref="StoreId"/> is accepted. Its items will be <see cref="NewItemIds"/> in that store.</summary>
public sealed record TransferOrderAccepted(StoreId StoreId, OrderId AcceptedOrderId, List<ItemId> NewItemIds) : IEvent;

/// <summary>Store <see cref="StoreId"/> received the items of its transfer order <see cref="CompletedOrderId"/>.</summary>
public sealed record TransferOrderCompleted(StoreId StoreId, OrderId CompletedOrderId) : IEvent;

[JsonUnion(TypeClassifier = typeof(JsonUnionTypeStructuralClassifier))]
public union OrderEvent(BuyingOrderCreated, TransferOrderCreated, TransferOrderCancelled, TransferOrderAccepted, TransferOrderCompleted) : IEvent;

public class OrderAggregate
{
    public const string Name = "order";

    public enum TransferStatus { Pending, Cancelled, Accepted, Completed }

    /// <param name="Transfer">The transfer order's source store and items, or null for a buying order or a new order.</param>
    /// <param name="NewItemIds">The items' identities in the ordering store, once the transfer order is accepted.</param>
    public sealed record State(OrderId Id, bool Exists, (StoreId From, List<ItemId> ItemIds)? Transfer, TransferStatus Status, List<ItemId> NewItemIds)
    {
        public static State Initial(OrderId id) => new(id, false, null, TransferStatus.Pending, []);

        public State Apply(OrderEvent evt) => evt switch
        {
            BuyingOrderCreated => this with { Exists = true },
            TransferOrderCreated created => this with { Exists = true, Transfer = (created.From, created.ItemIds) },
            TransferOrderCancelled => this with { Status = TransferStatus.Cancelled },
            TransferOrderAccepted accepted => this with { Status = TransferStatus.Accepted, NewItemIds = accepted.NewItemIds },
            TransferOrderCompleted => this with { Status = TransferStatus.Completed },
        };
    }

    private readonly State _state;

    private OrderAggregate(State state) => _state = state;

    public static OrderAggregate Rehydrate(OrderId id, IEnumerable<OrderEvent> events)
        => new(events.Aggregate(State.Initial(id), (state, evt) => state.Apply(evt)));

    /// <summary>The source store and items of a transfer order, for the handler to release or sell them.</summary>
    public (StoreId From, List<ItemId> ItemIds) TransferDetails =>
        _state.Transfer ?? throw new InvalidOperationException($"Order {_state.Id.Value} is not a transfer order.");

    /// <summary>The identities of an accepted transfer order's items in the ordering store, for the handler to receive them.</summary>
    public List<ItemId> NewItemIds => _state.NewItemIds;

    public List<OrderEvent> CreateBuyingOrder(List<ItemId> itemIds)
    {
        EnsureNew();
        return [new BuyingOrderCreated(_state.Id, itemIds)];
    }

    public List<OrderEvent> CreateTransferOrder(StoreId storeId, StoreId from, List<ItemId> itemIds)
    {
        EnsureNew();
        if (itemIds.Distinct().Count() != itemIds.Count)
            throw new InvalidOperationException($"Order {_state.Id.Value} of store {storeId.Value} lists the same item several times.");
        return [new TransferOrderCreated(storeId, _state.Id, from, itemIds)];
    }

    public List<OrderEvent> CancelTransferOrder(StoreId storeId)
    {
        EnsureTransferIs(TransferStatus.Pending, storeId);
        return [new TransferOrderCancelled(storeId, _state.Id)];
    }

    public List<OrderEvent> AcceptTransferOrder(StoreId storeId, List<TransferredItem> items)
    {
        EnsureTransferIs(TransferStatus.Pending, storeId);

        var orderedIds = TransferDetails.ItemIds;
        if (items.Count != orderedIds.Count || !orderedIds.ToHashSet().SetEquals(items.Select(item => item.Id)))
            throw new InvalidOperationException($"The accepted items are not the ones of order {_state.Id.Value} of store {storeId.Value}.");

        var newItemIds = items.Select(item => item.NewId).ToList();
        if (newItemIds.Distinct().Count() != newItemIds.Count)
            throw new InvalidOperationException($"Several items of order {_state.Id.Value} of store {storeId.Value} have the same new identity.");

        return [new TransferOrderAccepted(storeId, _state.Id, newItemIds)];
    }

    public List<OrderEvent> CompleteTransferOrder(StoreId storeId)
    {
        EnsureTransferIs(TransferStatus.Accepted, storeId);
        return [new TransferOrderCompleted(storeId, _state.Id)];
    }

    private void EnsureNew()
    {
        if (_state.Exists) throw new InvalidOperationException($"Order {_state.Id.Value} already exists.");
    }

    private void EnsureTransferIs(TransferStatus expected, StoreId storeId)
    {
        if (_state.Transfer is null) throw new InvalidOperationException($"Order {_state.Id.Value} is not a transfer order of store {storeId.Value}.");
        if (_state.Status != expected) throw new InvalidOperationException($"Order {_state.Id.Value} of store {storeId.Value} is {_state.Status}, not {expected}.");
    }
}
