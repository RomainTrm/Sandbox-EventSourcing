---
paths:
  - "Sandbox.DCB.Lite/**"
  - "Sandbox.DCB.Lite.Tests/**"
---

# Sandbox.DCB.Lite: DCB with a sequence number per tag

See `adrs/DCB event store.md` for why this variant exists (the `dcb_flags_lite` option).

## Event store (`EventStore.cs`)

- **Tables**:
  - `dcb_events` holds each event once, as JSONB.
  - `dcb_flags_lite` attaches an event to a tag: `(database, aggregate_name, aggregate_id, sequence_number, event_id)`, with a unique index on `(database, aggregate_name, aggregate_id, sequence_number)`.
  - **The tenant is part of the tag**: `Tag(Tenant, Name, Id)` maps to `database`, `aggregate_name` and `aggregate_id`. The store methods take no tenant parameter. A load or a save can span several tenants, which is how a command touching two stores (`CreateTransferOrder`) is saved atomically.
- **An event can belong to several tags.** It is inserted once in `dcb_events` and gets one flag per tag. If an event lists the same tag twice, it is flagged once.
- **Load**: `LoadEvents<TEvent>(tags)` returns `Dictionary<TagQuery, List<TEvent>>`.
  - Each stream is ordered by `sequence_number`.
  - Every requested tag is a key. `TagQuery.Version` is the number of events in that tag's stream, and an unknown tag gets version 0 with an empty list.
- **Optimistic concurrency**:
  - `SaveEvents(tagQueries, eventsToSave)` numbers each tag's new flags `Version + 1 + i`, following event order.
  - The unique index rejects a stale version, so `SaveEvents` throws. Don't add other locking.
  - Every tag that an event uses needs a `TagQuery` (version 0 for a new stream). Otherwise `SaveEvents` throws `ArgumentException` before it touches the database.
- **Transaction**: `SaveEvents` opens its own transaction (`await using var transaction = await connection.BeginTransaction()`), like `Sandbox.Aggregates`, runs the save and commits.
- **Single statement**: inside that transaction, the events and their flags are written by **one SQL statement**, with the values passed as arrays and `unnest`ed.
  - Event ids come from `nextval(pg_get_serial_sequence('dcb_events', 'id'))` in a CTE, so each flag joins to its event by its position in the array. Don't rely on the order of `RETURNING` rows, because Postgres doesn't guarantee it.
- **Event dispatch** happens only **after the commit**, **once per tag**: `Dispatch(tag.Tenant, tag.Id, evt)`, in event order and then tag order. The exact-runtime-type rule of `EventBus` applies.

## Command processing (`IDecider.cs`)

- A command's decision lives in a decider in `Commands/` (e.g. `CreateBuyingOrderDecider`). It implements `IDecider<TState>`. Its only dependency is the command, taken by its primary constructor (`CreateBuyingOrderDecider(CreateBuyingOrder command)`), so none of its methods take the command:
  - `BuildQuery()` returns the typed `Stream<TUnion>`s to load, built with the `Streams` helpers (`Streams.Order(store, id)`, `Streams.Item(store, id)`). There is no `GetTenant()`: each stream's tag carries its store.
  - `BuildFollowUpQuery(streams)` (optional, default `[]`) returns more streams to load once the `BuildQuery` streams are loaded, for streams only known from their events. For example, `CancelTransferOrderDecider` reads the item ids from the order's `TransferOrderCreated`. Follow-up streams are loaded with versions like the others, so they are covered by optimistic concurrency.
  - `Rehydrate(streams)` builds a `TState` (a nested record) from `LoadedStreams`, reading the command for the ids of the streams to get. `streams.Get(Streams.Order(store, id))` returns that stream's events as its union, so a `switch` over them is exhaustive.
  - `Decide(state)` returns `EventToSave<IEvent>`s: the plain event records, tagged with `Streams.X(id).Tag`. It throws to reject the command.
- `Process` loads the streams with one `LoadEvents<TUnion>` per union type, because a load deserializes every stream into the same type.
- **Deciders don't implement `ICommandHandler<>`.** A separate command handler (e.g. `CreateBuyingOrderHandler`, constructor `(IConnectionFactory, EventBus)` so that `Runner` discovers it) doesn't hold state. Its `Handle` builds the `EventStore` (`EventStore.Build(connectionFactory, eventBus)`) and a new decider from the command (`new CreateBuyingOrderDecider(command)`), then calls `decider.Process(eventStore)`.
- A decider never calls the `EventStore`. `Process` loads, rehydrates, decides, and saves with the loaded `TagQuery`s. So **every tag used by a decided event must be in `BuildQuery` or `BuildFollowUpQuery`**.

## Event types

- Events are plain `sealed record`s implementing `IEvent` (`Events.cs`). They have no shared base type.
- **One union per stream**: each kind of stream has a `union` of every event that can be flagged on it, for example `union OrderEvent(BuyingOrderCreated, ItemBought) : IEvent` and `union ItemEvent(ItemBought) : IEvent`. Each union is marked `[JsonUnion(TypeClassifier = typeof(JsonUnionTypeStructuralClassifier))]`. When an event starts being flagged on a stream, add it to that stream's union.
  - A union is read without a discriminator: the structural classifier picks the case from the JSON property names. So **two cases of a union must not have the same shape**, or deserialization throws.
  - If one case's property names are a superset of another's, mark the superset case's extra property `[property: JsonRequired]`. Otherwise the classifier rejects the union.
- On save, the `EventStore` serializes an `IEvent`-typed event as its runtime type, because `IEvent` itself would serialize as `{}`. It unwraps a union (`IUnion.Value`) before dispatching. A `closed record` hierarchy (the test fakes) is still serialized through its declared type and keeps its discriminator.
- Keep `AllowOutOfOrderMetadataProperties = true`, because JSONB reorders keys.

## Tests

- A failed insert aborts the shared `ImplicitRollbackTransactionConnectionFactory` transaction. After a test expects a database exception, it can't query again.
