using Sandbox.Common;
using Sandbox.Common.Database;
using Sandbox.DCB.Full.Tests.Fakes;
using static Sandbox.DCB.Full.EventStore;

namespace Sandbox.DCB.Full.Tests;

public class EventStoreTests : IAsyncLifetime
{
    private const string TagName = "item";

    private ImplicitRollbackTransactionConnectionFactory _factory = null!;
    private INotTransactionConnection _connection = null!;
    private EventStore _store = null!;
    private readonly string _tenant = NewTenant();

    public async Task InitializeAsync()
    {
        _factory = new ImplicitRollbackTransactionConnectionFactory(new DatabaseConfig());
        _connection = await _factory.CreateConnection();
        _store = new EventStore(_connection, new EventBus([]));
    }

    public async Task DisposeAsync()
    {
        await _connection.DisposeAsync();
        await ((IAsyncDisposable)_factory).DisposeAsync();
    }

    private static string NewTenant() => $"tenant-{Guid.NewGuid()}";
    private Tag NewTag(string name = TagName, string? id = null, string? tenant = null) => new(tenant ?? _tenant, name, id ?? Guid.NewGuid().ToString());
    /// <summary>Events of any type carrying any of the tags: one query item per tag.</summary>
    private static Query AnyType(params Tag[] tags) => OfTypes(tags);
    private static Query OfTypes(Tag[] tags, params Type[] types) => new(tags.Select(tag => new QueryItem([tag], [..types])).ToList());
    /// <summary>Events of any type carrying all of the tags: a single query item.</summary>
    private static Query AllOf(params Tag[] tags) => new([new QueryItem([..tags], [])]);
    private static EventToSave<TestEvent> On(TestEvent evt, params Tag[] tags) => new(evt, [..tags]);

    private Task<LoadResult<TestEvent>> Load(Query query) => _store.LoadEvents<TestEvent>(query);

    /// <summary>Saves with the pointer freshly loaded for the query.</summary>
    private async Task Append(Query query, params EventToSave<TestEvent>[] events) =>
        await _store.SaveEvents(query, (await Load(query)).Pointer, events);

    // --- Load ---

    [Fact]
    public async Task LoadEvents_NothingMatches_ReturnsNoEventsAndPointer0()
    {
        var result = await Load(AnyType(NewTag()));

        Assert.Empty(result.Events);
        Assert.Equal(0, result.Pointer);
    }

    [Fact]
    public async Task LoadEvents_ReturnsEventsInSavedOrder_AndPointerAfterPreviousOne()
    {
        var tag = NewTag();
        await Append(AnyType(tag), On(new ItemAdded("apple"), tag));
        var first = await Load(AnyType(tag));

        await Append(AnyType(tag), On(new ItemAdded("pear"), tag), On(new ItemRemoved("apple"), tag));
        var result = await Load(AnyType(tag));

        Assert.Equal([new ItemAdded("apple"), new ItemAdded("pear"), new ItemRemoved("apple")], result.Events);
        Assert.True(first.Pointer > 0);
        Assert.True(result.Pointer > first.Pointer);
    }

    [Fact]
    public async Task LoadEvents_FiltersByType()
    {
        var tag = NewTag();
        await Append(AnyType(tag), On(new ItemAdded("apple"), tag), On(new ItemRemoved("apple"), tag), On(new ItemAdded("pear"), tag));

        var result = await Load(OfTypes([tag], typeof(ItemAdded)));

        Assert.Equal([new ItemAdded("apple"), new ItemAdded("pear")], result.Events);
    }

    [Fact]
    public async Task LoadEvents_SeveralTypes_ReturnsEventsOfAnyOfThem()
    {
        var tag = NewTag();
        var other = NewTag();
        await Append(AnyType(tag, other),
            On(new ItemAdded("apple"), tag),
            On(new ItemTransferred(tag.Id, other.Id), tag, other),
            On(new ItemRemoved("apple"), tag));

        var result = await Load(OfTypes([tag], typeof(ItemAdded), typeof(ItemRemoved)));

        Assert.Equal([new ItemAdded("apple"), new ItemRemoved("apple")], result.Events);
    }

