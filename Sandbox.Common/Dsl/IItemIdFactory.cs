namespace Sandbox.Common.Dsl;

/// <summary>Generates the identities of items that enter an inventory without a caller-provided one.</summary>
public interface IItemIdFactory
{
    /// <summary>Returns exactly <paramref name="count"/> identities that were never used before in store <paramref name="storeId"/>.</summary>
    List<ItemId> Create(StoreId storeId, int count);
}

public class GuidItemIdFactory : IItemIdFactory
{
    public List<ItemId> Create(StoreId storeId, int count) =>
        Enumerable.Range(0, count).Select(_ => new ItemId(Guid.NewGuid().ToString())).ToList();
}
