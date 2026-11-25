using System;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using Opc.Ua.Tests;

namespace Opc.Ua.Server.Tests
{
    /// <summary>
    /// Test <see cref="CustomNodeManager2"/>
    /// </summary>
    [TestFixture]
    [Category("CustomNodeManager")]
    [SetCulture("en-us")]
    [SetUICulture("en-us")]
    [Parallelizable]
    public class CustomNodeManagerTests
    {
        /// <summary>
        /// Tests the componentCache methods with multiple threads
        /// </summary>
        [Test]
        public async Task TestComponentCacheAsync()
        {
            ITelemetryContext telemetry = NUnitTelemetryContext.Create();
            var fixture = new ServerFixture<StandardServer>();

            try
            {
                // Arrange
                const string ns = "http://test.org/UA/Data/";
                StandardServer server = await fixture.StartAsync()
                    .ConfigureAwait(false);

                var nodeManager = new TestableCustomNodeManger2(server.CurrentInstance, ns);

                var baseObject = new BaseObjectState(null);
                var nodeHandle = new NodeHandle(
                    new NodeId((string)CommonTestWorkers.NodeIdTestSetStatic[0].Identifier, 0),
                    baseObject);

                //Act
                await RunTaskInParallelAsync(
                    () => UseComponentCacheAsync(nodeManager, baseObject, nodeHandle),
                    100)
                    .ConfigureAwait(false);

                //Assert, that entry was deleted from cache after parallel operations on the same node
                NodeState handleFromCache = nodeManager.LookupNodeInComponentCache(
                    nodeManager.SystemContext,
                    nodeHandle);

                Assert.That(handleFromCache, Is.Null);
            }
            finally
            {
                await fixture.StopAsync().ConfigureAwait(false);
            }
        }

        /// <summary>
        /// A NaN ProcessingInterval of an AggregateFilter is revised like one that is too small: to
        /// the sampling interval, or the minimum processing interval if that is larger. With NaN the
        /// calculator never completes an interval, so every Write to the variable would loop. A
        /// negative ProcessingInterval was already revised this way.
        /// </summary>
        [TestCase(double.NaN)]
        [TestCase(-1000.0)]
        public async Task ReviseAggregateFilterReplacesAnInvalidProcessingIntervalAsync(double processingInterval)
        {
            var fixture = new ServerFixture<StandardServer>();
            try
            {
                StandardServer server = await fixture.StartAsync()
                    .ConfigureAwait(false);
                var nodeManager = new TestableCustomNodeManger2(server.CurrentInstance, "http://test.org/UA/Data/");
                var filter = new ServerAggregateFilter
                {
                    AggregateType = ObjectIds.AggregateFunction_Average,
                    StartTime = DateTime.UtcNow,
                    ProcessingInterval = processingInterval,
                    AggregateConfiguration = new AggregateConfiguration
                    {
                        UseServerCapabilitiesDefaults = false,
                        PercentDataBad = 100,
                        PercentDataGood = 100
                    }
                };

                StatusCode error = nodeManager.CallReviseAggregateFilter(
                    nodeManager.SystemContext,
                    null,
                    500,
                    10,
                    filter);

                Assert.That(StatusCode.IsGood(error), Is.True, error.ToString());
                Assert.That(
                    filter.ProcessingInterval,
                    Is.EqualTo(Math.Max(500, server.CurrentInstance.AggregateManager.MinimumProcessingInterval)));
            }
            finally
            {
                await fixture.StopAsync().ConfigureAwait(false);
            }
        }

