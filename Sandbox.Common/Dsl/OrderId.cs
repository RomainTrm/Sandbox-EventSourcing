using System.Text.Json.Serialization;

namespace Sandbox.Common.Dsl;

/// <summary>
/// Identifies an order of any kind. Use it where every kind of order applies (e.g. an item bought through any order),
/// and a subtype where only one kind does. It is serialized with a type discriminator, so the kind survives a round-trip.
/// </summary>
[JsonPolymorphic(InferClosedTypePolymorphism = true)]
public closed record OrderId(string Value);

/// <summary>Identifies a purchase order: a store buys items from a customer.</summary>
public sealed record PurchaseOrderId(string Value) : OrderId(Value);

/// <summary>Identifies a transfer order: a store buys items from another store.</summary>
public sealed record TransferOrderId(string Value) : OrderId(Value);
