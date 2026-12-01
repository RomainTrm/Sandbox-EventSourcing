using System.Text.Json.Serialization;
using Sandbox.Common;
using Sandbox.Common.Dsl;

namespace Sandbox.DCB.Full;

// Events are plain records. Each decider reads them through its own union of the events it requests.
// A query can span stores, and a loaded event doesn't say which tag matched it, so every event carries its StoreId.
// When a case's properties are a superset of another case's, the extra property is [JsonRequired] so the union's
// structural classifier can still pick the smaller case.

public sealed record BuyingOrderCreated(StoreId StoreId, OrderId OrderId, List<ItemId> ItemIds) : IEvent;

/// <summary>Store <see cref="StoreId"/> orders items from store <see cref="From"/>.</summary>
public sealed record TransferOrderCreated(StoreId StoreId, OrderId OrderId, [property: JsonRequired] StoreId From, List<ItemId> ItemIds) : IEvent;

/// <summary>Store <see cref="StoreId"/> cancels its transfer order <see cref="CancelledOrderId"/>.</summary>
public sealed record TransferOrderCancelled(StoreId StoreId, OrderId CancelledOrderId) : IEvent;

public sealed record ItemBought(StoreId StoreId, ItemId ItemId, OrderId OrderId, string Description, decimal Price) : IEvent;

/// <summary>The item of <see cref="StoreId"/> is set aside for the transfer order <see cref="OrderId"/> of store <see cref="ReservedFor"/>.</summary>
public sealed record ItemReserved(StoreId StoreId, ItemId ItemId, StoreId ReservedFor, OrderId OrderId) : IEvent;

/// <summary>The item of <see cref="StoreId"/> is available again because the transfer order <see cref="CancelledOrderId"/> was cancelled.</summary>
public sealed record ItemReleased(StoreId StoreId, [property: JsonRequired] ItemId ItemId, OrderId CancelledOrderId) : IEvent;

public static class Tags
{
    public static EventStore.Tag Order(StoreId store, OrderId id) => new(store.Value, "order", id.Value);
    public static EventStore.Tag Item(StoreId store, ItemId id) => new(store.Value, "item", id.Value);
}
