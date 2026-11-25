/* ========================================================================
 * Copyright (c) 2005-2026 The OPC Foundation, Inc. All rights reserved.
 *
 * OPC Foundation MIT License 1.00
 * ======================================================================*/

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Moq;
using NUnit.Framework;
using Opc.Ua.Tests;
using TestData;

namespace Opc.Ua.Server.Tests
{
    [TestFixture]
    [Category("Aggregators")]
    [Parallelizable]
    public class HistoryArchiveCompatibilityTests
    {
        [Test]
        public void LegacyHistoryRecordStorageLayoutIsUnchanged()
        {
            string[] fields = typeof(HistoryRecord)
                .GetFields(
                    BindingFlags.Instance |
                    BindingFlags.Public |
                    BindingFlags.NonPublic |
                    BindingFlags.DeclaredOnly)
                .Select(field => $"{field.FieldType.Name} {field.Name}")
                .OrderBy(value => value, StringComparer.Ordinal)
                .ToArray();

            Assert.That(
                fields,
                Is.EqualTo(s_historyRecordFields));
        }

        [Test]
        public void ProcessedReadDoesNotModifyLegacyRawHistory()
        {
            ITelemetryContext telemetry = NUnitTelemetryContext.Create();
            var nodeId = new NodeId("history-layout-test", 1);
            var archive = new HistoryArchive(telemetry);
            archive.CreateRecord(nodeId, BuiltInType.Int32);
            archive.Dispose();

            HistoryFile history = archive.GetHistoryFile(nodeId);
            List<DataValue> before = ReadAll(history);
            Assert.That(before, Has.Count.EqualTo(1001));
            Assert.That(before[0].Value, Is.EqualTo(1000));
            Assert.That(before[^1].Value, Is.EqualTo(0));

            var server = new Mock<IServerInternal>();
            server.SetupGet(value => value.Telemetry).Returns(telemetry);
            using var manager = new AggregateManager(server.Object);
            server.SetupGet(value => value.AggregateManager).Returns(manager);
            manager.RegisterFactory(
                ObjectIds.AggregateFunction_Average,
                Aggregators.GetNameForStandardAggregate(
                    ObjectIds.AggregateFunction_Average).Name,
                Aggregators.CreateStandardCalculator);

            var details = new ReadProcessedDetails
            {
                StartTime = before[0].ServerTimestamp,
                EndTime = before[^1].ServerTimestamp,
                ProcessingInterval = 60000,
                AggregateConfiguration = new AggregateConfiguration
                {
                    UseServerCapabilitiesDefaults = true
                }
            };
            var nodeToRead = new HistoryReadValueId
            {
                NodeId = nodeId,
                ParsedIndexRange = NumericRange.Empty
            };
            var result = new HistoryReadResult();

            ServiceResult error = ProcessedHistoryAdapter.Read(
                new ServerSystemContext(server.Object),
                server.Object,
                nodeId,
                history,
                details,
                ObjectIds.AggregateFunction_Average,
                archive.GetAnnotationTimestamps(nodeId),
                TimestampsToReturn.Both,
                nodeToRead,
                result);

            Assert.That(ServiceResult.IsGood(error), Is.True, error?.ToString());
            Assert.That(result.HistoryData?.Body, Is.TypeOf<HistoryData>());

            List<DataValue> after = ReadAll(history);
            Assert.That(after, Has.Count.EqualTo(before.Count));
            for (int ii = 0; ii < before.Count; ii++)
            {
                Assert.Multiple(() =>
                {
                    Assert.That(after[ii].Value, Is.EqualTo(before[ii].Value));
                    Assert.That(after[ii].StatusCode, Is.EqualTo(before[ii].StatusCode));
                    Assert.That(
                        after[ii].SourceTimestamp,
                        Is.EqualTo(before[ii].SourceTimestamp));
                    Assert.That(
                        after[ii].ServerTimestamp,
                        Is.EqualTo(before[ii].ServerTimestamp));
                });
            }
        }

