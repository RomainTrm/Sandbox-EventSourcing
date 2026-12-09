using Sandbox.Common;
using Sandbox.Common.Commands;
using Sandbox.Common.Dsl;

namespace Sandbox.DCB.Lite.Commands;

/// <summary>
/// Store <c>To</c> orders items from store <c>From</c>: the order is created in <c>To</c>, and each item is reserved
/// in <c>From</c> for that order. The streams of both stores are loaded and saved together, so it is atomic.
/// </summary>
public class CreateTransferOrderDecider(CreateTransferOrder command) : IDecider<CreateTransferOrderDecider.State>
{
    public sealed record SourceItem(ItemId Id, bool Exists, bool Reserved);

    public sealed record State(bool OrderExists, IReadOnlyList<SourceItem> SourceItems);

    public IReadOnlyList<Stream> BuildQuery() =>
        [Streams.TransferOrder(command.To, command.OrderId), ..command.Items.Select(itemId => Streams.Item(command.From, itemId))];

    public State Rehydrate(LoadedStreams streams)
    {
        var orderExists = streams.Get(Streams.TransferOrder(command.To, command.OrderId)).Any(evt => evt switch
        {
            BuyingOrderCreated or TransferOrderCreated or TransferOrderCancelled => true,
            ItemBought or ItemReserved or ItemReleased => false,
        });

        var sourceItems = command.Items
            .Select(itemId => streams.Get(Streams.Item(command.From, itemId)).Aggregate(
                new SourceItem(itemId, false, false),
                (item, evt) => evt switch
                {
                    ItemBought => item with { Exists = true },
                    ItemReserved => item with { Reserved = true },
                    ItemReleased => item with { Reserved = false },
                }))
            .ToList();

        return new State(orderExists, sourceItems);
    }

    public IEnumerable<EventStore.EventToSave<IEvent>> Decide(State state)
    {
        if (command.From == command.To)
            throw new InvalidOperationException($"Store {command.To.Value} can't order items from itself.");
        if (state.OrderExists)
            throw new InvalidOperationException($"Order {command.OrderId.Value} already exists in store {command.To.Value}.");

        var missing = state.SourceItems.Where(item => !item.Exists).ToList();
        if (missing.Count > 0)
            throw new InvalidOperationException($"Items {Join(missing)} don't exist in store {command.From.Value}.");

        var reserved = state.SourceItems.Where(item => item.Reserved).ToList();
        if (reserved.Count > 0)
            throw new InvalidOperationException($"Items {Join(reserved)} of store {command.From.Value} are already reserved.");

        var orderTag = Streams.TransferOrder(command.To, command.OrderId).Tag;
        return
        [
            new(new TransferOrderCreated(command.To, command.OrderId, command.From, command.Items), [orderTag]),
            ..command.Items.Select(itemId => new EventStore.EventToSave<IEvent>(
                new ItemReserved(command.From, itemId, command.To, command.OrderId),
                [Streams.Item(command.From, itemId).Tag, orderTag])),
        ];
    }

    private static string Join(IEnumerable<SourceItem> items) => string.Join(", ", items.Select(item => item.Id.Value));
}
