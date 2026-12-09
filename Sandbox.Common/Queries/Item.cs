using Sandbox.Common.Dsl;

namespace Sandbox.Common.Queries;

public record Item(ItemId Id, string Description, decimal Price, Reservation? Reserved);

public record Reservation(StoreId StoreId, TransferOrderId OrderId);