        /// <summary>
        /// Part 13 §5.4.2.2 (Table 49) and Part 11 §6.5.4.2 define intervals only for a
        /// ProcessingInterval of 0 or more. A negative or NaN ProcessingInterval is
        /// Bad_InvalidArgument for every aggregate, as StartTime = EndTime is. Before, the calculator
        /// never completed and the read ran until the heap limit.
        /// </summary>
        [TestCase("Average", -1000.0)]
        [TestCase("Average", double.NaN)]
        [TestCase("AnnotationCount", -1000.0)]
        [TestCase("AnnotationCount", double.NaN)]
        public void ProcessedReadWithANegativeOrNaNProcessingIntervalIsBadInvalidArgument(
            string aggregateName,
            double processingInterval)
        {
            ITelemetryContext telemetry = NUnitTelemetryContext.Create();
            var nodeId = new NodeId("processing-interval-test", 1);
            var archive = new HistoryArchive(telemetry);
            archive.CreateRecord(nodeId, BuiltInType.Int32);
            archive.Dispose();
            HistoryFile history = archive.GetHistoryFile(nodeId);
            List<DataValue> raw = ReadAll(history);

            var server = new Mock<IServerInternal>();
            server.SetupGet(value => value.Telemetry).Returns(telemetry);
            using var manager = new AggregateManager(server.Object);
            server.SetupGet(value => value.AggregateManager).Returns(manager);
            NodeId aggregateId = Aggregators.GetIdForStandardAggregate(new QualifiedName(aggregateName));
            manager.RegisterFactory(aggregateId, aggregateName, Aggregators.CreateStandardCalculator);

            var details = new ReadProcessedDetails
            {
                StartTime = raw[0].ServerTimestamp,
                EndTime = raw[^1].ServerTimestamp,
                ProcessingInterval = processingInterval,
                AggregateConfiguration = new AggregateConfiguration
                {
                    UseServerCapabilitiesDefaults = true
                }
            };
            var result = new HistoryReadResult();

            ServiceResult error = ProcessedHistoryAdapter.Read(
                new ServerSystemContext(server.Object),
                server.Object,
                nodeId,
                history,
                details,
                aggregateId,
                archive.GetAnnotationTimestamps(nodeId),
                TimestampsToReturn.Both,
                new HistoryReadValueId
                {
                    NodeId = nodeId,
                    ParsedIndexRange = NumericRange.Empty
                },
                result);

            Assert.That(error.StatusCode.Code, Is.EqualTo(StatusCodes.BadInvalidArgument));
            Assert.That(result.StatusCode.Code, Is.EqualTo(StatusCodes.BadInvalidArgument));
        }

        /// <summary>
        /// AnnotationCount counts the Annotations of each interval (Part 13 §5.4.3.20) with the
        /// interval boundaries of §5.4.2.2: [early, late) forward, (early, late] backward, so the
        /// Annotation at -5000 s belongs to [-5000 s, -2500 s) forward and to (-7500 s, -5000 s]
        /// backward, and the two Annotations at -5000 s are both counted. The interval that holds the
        /// start of the raw data is Partial (Table 68, §5.3.3.2).
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void AnnotationCountProcessedReadCountsTheAnnotationsOfEachInterval(bool backward)
        {
            List<DataValue> results = ReadProcessedFromSeededArchive(
                "AnnotationCount",
                backward ? 0 : -10000,
                backward ? -10000 : 0,
                2500000,
                out DateTime now);

            double[] times = backward
                ? new double[] { 0, -2500, -5000, -7500 }
                : new double[] { -10000, -7500, -5000, -2500 };
            int[] counts = { 0, 1, 2, 1 };

            Assert.That(results, Has.Count.EqualTo(4));

            for (int ii = 0; ii < results.Count; ii++)
            {
                bool partial = backward ? ii == 3 : ii == 0;
                string because = "interval " + ii;
                Assert.That((results[ii].SourceTimestamp - now).TotalSeconds, Is.EqualTo(times[ii]), because);
                Assert.That(results[ii].StatusCode.CodeBits, Is.EqualTo(StatusCodes.Good), because);
                Assert.That(results[ii].Value, Is.EqualTo(counts[ii]), because);
                Assert.That(
                    results[ii].StatusCode.AggregateBits,
                    Is.EqualTo(partial ? AggregateBits.Calculated | AggregateBits.Partial : AggregateBits.Calculated),
                    because);
            }
        }