    [Fact]
    public async Task LoadEvents_EventCarryingAnyOfTheTags_Matches()
    {
        var first = NewTag();
        var second = NewTag();
        await Append(AnyType(first, second), On(new ItemAdded("apple"), first), On(new ItemAdded("pear"), second));

        var result = await Load(AnyType(first, second));

        Assert.Equal([new ItemAdded("apple"), new ItemAdded("pear")], result.Events);
    }

    [Fact]
    public async Task LoadEvents_EventCarryingSeveralRequestedTags_IsReturnedOnce()
    {
        var from = NewTag();
        var to = NewTag();
        await Append(AnyType(from, to), On(new ItemTransferred(from.Id, to.Id), from, to));

        var result = await Load(AnyType(from, to));

        Assert.Equal([new ItemTransferred(from.Id, to.Id)], result.Events);
    }

    [Fact]
    public async Task LoadEvents_ItemWithSeveralTags_MatchesOnlyEventsCarryingAllOfThem()
    {
        var first = NewTag();
        var second = NewTag();
        var extra = NewTag();
        await Append(AnyType(first, second),
            On(new ItemAdded("only first"), first),
            On(new ItemAdded("only second"), second),
            On(new ItemAdded("both"), first, second),
            On(new ItemAdded("both and extra"), first, second, extra),
            On(new ItemAdded("first and extra"), first, extra));

        var result = await Load(AllOf(first, second));

        Assert.Equal([new ItemAdded("both"), new ItemAdded("both and extra")], result.Events);
    }

    [Fact]
    public async Task LoadEvents_ItemListingATagTwice_CountsItOnce()
    {
        var tag = NewTag();
        await Append(AnyType(tag), On(new ItemAdded("apple"), tag));

        Assert.Equal([new ItemAdded("apple")], (await Load(AllOf(tag, tag))).Events);
    }

    [Fact]
    public async Task LoadEvents_ItemWithTagsOfSeveralTenants_MatchesOnlyEventsCarryingAllOfThem()
    {
        var source = NewTag();
        var target = source with { Tenant = NewTenant() };
        await Append(AnyType(source, target),
            On(new ItemAdded("from"), source),
            On(new ItemTransferred(source.Id, target.Id), source, target),
            On(new ItemAdded("to"), target));

        Assert.Equal([new ItemTransferred(source.Id, target.Id)], (await Load(AllOf(source, target))).Events);
    }

    [Fact]
    public async Task LoadEvents_SeveralItems_PairsTypesWithTheTagsOfTheirItem()
    {
        var first = NewTag();
        var second = NewTag();
        await Append(AnyType(first, second),
            On(new ItemAdded("first"), first),
            On(new ItemRemoved("first"), first),
            On(new ItemAdded("second"), second),
            On(new ItemRemoved("second"), second));

        var result = await Load(new Query([new([first], [typeof(ItemAdded)]), new([second], [typeof(ItemRemoved)])]));

        Assert.Equal([new ItemAdded("first"), new ItemRemoved("second")], result.Events);
    }

    [Fact]
    public async Task LoadEvents_ItemWithoutTypes_IsNotRestrictedByTheTypesOfAnotherItem()
    {
        var first = NewTag();
        var second = NewTag();
        await Append(AnyType(first, second),
            On(new ItemAdded("first"), first),
            On(new ItemRemoved("first"), first),
            On(new ItemAdded("second"), second),
            On(new ItemRemoved("second"), second));

        var result = await Load(new Query([new([first], [typeof(ItemAdded)]), new([second], [])]));

        Assert.Equal([new ItemAdded("first"), new ItemAdded("second"), new ItemRemoved("second")], result.Events);
    }

