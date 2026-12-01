using Sandbox.Aggregates.Aggregates;
using Sandbox.Common;
using Sandbox.Common.Commands;
using Sandbox.Common.Database;

namespace Sandbox.Aggregates.Commands;

/// <summary>
/// Cancels a transfer order: the order is cancelled in the ordering store, and every item it reserved is released in
/// the source store. The order tells which store and items to load. Everything is saved in one atomic SaveEvents.
/// </summary>
public class CancelTransferOrderHandler(IConnectionFactory connectionFactory, EventBus eventBus) : ICommandHandler<CancelTransferOrder>
{
    private readonly Task<EventStore> _eventStore = EventStore.Build(connectionFactory, eventBus);

    public async Task Handle(CancelTransferOrder command)
    {
        var eventStore = await _eventStore;

        var orderQuery = new EventStore.Query(command.StoreId.Value, OrderAggregate.Name, command.OrderId.Value);
        var orderEvents = await eventStore.LoadEvents<OrderEvent>(orderQuery);
        var order = OrderAggregate.Rehydrate(command.OrderId, orderEvents);

        List<EventStore.SaveRequest> saveRequests =
        [
            new EventStore.SaveRequest<OrderEvent>(orderQuery, orderEvents.Count, order.CancelTransferOrder(command.StoreId)),
        ];

        var (from, itemIds) = order.TransferDetails;
        foreach (var itemId in itemIds)
        {
            var itemQuery = new EventStore.Query(from.Value, ItemAggregate.Name, itemId.Value);
            var itemEvents = await eventStore.LoadEvents<ItemEvent>(itemQuery);
            var item = ItemAggregate.Rehydrate(itemId, itemEvents);
            saveRequests.Add(new EventStore.SaveRequest<ItemEvent>(itemQuery, itemEvents.Count, item.Release(from, command.StoreId, command.OrderId)));
        }

        await eventStore.SaveEvents(saveRequests);
    }
}
