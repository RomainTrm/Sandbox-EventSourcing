using Sandbox.Aggregates.Aggregates;
using Sandbox.Common;
using Sandbox.Common.Commands;
using Sandbox.Common.Database;
using Sandbox.Common.Dsl;

namespace Sandbox.Aggregates.Commands;

/// <summary>
/// Completes an accepted transfer order: its items, under their new identities, are received in the ordering store.
/// Everything is saved in one atomic SaveEvents.
/// </summary>
public class TransferOrderReceivedHandler(IConnectionFactory connectionFactory, EventBus eventBus) : ICommandHandler<TransferOrderReceived>
{
    private readonly Task<EventStore> _eventStore = EventStore.Build(connectionFactory, eventBus);

    public async Task Handle(TransferOrderReceived command)
    {
        var eventStore = await _eventStore;

        var orderQuery = new EventStore.Query(command.StoreId.Value, TransferOrderAggregate.Name, command.OrderId.Value);
        var orderEvents = await eventStore.LoadEvents<TransferOrderEvent>(orderQuery);
        var order = TransferOrderAggregate.Rehydrate(command.OrderId, orderEvents);

        List<EventStore.SaveRequest> saveRequests =
        [
            new EventStore.SaveRequest<TransferOrderEvent>(orderQuery, orderEvents.Count, order.Complete(command.StoreId)),
        ];

        EventStore.Query ItemQuery(ItemId itemId) => new(command.StoreId.Value, ItemAggregate.Name, itemId.Value);
        var itemStreams = await eventStore.LoadEvents<ItemEvent>(order.NewItemIds.Select(ItemQuery));

        foreach (var itemId in order.NewItemIds)
        {
            var itemQuery = ItemQuery(itemId);
            var itemEvents = itemStreams[itemQuery];
            var item = ItemAggregate.Rehydrate(itemId, itemEvents);
            saveRequests.Add(new EventStore.SaveRequest<ItemEvent>(itemQuery, itemEvents.Count, item.Receive(command.StoreId, command.OrderId)));
        }

        await eventStore.SaveEvents(saveRequests);
    }
}