        /// <summary>
        /// Table 68: an AnnotationCount interval before the start or after the end of the raw data is
        /// Bad_NoData. The raw data decides where the data starts and ends, not the Annotations.
        /// </summary>
        [TestCase(-20000, -12000, 2000000, 4)]
        [TestCase(100, 5100, 1000000, 5)]
        public void AnnotationCountProcessedReadIsBadNoDataOutsideTheRawData(
            double startSeconds,
            double endSeconds,
            double processingInterval,
            int intervals)
        {
            List<DataValue> results = ReadProcessedFromSeededArchive(
                "AnnotationCount",
                startSeconds,
                endSeconds,
                processingInterval,
                out DateTime _);

            Assert.That(results, Has.Count.EqualTo(intervals));

            foreach (DataValue result in results)
            {
                Assert.That(result.StatusCode.CodeBits, Is.EqualTo(StatusCodes.BadNoData));
                Assert.That(result.Value, Is.Null);
            }
        }

        /// <summary>
        /// The calculator works on SourceTimestamp, which the archive sets 1.234 s after the
        /// ServerTimestamp. A forward read that starts at the ServerTimestamp -2000 s, whose
        /// SourceTimestamp is -1998.766 s, still gets the leading bound (the raw value at
        /// -2008.766 s), so [-2000 s, -1500 s) is a complete interval of the data: not Partial, and its
        /// start bound is interpolated. The raw values fall by 1 every 10 s, so the line at t is
        /// (1.234 - t) / 10: the bound at -2000 s is 200.1234 (Int32 200) and the time average 175.1234.
        /// </summary>
        [TestCase("Interpolative", 200.0)]
        [TestCase("StartBound", 200.0)]
        [TestCase("TimeAverage", 175.1234)]
        [TestCase("Count", 50.0)]
        [TestCase("AnnotationCount", 0.0)]
        public void ForwardReadStartingBetweenTheServerAndSourceTimestampGetsTheLeadingBound(string aggregateName, double expected)
        {
            List<DataValue> results = ReadProcessedFromSeededArchive(aggregateName, -2000, -1000, 500000, out DateTime _);

            Assert.That(results, Has.Count.EqualTo(2));
            AssertCompleteInterval(results[0], expected, aggregateName);
        }

        /// <summary>
        /// A backward read that ends at -1999.5 s, between the ServerTimestamp -2000 s and the
        /// SourceTimestamp -1998.766 s of a raw value, still reads the trailing bound (the raw value
        /// at -2008.766 s): (-1999.5 s, -1499.5 s] is a complete interval of the data. Its EndBound,
        /// at -1999.5 s, is 200.0734 (Int32 200) and its time average 175.0734.
        /// </summary>
        [TestCase("EndBound", 200.0)]
        [TestCase("TimeAverage", 175.0734)]
        public void BackwardReadEndingBetweenTheServerAndSourceTimestampGetsTheTrailingBound(string aggregateName, double expected)
        {
            List<DataValue> results = ReadProcessedFromSeededArchive(aggregateName, -999.5, -1999.5, 500000, out DateTime _);

            Assert.That(results, Has.Count.EqualTo(2));
            AssertCompleteInterval(results[1], expected, aggregateName);
        }

