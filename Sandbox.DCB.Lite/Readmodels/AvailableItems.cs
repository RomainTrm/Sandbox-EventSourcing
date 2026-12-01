using Sandbox.Common.Dsl;
using Sandbox.Common.Queries;

namespace Sandbox.DCB.Lite.Readmodels;

/// <summary>
/// Every handler is idempotent: the event store dispatches an event once per tag. An item reservation is also tagged
/// on the ordering store's order, so it updates the store the event names, not the tenant it was dispatched for.
/// </summary>
public class AvailableItems :
    IEventHandler<ItemBought>,
    IEventHandler<ItemReserved>,
    IEventHandler<ItemReleased>,
    IQueryHandler<GetAvailableItems, List<Item>>
{
    private readonly Dictionary<StoreId, OrderedDictionary<ItemId, Item>> _itemsByStore = new();

    public Task Handle(string tenant, string aggregateId, ItemBought @event)
    {
        ItemsOf(new StoreId(tenant)).TryAdd(@event.ItemId, new Item(@event.ItemId, @event.Description, @event.Price, null));
        return Task.CompletedTask;
    }

    public Task Handle(string tenant, string aggregateId, ItemReserved @event)
    {
        var items = ItemsOf(@event.StoreId);
        if (items.TryGetValue(@event.ItemId, out var item))
            items[@event.ItemId] = item with { Reserved = new Reservation(@event.ReservedFor, @event.OrderId) };
        return Task.CompletedTask;
    }

    public Task Handle(string tenant, string aggregateId, ItemReleased @event)
    {
        var items = ItemsOf(@event.StoreId);
        if (items.TryGetValue(@event.ItemId, out var item))
            items[@event.ItemId] = item with { Reserved = null };
        return Task.CompletedTask;
    }

    public List<Item> Request(GetAvailableItems query) =>
        _itemsByStore.TryGetValue(query.StoreId, out var items) ? items.Values.ToList() : [];

    private OrderedDictionary<ItemId, Item> ItemsOf(StoreId storeId)
    {
        if (!_itemsByStore.TryGetValue(storeId, out var items))
        {
            items = new OrderedDictionary<ItemId, Item>();
            _itemsByStore[storeId] = items;
        }
        return items;
    }
}