    [Fact]
    public async Task LoadEvents_IsolatesByTenant()
    {
        var tag = NewTag();
        await Append(AnyType(tag), On(new ItemAdded("apple"), tag));

        // Same name and id, another tenant.
        var result = await Load(AnyType(tag with { Tenant = NewTenant() }));

        Assert.Empty(result.Events);
        Assert.Equal(0, result.Pointer);
    }

    [Fact]
    public async Task LoadEvents_DoesNotCrossPairTenantsAndTags()
    {
        var otherTenant = NewTenant();
        var itemA = NewTag("item");
        var itemB = NewTag("item", tenant: otherTenant);
        await Append(AnyType(itemB), On(new ItemAdded("apple"), itemB));

        // Requesting (_tenant, item, B) and (otherTenant, item, A) must not match (otherTenant, item, B).
        Assert.Empty((await Load(AnyType(itemA with { Id = itemB.Id }, itemB with { Id = itemA.Id }))).Events);
    }

    [Fact]
    public async Task SaveEvents_EventTaggedInSeveralTenants_CanBeLoadedFromEach()
    {
        var from = NewTag();
        var to = NewTag(tenant: NewTenant());

        await Append(AnyType(from, to), On(new ItemTransferred(from.Id, to.Id), from, to));

        Assert.Equal([new ItemTransferred(from.Id, to.Id)], (await Load(AnyType(from))).Events);
        Assert.Equal([new ItemTransferred(from.Id, to.Id)], (await Load(AnyType(to))).Events);
    }

    [Fact]
    public async Task SaveEvents_EventAppendedInAnotherTenantOfTheQuery_InvalidatesPointer()
    {
        var tag = NewTag();
        var other = NewTag(tenant: NewTenant());
        var stale = await Load(AnyType(tag, other));
        await Append(AnyType(other), On(new ItemAdded("pear"), other));

        await Assert.ThrowsAsync<AppendConditionFailedException>(() =>
            _store.SaveEvents(AnyType(tag, other), stale.Pointer, [On(new ItemAdded("apple"), tag)]));
    }

    [Fact]
    public async Task LoadEvents_IsolatesByTagName()
    {
        var id = Guid.NewGuid().ToString();
        var item = NewTag("item", id);
        await Append(AnyType(item), On(new ItemAdded("apple"), item));

        Assert.Empty((await Load(AnyType(NewTag("store", id)))).Events);
    }

    [Fact]
    public async Task LoadEvents_DoesNotCrossPairNamesAndIds()
    {
        var itemA = NewTag("item");
        var storeB = NewTag("store");
        var itemB = NewTag("item", storeB.Id);
        await Append(AnyType(itemB), On(new ItemAdded("apple"), itemB));

        // Requesting ("item", A) and ("store", B) must not match ("item", B).
        Assert.Empty((await Load(AnyType(itemA, storeB))).Events);
    }

    // --- Save ---

    [Fact]
    public async Task SaveEvents_NewEvent_CanBeLoadedBack()
    {
        var tag = NewTag();

        await _store.SaveEvents(AnyType(tag), 0, [On(new ItemAdded("apple"), tag)]);

        Assert.Equal([new ItemAdded("apple")], (await Load(AnyType(tag))).Events);
    }

    [Fact]
    public async Task SaveEvents_SecondEventOnSameTag_IsAppended()
    {
        var tag = NewTag();
        await Append(AnyType(tag), On(new ItemAdded("apple"), tag));

        await Append(AnyType(tag), On(new ItemAdded("pear"), tag));

        Assert.Equal([new ItemAdded("apple"), new ItemAdded("pear")], (await Load(AnyType(tag))).Events);
    }

    [Fact]
    public async Task SaveEvents_EventWithSeveralTags_MatchesAQueryOnEitherTag()
    {
        var from = NewTag();
        var to = NewTag();

        await Append(AnyType(from, to), On(new ItemTransferred(from.Id, to.Id), from, to));

        Assert.Equal([new ItemTransferred(from.Id, to.Id)], (await Load(AnyType(from))).Events);
        Assert.Equal([new ItemTransferred(from.Id, to.Id)], (await Load(AnyType(to))).Events);
    }