        /// <summary>
        /// An infinite ProcessingInterval is kept (Part 13 Table 49: one interval) and no longer
        /// makes the revision throw: the earliest start time, queueSize - 1 intervals before now, is
        /// before DateTime.MinValue, so the requested start time stays.
        /// </summary>
        [Test]
        public async Task ReviseAggregateFilterAcceptsAnInfiniteProcessingIntervalAsync()
        {
            var fixture = new ServerFixture<StandardServer>();
            try
            {
                StandardServer server = await fixture.StartAsync()
                    .ConfigureAwait(false);
                var nodeManager = new TestableCustomNodeManger2(server.CurrentInstance, "http://test.org/UA/Data/");
                DateTime startTime = DateTime.UtcNow;
                var filter = new ServerAggregateFilter
                {
                    AggregateType = ObjectIds.AggregateFunction_Average,
                    StartTime = startTime,
                    ProcessingInterval = double.PositiveInfinity,
                    AggregateConfiguration = new AggregateConfiguration
                    {
                        UseServerCapabilitiesDefaults = false,
                        PercentDataBad = 100,
                        PercentDataGood = 100
                    }
                };

                StatusCode error = nodeManager.CallReviseAggregateFilter(
                    nodeManager.SystemContext,
                    null,
                    500,
                    10,
                    filter);

                Assert.That(StatusCode.IsGood(error), Is.True, error.ToString());
                Assert.That(filter.ProcessingInterval, Is.EqualTo(double.PositiveInfinity));
                Assert.That(filter.StartTime, Is.EqualTo(startTime));
            }
            finally
            {
                await fixture.StopAsync().ConfigureAwait(false);
            }
        }

        /// <summary>
        /// A durable MonitoredItem stored by an earlier version is restored only if its
        /// AggregateFilter passes the checks CreateMonitoredItems makes: an aggregate that does not
        /// support the variable's data type (Part 13 Table 50) or AnnotationCount (§5.4.3.20) is
        /// refused with Bad_AggregateNotSupported at Create, so such an item is not restored, like an
        /// item whose node or attribute is no longer valid. Other items are restored with their
        /// stored revised filter.
        /// </summary>
        [TestCase("Double", "Average", true)]
        [TestCase("String", "Count", true)]
        [TestCase("String", "Average", false)]
        [TestCase("Double", "AnnotationCount", false)]
        public async Task RestoreMonitoredItemChecksTheAggregateFilterAsync(
            string dataTypeName,
            string aggregateName,
            bool restored)
        {
            var fixture = new ServerFixture<StandardServer>();
            try
            {
                StandardServer server = await fixture.StartAsync()
                    .ConfigureAwait(false);
                const string ns = "http://test.org/UA/Data/";
                var nodeManager = new TestableCustomNodeManger2(server.CurrentInstance, ns);
                ushort namespaceIndex = (ushort)server.CurrentInstance.NamespaceUris.GetIndex(ns);

                var variable = new BaseDataVariableState(null)
                {
                    NodeId = new NodeId("RestoreAggregate_" + dataTypeName, namespaceIndex),
                    BrowseName = new QualifiedName("RestoreAggregate_" + dataTypeName, namespaceIndex),
                    DataType = dataTypeName == "String" ? DataTypeIds.String : DataTypeIds.Double,
                    ValueRank = ValueRanks.Scalar
                };
                var handle = new NodeHandle(variable.NodeId, variable);

                var aggregateId = (NodeId)typeof(ObjectIds)
                    .GetField("AggregateFunction_" + aggregateName)
                    .GetValue(null);
                var configuration = new AggregateConfiguration
                {
                    UseServerCapabilitiesDefaults = false,
                    PercentDataBad = 100,
                    PercentDataGood = 100
                };
                DateTime startTime = DateTime.UtcNow;
                var storedItem = new StoredMonitoredItem
                {
                    Id = 1,
                    SubscriptionId = 1,
                    NodeId = variable.NodeId,
                    AttributeId = Attributes.Value,
                    MonitoringMode = MonitoringMode.Reporting,
                    TimestampsToReturn = TimestampsToReturn.Both,
                    SamplingInterval = 1000,
                    QueueSize = 10,
                    DiscardOldest = true,
                    TypeMask = MonitoredItemTypeMask.DataChange,
                    OriginalFilter = new AggregateFilter
                    {
                        AggregateType = aggregateId,
                        StartTime = startTime,
                        ProcessingInterval = 1000,
                        AggregateConfiguration = configuration
                    },
                    FilterToUse = new ServerAggregateFilter
                    {
                        AggregateType = aggregateId,
                        StartTime = startTime,
                        ProcessingInterval = 1000,
                        AggregateConfiguration = configuration,
                        Stepped = false
                    }
                };

                bool result = nodeManager.CallRestoreMonitoredItem(
                    nodeManager.SystemContext,
                    handle,
                    storedItem,
                    out IMonitoredItem monitoredItem);

                Assert.That(result, Is.EqualTo(restored));
                Assert.That(monitoredItem, restored ? Is.Not.Null : Is.Null);
            }
            finally
            {
                await fixture.StopAsync().ConfigureAwait(false);
            }
        }

