using Sandbox.Common;
using Sandbox.Common.Commands;
using Sandbox.Common.Database;
using Sandbox.Common.Dsl;

namespace Sandbox.DCB.Full.Commands;

public class AcceptTransferOrderHandler(IConnectionFactory connectionFactory, EventBus eventBus, IItemIdFactory itemIdFactory)
    : ICommandHandler<AcceptTransferOrder>
{
    public async Task Handle(AcceptTransferOrder command)
    {
        var eventStore = await EventStore.Build(connectionFactory, eventBus);
        var decider = new AcceptTransferOrderDecider(command, itemIdFactory);
        await decider.Process(eventStore);
    }
}
