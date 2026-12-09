using Sandbox.Common;
using Sandbox.Common.Commands;
using Sandbox.Common.Database;

namespace Sandbox.DCB.Full.Commands;

public class CreatePurchaseOrderHandler(IConnectionFactory connectionFactory, EventBus eventBus) : ICommandHandler<CreatePurchaseOrder>
{
    public async Task Handle(CreatePurchaseOrder command)
    {
        var eventStore = await EventStore.Build(connectionFactory, eventBus);
        var decider = new CreatePurchaseOrderDecider(command);
        await decider.Process(eventStore);
    }
}
