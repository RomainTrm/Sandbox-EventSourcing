using Sandbox.Common;
using Sandbox.Common.Database;
using Sandbox.Common.Dsl;

namespace Sandbox.Aggregates;

public class AggregatesRunner(IConnectionFactory connectionFactory, IItemIdFactory? itemIdFactory = null) : Runner(connectionFactory, itemIdFactory);
