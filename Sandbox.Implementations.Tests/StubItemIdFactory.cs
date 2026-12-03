using Sandbox.Common.Dsl;

namespace Sandbox.Implementations.Tests;

/// <summary>Generates <c>store2-newItem1</c>, <c>store2-newItem2</c>, ... in order, prefixed by the store they are created for.</summary>
public class StubItemIdFactory : IItemIdFactory
{
    private int _created;

    public List<ItemId> Create(StoreId storeId, int count) =>
        Enumerable.Range(0, count).Select(_ => new ItemId($"{storeId.Value}-newItem{++_created}")).ToList();
}
