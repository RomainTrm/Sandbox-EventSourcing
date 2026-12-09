using Sandbox.Common.Dsl;

namespace Sandbox.Common.Commands;

/// <summary>Store <paramref name="StoreId"/> cancels its transfer order: the items it reserved become available again.</summary>
public record CancelTransferOrder(StoreId StoreId, TransferOrderId OrderId) : ICommand;
