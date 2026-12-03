using Sandbox.Common;
using Sandbox.Common.Commands;
using Sandbox.Common.Database;

namespace Sandbox.DCB.Full.Commands;

public class TransferOrderReceivedHandler(IConnectionFactory connectionFactory, EventBus eventBus) : ICommandHandler<TransferOrderReceived>
{
    public async Task Handle(TransferOrderReceived command)
    {
        var eventStore = await EventStore.Build(connectionFactory, eventBus);
        var decider = new TransferOrderReceivedDecider(command);
        await decider.Process(eventStore);
    }
}
