using Sandbox.Common;
using Sandbox.Common.Commands;
using Sandbox.Common.Database;

namespace Sandbox.DCB.Full.Commands;

public class AcceptTransferOrderHandler(IConnectionFactory connectionFactory, EventBus eventBus) : ICommandHandler<AcceptTransferOrder>
{
    public async Task Handle(AcceptTransferOrder command)
    {
        var eventStore = await EventStore.Build(connectionFactory, eventBus);
        var decider = new AcceptTransferOrderDecider(command);
        await decider.Process(eventStore);
    }
}
