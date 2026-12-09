using Sandbox.Common.Dsl;

namespace Sandbox.Common.Commands;

/// <summary>Store <paramref name="StoreId"/> buys new items from a customer: they are available in the store at once.</summary>
public record CreatePurchaseOrder(StoreId StoreId, PurchaseOrderId OrderId, List<NewItem> NewItems) : ICommand;

public record NewItem(ItemId Id, string Description, decimal Price);
