using Sandbox.Common;
using Sandbox.Common.Database;
using Sandbox.Common.Dsl;

namespace Sandbox.DCB.Full;

public class DcbFullRunner(IConnectionFactory connectionFactory, IItemIdFactory? itemIdFactory = null) : Runner(connectionFactory, itemIdFactory);