        /// <summary>
        /// Tests the Predefined Nodes methods with multiple threads
        /// </summary>
        [Test]
        public async Task TestPredefinedNodesAsync()
        {
            ITelemetryContext telemetry = NUnitTelemetryContext.Create();
            var fixture = new ServerFixture<StandardServer>();

            try
            {
                // Arrange
                const string ns = "http://test.org/UA/Data/";
                StandardServer server = await fixture.StartAsync()
                    .ConfigureAwait(false);

                var nodeManager = new TestableCustomNodeManger2(server.CurrentInstance, ns);
                int index = server.CurrentInstance.NamespaceUris.GetIndex(ns);

                var baseObject = new DataItemState(null);
                var nodeId = new NodeId(
                    (string)CommonTestWorkers.NodeIdTestSetStatic[0].Identifier,
                    (ushort)index);

                baseObject.NodeId = nodeId;

                //single threaded test
                nodeManager.AddPredefinedNode(nodeManager.SystemContext, baseObject);

                Assert.That(nodeManager.PredefinedNodes.ContainsKey(nodeId), Is.True);

                NodeState nodeState = nodeManager.Find(nodeId);
                Assert.That(nodeState, Is.Not.Null);

                var handle = nodeManager.GetManagerHandle(nodeId) as NodeHandle;
                Assert.That(handle, Is.Not.Null);

                nodeManager.DeleteNode(nodeManager.SystemContext, nodeId);

                Assert.That(nodeManager.PredefinedNodes, Is.Empty);

                nodeState = nodeManager.Find(nodeId);
                Assert.That(nodeState, Is.Null);

                handle = nodeManager.GetManagerHandle(nodeId) as NodeHandle;
                Assert.That(handle, Is.Null);

                nodeManager.AddPredefinedNode(nodeManager.SystemContext, baseObject);

                nodeManager.DeleteAddressSpace();

                Assert.That(nodeManager.PredefinedNodes, Is.Empty);

                //Act
                await RunTaskInParallelAsync(
                    () => UsePredefinedNodesAsync(nodeManager, baseObject, nodeId),
                    100)
                    .ConfigureAwait(false);

                //last operation added the Node back into the dictionary
                Assert.That(nodeManager.PredefinedNodes.ContainsKey(nodeId), Is.True);

                //delete full adress space
                nodeManager.DeleteAddressSpace();
                Assert.That(nodeManager.PredefinedNodes, Is.Empty);
            }
            finally
            {
                await fixture.StopAsync().ConfigureAwait(false);
            }
        }

        private static async Task UsePredefinedNodesAsync(
            TestableCustomNodeManger2 nodeManager,
            DataItemState baseObject,
            NodeId nodeId)
        {
            nodeManager.AddPredefinedNode(nodeManager.SystemContext, baseObject);
            _ = nodeManager.Find(nodeId);
            _ = nodeManager.GetManagerHandle(nodeId) as NodeHandle;

            nodeManager.DeleteNode(nodeManager.SystemContext, nodeId);

            _ = nodeManager.Find(nodeId);

            _ = nodeManager.GetManagerHandle(nodeId) as NodeHandle;

            nodeManager.AddPredefinedNode(nodeManager.SystemContext, baseObject);
            await Task.CompletedTask.ConfigureAwait(false);
        }

