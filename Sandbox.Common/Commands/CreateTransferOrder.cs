using Sandbox.Common.Dsl;

namespace Sandbox.Common.Commands;

/// <summary>Store <paramref name="To"/> orders items from store <paramref name="From"/>: they are reserved there until the order is accepted or cancelled.</summary>
public record CreateTransferOrder(StoreId From, StoreId To, TransferOrderId OrderId, List<ItemId> Items) : ICommand;
