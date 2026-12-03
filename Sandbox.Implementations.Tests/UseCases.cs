using Sandbox.Common;
using Sandbox.Common.Commands;
using Sandbox.Common.Database;
using Sandbox.Common.Dsl;
using Sandbox.Common.Queries;

namespace Sandbox.Implementations.Tests;

public class UseCases : IAsyncLifetime
{
    private ImplicitRollbackTransactionConnectionFactory _factory = null!;
    private NotDisposableDatabaseConnection _connection = null!;

    public async Task InitializeAsync()
    {
        _factory = new ImplicitRollbackTransactionConnectionFactory(new DatabaseConfig());
        _connection = await _factory.CreateConnection();
    }

    public async Task DisposeAsync()
    {
        await ((IAsyncDisposable)_connection).DisposeAsync();
        await ((IAsyncDisposable)_factory).DisposeAsync();
    }

    private readonly StoreId _store1 = new("store1");
    private readonly StoreId _store2 = new("store2");
    
    private readonly OrderId _orderId1 = new("order1");
    private readonly OrderId _orderId2 = new("order2");
    private readonly OrderId _orderId3 = new("order3");

    private readonly ItemId _itemId1 = new("item1"); 
    private readonly ItemId _itemId2 = new("item2"); 
    private readonly ItemId _itemId3 = new("item3"); 
    private readonly ItemId _itemId4 = new("item4"); 
    
    [Theory, ClassData(typeof(Runners))]
    public async Task BuyNewItemsOnStore(Runners.TestCase testCase)
    {
        var runner = testCase.Factory(_connection);

        await runner.RunCommand(new CreateBuyingOrder(_store1, _orderId1, [
            new NewItem(_itemId1, "St1Or1It1", 15m),
            new NewItem(_itemId2, "St1Or1It2", 25m),
        ]));
        
        await runner.RunCommand(new CreateBuyingOrder(_store1, _orderId2, [
            new NewItem(_itemId3, "St1Or2It3", 5m),
            new NewItem(_itemId4, "St1Or2It4", 10m),
        ]));
        
        await runner.RunCommand(new CreateBuyingOrder(_store2, _orderId1, [
            new NewItem(_itemId1, "St2Or1It1", 50m),
        ]));

        var result = runner.Request<GetAvailableItems, List<Item>>(new GetAvailableItems(_store1));
        Assert.Equal([
            new Item(_itemId1, "St1Or1It1", 15m, null),
            new Item(_itemId2, "St1Or1It2", 25m, null),
            new Item(_itemId3, "St1Or2It3", 5m, null),
            new Item(_itemId4, "St1Or2It4", 10m, null),
        ], result);
    }
    
    [Theory, ClassData(typeof(Runners))]
    public async Task CreateTransferOrderShouldReserveItems(Runners.TestCase testCase)
    {
        var runner = testCase.Factory(_connection);

        await runner.RunCommand(new CreateBuyingOrder(_store1, _orderId1, [
            new NewItem(_itemId1, "St1Or1It1", 15m),
            new NewItem(_itemId2, "St1Or1It2", 25m),
            new NewItem(_itemId3, "St1Or2It3", 5m),
        ]));
        
        await runner.RunCommand(new CreateTransferOrder(_store1, _store2, _orderId2, [
            _itemId1,
            _itemId2,
        ]));

        var result = runner.Request<GetAvailableItems, List<Item>>(new GetAvailableItems(_store1));
        Assert.Equal([
            new Item(_itemId1, "St1Or1It1", 15m, new Reservation(_store2, _orderId2)),
            new Item(_itemId2, "St1Or1It2", 25m, new Reservation(_store2, _orderId2)),
            new Item(_itemId3, "St1Or2It3", 5m, null),
        ], result);
    }

    [Theory, ClassData(typeof(Runners))]
    public async Task CreateTransferOrderShouldRejectAlreadyReservedItem(Runners.TestCase testCase)
    {
        var runner = testCase.Factory(_connection);

        await runner.RunCommand(new CreateBuyingOrder(_store1, _orderId1, [
            new NewItem(_itemId1, "St1Or1It1", 15m),
            new NewItem(_itemId2, "St1Or1It2", 25m),
            new NewItem(_itemId3, "St1Or2It3", 5m),
        ]));

        await runner.RunCommand(new CreateTransferOrder(_store1, _store2, _orderId2, [
            _itemId1,
        ]));

        // item1 is already reserved by order2: the whole command is rejected, so item3 is not reserved either.
        await Assert.ThrowsAsync<InvalidOperationException>(() => runner.RunCommand(new CreateTransferOrder(_store1, _store2, _orderId3, [
            _itemId3,
            _itemId1,
        ])));

        var result = runner.Request<GetAvailableItems, List<Item>>(new GetAvailableItems(_store1));
        Assert.Equal([
            new Item(_itemId1, "St1Or1It1", 15m, new Reservation(_store2, _orderId2)),
            new Item(_itemId2, "St1Or1It2", 25m, null),
            new Item(_itemId3, "St1Or2It3", 5m, null),
        ], result);
    }

