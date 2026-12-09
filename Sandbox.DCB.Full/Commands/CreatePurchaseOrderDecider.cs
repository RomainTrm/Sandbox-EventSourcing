using System.Text.Json.Serialization;
using Sandbox.Common;
using Sandbox.Common.Commands;
using Sandbox.Common.Dsl;

namespace Sandbox.DCB.Full.Commands;

public class CreatePurchaseOrderDecider(CreatePurchaseOrder command) : IDecider<CreatePurchaseOrderDecider.Event, CreatePurchaseOrderDecider.State>
{
    /// <summary>The events this decision reads: what creates the purchase order, and anything that brings an item into the store.</summary>
    [JsonUnion(TypeClassifier = typeof(JsonUnionTypeStructuralClassifier))]
    public union Event(PurchaseOrderCreated, ItemPurchased, ItemBought) : IEvent;

    public sealed record State(bool OrderExists, IReadOnlySet<ItemId> ExistingItems) : IDeciderState<State, Event>
    {
        public static State InitialState => new(false, new HashSet<ItemId>());

        // The query only selects tags of the command's store, so every loaded event belongs to it.
        public State ApplyEvent(Event evt) => evt switch
        {
            PurchaseOrderCreated => this with { OrderExists = true },
            ItemPurchased purchased => WithItem(purchased.ItemId),
            ItemBought bought => WithItem(bought.ItemId),
        };

        private State WithItem(ItemId itemId) => this with { ExistingItems = new HashSet<ItemId>(ExistingItems) { itemId } };
    }

    public IReadOnlyList<EventStore.Tag> BuildQuery() =>
        [Tags.PurchaseOrder(command.StoreId, command.OrderId), ..command.NewItems.Select(newItem => Tags.Item(command.StoreId, newItem.Id))];

    public IEnumerable<EventStore.EventToSave<IEvent>> Decide(State state)
    {
        if (state.OrderExists)
            throw new InvalidOperationException($"Purchase order {command.OrderId.Value} already exists in store {command.StoreId.Value}.");

        var existingItems = command.NewItems.Where(newItem => state.ExistingItems.Contains(newItem.Id)).ToList();
        if (existingItems.Count > 0)
            throw new InvalidOperationException($"Items {string.Join(", ", existingItems.Select(item => item.Id.Value))} already exist in store {command.StoreId.Value}.");

        var orderTag = Tags.PurchaseOrder(command.StoreId, command.OrderId);
        return
        [
            new(new PurchaseOrderCreated(command.StoreId, command.OrderId, command.NewItems.Select(newItem => newItem.Id).ToList()), [orderTag]),
            ..command.NewItems.Select(newItem => new EventStore.EventToSave<IEvent>(
                new ItemPurchased(command.StoreId, newItem.Id, command.OrderId, newItem.Description, newItem.Price),
                [Tags.Item(command.StoreId, newItem.Id), orderTag])),
        ];
    }
}
