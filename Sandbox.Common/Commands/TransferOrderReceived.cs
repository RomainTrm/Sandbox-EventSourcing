using Sandbox.Common.Dsl;

namespace Sandbox.Common.Commands;

/// <summary>Store <paramref name="StoreId"/> received the items of its accepted transfer order: they become available there.</summary>
public record TransferOrderReceived(StoreId StoreId, TransferOrderId OrderId) : ICommand;
