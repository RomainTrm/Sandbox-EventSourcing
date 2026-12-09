using Sandbox.Aggregates.Aggregates;
using Sandbox.Common;
using Sandbox.Common.Commands;
using Sandbox.Common.Database;
using Sandbox.Common.Dsl;

namespace Sandbox.Aggregates.Commands;

/// <summary>
/// Store <c>To</c> orders items from store <c>From</c>: the order is created in <c>To</c>, and each item is reserved
/// in <c>From</c> for that order. Both stores' aggregates are saved in one atomic SaveEvents.
/// </summary>
public class CreateTransferOrderHandler(IConnectionFactory connectionFactory, EventBus eventBus) : ICommandHandler<CreateTransferOrder>
{
    private readonly Task<EventStore> _eventStore = EventStore.Build(connectionFactory, eventBus);

    public async Task Handle(CreateTransferOrder command)
    {
        if (command.From == command.To)
            throw new InvalidOperationException($"Store {command.To.Value} can't order items from itself.");

        var eventStore = await _eventStore;

        var orderQuery = new EventStore.Query(command.To.Value, TransferOrderAggregate.Name, command.OrderId.Value);
        var orderEvents = await eventStore.LoadEvents<TransferOrderEvent>(orderQuery);
        var order = TransferOrderAggregate.Rehydrate(command.OrderId, orderEvents);

        List<EventStore.SaveRequest> saveRequests =
        [
            new EventStore.SaveRequest<TransferOrderEvent>(orderQuery, orderEvents.Count, order.Create(command.To, command.From, command.Items)),
        ];

        EventStore.Query ItemQuery(ItemId itemId) => new(command.From.Value, ItemAggregate.Name, itemId.Value);
        var itemStreams = await eventStore.LoadEvents<ItemEvent>(command.Items.Select(ItemQuery));

        foreach (var itemId in command.Items)
        {
            var itemQuery = ItemQuery(itemId);
            var itemEvents = itemStreams[itemQuery];
            var item = ItemAggregate.Rehydrate(itemId, itemEvents);
            saveRequests.Add(new EventStore.SaveRequest<ItemEvent>(itemQuery, itemEvents.Count, item.Reserve(command.From, command.To, command.OrderId)));
        }

        await eventStore.SaveEvents(saveRequests);
    }
}
