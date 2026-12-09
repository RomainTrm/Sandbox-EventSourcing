using Sandbox.Aggregates.Aggregates;
using Sandbox.Common;
using Sandbox.Common.Commands;
using Sandbox.Common.Database;
using Sandbox.Common.Dsl;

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

        var orderQuery = new EventStore.Query(command.StoreId.Value, TransferOrderAggregate.Name, command.OrderId.Value);
        var orderEvents = await eventStore.LoadEvents<TransferOrderEvent>(orderQuery);
        var order = TransferOrderAggregate.Rehydrate(command.OrderId, orderEvents);

        List<EventStore.SaveRequest> saveRequests =
        [
            new EventStore.SaveRequest<TransferOrderEvent>(orderQuery, orderEvents.Count, order.Cancel(command.StoreId)),
        ];

        var (from, itemIds) = order.Details;
        EventStore.Query ItemQuery(ItemId itemId) => new(from.Value, ItemAggregate.Name, itemId.Value);
        var itemStreams = await eventStore.LoadEvents<ItemEvent>(itemIds.Select(ItemQuery));

        foreach (var itemId in itemIds)
        {
            var itemQuery = ItemQuery(itemId);
            var itemEvents = itemStreams[itemQuery];
            var item = ItemAggregate.Rehydrate(itemId, itemEvents);
            saveRequests.Add(new EventStore.SaveRequest<ItemEvent>(itemQuery, itemEvents.Count, item.Release(from, command.StoreId, command.OrderId)));
        }

        await eventStore.SaveEvents(saveRequests);
    }
}
