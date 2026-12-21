Two tables : 

1. ``dcb_events`` that store events
2. ``dcb_flags`` that store flags for event streams

An event in ``dcb_events`` can be referenced by multiple streams in ``dcb_flags``.  

## ``dcb_flags_lite``

I chose to add a ``sequence_number`` but it seems that it doesn't match the description in [dcb.events](https://dcb.events/#writing-events).

After some experiments, I've abandoned it because of several issues:

1. Using a ``sequence_number`` means it should load the whole stream each time a stream id is used.
2. On the website, it seems that only useful events are loaded for a given stream, meaning we can run concurent commands on the same stream as long as new events should not be included in the stream loaded by the concurent command.
3. Loading streams can be tricky when the command doesn't name every stream it touches. As an example: Canceling a transfer order only gives the order id, so the item streams are only known after reading TransferOrderCreated. That takes a second load, and each item stream must be loaded in full just to get its version. Any concurrent event on one of those items then makes the cancellation fail, even if the event is unrelated.

## ``dcb_flags_full``

It doesn't contain ``sequence_number`` and is closer to DCB as described in [dcb.events](https://dcb.events).  
This way, it allows concurrent commands on the same stream, I managed to handle atomicity with Postgresql.

A query follows the [specification](https://dcb.events/specification/): it is a list of items combined with OR, and an item matches the events that have **one of** its types and **all** of its tags.  
One difference: each item needs at least one tag, because the tenant is stored on the tags and is used to lock.