    // --- Append condition ---

    [Fact]
    public async Task SaveEvents_WithStalePointer_Throws()
    {
        var tag = NewTag();
        var stale = await Load(AnyType(tag));
        await Append(AnyType(tag), On(new ItemAdded("apple"), tag));

        await Assert.ThrowsAsync<AppendConditionFailedException>(() =>
            _store.SaveEvents(AnyType(tag), stale.Pointer, [On(new ItemAdded("pear"), tag)]));

        Assert.Equal([new ItemAdded("apple")], (await Load(AnyType(tag))).Events);
    }

    [Fact]
    public async Task SaveEvents_EventOnAnotherTagAppendedMeanwhile_DoesNotInvalidatePointer()
    {
        var tag = NewTag();
        var other = NewTag();
        var loaded = await Load(AnyType(tag));
        await Append(AnyType(other), On(new ItemAdded("pear"), other));

        await _store.SaveEvents(AnyType(tag), loaded.Pointer, [On(new ItemAdded("apple"), tag)]);

        Assert.Equal([new ItemAdded("apple")], (await Load(AnyType(tag))).Events);
    }

    [Fact]
    public async Task SaveEvents_EventOfAnotherTypeAppendedMeanwhile_DoesNotInvalidatePointer()
    {
        var tag = NewTag();
        var query = OfTypes([tag], typeof(ItemAdded));
        var loaded = await Load(query);
        await Append(AnyType(tag), On(new ItemRemoved("apple"), tag));

        await _store.SaveEvents(query, loaded.Pointer, [On(new ItemAdded("pear"), tag)]);

        Assert.Equal([new ItemRemoved("apple"), new ItemAdded("pear")], (await Load(AnyType(tag))).Events);
    }

    [Fact]
    public async Task SaveEvents_EventCarryingOnlySomeTagsOfTheItemAppendedMeanwhile_DoesNotInvalidatePointer()
    {
        var first = NewTag();
        var second = NewTag();
        var loaded = await Load(AllOf(first, second));
        await Append(AnyType(first), On(new ItemAdded("pear"), first));

        await _store.SaveEvents(AllOf(first, second), loaded.Pointer, [On(new ItemAdded("apple"), first, second)]);

        Assert.Equal([new ItemAdded("apple")], (await Load(AllOf(first, second))).Events);
    }

    [Fact]
    public async Task SaveEvents_EventCarryingAllTagsOfTheItemAppendedMeanwhile_Throws()
    {
        var first = NewTag();
        var second = NewTag();
        var stale = await Load(AllOf(first, second));
        await Append(AnyType(first), On(new ItemAdded("pear"), first, second));

        await Assert.ThrowsAsync<AppendConditionFailedException>(() =>
            _store.SaveEvents(AllOf(first, second), stale.Pointer, [On(new ItemAdded("apple"), first, second)]));
    }

    [Fact]
    public async Task SaveEvents_WithLatestPointer_Succeeds()
    {
        var tag = NewTag();
        await Append(AnyType(tag), On(new ItemAdded("apple"), tag));
        var loaded = await Load(AnyType(tag));

        await _store.SaveEvents(AnyType(tag), loaded.Pointer, [On(new ItemRemoved("apple"), tag)]);

        Assert.Equal([new ItemAdded("apple"), new ItemRemoved("apple")], (await Load(AnyType(tag))).Events);
    }

    // --- Validation ---

