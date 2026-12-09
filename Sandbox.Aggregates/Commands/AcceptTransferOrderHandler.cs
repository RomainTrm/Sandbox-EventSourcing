using Sandbox.Aggregates.Aggregates;
using Sandbox.Common;
using Sandbox.Common.Commands;
using Sandbox.Common.Database;
using Sandbox.Common.Dsl;

namespace Sandbox.Aggregates.Commands;

/// <summary>
/// Accepts a transfer order: each item is sold and sent by the source store, and bought by the ordering store under its
/// new identity. Both stores' aggregates are saved in one atomic SaveEvents.
/// </summary>
public class AcceptTransferOrderHandler(IConnectionFactory connectionFactory, EventBus eventBus, IItemIdFactory itemIdFactory)
    : ICommandHandler<AcceptTransferOrder>
{
    private readonly Task<EventStore> _eventStore = EventStore.Build(connectionFactory, eventBus);

    public async Task Handle(AcceptTransferOrder command)
    {
        var eventStore = await _eventStore;

        var orderQuery = new EventStore.Query(command.StoreId.Value, TransferOrderAggregate.Name, command.OrderId.Value);
        var orderEvents = await eventStore.LoadEvents<TransferOrderEvent>(orderQuery);
        var order = TransferOrderAggregate.Rehydrate(command.OrderId, orderEvents);

        var (from, itemIds) = order.Details;
        var newItemIds = itemIdFactory.Create(command.StoreId, itemIds.Count);

        List<EventStore.SaveRequest> saveRequests =
        [
            new EventStore.SaveRequest<TransferOrderEvent>(orderQuery, orderEvents.Count, order.Accept(command.StoreId, newItemIds)),
        ];

        EventStore.Query SoldQuery(ItemId itemId) => new(from.Value, ItemAggregate.Name, itemId.Value);
        EventStore.Query BoughtQuery(ItemId itemId) => new(command.StoreId.Value, ItemAggregate.Name, itemId.Value);
        var itemStreams = await eventStore.LoadEvents<ItemEvent>([..itemIds.Select(SoldQuery), ..newItemIds.Select(BoughtQuery)]);

        foreach (var (itemId, newItemId) in itemIds.Zip(newItemIds))
        {
            var soldQuery = SoldQuery(itemId);
            var soldEvents = itemStreams[soldQuery];
            var soldItem = ItemAggregate.Rehydrate(itemId, soldEvents);
            saveRequests.Add(new EventStore.SaveRequest<ItemEvent>(soldQuery, soldEvents.Count, soldItem.Sell(from, command.StoreId, newItemId, command.OrderId)));

            var boughtQuery = BoughtQuery(newItemId);
            var boughtEvents = itemStreams[boughtQuery];
            var boughtItem = ItemAggregate.Rehydrate(newItemId, boughtEvents);
            var (description, price) = soldItem.Details;
            var newBoughtEvents = boughtItem.BuyFromStore(command.OrderId, description, price, new PreviousIdentity(from, itemId));
            saveRequests.Add(new EventStore.SaveRequest<ItemEvent>(boughtQuery, boughtEvents.Count, newBoughtEvents));
        }

        await eventStore.SaveEvents(saveRequests);
    }
}
