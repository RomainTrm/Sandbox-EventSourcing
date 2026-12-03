using Sandbox.Aggregates.Aggregates;
using Sandbox.Common;
using Sandbox.Common.Commands;
using Sandbox.Common.Database;

namespace Sandbox.Aggregates.Commands;

/// <summary>
/// Accepts a transfer order: each item is sold and sent by the source store, and bought by the ordering store under its
/// new identity. Both stores' aggregates are saved in one atomic SaveEvents.
/// </summary>
public class AcceptTransferOrderHandler(IConnectionFactory connectionFactory, EventBus eventBus) : ICommandHandler<AcceptTransferOrder>
{
    private readonly Task<EventStore> _eventStore = EventStore.Build(connectionFactory, eventBus);

    public async Task Handle(AcceptTransferOrder command)
    {
        var eventStore = await _eventStore;

        var orderQuery = new EventStore.Query(command.StoreId.Value, OrderAggregate.Name, command.OrderId.Value);
        var orderEvents = await eventStore.LoadEvents<OrderEvent>(orderQuery);
        var order = OrderAggregate.Rehydrate(command.OrderId, orderEvents);

        List<EventStore.SaveRequest> saveRequests =
        [
            new EventStore.SaveRequest<OrderEvent>(orderQuery, orderEvents.Count, order.AcceptTransferOrder(command.StoreId, command.Items)),
        ];

        var (from, _) = order.TransferDetails;
        foreach (var (itemId, newItemId) in command.Items)
        {
            var soldQuery = new EventStore.Query(from.Value, ItemAggregate.Name, itemId.Value);
            var soldEvents = await eventStore.LoadEvents<ItemEvent>(soldQuery);
            var soldItem = ItemAggregate.Rehydrate(itemId, soldEvents);
            saveRequests.Add(new EventStore.SaveRequest<ItemEvent>(soldQuery, soldEvents.Count, soldItem.Sell(from, command.StoreId, command.OrderId)));

            var boughtQuery = new EventStore.Query(command.StoreId.Value, ItemAggregate.Name, newItemId.Value);
            var boughtEvents = await eventStore.LoadEvents<ItemEvent>(boughtQuery);
            var boughtItem = ItemAggregate.Rehydrate(newItemId, boughtEvents);
            var (description, price) = soldItem.Details;
            var newBoughtEvents = boughtItem.BuyFromStore(command.OrderId, description, price, new PreviousIdentity(from, itemId));
            saveRequests.Add(new EventStore.SaveRequest<ItemEvent>(boughtQuery, boughtEvents.Count, newBoughtEvents));
        }

        await eventStore.SaveEvents(saveRequests);
    }
}
