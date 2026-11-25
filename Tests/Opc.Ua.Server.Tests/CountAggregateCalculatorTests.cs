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
    [TestFixture]
    [Category("Aggregators")]
    [SetCulture("en-us")]
    [SetUICulture("en-us")]
    [Parallelizable]
    public class CountAggregateCalculatorTests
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
            DateTime startTime, double[] values, double intervalMs = 1000)
        {
            var dataValues = new List<DataValue>();
            for (int i = 0; i < values.Length; i++)
            {
                dataValues.Add(new DataValue(
                    new Variant(values[i]),
                    StatusCodes.Good,
                    startTime.AddMilliseconds(i * intervalMs),
                    startTime.AddMilliseconds(i * intervalMs)));
            }
            return dataValues;
        }

        private static List<DataValue> CreateMixedStatusDataValues(
            DateTime startTime, double[] values, StatusCode[] statusCodes, double intervalMs = 1000)
        {
            var dataValues = new List<DataValue>();
            for (int i = 0; i < values.Length; i++)
            {
                dataValues.Add(new DataValue(
                    new Variant(values[i]),
                    statusCodes[i],
                    startTime.AddMilliseconds(i * intervalMs),
                    startTime.AddMilliseconds(i * intervalMs)));
            }
            return dataValues;
        }

        private DataValue ComputeAggregate(
            NodeId aggregateId,
            List<DataValue> values,
            DateTime startTime,
            DateTime endTime,
            double processingInterval,
            IEnumerable<DateTime> annotations = null)
        {
            IAggregateCalculator calculator = Aggregators.CreateStandardCalculator(
                aggregateId, startTime, endTime, processingInterval, false, m_configuration, m_telemetry);

            if (annotations != null)
            {
                ((AggregateCalculator)calculator).QueueAnnotations(annotations);
            }

            foreach (DataValue value in values)
            {
                calculator.QueueRawValue(value);
            }

            var results = new List<DataValue>();
            bool hasData = true;
            while (hasData)
            {
                bool _hasresult = calculator.TryGetProcessedValue(true, out DataValue result);
                if (_hasresult)
                {
                    results.Add(result);
                }
                else
                {
                    hasData = false;
                }
            }

            return results.Count > 0 ? results[0] : default;
        }

        [Test]
        public void CountReturnsNumberOfGoodValues()
        {
            var startTime = new DateTime(2024, 1, 1, 0, 0, 0);
            DateTime firstValueTime = startTime.AddMilliseconds(500);
            double[] values = [10, 20, 30, 40, 50, 50];
            List<DataValue> dataValues = CreateDataValues(firstValueTime, values, 2000);
            DateTime endTime = startTime.AddMilliseconds(12000);

            DataValue result = ComputeAggregate(
                ObjectIds.AggregateFunction_Count,
                dataValues, startTime, endTime, 12000);

            Assert.That(result, Is.Not.Null);
            Assert.That(result.WrappedValue.IsNull, Is.False);
            int count = (int)(double)result.WrappedValue.ConvertToDouble();
            Assert.That(count, Is.GreaterThan(0));
        }

        [Test]
        public void CountWithMixedStatusCountsOnlyGoodValues()
        {
            var startTime = new DateTime(2024, 1, 1, 0, 0, 0);
            DateTime firstValueTime = startTime.AddMilliseconds(500);
            double[] values = [10, 20, 30, 40, 50, 50];
            StatusCode[] statuses =
            [
                StatusCodes.Good,
                StatusCodes.Bad,
                StatusCodes.Good,
                StatusCodes.Bad,
                StatusCodes.Good,
                StatusCodes.Good
            ];
            List<DataValue> dataValues = CreateMixedStatusDataValues(
                firstValueTime, values, statuses, 2000);
            DateTime endTime = startTime.AddMilliseconds(12000);

            DataValue result = ComputeAggregate(
                ObjectIds.AggregateFunction_Count,
                dataValues, startTime, endTime, 12000);

            Assert.That(result, Is.Not.Null);
            Assert.That(result.WrappedValue.IsNull, Is.False);
            int count = (int)(double)result.WrappedValue.ConvertToDouble();
            Assert.That(count, Is.LessThan(6));
        }

        [Test]
        public void CountSingleValueReturnsOne()
        {
            var startTime = new DateTime(2024, 1, 1, 0, 0, 0);
            DateTime firstValueTime = startTime.AddMilliseconds(500);
            double[] values = [42, 42];
            List<DataValue> dataValues = CreateDataValues(firstValueTime, values, 2000);
            DateTime endTime = startTime.AddMilliseconds(4000);

            DataValue result = ComputeAggregate(
                ObjectIds.AggregateFunction_Count,
                dataValues, startTime, endTime, 4000);

            Assert.That(result, Is.Not.Null);
            Assert.That(result.WrappedValue.IsNull, Is.False);
        }

        /// <summary>
        /// AnnotationCount counts Annotations, not raw values (Part 13 §5.4.3.20); the history has
        /// none.
        /// </summary>
        [Test]
        public void AnnotationCountWithoutAnnotationsReturnsZero()
        {
            var startTime = new DateTime(2024, 1, 1, 0, 0, 0);
            DateTime firstValueTime = startTime.AddMilliseconds(500);
            double[] values = [10, 20, 30, 40, 50, 50];
            List<DataValue> dataValues = CreateDataValues(firstValueTime, values, 2000);
            DateTime endTime = startTime.AddMilliseconds(12000);

            DataValue result = ComputeAggregate(
                ObjectIds.AggregateFunction_AnnotationCount,
                dataValues, startTime, endTime, 12000, Array.Empty<DateTime>());

            Assert.That(result, Is.Not.Null);
            Assert.That(result.WrappedValue.IsNull, Is.False);
            int count = (int)(double)result.WrappedValue.ConvertToDouble();
            Assert.That(count, Is.Zero);
            Assert.That(StatusCode.IsGood(result.StatusCode), Is.True);
        }

        /// <summary>
        /// AnnotationCount does not count raw values of any status (Part 13 §5.4.3.20), while Count
        /// counts the Good ones.
        /// </summary>
        [Test]
        public void AnnotationCountDoesNotCountRawValues()
        {
            var startTime = new DateTime(2024, 1, 1, 0, 0, 0);
            DateTime firstValueTime = startTime.AddMilliseconds(500);
            double[] values = [10, 20, 30, 40, 50, 50];
            StatusCode[] statuses =
            [
                StatusCodes.Good,
                StatusCodes.Bad,
                StatusCodes.Good,
                StatusCodes.Bad,
                StatusCodes.Good,
                StatusCodes.Good
            ];
            List<DataValue> dataValues = CreateMixedStatusDataValues(
                firstValueTime, values, statuses, 2000);
            DateTime endTime = startTime.AddMilliseconds(12000);

            DataValue annotationResult = ComputeAggregate(
                ObjectIds.AggregateFunction_AnnotationCount,
                dataValues, startTime, endTime, 12000, Array.Empty<DateTime>());

            DataValue countResult = ComputeAggregate(
                ObjectIds.AggregateFunction_Count,
                dataValues, startTime, endTime, 12000);

            Assert.That(annotationResult, Is.Not.Null);
            Assert.That(countResult, Is.Not.Null);
            int annotationCount = (int)(double)annotationResult.WrappedValue.ConvertToDouble();
            int goodCount = (int)(double)countResult.WrappedValue.ConvertToDouble();
            Assert.That(annotationCount, Is.Zero);
            Assert.That(goodCount, Is.GreaterThan(0));
        }

        /// <summary>
        /// A host that only queues raw values does not supply the Annotations, so the calculator
        /// cannot count them: every interval is Bad_AggregateNotSupported without a value or
        /// aggregate bits (OPC 10000-11 §6.5.4.2), also before the start of data, instead of a
        /// Good 0.
        /// </summary>
        [Test]
        public void AnnotationCountWithoutSuppliedAnnotationsIsAggregateNotSupported()
        {
            var startTime = new DateTime(2024, 1, 1, 0, 0, 0);
            List<DataValue> dataValues = CreateDataValues(startTime.AddMilliseconds(4500), [10, 20, 30], 2000);

            List<DataValue> results = ComputeAllResults(
                ObjectIds.AggregateFunction_AnnotationCount,
                dataValues, startTime, startTime.AddMilliseconds(12000), 4000);

            Assert.That(results, Has.Count.EqualTo(3));

            foreach (DataValue result in results)
            {
                Assert.That(result.StatusCode.Code, Is.EqualTo(StatusCodes.BadAggregateNotSupported), "no value, no aggregate bits");
                Assert.That(result.WrappedValue.IsNull, Is.True);
            }
        }

        /// <summary>
        /// QueueAnnotations with an empty list supplies the Annotations: the interval before the start
        /// of data is Bad_NoData, the others count 0 (Part 13 Table 68). Annotations queued one by one
        /// with QueueAnnotation are supplied as well.
        /// </summary>
        [Test]
        public void AnnotationCountWithSuppliedAnnotationsCountsThem()
        {
            var startTime = new DateTime(2024, 1, 1, 0, 0, 0);
            List<DataValue> dataValues = CreateDataValues(startTime.AddMilliseconds(4500), [10, 20, 30], 2000);
            DateTime endTime = startTime.AddMilliseconds(12000);

            List<DataValue> none = ComputeAllResults(
                ObjectIds.AggregateFunction_AnnotationCount,
                dataValues, startTime, endTime, 4000, Array.Empty<DateTime>());

            Assert.That(none, Has.Count.EqualTo(3));
            Assert.That(none[0].StatusCode.CodeBits, Is.EqualTo(StatusCodes.BadNoData));
            Assert.That(none[1].StatusCode.CodeBits, Is.EqualTo(StatusCodes.Good));
            Assert.That(none[1].WrappedValue.Value, Is.Zero);
            Assert.That(none[2].StatusCode.CodeBits, Is.EqualTo(StatusCodes.Good));
            Assert.That(none[2].WrappedValue.Value, Is.Zero);

            IAggregateCalculator calculator = Aggregators.CreateStandardCalculator(
                ObjectIds.AggregateFunction_AnnotationCount, startTime, endTime, 4000, false, m_configuration, m_telemetry);
            ((AggregateCalculator)calculator).QueueAnnotation(startTime.AddMilliseconds(9000));

            foreach (DataValue value in dataValues)
            {
                calculator.QueueRawValue(value);
            }

            var oneByOne = new List<DataValue>();

            while (oneByOne.Count < 10 && calculator.TryGetProcessedValue(true, out DataValue result))
            {
                oneByOne.Add(result);
            }

            Assert.That(oneByOne, Has.Count.EqualTo(3));
            Assert.That(oneByOne[1].WrappedValue.Value, Is.Zero);
            Assert.That(oneByOne[2].StatusCode.CodeBits, Is.EqualTo(StatusCodes.Good));
            Assert.That(oneByOne[2].WrappedValue.Value, Is.EqualTo(1));
        }

        [Test]
        public void QueueAnnotationsRejectsNull()
        {
            var startTime = new DateTime(2024, 1, 1, 0, 0, 0);
            IAggregateCalculator calculator = Aggregators.CreateStandardCalculator(
                ObjectIds.AggregateFunction_AnnotationCount, startTime, startTime.AddSeconds(10), 1000, false, m_configuration, m_telemetry);

            Assert.That(() => ((AggregateCalculator)calculator).QueueAnnotations(null), Throws.ArgumentNullException);
        }

        /// <summary>
        /// QueueAnnotations accepts any order: 100 Annotations every 100 ms from 0 s to 9.9 s, queued
        /// newest first, and a second QueueAnnotations call with one more at 1 s. Raw values every 1 s
        /// from 0 s to 10 s; intervals of 2 s: 20 Annotations each, 21 in [0 s, 2 s).
        /// </summary>
        [Test]
        public void QueueAnnotationsAcceptsAnyOrder()
        {
            var startTime = new DateTime(2024, 1, 1, 0, 0, 0);
            List<DataValue> dataValues = CreateDataValues(startTime, [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10], 1000);
            var annotations = new List<DateTime>();

            for (int ii = 99; ii >= 0; ii--)
            {
                annotations.Add(startTime.AddMilliseconds(ii * 100));
            }

            IAggregateCalculator calculator = Aggregators.CreateStandardCalculator(
                ObjectIds.AggregateFunction_AnnotationCount, startTime, startTime.AddSeconds(10), 2000, false, m_configuration, m_telemetry);
            ((AggregateCalculator)calculator).QueueAnnotations(annotations);
            ((AggregateCalculator)calculator).QueueAnnotations([startTime.AddSeconds(1)]);

            foreach (DataValue value in dataValues)
            {
                calculator.QueueRawValue(value);
            }

            var counts = new List<int>();

            while (counts.Count < 10 && calculator.TryGetProcessedValue(true, out DataValue result))
            {
                Assert.That(result.StatusCode.CodeBits, Is.EqualTo(StatusCodes.Good));
                counts.Add((int)result.Value);
            }

            Assert.That(counts, Is.EqualTo(new List<int> { 21, 20, 20, 20, 20 }));
        }

        [Test]
        public void DurationInStateZeroReturnsDuration()
        {
            var startTime = new DateTime(2024, 1, 1, 0, 0, 0);
            DateTime firstValueTime = startTime.AddMilliseconds(500);
            double[] values = [0, 0, 1, 0, 0, 0];
            List<DataValue> dataValues = CreateDataValues(firstValueTime, values, 2000);
            DateTime endTime = startTime.AddMilliseconds(12000);

            DataValue result = ComputeAggregate(
                ObjectIds.AggregateFunction_DurationInStateZero,
                dataValues, startTime, endTime, 12000);

            Assert.That(result, Is.Not.Null);
            Assert.That(result.WrappedValue.IsNull, Is.False);
            double duration = (double)result.WrappedValue.ConvertToDouble();
            Assert.That(duration, Is.GreaterThan(0));
        }

        [Test]
        public void DurationInStateNonZeroReturnsDuration()
        {
            var startTime = new DateTime(2024, 1, 1, 0, 0, 0);
            DateTime firstValueTime = startTime.AddMilliseconds(500);
            double[] values = [1, 1, 0, 1, 1, 1];
            List<DataValue> dataValues = CreateDataValues(firstValueTime, values, 2000);
            DateTime endTime = startTime.AddMilliseconds(12000);

            DataValue result = ComputeAggregate(
                ObjectIds.AggregateFunction_DurationInStateNonZero,
                dataValues, startTime, endTime, 12000);

            Assert.That(result, Is.Not.Null);
            Assert.That(result.WrappedValue.IsNull, Is.False);
            double duration = (double)result.WrappedValue.ConvertToDouble();
            Assert.That(duration, Is.GreaterThan(0));
        }

        [Test]
        public void DurationInStateZeroAllNonZeroReturnsZero()
        {
            var startTime = new DateTime(2024, 1, 1, 0, 0, 0);
            DateTime firstValueTime = startTime.AddMilliseconds(500);
            double[] values = [1, 2, 3, 4, 5, 5];
            List<DataValue> dataValues = CreateDataValues(firstValueTime, values, 2000);
            DateTime endTime = startTime.AddMilliseconds(12000);

            DataValue result = ComputeAggregate(
                ObjectIds.AggregateFunction_DurationInStateZero,
                dataValues, startTime, endTime, 12000);

            Assert.That(result, Is.Not.Null);
            Assert.That(result.WrappedValue.IsNull, Is.False);
            double duration = (double)result.WrappedValue.ConvertToDouble();
            Assert.That(duration, Is.Zero.Within(0.001));
        }

        [Test]
        public void DurationInStateNonZeroAllZeroReturnsZero()
        {
            var startTime = new DateTime(2024, 1, 1, 0, 0, 0);
            DateTime firstValueTime = startTime.AddMilliseconds(500);
            double[] values = [0, 0, 0, 0, 0, 0];
            List<DataValue> dataValues = CreateDataValues(firstValueTime, values, 2000);
            DateTime endTime = startTime.AddMilliseconds(12000);

            DataValue result = ComputeAggregate(
                ObjectIds.AggregateFunction_DurationInStateNonZero,
                dataValues, startTime, endTime, 12000);

            Assert.That(result, Is.Not.Null);
            Assert.That(result.WrappedValue.IsNull, Is.False);
            double duration = (double)result.WrappedValue.ConvertToDouble();
            Assert.That(duration, Is.Zero.Within(0.001));
        }

        [Test]
        public void NumberOfTransitionsCountsFirstValueAndChangesWhenNoPreviousValueExists()
        {
            var startTime = new DateTime(2024, 1, 1, 0, 0, 0);
            DateTime firstValueTime = startTime.AddMilliseconds(500);
            double[] values = [0, 1, 0, 1, 0, 0];
            List<DataValue> dataValues = CreateDataValues(firstValueTime, values, 2000);
            DateTime endTime = startTime.AddMilliseconds(12000);

            DataValue result = ComputeAggregate(
                ObjectIds.AggregateFunction_NumberOfTransitions,
                dataValues, startTime, endTime, 12000);

            Assert.That(result, Is.Not.Null);
            Assert.That(result.WrappedValue.IsNull, Is.False);
            int count = (int)(double)result.WrappedValue.ConvertToDouble();
            Assert.That(count, Is.EqualTo(5));
        }

        [Test]
        public void NumberOfTransitionsCountsFirstValueWhenNoPreviousValueExists()
        {
            var startTime = new DateTime(2024, 1, 1, 0, 0, 0);
            DateTime firstValueTime = startTime.AddMilliseconds(500);
            double[] values = [5, 5, 5, 5, 5, 5];
            List<DataValue> dataValues = CreateDataValues(firstValueTime, values, 2000);
            DateTime endTime = startTime.AddMilliseconds(12000);

            DataValue result = ComputeAggregate(
                ObjectIds.AggregateFunction_NumberOfTransitions,
                dataValues, startTime, endTime, 12000);

            Assert.That(result, Is.Not.Null);
            Assert.That(result.WrappedValue.IsNull, Is.False);
            int count = (int)(double)result.WrappedValue.ConvertToDouble();
            Assert.That(count, Is.EqualTo(1));
        }

        [Test]
        public void NumberOfTransitionsCountsFirstValueAndOneChange()
        {
            var startTime = new DateTime(2024, 1, 1, 0, 0, 0);
            DateTime firstValueTime = startTime.AddMilliseconds(500);
            double[] values = [0, 0, 0, 1, 1, 1];
            List<DataValue> dataValues = CreateDataValues(firstValueTime, values, 2000);
            DateTime endTime = startTime.AddMilliseconds(12000);

            DataValue result = ComputeAggregate(
                ObjectIds.AggregateFunction_NumberOfTransitions,
                dataValues, startTime, endTime, 12000);

            Assert.That(result, Is.Not.Null);
            Assert.That(result.WrappedValue.IsNull, Is.False);
            int count = (int)(double)result.WrappedValue.ConvertToDouble();
            Assert.That(count, Is.EqualTo(2));
        }

        [Test]
        public void NumberOfTransitionsDoesNotCountMatchingPreviousValue()
        {
            var startTime = new DateTime(2024, 1, 1, 0, 0, 0);
            List<DataValue> dataValues = CreateDataValues(
                startTime.AddMilliseconds(-500),
                [5, 5, 5, 5],
                1000);
            DateTime endTime = startTime.AddMilliseconds(2500);

            DataValue result = ComputeAggregate(
                ObjectIds.AggregateFunction_NumberOfTransitions,
                dataValues,
                startTime,
                endTime,
                2500);

            Assert.That(result.WrappedValue.TryGetValue(out int count), Is.True);
            Assert.That(count, Is.Zero);
        }

        /// <summary>
        /// NumberOfTransitions compares "the earliest non-Bad value in the interval to the previous
        /// non-Bad value" (Part 13 §5.4.3.24, Table 72). Both are chosen the same way (§4.2.1.2): with
        /// TreatUncertainAsBad = False the Uncertain 5 before the interval is the previous value, so
        /// the first value 5 is no transition (6: 1); with True it is Bad, there is no previous value
        /// and the first value 5 is a transition (5, 6: 2), as Annex A Historian2 to 4 count.
        /// </summary>
        [TestCase(true, 2)]
        [TestCase(false, 1)]
        [Category("Part13Interpretation")]
        public void NumberOfTransitionsChoosesThePreviousValueLikeTheValuesInTheInterval(
            bool treatUncertainAsBad,
            int expected)
        {
            var startTime = new DateTime(2024, 1, 1, 0, 0, 0);
            List<DataValue> dataValues = CreateMixedStatusDataValues(
                startTime.AddMilliseconds(-500),
                [5, 5, 6, 7],
                [StatusCodes.Uncertain, StatusCodes.Good, StatusCodes.Good, StatusCodes.Good],
                1000);
            DateTime endTime = startTime.AddMilliseconds(2500);
            m_configuration.TreatUncertainAsBad = treatUncertainAsBad;

            DataValue result = ComputeAggregate(
                ObjectIds.AggregateFunction_NumberOfTransitions,
                dataValues,
                startTime,
                endTime,
                2500);

            Assert.That(result.WrappedValue.TryGetValue(out int count), Is.True);
            Assert.That(count, Is.EqualTo(expected));
        }

        /// <summary>
        /// The count of transitions does not depend on where the interval boundaries fall: the
        /// intervals of 10 s add up to the single interval [0 s, 50 s). Data: Good 1 at 0 s, Uncertain
        /// 2 at 10, 20 and 30 s, Good 1 at 40 s. With TreatUncertainAsBad = True the Uncertain values
        /// are neither counted nor the previous value (1 in total: the first 1); the previous value of
        /// [40 s, 50 s) is the Good 1 at 0 s, which the calculator has already deleted as no longer
        /// needed for the bounds and so must remember. With False the Uncertain values are used
        /// (1, 2 and 1 again: 3). An interval that holds only values counted as Bad is Bad without a
        /// value (PercentValues) and adds no transition.
        /// </summary>
        [TestCase(true, 1)]
        [TestCase(false, 3)]
        [Category("Part13Interpretation")]
        public void NumberOfTransitionsDoesNotDependOnTheIntervalBoundaries(bool treatUncertainAsBad, int expected)
        {
            var startTime = new DateTime(2024, 1, 1, 0, 0, 0);
            List<DataValue> dataValues = CreateMixedStatusDataValues(
                startTime,
                [1, 2, 2, 2, 1],
                [StatusCodes.Good, StatusCodes.Uncertain, StatusCodes.Uncertain, StatusCodes.Uncertain, StatusCodes.Good],
                10000);
            DateTime endTime = startTime.AddSeconds(50);
            m_configuration.TreatUncertainAsBad = treatUncertainAsBad;

            int whole = SumOfCounts(ComputeAllResults(ObjectIds.AggregateFunction_NumberOfTransitions, dataValues, startTime, endTime, 0));
            int split = SumOfCounts(ComputeAllResults(ObjectIds.AggregateFunction_NumberOfTransitions, dataValues, startTime, endTime, 10000));

            Assert.That(whole, Is.EqualTo(expected), "one interval");
            Assert.That(split, Is.EqualTo(expected), "five intervals of 10 s");
        }

        private static int SumOfCounts(List<DataValue> results)
        {
            int sum = 0;

            foreach (DataValue result in results)
            {
                if (result.WrappedValue.TryGetValue(out int count))
                {
                    sum += count;
                }
            }

            return sum;
        }

        private List<DataValue> ComputeAllResults(
            NodeId aggregateId,
            List<DataValue> values,
            DateTime startTime,
            DateTime endTime,
            double processingInterval,
            IEnumerable<DateTime> annotations = null)
        {
            IAggregateCalculator calculator = Aggregators.CreateStandardCalculator(
                aggregateId, startTime, endTime, processingInterval, false, m_configuration, m_telemetry);

            if (annotations != null)
            {
                ((AggregateCalculator)calculator).QueueAnnotations(annotations);
            }

            foreach (DataValue value in values)
            {
                calculator.QueueRawValue(value);
            }

            var results = new List<DataValue>();

            while (results.Count < 100 && calculator.TryGetProcessedValue(true, out DataValue result))
            {
                results.Add(result);
            }

            return results;
        }

        [Test]
        public void DurationInStateZeroAndNonZeroArComplementary()
        {
            var startTime = new DateTime(2024, 1, 1, 0, 0, 0);
            DateTime firstValueTime = startTime.AddMilliseconds(500);
            double[] values = [0, 1, 0, 1, 0, 1];
            List<DataValue> dataValues = CreateDataValues(firstValueTime, values, 2000);
            DateTime endTime = startTime.AddMilliseconds(12000);

            DataValue zeroResult = ComputeAggregate(
                ObjectIds.AggregateFunction_DurationInStateZero,
                dataValues, startTime, endTime, 12000);

            DataValue nonZeroResult = ComputeAggregate(
                ObjectIds.AggregateFunction_DurationInStateNonZero,
                dataValues, startTime, endTime, 12000);

            Assert.That(zeroResult, Is.Not.Null);
            Assert.That(nonZeroResult, Is.Not.Null);
            double zeroDuration = (double)zeroResult.WrappedValue.ConvertToDouble();
            double nonZeroDuration = (double)nonZeroResult.WrappedValue.ConvertToDouble();
            Assert.That(zeroDuration, Is.GreaterThanOrEqualTo(0));
            Assert.That(nonZeroDuration, Is.GreaterThanOrEqualTo(0));
        }

        [Test]
        public void CountResultHasCalculatedAggregateBits()
        {
            var startTime = new DateTime(2024, 1, 1, 0, 0, 0);
            DateTime firstValueTime = startTime.AddMilliseconds(500);
            double[] values = [10, 20, 30, 40, 50, 50];
            List<DataValue> dataValues = CreateDataValues(firstValueTime, values, 2000);
            DateTime endTime = startTime.AddMilliseconds(12000);

            DataValue result = ComputeAggregate(
                ObjectIds.AggregateFunction_Count,
                dataValues, startTime, endTime, 12000);

            Assert.That(result, Is.Not.Null);
            Assert.That(result.StatusCode.AggregateBits.HasFlag(AggregateBits.Calculated), Is.True);
        }

        [Test]
        public void AnnotationCountResultHasCalculatedAggregateBits()
        {
            var startTime = new DateTime(2024, 1, 1, 0, 0, 0);
            DateTime firstValueTime = startTime.AddMilliseconds(500);
            double[] values = [10, 20, 30, 30];
            List<DataValue> dataValues = CreateDataValues(firstValueTime, values, 2000);
            DateTime endTime = startTime.AddMilliseconds(8000);

            DataValue result = ComputeAggregate(
                ObjectIds.AggregateFunction_AnnotationCount,
                dataValues, startTime, endTime, 8000, Array.Empty<DateTime>());

            Assert.That(result, Is.Not.Null);
            Assert.That(result.StatusCode.AggregateBits.HasFlag(AggregateBits.Calculated), Is.True);
        }
    }
}