    [Theory, ClassData(typeof(Runners))]
    public async Task CancelTransferOrderShouldReleaseReservedItems(Runners.TestCase testCase)
    {
        var runner = testCase.Factory(_connection);

        await runner.RunCommand(new CreateBuyingOrder(_store1, _orderId1, [
            new NewItem(_itemId1, "St1Or1It1", 15m),
            new NewItem(_itemId2, "St1Or1It2", 25m),
            new NewItem(_itemId3, "St1Or2It3", 5m),
        ]));

        await runner.RunCommand(new CreateTransferOrder(_store1, _store2, _orderId2, [
            _itemId1,
            _itemId2,
        ]));

        await runner.RunCommand(new CancelTransferOrder(_store2, _orderId2));

        var result = runner.Request<GetAvailableItems, List<Item>>(new GetAvailableItems(_store1));
        Assert.Equal([
            new Item(_itemId1, "St1Or1It1", 15m, null),
            new Item(_itemId2, "St1Or1It2", 25m, null),
            new Item(_itemId3, "St1Or2It3", 5m, null),
        ], result);
    }

    [Theory, ClassData(typeof(Runners))]
    public async Task CreateTransferOrderShouldRejectItemListedTwice(Runners.TestCase testCase)
    {
        var runner = testCase.Factory(_connection);
        await runner.RunCommand(new CreateBuyingOrder(_store1, _orderId1, [new NewItem(_itemId1, "St1Or1It1", 15m)]));

        await Assert.ThrowsAsync<InvalidOperationException>(() => runner.RunCommand(new CreateTransferOrder(_store1, _store2, _orderId2, [_itemId1, _itemId1])));

        Assert.Equal([new Item(_itemId1, "St1Or1It1", 15m, null)], AvailableItems(runner, _store1));
    }

    [Theory, ClassData(typeof(Runners))]
    public async Task AcceptTransferOrderShouldPutItemsInTransit(Runners.TestCase testCase)
    {
        var runner = testCase.Factory(_connection);
        await CreateTransferOrderOfItems1And2(runner);

        await runner.RunCommand(AcceptOrder2);

        // Items in transit are not in any store.
        Assert.Equal([new Item(_itemId3, "St1Or1It3", 5m, null)], AvailableItems(runner, _store1));
        Assert.Equal([new Item(_itemId1, "St2Or1It1", 50m, null)], AvailableItems(runner, _store2));
    }

    [Theory, ClassData(typeof(Runners))]
    public async Task TransferOrderReceivedShouldAddItemsToNewStore(Runners.TestCase testCase)
    {
        var runner = testCase.Factory(_connection);
        await CreateTransferOrderOfItems1And2(runner);
        await runner.RunCommand(AcceptOrder2);

        await runner.RunCommand(new TransferOrderReceived(_store2, _orderId2));

        Assert.Equal([new Item(_itemId3, "St1Or1It3", 5m, null)], AvailableItems(runner, _store1));
        Assert.Equal([
            new Item(_itemId1, "St2Or1It1", 50m, null),
            new Item(_itemId3, "St1Or1It1", 15m, null),
            new Item(_itemId4, "St1Or1It2", 25m, null),
        ], AvailableItems(runner, _store2));
    }

    [Theory, ClassData(typeof(Runners))]
    public async Task AcceptTransferOrderShouldRejectInvalidItems(Runners.TestCase testCase)
    {
        var runner = testCase.Factory(_connection);
        await CreateTransferOrderOfItems1And2(runner);

        List<List<TransferredItem>> invalidItems =
        [
            // item1 already exists in store2.
            [new TransferredItem(_itemId1, _itemId1), new TransferredItem(_itemId2, _itemId4)],
            // item2 is missing.
            [new TransferredItem(_itemId1, _itemId3)],
            // item3 was not ordered.
            [new TransferredItem(_itemId1, _itemId2), new TransferredItem(_itemId2, _itemId3), new TransferredItem(_itemId3, _itemId4)],
            // item1 is listed twice.
            [new TransferredItem(_itemId1, _itemId2), new TransferredItem(_itemId1, _itemId3), new TransferredItem(_itemId2, _itemId4)],
            // Both items get the same new identity.
            [new TransferredItem(_itemId1, _itemId4), new TransferredItem(_itemId2, _itemId4)],
        ];
        foreach (var items in invalidItems)
            await Assert.ThrowsAsync<InvalidOperationException>(() => runner.RunCommand(new AcceptTransferOrder(_store2, _orderId2, items)));

        Assert.Equal([
            new Item(_itemId1, "St1Or1It1", 15m, new Reservation(_store2, _orderId2)),
            new Item(_itemId2, "St1Or1It2", 25m, new Reservation(_store2, _orderId2)),
            new Item(_itemId3, "St1Or1It3", 5m, null),
        ], AvailableItems(runner, _store1));

        // The order is still pending, so it can be accepted with valid items.
        await runner.RunCommand(AcceptOrder2);
    }

