/* ========================================================================
 * Copyright (c) 2005-2025 The OPC Foundation, Inc. All rights reserved.
 *
 * OPC Foundation MIT License 1.00
 *
 * Permission is hereby granted, free of charge, to any person
 * obtaining a copy of this software and associated documentation
 * files (the "Software"), to deal in the Software without
 * restriction, including without limitation the rights to use,
 * copy, modify, merge, publish, distribute, sublicense, and/or sell
 * copies of the Software, and to permit persons to whom the
 * Software is furnished to do so, subject to the following
 * conditions:
 *
 * The above copyright notice and this permission notice shall be
 * included in all copies or substantial portions of the Software.
 * THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND,
 * EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES
 * OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND
 * NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT
 * HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY,
 * WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING
 * FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR
 * OTHER DEALINGS IN THE SOFTWARE.
 *
 * The complete license agreement can be found here:
 * http://opcfoundation.org/License/MIT/1.00/
 * ======================================================================*/

using System;
using System.Collections.Generic;
using NUnit.Framework;
using Opc.Ua.Tests;

namespace Opc.Ua.Server.Tests
{
    /// <summary>
    /// Value-validated tests for the status-based aggregates defined in OPC UA Part 13 v1.05.07
    /// §5.4.3.31-.36 (DurationGood, DurationBad, PercentGood, PercentBad, WorstQuality,
    /// WorstQuality2).
    /// </summary>
    [TestFixture]
    [Category("Aggregators")]
    [SetCulture("en-us")]
    [SetUICulture("en-us")]
    [Parallelizable]
    public class StatusAggregateCalculatorTests
    {
        private ITelemetryContext m_telemetry;
        private AggregateConfiguration m_configuration;

        [SetUp]
        public void SetUp()
        {
            m_telemetry = NUnitTelemetryContext.Create();
            m_configuration = new AggregateConfiguration
            {
                TreatUncertainAsBad = false,
                PercentDataBad = 100,
                PercentDataGood = 100,
                UseSlopedExtrapolation = false
            };
        }

        private static List<DataValue> CreateDataValues(
            DateTime startTime, (double Value, StatusCode Status)[] items, double intervalMs = 1000)
        {
            var dataValues = new List<DataValue>();
            for (int i = 0; i < items.Length; i++)
            {
                DateTime t = startTime.AddMilliseconds(i * intervalMs);
                dataValues.Add(new DataValue(new Variant(items[i].Value), items[i].Status, t, t));
            }
            return dataValues;
        }

        private DataValue ComputeAggregate(
            NodeId aggregateId,
            List<DataValue> values,
            DateTime startTime,
            DateTime endTime,
            double processingInterval)
        {
            IAggregateCalculator calculator = Aggregators.CreateStandardCalculator(
                aggregateId, startTime, endTime, processingInterval, false, m_configuration, m_telemetry);

            if (endTime < startTime)
            {
                for (int ii = values.Count - 1; ii >= 0; ii--)
                {
                    Assert.That(calculator.QueueRawValue(values[ii]), Is.True);
                }
            }
            else
            {
                foreach (DataValue value in values)
                {
                    Assert.That(calculator.QueueRawValue(value), Is.True);
                }
            }

            var results = new List<DataValue>();
            while (calculator.TryGetProcessedValue(true, out DataValue result))
            {
                results.Add(result);
            }

            return results.Count > 0 ? results[0] : default;
        }

        [Test]
        public void WorstQualityAllGoodReturnsGood()
        {
            var startTime = new DateTime(2024, 1, 1, 0, 0, 0);
            DateTime endTime = startTime.AddMilliseconds(10000);
            List<DataValue> values = CreateDataValues(
                startTime,
                [
                    (1, StatusCodes.Good),
                    (2, StatusCodes.Good),
                    (3, StatusCodes.Good),
                    (4, StatusCodes.Good),
                    (5, StatusCodes.Good)
                ],
                2000);

            DataValue result = ComputeAggregate(
                ObjectIds.AggregateFunction_WorstQuality, values, startTime, endTime, 10000);

            Assert.That(result.WrappedValue.TryGetValue(out StatusCode worst), Is.True);
            Assert.That(StatusCode.IsGood(worst), Is.True);
            Assert.That(StatusCode.IsGood(result.StatusCode), Is.True);
            Assert.That(result.StatusCode.AggregateBits & AggregateBits.Calculated,
                Is.EqualTo(AggregateBits.Calculated));
        }

