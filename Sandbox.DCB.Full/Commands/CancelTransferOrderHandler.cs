using Sandbox.Common;
using Sandbox.Common.Commands;
using Sandbox.Common.Database;

namespace Sandbox.DCB.Full.Commands;

public class CancelTransferOrderHandler(IConnectionFactory connectionFactory, EventBus eventBus) : ICommandHandler<CancelTransferOrder>
{
    public async Task Handle(CancelTransferOrder command)
    {
        var eventStore = await EventStore.Build(connectionFactory, eventBus);
        var decider = new CancelTransferOrderDecider(command);
        await decider.Process(eventStore);
    }
}
