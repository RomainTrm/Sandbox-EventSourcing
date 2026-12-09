using Sandbox.Common;
using Sandbox.Common.Commands;
using Sandbox.Common.Dsl;

namespace Sandbox.DCB.Lite.Commands;

public class CreateBuyingOrderDecider(CreatePurchaseOrder command) : IDecider<CreateBuyingOrderDecider.State>
{
    public sealed record State(bool OrderExists, IReadOnlySet<ItemId> ExistingItems);

    public IReadOnlyList<Stream> BuildQuery() =>
        [Streams.PurchaseOrder(command.StoreId, command.OrderId), ..command.NewItems.Select(newItem => Streams.Item(command.StoreId, newItem.Id))];

    public State Rehydrate(LoadedStreams streams)
    {
        var orderExists = streams.Get(Streams.PurchaseOrder(command.StoreId, command.OrderId)).Any(evt => evt switch
        {
            BuyingOrderCreated or TransferOrderCreated or TransferOrderCancelled => true,
            ItemBought or ItemReserved or ItemReleased => false,
        });

        var existingItems = command.NewItems
            .Select(newItem => newItem.Id)
            .Where(itemId => streams.Get(Streams.Item(command.StoreId, itemId)).Any(evt => evt switch
            {
                ItemBought or ItemReserved or ItemReleased => true,
            }))
            .ToHashSet();

        return new State(orderExists, existingItems);
    }

    public IEnumerable<EventStore.EventToSave<IEvent>> Decide(State state)
    {
        if (state.OrderExists)
            throw new InvalidOperationException($"Order {command.OrderId.Value} already exists in store {command.StoreId.Value}.");

        var existingItems = command.NewItems.Where(newItem => state.ExistingItems.Contains(newItem.Id)).ToList();
        if (existingItems.Count > 0)
            throw new InvalidOperationException(
                $"Items {string.Join(", ", existingItems.Select(item => item.Id.Value))} already exist in store {command.StoreId.Value}.");

        var orderTag = Streams.PurchaseOrder(command.StoreId, command.OrderId).Tag;
        return
        [
            new(new BuyingOrderCreated(command.OrderId, command.NewItems.Select(newItem => newItem.Id).ToList()), [orderTag]),
            ..command.NewItems.Select(newItem => new EventStore.EventToSave<IEvent>(
                new ItemBought(newItem.Id, command.OrderId, newItem.Description, newItem.Price),
                [Streams.Item(command.StoreId, newItem.Id).Tag, orderTag])),
        ];
    }
}
