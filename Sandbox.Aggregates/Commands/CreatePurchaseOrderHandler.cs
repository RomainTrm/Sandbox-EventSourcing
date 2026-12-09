using Sandbox.Aggregates.Aggregates;
using Sandbox.Common;
using Sandbox.Common.Commands;
using Sandbox.Common.Database;
using Sandbox.Common.Dsl;

namespace Sandbox.Aggregates.Commands;

public class CreatePurchaseOrderHandler(IConnectionFactory connectionFactory, EventBus eventBus) : ICommandHandler<CreatePurchaseOrder>
{
    private readonly Task<EventStore> _eventStore = EventStore.Build(connectionFactory, eventBus);

    public async Task Handle(CreatePurchaseOrder command)
    {
        var eventStore = await _eventStore;
        var tenant = command.StoreId.Value;

        var orderQuery = new EventStore.Query(tenant, PurchaseOrderAggregate.Name, command.OrderId.Value);
        var orderEvents = await eventStore.LoadEvents<PurchaseOrderEvent>(orderQuery);
        var order = PurchaseOrderAggregate.Rehydrate(command.OrderId, orderEvents);
        var newOrderEvents = order.Create(command.StoreId, command.NewItems.Select(newItem => newItem.Id).ToList());

        List<EventStore.SaveRequest> saveRequests = [new EventStore.SaveRequest<PurchaseOrderEvent>(orderQuery, orderEvents.Count, newOrderEvents)];

        EventStore.Query ItemQuery(ItemId itemId) => new(tenant, ItemAggregate.Name, itemId.Value);
        var itemStreams = await eventStore.LoadEvents<ItemEvent>(command.NewItems.Select(newItem => ItemQuery(newItem.Id)));

        foreach (var newItem in command.NewItems)
        {
            var itemQuery = ItemQuery(newItem.Id);
            var itemEvents = itemStreams[itemQuery];
            var item = ItemAggregate.Rehydrate(newItem.Id, itemEvents);
            var newItemEvents = item.BuyFromCustomer(command.StoreId, command.OrderId, newItem.Description, newItem.Price);
            saveRequests.Add(new EventStore.SaveRequest<ItemEvent>(itemQuery, itemEvents.Count, newItemEvents));
        }

        await eventStore.SaveEvents(saveRequests);
    }
}
