using System.Text.Json.Serialization;
using Sandbox.Common;
using Sandbox.Common.Dsl;

namespace Sandbox.DCB.Full;

// Events are plain records. Each decider reads them through its own union of the events it requests.
// A query can span stores, and a loaded event doesn't say which tag matched it, so every event carries its StoreId.
// When a case's properties are a superset of another case's, the extra property is [JsonRequired] so the union's
// structural classifier can still pick the smaller case.

/// <summary>Store <see cref="StoreId"/> bought <see cref="ItemIds"/> from a customer.</summary>
public sealed record PurchaseOrderCreated(StoreId StoreId, PurchaseOrderId OrderId, List<ItemId> ItemIds) : IEvent;

/// <summary>Store <see cref="StoreId"/> orders items from store <see cref="From"/>.</summary>
public sealed record TransferOrderCreated(StoreId StoreId, TransferOrderId OrderId, StoreId From, List<ItemId> ItemIds) : IEvent;

/// <summary>Store <see cref="StoreId"/> cancels its transfer order <see cref="CancelledOrderId"/>.</summary>
public sealed record TransferOrderCancelled(StoreId StoreId, TransferOrderId CancelledOrderId) : IEvent;

/// <summary>The transfer order of store <see cref="StoreId"/> is accepted. Its items will be <see cref="NewItemIds"/> in that store.</summary>
public sealed record TransferOrderAccepted(StoreId StoreId, TransferOrderId AcceptedOrderId, List<ItemId> NewItemIds) : IEvent;

/// <summary>Store <see cref="StoreId"/> received the items of its transfer order <see cref="CompletedOrderId"/>.</summary>
public sealed record TransferOrderCompleted(StoreId StoreId, TransferOrderId CompletedOrderId) : IEvent;

/// <summary>Store <see cref="StoreId"/> bought the item from a customer through <see cref="PurchaseOrderId"/>: it is in the store at once.</summary>
public sealed record ItemPurchased(StoreId StoreId, ItemId ItemId, PurchaseOrderId PurchaseOrderId, string Description, decimal Price) : IEvent;

/// <summary>The item now belongs to the store through a transfer order, but it is in transit until its <see cref="ItemReceived"/>.</summary>
/// <param name="PreviousIdentity">The item's identity in the store it was transferred from.</param>
public sealed record ItemBought(StoreId StoreId, ItemId ItemId, TransferOrderId OrderId, string Description, decimal Price, PreviousIdentity PreviousIdentity) : IEvent;

public sealed record PreviousIdentity(StoreId StoreId, ItemId ItemId);

/// <summary>
/// The item of <see cref="StoreId"/> is set aside for the transfer order <see cref="OrderId"/> of store <see cref="ReservedFor"/>.
/// It carries the item's description and price, so the order can be accepted from its own tag.
/// </summary>
public sealed record ItemReserved(StoreId StoreId, ItemId ItemId, [property: JsonRequired] StoreId ReservedFor, TransferOrderId OrderId, string Description, decimal Price) : IEvent;

/// <summary>The item of <see cref="StoreId"/> is available again because the transfer order <see cref="CancelledOrderId"/> was cancelled.</summary>
public sealed record ItemReleased(StoreId StoreId, [property: JsonRequired] ItemId ItemId, TransferOrderId CancelledOrderId) : IEvent;

/// <summary>The item of <see cref="StoreId"/> now belongs to store <see cref="SoldTo"/>, through its transfer order <see cref="OrderId"/>.</summary>
public sealed record ItemSold(StoreId StoreId, ItemId ItemId, StoreId SoldTo, TransferOrderId OrderId) : IEvent;

/// <summary>The item left <see cref="StoreId"/> for store <see cref="SentTo"/>.</summary>
public sealed record ItemSent(StoreId StoreId, ItemId ItemId, StoreId SentTo, TransferOrderId OrderId) : IEvent;

/// <summary>The item bought through the transfer order <see cref="ReceivedOrderId"/> arrived in <see cref="StoreId"/>.</summary>
public sealed record ItemReceived(StoreId StoreId, ItemId ItemId, TransferOrderId ReceivedOrderId) : IEvent;

public static class Tags
{
    public static EventStore.Tag PurchaseOrder(StoreId store, PurchaseOrderId id) => new(store.Value, "purchase-order", id.Value);
    public static EventStore.Tag TransferOrder(StoreId store, TransferOrderId id) => new(store.Value, "transfer-order", id.Value);
    public static EventStore.Tag Item(StoreId store, ItemId id) => new(store.Value, "item", id.Value);
}
