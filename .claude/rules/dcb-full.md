---
paths:
  - "Sandbox.DCB.Full/**"
  - "Sandbox.DCB.Full.Tests/**"
---

# Sandbox.DCB.Full: DCB with a query and a pointer

See `adrs/DCB event store.md` (the `dcb_flags_full` option) and [dcb.events](https://dcb.events).

## Event store (`EventStore.cs`)

- **Tables**:
  - `dcb_events_full` stores each event once: `event_type` (the CLR `Type.Name`) and `data` (JSONB).
  - `dcb_flags_full` attaches an event to a tag: `(database, aggregate_name, aggregate_id, event_id)`. There is no sequence number.
  - **The tenant is part of the tag**: `Tag(Tenant, Name, Id)` maps to `database`, `aggregate_name` and `aggregate_id`. The store methods take no tenant parameter. A query and an event can span several tenants: that is how a command touching two stores (`CreateTransferOrder`) is decided and appended atomically. The tenant lives only on the flags, so **every event needs at least one tag**, and so does every query item (dcb.events allows items with only types, this store doesn't). Without one, or when a query has no item, the store throws `ArgumentException`.
- **Query**: as in dcb.events, `Query(Items)` matches an event that matches **any** of its `QueryItem(Tags, Types)`s. An item matches an event whose `event_type` is one of `Types` (any type when `Types` is empty) **and** that carries **all** of `Tags`. So an OR on tags takes one item per tag.
  - The items are flattened into parallel arrays, `unnest`ed with each row's item position. An event matches an item when its number of flags among the item's tags equals the item's number of distinct tags.
- **Load**: `LoadEvents<TEvent>(query)` returns `LoadResult(Events, Pointer)`.
  - Events are ordered by id, and each one appears once even when it matches several items.
  - `Pointer` is the id of the last matching event, or 0 when nothing matches.
- **Append condition**: `SaveEvents(query, pointer, events)` saves only if the query's current pointer still equals `pointer`. Otherwise it throws `AppendConditionFailedException`.
  - A new event that doesn't match the query, because it lacks one of an item's tags or is of another type, doesn't invalidate the pointer. That is what DCB is for.
- **Locking**: inside its own transaction (`await using var transaction = await connection.BeginTransaction()`), `SaveEvents` first takes `pg_advisory_xact_lock(hashtext(tenant))` for **every tenant of the query items' tags and of the events' tags**, in ordinal order so that two saves can't deadlock. It then checks the pointer and inserts, so saves touching a common tenant can't interleave. The lock is released at commit or rollback. Don't add C# locks.
- **Insert**: the events and their flags are written by **one statement**. Ids are reserved with `nextval(pg_get_serial_sequence('dcb_events_full', 'id'))` in a CTE, and each flag is joined to its event by position, because the order of `RETURNING` rows isn't guaranteed.
- **Event dispatch** happens only **after the commit**, **once per tag**: `Dispatch(tag.Tenant, tag.Id, evt)`, in event order and then tag order.

## Command processing (`IDecider.cs`, `IDeciderState.cs`)

- A command's decision lives in a decider in `Commands/` (e.g. `CreatePurchaseOrderDecider`). It implements `IDecider<TEvent, TState>`. Its only dependency is the command, taken by its primary constructor (`CreatePurchaseOrderDecider(CreatePurchaseOrder command)`), so none of its methods take the command. A decision that creates item identities also takes the `IItemIdFactory` (e.g. `AcceptTransferOrderDecider`), which its handler gets from `Runner`:
  - `TEvent` is a nested `union Event(...)` of the events the decision **reads**.
  - `BuildQuery()` returns the `QueryItem`s the decision depends on: each pairs tags with the event types to read through them. Tags are built with `Tags.PurchaseOrder(store, id)`, `Tags.TransferOrder(store, id)` or `Tags.Item(store, id)` (each kind of order has its own tag name and id type). There is no `GetTenant()`: each tag carries its store. **Every item lists its types explicitly**: they aren't derived from the union, because only the decider knows which types go with which tags (e.g. `CreateTransferOrderDecider` only reads `TransferOrderCreated` on the order's tag).
  - `Decide(state)` returns `EventToSave<IEvent>`s, the plain event records. They don't have to be cases of the union. It throws to reject the command.
- `TState` is a nested `State` record that implements `IDeciderState<State, Event>`. That interface is the only base type it declares:
  - `public static State InitialState` is the state before any loaded event is applied. It is `static abstract` in the interface, so a state without one doesn't compile. Don't make it `static virtual`: a default-implemented static auto-property is silently `null`.
  - `ApplyEvent(evt)` is an instance method that returns the next state (`this with { ... }`). Events are applied in load order. The nested state doesn't see the decider's command, so anything it depends on must already be selected by the query.
  - `Process` rehydrates with `IDeciderState<TState, TEvent>.Build(loaded.Events)`, which folds from `InitialState`. Don't write the fold by hand.
- **Deciders don't implement `ICommandHandler<>`.** A separate command handler (e.g. `CreatePurchaseOrderHandler`, constructor `(IConnectionFactory, EventBus)` so that `Runner` discovers it) doesn't hold state. Its `Handle` builds the `EventStore` (`EventStore.Build(connectionFactory, eventBus)`) and a new decider from the command (`new CreatePurchaseOrderDecider(command)`), then calls `decider.Process(eventStore)`.
- A decider never calls the `EventStore`. `Process` loads the query, rehydrates, decides, and saves with the **same query and the loaded pointer** as the append condition.
- A decided event can carry tags that aren't in the query. They are written, but they aren't part of the append condition. For example, `CancelTransferOrderDecider` queries only the order tag, which names the items, and tags each `ItemReleased` on its item as well, so later decisions on the item see the release.
- A query is built from the command alone, so it can't select tags that are only known from loaded events. When a decision needs such data, carry it on an event that is tagged on something the command names. For example, `AcceptTransferOrder` doesn't name the source store, so `ItemReserved`, which is tagged on the order, carries the item's description and price.

## Event types

- Events are plain `sealed record`s implementing `IEvent` (`Events.cs`). They have no shared base type. Because `event_type` holds `Type.Name`, two event types must not share a name.
- **Every event carries its `StoreId`.** A query can span stores, and `ApplyEvent` doesn't know which tag matched an event, so without it `(store1, item1)` and `(store2, item1)` would be indistinguishable. A state that reads several stores keys its data by `StoreId`.
- A decider's union must list every event that affects its decision. For example, `CreateTransferOrderDecider` reads `ItemReserved`, because a reserved item can't be reserved again.
- **One union per decider**: it lists only the events that decider requests, and it is marked `[JsonUnion(TypeClassifier = typeof(JsonUnionTypeStructuralClassifier))]`. Keep it in sync with the types listed in `BuildQuery()`: an event added to a decision goes in both. `DeciderQueryTests` checks it for every decider.
  - On a mismatch, a union case that no query item lists is never loaded.
  - Conversely, a listed type that isn't a case of the union (or an item with empty `Types`, which loads any type) fails to deserialize, or is silently read as another case with the same shape (`ItemSent` has the same shape as `ItemSold`).
  - A union is read without a discriminator: the structural classifier picks the case from the JSON property names. So **two cases of a union must not have the same shape**, or deserialization throws.
  - If one case's property names are a superset of another's, mark the superset case's extra property `[property: JsonRequired]`. Otherwise the classifier rejects the union.
- On save, the `EventStore` serializes an `IEvent`-typed event as its runtime type, because `IEvent` itself would serialize as `{}`. It unwraps a union (`IUnion.Value`) for `event_type` and dispatch. A `closed record` hierarchy (the test fakes) is still serialized through its declared type and keeps its discriminator.
- Keep `AllowOutOfOrderMetadataProperties = true`, because JSONB reorders keys.

## Tests

- The test factory runs everything in one transaction, and advisory locks are re-entrant within a session. So the tests check the pointer logic one save after another; they can't race two saves.
- `DeciderQueryTests` finds the deciders by reflection and builds each one with sample arguments, so a new decider is covered automatically. `BuildQuery()` must therefore list the same types whatever the command's values are. A new kind of constructor argument may need a case in the test's `Sample` method.