        [Test]
        public async Task ParallelProcessedReadsUseIndependentSnapshots()
        {
            ITelemetryContext telemetry = NUnitTelemetryContext.Create();
            var nodeId = new NodeId("parallel-history-test", 1);
            var archive = new HistoryArchive(telemetry);
            archive.CreateRecord(nodeId, BuiltInType.Double, true);
            archive.Dispose();

            HistoryFile history = archive.GetHistoryFile(nodeId);
            List<DataValue> before = ReadAll(history);

            var server = new Mock<IServerInternal>();
            server.SetupGet(value => value.Telemetry).Returns(telemetry);
            using var manager = new AggregateManager(server.Object);
            server.SetupGet(value => value.AggregateManager).Returns(manager);
            manager.RegisterFactory(
                ObjectIds.AggregateFunction_Average,
                Aggregators.GetNameForStandardAggregate(
                    ObjectIds.AggregateFunction_Average).Name,
                Aggregators.CreateStandardCalculator);

            Task<(ServiceResult Error, int Count)>[] reads = Enumerable.Range(0, 8)
                .Select(_ => Task.Run(() =>
                {
                    var details = new ReadProcessedDetails
                    {
                        StartTime = before[0].ServerTimestamp,
                        EndTime = before[^1].ServerTimestamp,
                        ProcessingInterval = 120000,
                        AggregateConfiguration = new AggregateConfiguration
                        {
                            UseServerCapabilitiesDefaults = true
                        }
                    };
                    var result = new HistoryReadResult();
                    ServiceResult error = ProcessedHistoryAdapter.Read(
                        new ServerSystemContext(server.Object),
                        server.Object,
                        nodeId,
                        history,
                        details,
                        ObjectIds.AggregateFunction_Average,
                        archive.GetAnnotationTimestamps(nodeId),
                        TimestampsToReturn.Source,
                        new HistoryReadValueId
                        {
                            NodeId = nodeId,
                            ParsedIndexRange = NumericRange.Empty
                        },
                        result);
                    int count = result.HistoryData?.Body is HistoryData data
                        ? data.DataValues.Count
                        : 0;
                    return (error, count);
                }))
                .ToArray();

            (ServiceResult Error, int Count)[] results = await Task.WhenAll(reads)
                .ConfigureAwait(false);
            Assert.That(results.All(value => ServiceResult.IsGood(value.Error)), Is.True);
            Assert.That(
                results.Select(value => value.Count).Distinct().Count(),
                Is.EqualTo(1));
            Assert.That(results[0].Count, Is.GreaterThan(0));

            List<DataValue> after = ReadAll(history);
            Assert.That(after, Has.Count.EqualTo(before.Count));
            Assert.That(
                after.Select(value => value.Value),
                Is.EqualTo(before.Select(value => value.Value)));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void RawReaderDoesNotCreateEmptyFinalPage(bool forward)
        {
            DateTime origin = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            var source = new ListHistoryDataSource(
            [
                CreateValue(1, origin.AddSeconds(1)),
                CreateValue(2, origin.AddSeconds(2)),
                CreateValue(3, origin.AddSeconds(3))
            ]);
            var details = new ReadRawModifiedDetails
            {
                StartTime = forward ? origin : origin.AddSeconds(4),
                EndTime = forward ? origin.AddSeconds(4) : origin,
                NumValuesPerNode = 1,
                ReturnBounds = false
            };
            using var reader = new HistoryDataReader(
                new NodeId("paged-history", 1),
                source);

            var pages = new List<DataValueCollection>();
            var hasContinuationPoint = new List<bool>();
            bool firstPage = true;
            bool complete;
            do
            {
                var values = new DataValueCollection();
                if (firstPage)
                {
                    reader.BeginReadRaw(
                        null,
                        details,
                        TimestampsToReturn.Both,
                        NumericRange.Empty,
                        QualifiedName.Null,
                        values);
                    firstPage = false;
                }

                complete = reader.NextReadRaw(
                    null,
                    TimestampsToReturn.Both,
                    NumericRange.Empty,
                    QualifiedName.Null,
                    values);
                pages.Add(values);
                hasContinuationPoint.Add(!complete);
            } while (!complete);

            Assert.That(pages, Has.Count.EqualTo(3));
            Assert.That(pages.All(page => page.Count == 1), Is.True);
            Assert.That(hasContinuationPoint, Is.EqualTo(new[] { true, true, false }));
            Assert.That(
                pages.Select(page => (int)page[0].Value),
                Is.EqualTo(forward ? new[] { 1, 2, 3 } : new[] { 3, 2, 1 }));
        }

        private static DataValue CreateValue(int value, DateTime timestamp)
        {
            return new DataValue
            {
                Value = value,
                StatusCode = StatusCodes.Good,
                SourceTimestamp = timestamp,
                ServerTimestamp = timestamp
            };
        }

        /// <summary>
        /// Reads one aggregate through ProcessedHistoryAdapter from a seeded Int32 archive: raw values
        /// 1000 to 0 every 10 s from -10000 s to 0 s, SourceTimestamp = ServerTimestamp + 1.234 s, and
        /// Annotations at -7500 s, -5000 s (twice) and -2500 s. The times are seconds relative to the
        /// newest ServerTimestamp, which is returned as now.
        /// </summary>
        private static List<DataValue> ReadProcessedFromSeededArchive(
            string aggregateName,
            double startSeconds,
            double endSeconds,
            double processingInterval,
            out DateTime now)
        {
            ITelemetryContext telemetry = NUnitTelemetryContext.Create();
            var nodeId = new NodeId("processed-read-test", 1);
            var archive = new HistoryArchive(telemetry);
            archive.CreateRecord(nodeId, BuiltInType.Int32);
            archive.Dispose();
            HistoryFile history = archive.GetHistoryFile(nodeId);
            now = history.FirstRaw(DateTime.MaxValue, false, false, out int _).ServerTimestamp;

            var server = new Mock<IServerInternal>();
            server.SetupGet(value => value.Telemetry).Returns(telemetry);
            using var manager = new AggregateManager(server.Object);
            server.SetupGet(value => value.AggregateManager).Returns(manager);
            NodeId aggregateId = Aggregators.GetIdForStandardAggregate(new QualifiedName(aggregateName));
            manager.RegisterFactory(aggregateId, aggregateName, Aggregators.CreateStandardCalculator);

            var details = new ReadProcessedDetails
            {
                StartTime = now.AddSeconds(startSeconds),
                EndTime = now.AddSeconds(endSeconds),
                ProcessingInterval = processingInterval,
                AggregateConfiguration = new AggregateConfiguration
                {
                    UseServerCapabilitiesDefaults = true
                }
            };
            var result = new HistoryReadResult();

            ServiceResult error = ProcessedHistoryAdapter.Read(
                new ServerSystemContext(server.Object),
                server.Object,
                nodeId,
                history,
                details,
                aggregateId,
                archive.GetAnnotationTimestamps(nodeId),
                TimestampsToReturn.Source,
                new HistoryReadValueId
                {
                    NodeId = nodeId,
                    ParsedIndexRange = NumericRange.Empty
                },
                result);

            Assert.That(ServiceResult.IsGood(error), Is.True, error?.ToString());
            Assert.That(result.HistoryData?.Body, Is.TypeOf<HistoryData>());
            return new List<DataValue>(((HistoryData)result.HistoryData.Body).DataValues);
        }

        private static void AssertCompleteInterval(DataValue result, double expected, string because)
        {
            Assert.That(result.StatusCode.CodeBits, Is.EqualTo(StatusCodes.Good), because + ": " + result.StatusCode);
            Assert.That(result.StatusCode.AggregateBits & AggregateBits.Partial, Is.Not.EqualTo(AggregateBits.Partial), because + ": not Partial");
            Assert.That(Convert.ToDouble(result.Value, CultureInfo.InvariantCulture), Is.EqualTo(expected).Within(1e-6), because);
        }

        private static List<DataValue> ReadAll(HistoryFile source)
        {
            var values = new List<DataValue>();
            DataValue value = source.FirstRaw(
                DateTime.MinValue,
                true,
                false,
                out int position);
            while (value != null)
            {
                values.Add(value);
                value = source.NextRaw(
                    value.ServerTimestamp,
                    true,
                    false,
                    ref position);
            }

            return values;
        }

        private static readonly string[] s_historyRecordFields =
        [
            "Boolean Historizing",
            "List`1 RawData"
        ];

        private sealed class ListHistoryDataSource : IHistoryDataSource
        {
            public ListHistoryDataSource(IReadOnlyList<DataValue> values)
            {
                m_values = values;
            }

            public DataValue FirstRaw(
                DateTime startTime,
                bool isForward,
                bool isReadModified,
                out int position)
            {
                position = -1;
                if (isForward)
                {
                    for (int ii = 0; ii < m_values.Count; ii++)
                    {
                        if (m_values[ii].ServerTimestamp >= startTime)
                        {
                            position = ii;
                            break;
                        }
                    }
                }
                else
                {
                    for (int ii = m_values.Count - 1; ii >= 0; ii--)
                    {
                        if (m_values[ii].ServerTimestamp <= startTime)
                        {
                            position = ii;
                            break;
                        }
                    }
                }
                return GetValue(position);
            }

            public DataValue NextRaw(
                DateTime lastTime,
                bool isForward,
                bool isReadModified,
                ref int position)
            {
                position += isForward ? 1 : -1;
                return GetValue(position);
            }

            private DataValue GetValue(int position)
            {
                if (position < 0 || position >= m_values.Count)
                {
                    return null;
                }

                DataValue value = m_values[position];
                return new DataValue
                {
                    WrappedValue = value.WrappedValue,
                    StatusCode = value.StatusCode,
                    SourceTimestamp = value.SourceTimestamp,
                    ServerTimestamp = value.ServerTimestamp
                };
            }

            private readonly IReadOnlyList<DataValue> m_values;
        }
    }
}
