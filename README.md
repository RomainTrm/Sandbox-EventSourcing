# Sandbox-EventSourcing

Several implementations of the same problem to explore and compare some event sourcing strategies.

## Business problem

The app allow a ``store`` for buying and selling ``item``s to ``customer``s.  
Every buying/selling is expressed in the form of an ``order``. An ``order`` can include as many ``item``s as needed.  
There are several ``store``s, each manage his own inventory of ``item``s, it can only sell ``item``s from his own inventory.  
A ``store`` can buy ``item``s to another ``store`` through a dedicated ``order``.  
When an ``item`` moves from one inventory to another, it should be considered as a new ``item`` with a new identity, old identity is saved in a property of the ``item`` for traceability. 

## Strategies

Learnings and decisions made are detailed in the [ADRs](adrs).

### 1. Classical "Aggregates" approach

Each ``aggregate`` own his stream of ``event``s, ``event``s are not shared between ``aggregate``s.  
A ``command`` load every ``event``s of the ``aggregate``, then a new ``event``s are appended to the stream.  
In case of a ``command`` that must handle several ``aggregate``s at once, the ``command handler`` is responsible for the orchestration of the ``aggregate``s.  
This specific implementation seats in ``Sandbox.Aggregates``.

### 2. Dynamic Consistency Boundary (DCB) approach

There is no ``aggregate``: each ``event`` is stored once and tagged with every stream it belongs to (an ``order``, an ``item``, ...), so one ``event`` can be shared by several streams.  
A ``command`` loads only the streams and ``event``s it needs to make its decision, then appends new ``event``s with their tags in one atomic write. That write fails if one of the loaded streams has changed in the meantime.  
In case of a ``command`` that spans several streams, no orchestration is needed: the consistency boundary is defined by the ``command`` itself, not by an ``aggregate``.  
More details on [dcb.events](https://dcb.events/).

## How to run?

Start database : ``docker-compose -f docker-compose.yml up postgres admin``.  
Add new migrations scripts in ``Sandbox.Updater\Migrations`` then declare them in ``Sandbox.Updater\UpgrateSteps.cs``.  
Update database schema by executing ``Sandbox.Updater``.  
Explore database on [adminer](http://127.0.0.1:8381/?pgsql=postgres&username=postgres) with ``postgres`` as a password.  

## Thoughts and notes

- On DCB, is there a way to factorize and compose states? This way when a new ``event`` is introduced, it may update all impacted deciders at once.
- On DCB, a query item is an AND on tags. Find a use case to highlight this requirement: no command needs an item with several tags yet.
- DCB requires to know what events are required for every decider:
  - Adding a new event may require to go through all existing deciders to decide if it is required.
  - A missing event on a decider can result in a bad decision. With traditional aggregates, requesting a stream ensure the presence of the event.
