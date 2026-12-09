using System.Text.Json.Serialization;
using Sandbox.Common;
using Sandbox.Common.Dsl;

namespace Sandbox.Aggregates.Aggregates;

/// <summary>Store <see cref="StoreId"/> bought <see cref="ItemIds"/> from a customer.</summary>
public sealed record PurchaseOrderCreated(StoreId StoreId, PurchaseOrderId OrderId, List<ItemId> ItemIds) : IEvent;

[JsonUnion(TypeClassifier = typeof(JsonUnionTypeStructuralClassifier))]
public union PurchaseOrderEvent(PurchaseOrderCreated) : IEvent;

/// <summary>A purchase from a customer: it is complete as soon as it is created.</summary>
public class PurchaseOrderAggregate
{
    public const string Name = "purchase-order";

    public sealed record State(PurchaseOrderId Id, bool Exists)
    {
        public static State Initial(PurchaseOrderId id) => new(id, false);

        public State Apply(PurchaseOrderEvent evt) => evt switch
        {
            PurchaseOrderCreated => this with { Exists = true },
        };
    }

    private readonly State _state;

    private PurchaseOrderAggregate(State state) => _state = state;

    public static PurchaseOrderAggregate Rehydrate(PurchaseOrderId id, IEnumerable<PurchaseOrderEvent> events)
        => new(events.Aggregate(State.Initial(id), (state, evt) => state.Apply(evt)));

    public List<PurchaseOrderEvent> Create(StoreId storeId, List<ItemId> itemIds)
    {
        if (_state.Exists) throw new InvalidOperationException($"Purchase order {_state.Id.Value} already exists in store {storeId.Value}.");
        return [new PurchaseOrderCreated(storeId, _state.Id, itemIds)];
    }
}
