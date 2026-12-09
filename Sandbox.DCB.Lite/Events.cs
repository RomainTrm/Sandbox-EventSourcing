using System.Text.Json.Serialization;
using Sandbox.Common;
using Sandbox.Common.Dsl;

namespace Sandbox.DCB.Lite;

// When a case's properties are a superset of another case's in the same union, the extra property is [JsonRequired]
// so the structural classifier can still pick the smaller case.

public sealed record BuyingOrderCreated(PurchaseOrderId OrderId, List<ItemId> ItemIds) : IEvent;

/// <summary>Store <see cref="StoreId"/> orders items from store <see cref="From"/>.</summary>
public sealed record TransferOrderCreated(StoreId StoreId, TransferOrderId OrderId, [property: JsonRequired] StoreId From, List<ItemId> ItemIds) : IEvent;

/// <summary>Store <see cref="StoreId"/> cancels its transfer order <see cref="CancelledOrderId"/>.</summary>
public sealed record TransferOrderCancelled(StoreId StoreId, TransferOrderId CancelledOrderId) : IEvent;

public sealed record ItemBought(ItemId ItemId, PurchaseOrderId OrderId, string Description, decimal Price) : IEvent;

/// <summary>The item of <see cref="StoreId"/> is set aside for the transfer order <see cref="OrderId"/> of store <see cref="ReservedFor"/>.</summary>
public sealed record ItemReserved(StoreId StoreId, ItemId ItemId, StoreId ReservedFor, TransferOrderId OrderId) : IEvent;

/// <summary>The item of <see cref="StoreId"/> is available again because the transfer order <see cref="CancelledOrderId"/> was cancelled.</summary>
public sealed record ItemReleased(StoreId StoreId, [property: JsonRequired] ItemId ItemId, TransferOrderId CancelledOrderId) : IEvent;

// One union per stream: every event that can be flagged on that stream.

[JsonUnion(TypeClassifier = typeof(JsonUnionTypeStructuralClassifier))]
public union OrderEvent(BuyingOrderCreated, TransferOrderCreated, TransferOrderCancelled, ItemBought, ItemReserved, ItemReleased) : IEvent;

[JsonUnion(TypeClassifier = typeof(JsonUnionTypeStructuralClassifier))]
public union ItemEvent(ItemBought, ItemReserved, ItemReleased) : IEvent;

public static class Streams
{
    public static Stream<OrderEvent> PurchaseOrder(StoreId store, PurchaseOrderId id) => new(new EventStore.Tag(store.Value, "purchase-order", id.Value));
    public static Stream<OrderEvent> TransferOrder(StoreId store, TransferOrderId id) => new(new EventStore.Tag(store.Value, "transfer-order", id.Value));
    public static Stream<ItemEvent> Item(StoreId store, ItemId id) => new(new EventStore.Tag(store.Value, "item", id.Value));
}
