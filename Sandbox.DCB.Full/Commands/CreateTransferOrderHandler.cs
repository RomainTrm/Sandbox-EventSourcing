using Sandbox.Common;
using Sandbox.Common.Commands;
using Sandbox.Common.Database;

namespace Sandbox.DCB.Full.Commands;

public class CreateTransferOrderHandler(IConnectionFactory connectionFactory, EventBus eventBus) : ICommandHandler<CreateTransferOrder>
{
    public async Task Handle(CreateTransferOrder command)
    {
        var eventStore = await EventStore.Build(connectionFactory, eventBus);
        var decider = new CreateTransferOrderDecider(command);
        await decider.Process(eventStore);
    }
}
