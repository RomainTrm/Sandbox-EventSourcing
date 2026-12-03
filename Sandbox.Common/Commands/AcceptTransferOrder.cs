using Sandbox.Common.Dsl;

namespace Sandbox.Common.Commands;

/// <summary>
/// The transfer order of store <paramref name="StoreId"/> is accepted: its items leave the source store and are in
/// transit until <see cref="TransferOrderReceived"/>. <paramref name="Items"/> must list exactly the ordered items.
/// </summary>
public record AcceptTransferOrder(StoreId StoreId, OrderId OrderId, List<TransferredItem> Items) : ICommand;

/// <summary>The item <paramref name="Id"/> of the source store becomes <paramref name="NewId"/> in the ordering store.</summary>
public record TransferredItem(ItemId Id, ItemId NewId);