    [Theory, ClassData(typeof(Runners))]
    public async Task AcceptedTransferOrderShouldNotBeCancelledOrAcceptedAgain(Runners.TestCase testCase)
    {
        var runner = testCase.Factory(_connection);
        await CreateTransferOrderOfItems1And2(runner);
        await runner.RunCommand(AcceptOrder2);

        await Assert.ThrowsAsync<InvalidOperationException>(() => runner.RunCommand(new CancelTransferOrder(_store2, _orderId2)));
        await Assert.ThrowsAsync<InvalidOperationException>(() => runner.RunCommand(AcceptOrder2));

        await runner.RunCommand(new TransferOrderReceived(_store2, _orderId2));
        await Assert.ThrowsAsync<InvalidOperationException>(() => runner.RunCommand(new CancelTransferOrder(_store2, _orderId2)));
    }

    [Theory, ClassData(typeof(Runners))]
    public async Task CancelledTransferOrderShouldNotBeAccepted(Runners.TestCase testCase)
    {
        var runner = testCase.Factory(_connection);
        await CreateTransferOrderOfItems1And2(runner);
        await runner.RunCommand(new CancelTransferOrder(_store2, _orderId2));

        await Assert.ThrowsAsync<InvalidOperationException>(() => runner.RunCommand(AcceptOrder2));

        // The released items can be ordered again, and that order can be accepted.
        await runner.RunCommand(new CreateTransferOrder(_store1, _store2, _orderId3, [_itemId1]));
        await runner.RunCommand(new AcceptTransferOrder(_store2, _orderId3, [new TransferredItem(_itemId1, _itemId3)]));
    }

    [Theory, ClassData(typeof(Runners))]
    public async Task TransferOrderShouldBeReceivedOnceAfterAcceptance(Runners.TestCase testCase)
    {
        var runner = testCase.Factory(_connection);
        await CreateTransferOrderOfItems1And2(runner);

        await Assert.ThrowsAsync<InvalidOperationException>(() => runner.RunCommand(new TransferOrderReceived(_store2, _orderId2)));

        await runner.RunCommand(AcceptOrder2);
        await runner.RunCommand(new TransferOrderReceived(_store2, _orderId2));

        await Assert.ThrowsAsync<InvalidOperationException>(() => runner.RunCommand(new TransferOrderReceived(_store2, _orderId2)));
    }

    [Theory, ClassData(typeof(Runners))]
    public async Task TransferredItemShouldBeOrderedOnlyFromItsNewStoreOnceReceived(Runners.TestCase testCase)
    {
        var runner = testCase.Factory(_connection);
        await CreateTransferOrderOfItems1And2(runner);
        await runner.RunCommand(AcceptOrder2);

        // item1 was sold by store1, and is in transit to store2 as item3.
        await Assert.ThrowsAsync<InvalidOperationException>(() => runner.RunCommand(new CreateTransferOrder(_store1, _store2, _orderId3, [_itemId1])));
        await Assert.ThrowsAsync<InvalidOperationException>(() => runner.RunCommand(new CreateTransferOrder(_store2, _store1, _orderId3, [_itemId3])));

        await runner.RunCommand(new TransferOrderReceived(_store2, _orderId2));
        await runner.RunCommand(new CreateTransferOrder(_store2, _store1, _orderId3, [_itemId3]));

        Assert.Equal([
            new Item(_itemId1, "St2Or1It1", 50m, null),
            new Item(_itemId3, "St1Or1It1", 15m, new Reservation(_store1, _orderId3)),
            new Item(_itemId4, "St1Or1It2", 25m, null),
        ], AvailableItems(runner, _store2));
    }

    /// <summary>Accepts the order of <see cref="CreateTransferOrderOfItems1And2"/>: item1 and item2 become item3 and item4 in store2.</summary>
    private AcceptTransferOrder AcceptOrder2 => new(_store2, _orderId2, [
        new TransferredItem(_itemId1, _itemId3),
        new TransferredItem(_itemId2, _itemId4),
    ]);

    /// <summary>Store1 owns item1, item2 and item3. Store2 owns its own item1, and orders item1 and item2 from store1.</summary>
    private async Task CreateTransferOrderOfItems1And2(Runner runner)
    {
        await runner.RunCommand(new CreateBuyingOrder(_store1, _orderId1, [
            new NewItem(_itemId1, "St1Or1It1", 15m),
            new NewItem(_itemId2, "St1Or1It2", 25m),
            new NewItem(_itemId3, "St1Or1It3", 5m),
        ]));
        await runner.RunCommand(new CreateBuyingOrder(_store2, _orderId1, [
            new NewItem(_itemId1, "St2Or1It1", 50m),
        ]));
        await runner.RunCommand(new CreateTransferOrder(_store1, _store2, _orderId2, [_itemId1, _itemId2]));
    }

    private static List<Item> AvailableItems(Runner runner, StoreId storeId) =>
        runner.Request<GetAvailableItems, List<Item>>(new GetAvailableItems(storeId));
}