        /// <summary>
        /// Test Methods  AddNodeToComponentCache,  RemoveNodeFromComponentCache & LookupNodeInComponentCache & verify the node is added to the cache
        /// </summary>
        private static async Task UseComponentCacheAsync(
            TestableCustomNodeManger2 nodeManager,
            BaseObjectState baseObject,
            NodeHandle nodeHandle)
        {
            //-- Act
            nodeManager.AddNodeToComponentCache(nodeManager.SystemContext, nodeHandle, baseObject);
            nodeManager.AddNodeToComponentCache(nodeManager.SystemContext, nodeHandle, baseObject);

            NodeState handleFromCache = nodeManager.LookupNodeInComponentCache(
                nodeManager.SystemContext,
                nodeHandle);

            //-- Assert

            Assert.That(handleFromCache, Is.Not.Null);

            nodeManager.RemoveNodeFromComponentCache(nodeManager.SystemContext, nodeHandle);

            handleFromCache = nodeManager.LookupNodeInComponentCache(
                nodeManager.SystemContext,
                nodeHandle);

            Assert.That(handleFromCache, Is.Not.Null);

            nodeManager.RemoveNodeFromComponentCache(nodeManager.SystemContext, nodeHandle);

            await Task.CompletedTask.ConfigureAwait(false);
        }

        public static async Task<(bool IsSuccess, Exception Error)> RunTaskInParallelAsync(
            Func<Task> task,
            int iterations)
        {
            var cancellationTokenSource = new CancellationTokenSource();
            Exception error = null;
            int tasksCompletedCount = 0;
            ParallelLoopResult result = Parallel.For(
                0,
                iterations,
                new ParallelOptions(),
                async _ =>
                {
                    try
                    {
                        await task().ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        error = ex;
                        cancellationTokenSource.Cancel();
                    }
                    finally
                    {
                        tasksCompletedCount++;
                    }
                });

            int spinWaitCount = 0;
            const int maxSpinWaitCount = 100;
            while (iterations > tasksCompletedCount &&
                error is null &&
                spinWaitCount < maxSpinWaitCount)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(100)).ConfigureAwait(false);
                spinWaitCount++;
            }

            return (error == null, error);
        }
    }

    public class TestableCustomNodeManger2 : CustomNodeManager2
    {
        public TestableCustomNodeManger2(IServerInternal server, params string[] namespaceUris)
            : base(server, namespaceUris)
        {
        }

        public new NodeState AddNodeToComponentCache(
            ISystemContext context,
            NodeHandle handle,
            NodeState node)
        {
            return base.AddNodeToComponentCache(context, handle, node);
        }

        public new void RemoveNodeFromComponentCache(ISystemContext context, NodeHandle handle)
        {
            base.RemoveNodeFromComponentCache(context, handle);
        }

        public new NodeState LookupNodeInComponentCache(ISystemContext context, NodeHandle handle)
        {
            return base.LookupNodeInComponentCache(context, handle);
        }

        public new NodeIdDictionary<NodeState> PredefinedNodes => base.PredefinedNodes;

        public StatusCode CallReviseAggregateFilter(
            ServerSystemContext context,
            NodeHandle handle,
            double samplingInterval,
            uint queueSize,
            ServerAggregateFilter filterToUse)
        {
            return ReviseAggregateFilter(context, handle, samplingInterval, queueSize, filterToUse);
        }

        public bool CallRestoreMonitoredItem(
            ServerSystemContext context,
            NodeHandle handle,
            IStoredMonitoredItem storedMonitoredItem,
            out IMonitoredItem monitoredItem)
        {
            return RestoreMonitoredItem(context, handle, storedMonitoredItem, null, out monitoredItem);
        }

        public new virtual void AddPredefinedNode(ISystemContext context, NodeState node)
        {
            base.AddPredefinedNode(context, node);
        }
    }
}