        [Test]
        public void WorstQualityWithBadValuesReturnsBadAndMultipleValuesBit()
        {
            var startTime = new DateTime(2024, 1, 1, 0, 0, 0);
            DateTime endTime = startTime.AddMilliseconds(10000);

            // Bad values placed in the interior so the result is independent of how boundary
            // values are handled.
            List<DataValue> values = CreateDataValues(
                startTime,
                [
                    (1, StatusCodes.Good),
                    (2, StatusCodes.Bad),
                    (3, StatusCodes.Bad),
                    (4, StatusCodes.Good),
                    (5, StatusCodes.Good)
                ],
                1000);

            DataValue result = ComputeAggregate(
                ObjectIds.AggregateFunction_WorstQuality, values, startTime, endTime, 10000);

            Assert.That(result.WrappedValue.TryGetValue(out StatusCode worst), Is.True);
            Assert.That(StatusCode.IsBad(worst), Is.True);
            Assert.That(result.StatusCode.AggregateBits & AggregateBits.MultipleValues,
                Is.EqualTo(AggregateBits.MultipleValues));
        }

        [Test]
        public void WorstQualityWithUncertainValuesReturnsUncertain()
        {
            var startTime = new DateTime(2024, 1, 1, 0, 0, 0);
            DateTime endTime = startTime.AddMilliseconds(10000);

            List<DataValue> values = CreateDataValues(
                startTime,
                [
                    (1, StatusCodes.Good),
                    (2, StatusCodes.Uncertain),
                    (3, StatusCodes.Uncertain),
                    (4, StatusCodes.Good),
                    (5, StatusCodes.Good)
                ],
                1000);

            DataValue result = ComputeAggregate(
                ObjectIds.AggregateFunction_WorstQuality, values, startTime, endTime, 10000);

            Assert.That(result.WrappedValue.TryGetValue(out StatusCode worst), Is.True);
            Assert.That(StatusCode.IsUncertain(worst), Is.True);
        }

        [Test]
        public void WorstQualityPreservesFirstGoodStatusCode()
        {
            var startTime = new DateTime(2024, 1, 1, 0, 0, 0);
            DateTime endTime = startTime.AddMilliseconds(2000);
            List<DataValue> values = CreateDataValues(
                startTime,
                [
                    (1, StatusCodes.GoodClamped),
                    (2, StatusCodes.Good),
                    (3, StatusCodes.Good)
                ]);

            DataValue result = ComputeAggregate(
                ObjectIds.AggregateFunction_WorstQuality, values, startTime, endTime, 2000);

            Assert.That(result.WrappedValue.TryGetValue(out StatusCode worst), Is.True);
            Assert.That(worst, Is.EqualTo(StatusCodes.GoodClamped));
            Assert.That(
                result.StatusCode.AggregateBits,
                Is.EqualTo(AggregateBits.Calculated | AggregateBits.MultipleValues));
        }

        [Test]
        public void WorstQualityPreservesFirstUncertainStatusCodeAfterGood()
        {
            var startTime = new DateTime(2024, 1, 1, 0, 0, 0);
            DateTime endTime = startTime.AddMilliseconds(4000);
            List<DataValue> values = CreateDataValues(
                startTime,
                [
                    (1, StatusCodes.GoodClamped),
                    (2, StatusCodes.Good),
                    (3, StatusCodes.UncertainLastUsableValue),
                    (4, StatusCodes.UncertainDataSubNormal),
                    (5, StatusCodes.Good)
                ]);

            DataValue result = ComputeAggregate(
                ObjectIds.AggregateFunction_WorstQuality, values, startTime, endTime, 4000);

            Assert.That(result.WrappedValue.TryGetValue(out StatusCode worst), Is.True);
            Assert.That(worst, Is.EqualTo(StatusCodes.UncertainLastUsableValue));
            Assert.That(
                result.StatusCode.AggregateBits,
                Is.EqualTo(AggregateBits.Calculated | AggregateBits.MultipleValues));
        }

