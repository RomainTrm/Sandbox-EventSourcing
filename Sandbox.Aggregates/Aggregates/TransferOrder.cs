using System.Text.Json.Serialization;
using Sandbox.Common;
using Sandbox.Common.Dsl;

namespace Sandbox.Aggregates.Aggregates;

/// <summary>Store <see cref="StoreId"/> orders items from store <see cref="From"/>.</summary>
public sealed record TransferOrderCreated(StoreId StoreId, TransferOrderId OrderId, StoreId From, List<ItemId> ItemIds) : IEvent;

/// <summary>Store <see cref="StoreId"/> cancels its transfer order <see cref="CancelledOrderId"/>.</summary>
public sealed record TransferOrderCancelled(StoreId StoreId, TransferOrderId CancelledOrderId) : IEvent;

/// <summary>The transfer order of store <see cref="StoreId"/> is accepted. Its items will be <see cref="NewItemIds"/> in that store.</summary>
public sealed record TransferOrderAccepted(StoreId StoreId, TransferOrderId AcceptedOrderId, List<ItemId> NewItemIds) : IEvent;

/// <summary>Store <see cref="StoreId"/> received the items of its transfer order <see cref="CompletedOrderId"/>.</summary>
public sealed record TransferOrderCompleted(StoreId StoreId, TransferOrderId CompletedOrderId) : IEvent;

[JsonUnion(TypeClassifier = typeof(JsonUnionTypeStructuralClassifier))]
public union TransferOrderEvent(TransferOrderCreated, TransferOrderCancelled, TransferOrderAccepted, TransferOrderCompleted) : IEvent;

/// <summary>A purchase from another store: Pending, then either Cancelled, or Accepted and then Completed.</summary>
public class TransferOrderAggregate
{
    public const string Name = "transfer-order";

    public enum Status { New, Pending, Cancelled, Accepted, Completed }

    /// <param name="From">The source store, once the order is created.</param>
    /// <param name="ItemIds">The ordered items, in the source store.</param>
    /// <param name="NewItemIds">The items' identities in the ordering store, once the order is accepted.</param>
    public sealed record State(TransferOrderId Id, Status Status, StoreId? From, List<ItemId> ItemIds, List<ItemId> NewItemIds)
    {
        public static State Initial(TransferOrderId id) => new(id, Status.New, null, [], []);

        public State Apply(TransferOrderEvent evt) => evt switch
        {
            TransferOrderCreated created => this with { Status = Status.Pending, From = created.From, ItemIds = created.ItemIds },
            TransferOrderCancelled => this with { Status = Status.Cancelled },
            TransferOrderAccepted accepted => this with { Status = Status.Accepted, NewItemIds = accepted.NewItemIds },
            TransferOrderCompleted => this with { Status = Status.Completed },
        };
    }

    private readonly State _state;

    private TransferOrderAggregate(State state) => _state = state;

    public static TransferOrderAggregate Rehydrate(TransferOrderId id, IEnumerable<TransferOrderEvent> events)
        => new(events.Aggregate(State.Initial(id), (state, evt) => state.Apply(evt)));

    /// <summary>The source store and items of the order, for the handler to release or sell them.</summary>
    public (StoreId From, List<ItemId> ItemIds) Details =>
        _state.From is { } from ? (from, _state.ItemIds) : throw new InvalidOperationException($"Transfer order {_state.Id.Value} doesn't exist.");

    /// <summary>The identities of an accepted order's items in the ordering store, for the handler to receive them.</summary>
    public List<ItemId> NewItemIds => _state.NewItemIds;

    public List<TransferOrderEvent> Create(StoreId storeId, StoreId from, List<ItemId> itemIds)
    {
        if (_state.Status != Status.New)
            throw new InvalidOperationException($"Transfer order {_state.Id.Value} already exists in store {storeId.Value}.");
        if (itemIds.Distinct().Count() != itemIds.Count)
            throw new InvalidOperationException($"Transfer order {_state.Id.Value} of store {storeId.Value} lists the same item several times.");
        return [new TransferOrderCreated(storeId, _state.Id, from, itemIds)];
    }

    public List<TransferOrderEvent> Cancel(StoreId storeId)
    {
        EnsureStatusIs(Status.Pending, storeId);
        return [new TransferOrderCancelled(storeId, _state.Id)];
    }

    /// <param name="newItemIds">The identities of the ordered items in the ordering store.</param>
    public List<TransferOrderEvent> Accept(StoreId storeId, List<ItemId> newItemIds)
    {
        EnsureStatusIs(Status.Pending, storeId);
        return [new TransferOrderAccepted(storeId, _state.Id, newItemIds)];
    }

    public List<TransferOrderEvent> Complete(StoreId storeId)
    {
        EnsureStatusIs(Status.Accepted, storeId);
        return [new TransferOrderCompleted(storeId, _state.Id)];
    }

    private void EnsureStatusIs(Status expected, StoreId storeId)
    {
        if (_state.Status == Status.New) throw new InvalidOperationException($"Transfer order {_state.Id.Value} doesn't exist in store {storeId.Value}.");
        if (_state.Status != expected) throw new InvalidOperationException($"Transfer order {_state.Id.Value} of store {storeId.Value} is {_state.Status}, not {expected}.");
    }
}
