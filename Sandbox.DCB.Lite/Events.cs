using System.Text.Json.Serialization;
using Sandbox.Common;
using Sandbox.Common.Dsl;

namespace Sandbox.DCB.Lite;

// When a case's properties are a superset of another case's in the same union, the extra property is [JsonRequired]
// so the structural classifier can still pick the smaller case.

public sealed record BuyingOrderCreated(OrderId OrderId, List<ItemId> ItemIds) : IEvent;

/// <summary>Store <see cref="StoreId"/> orders items from store <see cref="From"/>.</summary>
public sealed record TransferOrderCreated(StoreId StoreId, OrderId OrderId, [property: JsonRequired] StoreId From, List<ItemId> ItemIds) : IEvent;

/// <summary>Store <see cref="StoreId"/> cancels its transfer order <see cref="CancelledOrderId"/>.</summary>
public sealed record TransferOrderCancelled(StoreId StoreId, OrderId CancelledOrderId) : IEvent;

public sealed record ItemBought(ItemId ItemId, OrderId OrderId, string Description, decimal Price) : IEvent;

/// <summary>The item of <see cref="StoreId"/> is set aside for the transfer order <see cref="OrderId"/> of store <see cref="ReservedFor"/>.</summary>
public sealed record ItemReserved(StoreId StoreId, ItemId ItemId, StoreId ReservedFor, OrderId OrderId) : IEvent;

/// <summary>The item of <see cref="StoreId"/> is available again because the transfer order <see cref="CancelledOrderId"/> was cancelled.</summary>
public sealed record ItemReleased(StoreId StoreId, [property: JsonRequired] ItemId ItemId, OrderId CancelledOrderId) : IEvent;

// One union per stream: every event that can be flagged on that stream.

[JsonUnion(TypeClassifier = typeof(JsonUnionTypeStructuralClassifier))]
public union OrderEvent(BuyingOrderCreated, TransferOrderCreated, TransferOrderCancelled, ItemBought, ItemReserved, ItemReleased) : IEvent;

[JsonUnion(TypeClassifier = typeof(JsonUnionTypeStructuralClassifier))]
public union ItemEvent(ItemBought, ItemReserved, ItemReleased) : IEvent;

public static class Streams
{
    public static Stream<OrderEvent> Order(StoreId store, OrderId id) => new(new EventStore.Tag(store.Value, "order", id.Value));
    public static Stream<ItemEvent> Item(StoreId store, ItemId id) => new(new EventStore.Tag(store.Value, "item", id.Value));
}