        [Test]
        public void WorstQualityPreservesFirstBadStatusCodeAfterUncertain()
        {
            var startTime = new DateTime(2024, 1, 1, 0, 0, 0);
            DateTime endTime = startTime.AddMilliseconds(6000);
            List<DataValue> values = CreateDataValues(
                startTime,
                [
                    (1, StatusCodes.GoodClamped),
                    (2, StatusCodes.Good),
                    (3, StatusCodes.UncertainLastUsableValue),
                    (4, StatusCodes.UncertainDataSubNormal),
                    (5, StatusCodes.BadOutOfRange),
                    (6, StatusCodes.BadSensorFailure),
                    (7, StatusCodes.Good)
                ]);

            DataValue result = ComputeAggregate(
                ObjectIds.AggregateFunction_WorstQuality, values, startTime, endTime, 6000);

            Assert.That(result.WrappedValue.TryGetValue(out StatusCode worst), Is.True);
            Assert.That(worst, Is.EqualTo(StatusCodes.BadOutOfRange));
            Assert.That(
                result.StatusCode.AggregateBits,
                Is.EqualTo(AggregateBits.Calculated | AggregateBits.MultipleValues));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void WorstQuality2IncludesRequestStartAndExcludesRequestEnd(bool reverse)
        {
            var baseTime = new DateTime(2024, 1, 1, 0, 0, 0);
            DateTime startTime = baseTime.AddMilliseconds(reverse ? 8000 : 2000);
            DateTime endTime = baseTime.AddMilliseconds(reverse ? 2000 : 8000);
            List<DataValue> values = reverse
                ?
                [
                    new DataValue(
                        new Variant(1),
                        StatusCodes.BadOutOfRange,
                        baseTime.AddMilliseconds(2000)),
                    new DataValue(
                        new Variant(2),
                        StatusCodes.Good,
                        baseTime.AddMilliseconds(4000)),
                    new DataValue(
                        new Variant(3),
                        StatusCodes.UncertainLastUsableValue,
                        baseTime.AddMilliseconds(10000))
                ]
                :
                [
                    new DataValue(
                        new Variant(1),
                        StatusCodes.UncertainLastUsableValue,
                        baseTime),
                    new DataValue(
                        new Variant(2),
                        StatusCodes.Good,
                        baseTime.AddMilliseconds(4000)),
                    new DataValue(
                        new Variant(3),
                        StatusCodes.BadSensorFailure,
                        baseTime.AddMilliseconds(8000))
                ];

            DataValue result = ComputeAggregate(
                ObjectIds.AggregateFunction_WorstQuality2, values, startTime, endTime, 6000);

            Assert.That(result.WrappedValue.TryGetValue(out StatusCode worst), Is.True);
            Assert.That(worst, Is.EqualTo(StatusCodes.UncertainDataSubNormal));
            Assert.That(result.SourceTimestamp, Is.EqualTo(startTime));
            Assert.That(result.StatusCode.CodeBits, Is.EqualTo(StatusCodes.Good));
            Assert.That(result.StatusCode.AggregateBits, Is.EqualTo(AggregateBits.Calculated));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void WorstQuality2SetsMultipleValuesForRequestStartAndInteriorWorstQuality(bool reverse)
        {
            var earlyTime = new DateTime(2024, 1, 1, 0, 0, 0);
            DateTime lateTime = earlyTime.AddMilliseconds(10000);
            StatusCode earlyStatus = reverse ? StatusCodes.Good : StatusCodes.BadOutOfRange;
            StatusCode lateStatus = reverse ? StatusCodes.BadSensorFailure : StatusCodes.Good;
            List<DataValue> values = CreateDataValues(
                earlyTime,
                [
                    (1, earlyStatus),
                    (2, StatusCodes.BadOutOfRange),
                    (3, lateStatus)
                ],
                5000);
            DateTime startTime = reverse ? lateTime : earlyTime;
            DateTime endTime = reverse ? earlyTime : lateTime;
            StatusCode expected = reverse ? StatusCodes.BadSensorFailure : StatusCodes.BadOutOfRange;

            DataValue result = ComputeAggregate(
                ObjectIds.AggregateFunction_WorstQuality2, values, startTime, endTime, 10000);

            Assert.That(result.WrappedValue.TryGetValue(out StatusCode worst), Is.True);
            Assert.That(worst, Is.EqualTo(expected));
            Assert.That(
                result.StatusCode.AggregateBits,
                Is.EqualTo(AggregateBits.Calculated | AggregateBits.MultipleValues));
        }

        [Test]
        public void PercentGoodAllGoodReturns100()
        {
            var startTime = new DateTime(2024, 1, 1, 0, 0, 0);
            DateTime endTime = startTime.AddMilliseconds(10000);

            // First value at the interval start so the start bound is a Good raw value.
            List<DataValue> values = CreateDataValues(
                startTime,
                [
                    (1, StatusCodes.Good),
                    (2, StatusCodes.Good),
                    (3, StatusCodes.Good),
                    (4, StatusCodes.Good),
                    (5, StatusCodes.Good)
                ],
                2000);

            DataValue result = ComputeAggregate(
                ObjectIds.AggregateFunction_PercentGood, values, startTime, endTime, 10000);

            Assert.That(result.WrappedValue.TryGetValue(out double percent), Is.True);
            Assert.That(percent, Is.EqualTo(100.0).Within(0.0001));
        }

        [Test]
        public void PercentBadAllGoodReturnsZero()
        {
            var startTime = new DateTime(2024, 1, 1, 0, 0, 0);
            DateTime endTime = startTime.AddMilliseconds(10000);

            List<DataValue> values = CreateDataValues(
                startTime,
                [
                    (1, StatusCodes.Good),
                    (2, StatusCodes.Good),
                    (3, StatusCodes.Good),
                    (4, StatusCodes.Good),
                    (5, StatusCodes.Good)
                ],
                2000);

            DataValue result = ComputeAggregate(
                ObjectIds.AggregateFunction_PercentBad, values, startTime, endTime, 10000);

            Assert.That(result.WrappedValue.TryGetValue(out double percent), Is.True);
            Assert.That(percent, Is.Zero);
        }

        [Test]
        public void DurationGoodResultIsGoodCalculated()
        {
            var startTime = new DateTime(2024, 1, 1, 0, 0, 0);
            DateTime endTime = startTime.AddMilliseconds(10000);

            List<DataValue> values = CreateDataValues(
                startTime,
                [
                    (1, StatusCodes.Good),
                    (2, StatusCodes.Good),
                    (3, StatusCodes.Good),
                    (4, StatusCodes.Good),
                    (5, StatusCodes.Good)
                ],
                2000);

            DataValue result = ComputeAggregate(
                ObjectIds.AggregateFunction_DurationGood, values, startTime, endTime, 10000);

            // Part 13 §5.4.3.31: StatusCode is always Good, Calculated.
            Assert.That(StatusCode.IsGood(result.StatusCode), Is.True);
            Assert.That(result.StatusCode.AggregateBits & AggregateBits.Calculated,
                Is.EqualTo(AggregateBits.Calculated));
            Assert.That(result.WrappedValue.TryGetValue(out double duration), Is.True);
            Assert.That(duration, Is.GreaterThanOrEqualTo(0.0));
        }

        [Test]
        public void WorstQuality2WithBadValuesReturnsBad()
        {
            var startTime = new DateTime(2024, 1, 1, 0, 0, 0);
            DateTime endTime = startTime.AddMilliseconds(10000);

            List<DataValue> values = CreateDataValues(
                startTime,
                [
                    (1, StatusCodes.Good),
                    (2, StatusCodes.Bad),
                    (3, StatusCodes.Bad),
                    (4, StatusCodes.Good),
                    (5, StatusCodes.Good)
                ],
                1000);

            DataValue result = ComputeAggregate(
                ObjectIds.AggregateFunction_WorstQuality2, values, startTime, endTime, 10000);

            Assert.That(result.WrappedValue.TryGetValue(out StatusCode worst), Is.True);
            Assert.That(StatusCode.IsBad(worst), Is.True);
            Assert.That(StatusCode.IsGood(result.StatusCode), Is.True);
        }

        [Test]
        public void DurationBadAllGoodReturnsZero()
        {
            var startTime = new DateTime(2024, 1, 1, 0, 0, 0);
            DateTime endTime = startTime.AddMilliseconds(10000);

            List<DataValue> values = CreateDataValues(
                startTime,
                [
                    (1, StatusCodes.Good),
                    (2, StatusCodes.Good),
                    (3, StatusCodes.Good),
                    (4, StatusCodes.Good),
                    (5, StatusCodes.Good)
                ],
                2000);

            DataValue result = ComputeAggregate(
                ObjectIds.AggregateFunction_DurationBad, values, startTime, endTime, 10000);

            // Part 13 §5.4.3.32: StatusCode is always Good, Calculated; no Bad data → duration 0.
            Assert.That(StatusCode.IsGood(result.StatusCode), Is.True);
            Assert.That(result.WrappedValue.TryGetValue(out double duration), Is.True);
            Assert.That(duration, Is.Zero);
        }

        private static readonly DateTime s_noon = new(2011, 1, 1, 12, 0, 0, DateTimeKind.Utc);

        private static DataValue At(int seconds, Variant value, StatusCode status)
        {
            DateTime t = s_noon.AddSeconds(seconds);
            return new DataValue(value, status, t, t);
        }

        /// <summary>
        /// The raw data of the SampleServer HistorianString1/HistorianString2 nodes. One value ("123")
        /// can be converted to a number, the others can not.
        /// </summary>
        private static List<DataValue> CreateStringHistory()
        {
            return
            [
                At(10, new Variant("abc"), StatusCodes.Good),
                At(20, new Variant("sdfgd"), StatusCodes.Good),
                At(30, new Variant("123"), StatusCodes.Good),
                At(40, new Variant("sdfgh"), StatusCodes.Bad),
                At(50, new Variant("eeee"), StatusCodes.Bad),
                At(60, new Variant("rtrtttt"), StatusCodes.Bad),
                At(70, new Variant("ewrwrwr"), StatusCodes.Good),
                At(80, new Variant("qwerty"), StatusCodes.Good),
                At(90, new Variant("ytrewq"), StatusCodes.Uncertain),
                At(100, new Variant("aaaaaaa"), StatusCodes.Good),
                At(110, new Variant("vvvvvvv"), StatusCodes.Bad)
            ];
        }

        /// <summary>
        /// The raw data of Historian1 in the Part 13 Annex A examples (AggregateExamples.csv).
        /// </summary>
        private static List<DataValue> CreateAnnexAHistorian1()
        {
            return
            [
                At(10, new Variant(10.0), StatusCodes.Good),
                At(20, new Variant(20.0), StatusCodes.Good),
                At(30, new Variant(30.0), StatusCodes.Good),
                At(40, Variant.Null, StatusCodes.Bad),
                At(50, new Variant(50.0), StatusCodes.Good),
                At(60, new Variant(60.0), StatusCodes.Good),
                At(70, new Variant(70.0), StatusCodes.Uncertain),
                At(80, new Variant(80.0), StatusCodes.Good),
                At(90, new Variant(90.0), StatusCodes.Good)
            ];
        }

        private List<DataValue> ComputeAll(
            NodeId aggregateId,
            List<DataValue> values,
            DateTime startTime,
            DateTime endTime,
            double processingInterval,
            bool stepped)
        {
            IAggregateCalculator calculator = Aggregators.CreateStandardCalculator(
                aggregateId, startTime, endTime, processingInterval, stepped, m_configuration, m_telemetry);

            foreach (DataValue value in values)
            {
                Assert.That(calculator.QueueRawValue(value), Is.True);
            }

            var results = new List<DataValue>();
            while (calculator.TryGetProcessedValue(true, out DataValue result))
            {
                results.Add(result);
            }

            return results;
        }

        private static void AssertValues(List<DataValue> results, double[] expected)
        {
            Assert.That(results, Has.Count.GreaterThanOrEqualTo(expected.Length));

            for (int ii = 0; ii < expected.Length; ii++)
            {
                Assert.That(StatusCode.IsGood(results[ii].StatusCode), Is.True, $"status [{ii}]");
                Assert.That(results[ii].StatusCode.AggregateBits & AggregateBits.Calculated,
                    Is.EqualTo(AggregateBits.Calculated), $"Calculated bit [{ii}]");
                Assert.That(results[ii].WrappedValue.TryGetValue(out double actual), Is.True, $"value [{ii}]");
                Assert.That(actual, Is.EqualTo(expected[ii]).Within(0.001), $"value [{ii}]");
            }
        }

        private static NodeId GetStatusAggregateId(string name)
        {
            return name switch
            {
                "DurationGood" => ObjectIds.AggregateFunction_DurationGood,
                "DurationBad" => ObjectIds.AggregateFunction_DurationBad,
                "PercentGood" => ObjectIds.AggregateFunction_PercentGood,
                "PercentBad" => ObjectIds.AggregateFunction_PercentBad,
                _ => throw new ArgumentOutOfRangeException(nameof(name))
            };
        }

        /// <summary>
        /// Part 13 5.4.2.3 Table 50: the aggregates are valid for all DataTypes. 5.4.3.31/5.4.3.32: the status of
        /// a region is the status of the data point that starts it, so the String values are not looked at.
        /// One interval of 238 s over the whole history: 60 s Good, 10 s Uncertain, 168 s Bad.
        /// </summary>
        [TestCase("DurationGood", false, 60000.0)]
        [TestCase("DurationGood", true, 60000.0)]
        [TestCase("DurationBad", false, 168000.0)]
        [TestCase("DurationBad", true, 168000.0)]
        [TestCase("PercentGood", false, 60000.0 / 238000.0 * 100)]
        [TestCase("PercentGood", true, 60000.0 / 238000.0 * 100)]
        [TestCase("PercentBad", false, 168000.0 / 238000.0 * 100)]
        [TestCase("PercentBad", true, 168000.0 / 238000.0 * 100)]
        public void StringDataUsesStatusOnlyOverWholeHistory(string aggregateName, bool stepped, double expected)
        {
            List<DataValue> results = ComputeAll(
                GetStatusAggregateId(aggregateName),
                CreateStringHistory(),
                s_noon,
                s_noon.AddSeconds(238),
                238000,
                stepped);

            AssertValues(results, [expected]);
        }

        /// <summary>
        /// One interval per raw value. The Good value "123" is treated like the other Good values and the
        /// Uncertain value is neither Good nor Bad time (TreatUncertainAsBad = False).
        /// </summary>
        [TestCase("DurationGood", false)]
        [TestCase("DurationGood", true)]
        [TestCase("DurationBad", false)]
        [TestCase("DurationBad", true)]
        public void StringDataUsesStatusOnlyPerRawValue(string aggregateName, bool stepped)
        {
            double[] expected = aggregateName == "DurationGood"
                ? [10000, 10000, 10000, 0, 0, 0, 10000, 10000, 0, 10000]
                : [0, 0, 0, 10000, 10000, 10000, 0, 0, 0, 0];

            List<DataValue> results = ComputeAll(
                GetStatusAggregateId(aggregateName),
                CreateStringHistory(),
                s_noon.AddSeconds(10),
                s_noon.AddSeconds(110),
                10000,
                stepped);

            AssertValues(results, expected);
        }

        /// <summary>
        /// Part 13 5.4.3.36 and 5.4.2.3 Table 50: WorstQuality2 is the worst status of the raw values and of
        /// the simple start bound, for all DataTypes. The start bound of a String node is built from the
        /// statuses only: between two Good values it is Good (never Bad_TypeMismatch), and on a node with
        /// Stepped = False it is Uncertain when the value after it is Bad (Part 13 3.1.9).
        /// </summary>
        [TestCase(false, 15, StatusCodes.Good)]
        [TestCase(true, 15, StatusCodes.Good)]
        [TestCase(false, 20, StatusCodes.Good)]
        [TestCase(false, 32, StatusCodes.UncertainDataSubNormal)]
        [TestCase(true, 32, StatusCodes.Good)]
        [TestCase(false, 35, StatusCodes.Bad)]
        [TestCase(true, 35, StatusCodes.Bad)]
        public void WorstQuality2StringDataUsesStatusOnly(bool stepped, int startSeconds, uint expected)
        {
            // intervals of 5 s for the start at 32 s (no raw value inside), 10 s otherwise.
            int length = startSeconds == 32 ? 5 : 10;

            List<DataValue> results = ComputeAll(
                ObjectIds.AggregateFunction_WorstQuality2,
                CreateStringHistory(),
                s_noon.AddSeconds(startSeconds),
                s_noon.AddSeconds(startSeconds + length),
                length * 1000,
                stepped);

            Assert.That(results, Is.Not.Empty);
            Assert.That(results[0].WrappedValue.TryGetValue(out StatusCode worst), Is.True);
            Assert.That(worst.CodeBits, Is.EqualTo(expected));
            Assert.That(StatusCode.IsGood(results[0].StatusCode), Is.True);
            Assert.That(results[0].StatusCode.AggregateBits & AggregateBits.Calculated,
                Is.EqualTo(AggregateBits.Calculated));
        }

        /// <summary>
        /// Part 13 Annex A (AggregateExamples.csv), Historian1: Stepped = False, TreatUncertainAsBad = False,
        /// ProcessingInterval = 16000. The Uncertain time in the interval at 12:01:04 is neither Good nor Bad.
        /// </summary>
        [TestCase("DurationGood", new double[] { 6000, 16000, 0, 14000, 0, 10001 })]
        [TestCase("DurationBad", new double[] { 10000, 0, 8000, 2000, 0, 0 })]
        [TestCase("PercentGood", new double[] { 37.5, 100, 0, 87.5, 0, 100 })]
        [TestCase("PercentBad", new double[] { 62.5, 0, 50, 12.5, 0, 0 })]
        public void AnnexAHistorian1(string aggregateName, double[] expected)
        {
            List<DataValue> results = ComputeAll(
                GetStatusAggregateId(aggregateName),
                CreateAnnexAHistorian1(),
                s_noon,
                s_noon.AddSeconds(100),
                16000,
                false);

            AssertValues(results, expected);
        }
    }
}
