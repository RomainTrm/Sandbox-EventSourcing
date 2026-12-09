using Sandbox.Common.Dsl;

namespace Sandbox.Common.Commands;

/// <summary>
/// The transfer order of store <paramref name="StoreId"/> is accepted: its items leave the source store and are in
/// transit, under new identities, until <see cref="TransferOrderReceived"/>.
/// </summary>
public record AcceptTransferOrder(StoreId StoreId, TransferOrderId OrderId) : ICommand;