    [Fact]
    public async Task LoadEvents_QueryWithoutItems_ThrowsArgumentException()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => Load(AnyType()));
    }

    [Fact]
    public async Task SaveEvents_QueryWithoutItems_ThrowsArgumentException()
    {
        var tag = NewTag();

        await Assert.ThrowsAsync<ArgumentException>(() =>
            _store.SaveEvents(AnyType(), 0, [On(new ItemAdded("apple"), tag)]));
    }

    [Fact]
    public async Task QueryWithAnItemWithoutTags_ThrowsArgumentException()
    {
        var tag = NewTag();
        var query = new Query([new([tag], []), new([], [typeof(ItemAdded)])]);

        await Assert.ThrowsAsync<ArgumentException>(() => Load(query));
        await Assert.ThrowsAsync<ArgumentException>(() => _store.SaveEvents(query, 0, [On(new ItemAdded("apple"), tag)]));
    }

    [Fact]
    public async Task SaveEvents_EventWithoutTags_ThrowsArgumentException()
    {
        var tag = NewTag();

        await Assert.ThrowsAsync<ArgumentException>(() =>
            _store.SaveEvents(AnyType(tag), 0, [On(new ItemAdded("apple"))]));
    }

    [Fact]
    public async Task SaveEvents_EmptyNewEvents_DoesNothing()
    {
        var tag = NewTag();

        await _store.SaveEvents<TestEvent>(AnyType(tag), 0, []);

        Assert.Empty((await Load(AnyType(tag))).Events);
    }

    // --- Dispatch ---

    [Fact]
    public async Task SaveEvents_DispatchesSavedEventsInOrder()
    {
        var handler = new RecordingHandler();
        var store = new EventStore(_connection, new EventBus([handler]));
        var tag = NewTag();

        await store.SaveEvents(AnyType(tag), 0, [On(new ItemAdded("apple"), tag), On(new ItemRemoved("apple"), tag)]);

        Assert.Equal(
            [(_tenant, tag.Id, new ItemAdded("apple")), (_tenant, tag.Id, new ItemRemoved("apple"))],
            handler.Received);
    }

    [Fact]
    public async Task SaveEvents_EventWithSeveralTags_IsDispatchedOncePerTag()
    {
        var handler = new RecordingHandler();
        var store = new EventStore(_connection, new EventBus([handler]));
        var from = NewTag();
        var to = NewTag();
        var transferred = new ItemTransferred(from.Id, to.Id);

        await store.SaveEvents(AnyType(from, to), 0, [On(transferred, from, to)]);

        Assert.Equal([(_tenant, from.Id, transferred), (_tenant, to.Id, transferred)], handler.Received);
    }

    [Fact]
    public async Task SaveEvents_EventTaggedInSeveralTenants_IsDispatchedToEachTagsTenant()
    {
        var handler = new RecordingHandler();
        var store = new EventStore(_connection, new EventBus([handler]));
        var otherTenant = NewTenant();
        var from = NewTag();
        var to = NewTag(tenant: otherTenant);
        var transferred = new ItemTransferred(from.Id, to.Id);

        await store.SaveEvents(AnyType(from, to), 0, [On(transferred, from, to)]);

        Assert.Equal([(_tenant, from.Id, transferred), (otherTenant, to.Id, transferred)], handler.Received);
    }

    [Fact]
    public async Task SaveEvents_WithStalePointer_DispatchesNothing()
    {
        var tag = NewTag();
        await Append(AnyType(tag), On(new ItemAdded("apple"), tag));
        var handler = new RecordingHandler();
        var store = new EventStore(_connection, new EventBus([handler]));

        await Assert.ThrowsAsync<AppendConditionFailedException>(() =>
            store.SaveEvents(AnyType(tag), 0, [On(new ItemAdded("pear"), tag)]));

        Assert.Empty(handler.Received);
    }

    [Fact]
    public async Task SaveEvents_DoesNotDispatchToBaseTypeHandlers()
    {
        var handler = new BaseTypeHandler();
        var store = new EventStore(_connection, new EventBus([handler]));
        var tag = NewTag();

        await store.SaveEvents(AnyType(tag), 0, [On(new ItemAdded("apple"), tag)]);

        Assert.Equal(0, handler.Calls);
    }
}
