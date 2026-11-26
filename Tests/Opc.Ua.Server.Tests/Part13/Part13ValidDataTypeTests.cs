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
using System.Globalization;
using NUnit.Framework;

namespace Opc.Ua.Server.Tests.Part13
{
    /// <summary>
    /// Part 13 §5.4.2.3, Table 50: the valid source data types of each aggregate. "Some Aggregates
    /// are intended for numeric data types - i.e. integers or real/floating point numbers. Dates,
    /// strings, arrays, etc. are not supported. Other Aggregates are intended for digital data
    /// types - i.e. Boolean or enumerations." A value the aggregate cannot use gives
    /// Bad_AggregateInvalidInputs (Table 45: "invalid data inputs, errors attempting to perform
    /// data conversions"); a variable whose DataType is not supported gives Bad_AggregateNotSupported
    /// (Table 45: "not supported by the Server for the specified Node").
    /// </summary>
    [TestFixture]
    [Category("Part13")]
    [SetCulture("en-us")]
    [SetUICulture("en-us")]
    [Parallelizable]
    public class Part13ValidDataTypeTests
    {
        private static readonly DateTime s_t0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        /// <summary>Table 50: valid data type "Numeric".</summary>
        private static readonly string[] s_numericAggregates = [
            "Interpolative", "Average", "TimeAverage", "TimeAverage2", "Total", "Total2",
            "Minimum", "Maximum", "MinimumActualTime", "MaximumActualTime", "Range",
            "Minimum2", "Maximum2", "MinimumActualTime2", "MaximumActualTime2", "Range2",
            "Delta", "DeltaBounds", "StandardDeviationSample", "VarianceSample",
            "StandardDeviationPopulation", "VariancePopulation"
        ];

        /// <summary>Table 50: valid data type "Numeric or Boolean".</summary>
        private static readonly string[] s_numericOrBooleanAggregates = [
            "DurationInStateZero", "DurationInStateNonZero", "NumberOfTransitions"
        ];

        /// <summary>Table 50: valid data type "All".</summary>
        private static readonly string[] s_allTypeAggregates = [
            "AnnotationCount", "Count", "Start", "End", "StartBound", "EndBound",
            "DurationGood", "DurationBad", "PercentGood", "PercentBad", "WorstQuality", "WorstQuality2"
        ];

        /// <summary>The non-numeric samples of each kind.</summary>
        private static readonly string[] s_nonNumericKinds = ["Boolean", "String", "NumericString", "DateTime", "DoubleArray"];

        public static IEnumerable<TestCaseData> NumericAggregatesWithNonNumericData()
        {
            foreach (string aggregateName in s_numericAggregates)
            {
                foreach (string kind in s_nonNumericKinds)
                {
                    yield return new TestCaseData(aggregateName, kind).SetName("Table50.Numeric." + aggregateName + "." + kind);
                }
            }
        }

        /// <summary>
        /// A numeric aggregate does not use Boolean, String (also a String that holds a number),
        /// DateTime or array values; every interval that holds them is Bad_AggregateInvalidInputs.
        /// </summary>
        [TestCaseSource(nameof(NumericAggregatesWithNonNumericData))]
        public void NumericAggregateRejectsNonNumericData(string aggregateName, string kind)
        {
            List<DataValue> results = Run(aggregateName, Samples(kind), 5, 25, 20000);

            Assert.That(results.Count, Is.EqualTo(1));
            Assert.That(results[0].StatusCode.CodeBits, Is.EqualTo(StatusCodes.BadAggregateInvalidInputs),
                aggregateName + " on " + kind + ": " + AggregateResultComparer.FormatStatus(results[0].StatusCode));
            Assert.That(results[0].Value, Is.Null);
        }

        /// <summary>
        /// DurationInStateZero, DurationInStateNonZero and NumberOfTransitions accept Boolean values,
        /// but not Strings.
        /// </summary>
        [Test]
        public void NumericOrBooleanAggregatesAcceptBooleanButNotString()
        {
            foreach (string aggregateName in s_numericOrBooleanAggregates)
            {
                DataValue boolean = Run(aggregateName, Samples("Boolean"), 5, 25, 20000)[0];
                Assert.That(StatusCode.IsGood(boolean.StatusCode), Is.True,
                    aggregateName + " on Boolean: " + AggregateResultComparer.FormatStatus(boolean.StatusCode));
                Assert.That(boolean.Value, Is.Not.Null, aggregateName + " on Boolean has a value");

                DataValue text = Run(aggregateName, Samples("String"), 5, 25, 20000)[0];
                Assert.That(text.StatusCode.CodeBits, Is.EqualTo(StatusCodes.BadAggregateInvalidInputs), aggregateName + " on String");
            }
        }

        /// <summary>
        /// The aggregates valid for all data types are calculated on String values.
        /// </summary>
        [Test]
        public void AllTypeAggregatesAcceptStrings()
        {
            foreach (string aggregateName in s_allTypeAggregates)
            {
                DataValue result = Run(aggregateName, Samples("String"), 5, 25, 20000)[0];
                Assert.That(StatusCode.IsGood(result.StatusCode), Is.True,
                    aggregateName + " on String: " + AggregateResultComparer.FormatStatus(result.StatusCode));
            }
        }

        /// <summary>
        /// A numeric variable with one String sample at 30 s (Double values 0, 10, 20, ... every
        /// 10 s): only the intervals that use the String are Bad_AggregateInvalidInputs. Average uses
        /// the raw values of [30 s, 40 s); TimeAverage also uses it as the end bound of
        /// [20 s, 30 s). The other intervals keep the sloped interpolation of the variable:
        /// TimeAverage of [0 s, 10 s) is 5 (stepped would give 0).
        /// </summary>
        [Test]
        public void NonNumericSampleInvalidatesOnlyTheIntervalsThatUseIt()
        {
            List<DataValue> raw = new List<DataValue>();

            for (int seconds = 0; seconds <= 70; seconds += 10)
            {
                Variant value = seconds == 30 ? new Variant("text") : new Variant((double)seconds);
                raw.Add(new DataValue(value, StatusCodes.Good, At(seconds), At(seconds)));
            }

            List<DataValue> average = Run("Average", raw, 0, 60, 10000);
            List<DataValue> timeAverage = Run("TimeAverage", raw, 0, 60, 10000);

            Assert.That(Codes(average), Is.EqualTo(new uint[] {
                StatusCodes.Good, StatusCodes.Good, StatusCodes.Good,
                StatusCodes.BadAggregateInvalidInputs, StatusCodes.Good, StatusCodes.Good }), "Average");
            Assert.That(Codes(timeAverage), Is.EqualTo(new uint[] {
                StatusCodes.Good, StatusCodes.Good, StatusCodes.BadAggregateInvalidInputs,
                StatusCodes.BadAggregateInvalidInputs, StatusCodes.Good, StatusCodes.Good }), "TimeAverage");
            Assert.That(Convert.ToDouble(timeAverage[0].Value, CultureInfo.InvariantCulture), Is.EqualTo(5).Within(1e-9),
                "sloped interpolation is kept for the numeric intervals");
        }

        /// <summary>
        /// Table 45: Bad_AggregateInvalidInputs means that the value "could not be derived due to
        /// invalid data inputs". A String sample the aggregate does not read is not an input, so the
        /// result is the one with a number in its place. Raw: Good 10@0, the sample @4, Good 20@8,
        /// Good 30@10; interval [0 s, 10 s). Delta reads only its first and last Good values
        /// (§5.4.3.27); Average, StandardDeviation and Variance only the Good values; with
        /// TreatUncertainAsBad = True no aggregate reads an Uncertain value inside the interval
        /// (§4.2.1.2).
        /// </summary>
        [TestCase("Delta", true, false)]
        [TestCase("Delta", false, false)]
        [TestCase("Average", false, false)]
        [TestCase("Average", false, true)]
        [TestCase("StandardDeviationSample", false, false)]
        [TestCase("VariancePopulation", false, true)]
        [TestCase("TimeAverage", false, true)]
        [TestCase("Total", false, true)]
        [TestCase("TimeAverage2", false, true)]
        [TestCase("Total2", false, true)]
        [TestCase("Minimum", false, true)]
        [TestCase("MaximumActualTime", false, true)]
        [TestCase("Range", false, true)]
        [TestCase("Minimum2", false, true)]
        [TestCase("Range2", false, true)]
        [TestCase("DurationInStateNonZero", false, true)]
        [TestCase("NumberOfTransitions", false, true)]
        public void ASampleTheAggregateDoesNotReadDoesNotMakeTheIntervalInvalid(string aggregateName, bool goodSample, bool treatUncertainAsBad)
        {
            DataValue withText = RunWithSample(aggregateName, new Variant("text"), goodSample, treatUncertainAsBad);
            DataValue withNumber = RunWithSample(aggregateName, new Variant(99.0), goodSample, treatUncertainAsBad);
            string because = aggregateName + (goodSample ? ", Good" : ", Uncertain") + " sample, TreatUncertainAsBad = " + treatUncertainAsBad;

            Assert.That(withNumber.StatusCode.CodeBits, Is.Not.EqualTo(StatusCodes.BadAggregateInvalidInputs), because);
            Assert.That(AggregateResultComparer.FormatStatus(withText.StatusCode),
                Is.EqualTo(AggregateResultComparer.FormatStatus(withNumber.StatusCode)), because);
            Assert.That(withText.Value, Is.EqualTo(withNumber.Value), because);
        }

        /// <summary>
        /// A String sample the aggregate reads still makes the interval Bad_AggregateInvalidInputs: a
        /// Good one for every numeric aggregate, and with TreatUncertainAsBad = False an Uncertain one
        /// for the aggregates that use Uncertain values (Minimum compares it with the result, Mantis
        /// 11427; TimeAverage2 and NumberOfTransitions include it).
        /// </summary>
        [TestCase("Average", true, false)]
        [TestCase("StandardDeviationSample", true, true)]
        [TestCase("TimeAverage", true, true)]
        [TestCase("Minimum", false, false)]
        [TestCase("TimeAverage2", false, false)]
        [TestCase("NumberOfTransitions", false, false)]
        public void ASampleTheAggregateReadsMakesTheIntervalInvalid(string aggregateName, bool goodSample, bool treatUncertainAsBad)
        {
            DataValue result = RunWithSample(aggregateName, new Variant("text"), goodSample, treatUncertainAsBad);

            Assert.That(result.StatusCode.CodeBits, Is.EqualTo(StatusCodes.BadAggregateInvalidInputs),
                aggregateName + ": " + AggregateResultComparer.FormatStatus(result.StatusCode));
            Assert.That(result.Value, Is.Null);
        }

        /// <summary>
        /// Delta reads its first and last Good values (§5.4.3.27): a String there makes the interval
        /// Bad_AggregateInvalidInputs.
        /// </summary>
        [TestCase(0)]
        [TestCase(8)]
        public void DeltaWithAStringAsItsFirstOrLastGoodValueIsInvalid(int stringSeconds)
        {
            List<DataValue> raw = new List<DataValue>();

            foreach (int seconds in new[] { 0, 4, 8, 10 })
            {
                Variant value = seconds == stringSeconds ? new Variant("text") : new Variant((double)seconds);
                raw.Add(new DataValue(value, StatusCodes.Good, At(seconds), At(seconds)));
            }

            DataValue result = Run("Delta", raw, 0, 10, 10000)[0];

            Assert.That(result.StatusCode.CodeBits, Is.EqualTo(StatusCodes.BadAggregateInvalidInputs));
        }

        /// <summary>
        /// NumberOfTransitions compares the first value in the interval with the previous value
        /// (Table 72), so a Good String before the interval is read: Bad_AggregateInvalidInputs. With
        /// TreatUncertainAsBad = True an Uncertain String is not the previous value (§4.2.1.2): the
        /// previous value is 0 at -4 s, and 1 and 2 in the interval are two transitions.
        /// </summary>
        [Test]
        [Category("Part13Interpretation")]
        public void NumberOfTransitionsReadsItsPreviousValue()
        {
            DataValue read = RunOne("NumberOfTransitions", false, false,
                Sample(-5, new Variant("x"), StatusCodes.Good), Sample(2, 1), Sample(6, 2), Sample(12, 3));
            Assert.That(read.StatusCode.CodeBits, Is.EqualTo(StatusCodes.BadAggregateInvalidInputs), "the Good String is the previous value");
            Assert.That(read.Value, Is.Null);

            DataValue notRead = RunOne("NumberOfTransitions", false, true,
                Sample(-5, new Variant("x"), StatusCodes.UncertainDataSubNormal), Sample(-4, 0), Sample(2, 1), Sample(6, 2), Sample(12, 3));
            Assert.That(notRead.StatusCode.CodeBits, Is.EqualTo(StatusCodes.Good), "the Uncertain String is not read");
            Assert.That(Convert.ToInt32(notRead.Value, CultureInfo.InvariantCulture), Is.EqualTo(2), "0 before the interval, then 1 and 2");
        }

        /// <summary>
        /// These aggregates use Simple Bounding Values (§3.1.9): the start bound at 0 s is the String
        /// at -5 s (stepped) or the line from it to 1 at 2 s (sloped), so the interval reads the
        /// String, although every value in the interval is numeric.
        /// </summary>
        [TestCase("Minimum2", false)]
        [TestCase("Minimum2", true)]
        [TestCase("Maximum2", false)]
        [TestCase("Maximum2", true)]
        [TestCase("Range2", false)]
        [TestCase("Range2", true)]
        [TestCase("TimeAverage2", false)]
        [TestCase("TimeAverage2", true)]
        [TestCase("DurationInStateNonZero", false)]
        [TestCase("DurationInStateNonZero", true)]
        [TestCase("DeltaBounds", false)]
        [TestCase("DeltaBounds", true)]
        public void ASimpleBoundFromAStringBeforeTheIntervalIsAnInvalidInput(string aggregateName, bool stepped)
        {
            DataValue result = RunOne(aggregateName, stepped, false,
                Sample(-5, new Variant("x"), StatusCodes.Good), Sample(2, 1), Sample(6, 2), Sample(12, 3));

            Assert.That(result.StatusCode.CodeBits, Is.EqualTo(StatusCodes.BadAggregateInvalidInputs),
                aggregateName + ": " + AggregateResultComparer.FormatStatus(result.StatusCode));
            Assert.That(result.Value, Is.Null);
        }

        /// <summary>
        /// The end bound at 10 s lies between 2 at 6 s and a String at 12 s. A sloped bound is
        /// calculated from both values (§3.1.8, §3.1.9), so TimeAverage (always sloped, §5.4.3.6) and a
        /// sloped Maximum2 read the String. A stepped Maximum2 takes the end bound from 2 at 6 s, and
        /// Interpolative uses only the bound at the start time (1 at 0 s), so neither reads it.
        /// </summary>
        [TestCase("TimeAverage", false, true)]
        [TestCase("TimeAverage", true, true)]
        [TestCase("Maximum2", false, true)]
        [TestCase("Maximum2", true, false)]
        [TestCase("Interpolative", false, false)]
        [TestCase("Interpolative", true, false)]
        public void AStringAfterTheIntervalIsReadOnlyByASlopedBound(string aggregateName, bool stepped, bool read)
        {
            DataValue result = RunOne(aggregateName, stepped, false,
                Sample(0, 1), Sample(6, 2), Sample(12, new Variant("x"), StatusCodes.Good));

            if (read)
            {
                Assert.That(result.StatusCode.CodeBits, Is.EqualTo(StatusCodes.BadAggregateInvalidInputs),
                    aggregateName + ": " + AggregateResultComparer.FormatStatus(result.StatusCode));
                Assert.That(result.Value, Is.Null);
                return;
            }

            Assert.That(result.StatusCode.CodeBits, Is.EqualTo(StatusCodes.Good),
                aggregateName + ": " + AggregateResultComparer.FormatStatus(result.StatusCode));
            Assert.That(Convert.ToDouble(result.Value, CultureInfo.InvariantCulture),
                Is.EqualTo(aggregateName == "Maximum2" ? 2 : 1), "the String is not read");
        }

        /// <summary>
        /// §5.4.2.3: "Dates, strings, arrays, etc. are not supported" by the numeric aggregates, and
        /// the Numeric or Boolean aggregates accept scalar Boolean values only. Arrays of any element
        /// type and rank and ByteString values are Bad_AggregateInvalidInputs for both; the "All"
        /// aggregates calculate them (Table 50).
        /// </summary>
        [TestCase("Int32Array")]
        [TestCase("BooleanArray")]
        [TestCase("DoubleMatrix")]
        [TestCase("ByteString")]
        public void ArraysAndByteStringsAreOnlyAcceptedByTheAllAggregates(string kind)
        {
            Variant sample = ArrayOrByteStringSample(kind);
            DataValue[] raw = {
                Sample(0, sample, StatusCodes.Good),
                Sample(4, sample, StatusCodes.Good),
                Sample(8, sample, StatusCodes.Good),
                Sample(12, sample, StatusCodes.Good)
            };

            foreach (string aggregateName in new[] { "Average", "Maximum", "DurationInStateNonZero", "NumberOfTransitions" })
            {
                DataValue result = RunOne(aggregateName, false, false, raw);
                Assert.That(result.StatusCode.CodeBits, Is.EqualTo(StatusCodes.BadAggregateInvalidInputs), aggregateName + " on " + kind);
                Assert.That(result.Value, Is.Null, aggregateName + " on " + kind);
            }

            foreach (string aggregateName in new[] { "Count", "Start", "WorstQuality" })
            {
                DataValue result = RunOne(aggregateName, false, false, raw);
                Assert.That(StatusCode.IsGood(result.StatusCode), Is.True,
                    aggregateName + " on " + kind + ": " + AggregateResultComparer.FormatStatus(result.StatusCode));
            }
        }

        /// <summary>
        /// An interval before the data reads no value: its bounds have no value before them, so they
        /// are Bad_NoData (§3.1.8, §3.1.9), and the value after a bound is not read. The interval is
        /// Bad_NoData ("Before Start of Data") for every aggregate, also on a String or Boolean variable
        /// whose values would be invalid inputs, sloped or stepped. Raw: the values at 20, 25 and 30 s;
        /// interval [0 s, 10 s).
        /// </summary>
        [TestCase("String")]
        [TestCase("Boolean")]
        public void AnIntervalBeforeTheDataIsBadNoDataWhateverTheDataType(string kind)
        {
            DataValue[] raw = {
                Sample(20, KindSample(kind, 20), StatusCodes.Good),
                Sample(25, KindSample(kind, 25), StatusCodes.Good),
                Sample(30, KindSample(kind, 30), StatusCodes.Good)
            };

            foreach (string aggregateName in new[] { "Interpolative", "TimeAverage", "Total", "TimeAverage2", "Minimum2", "DeltaBounds", "Average" })
            {
                foreach (bool stepped in new[] { false, true })
                {
                    DataValue result = RunOne(aggregateName, stepped, false, raw);
                    Assert.That(result.StatusCode.CodeBits, Is.EqualTo(StatusCodes.BadNoData),
                        aggregateName + " on " + kind + (stepped ? ", stepped: " : ", sloped: ") +
                        AggregateResultComparer.FormatStatus(result.StatusCode));
                }
            }
        }

        /// <summary>
        /// A Simple Bounding Value whose value before the timestamp is Bad is Bad_NoData (§3.1.9), so
        /// the value after the timestamp is not read either: a String after the interval does not make
        /// it Bad_AggregateInvalidInputs. Raw: Bad at -5 s, a Good String at 12 s; interval [0 s, 10 s),
        /// sloped.
        /// </summary>
        [TestCase("Minimum2")]
        [TestCase("Maximum2")]
        [TestCase("Range2")]
        [TestCase("DeltaBounds")]
        [TestCase("TimeAverage2")]
        public void ASimpleBoundAfterABadValueDoesNotReadTheValueAfterIt(string aggregateName)
        {
            DataValue result = RunOne(aggregateName, false, false,
                Sample(-5, Variant.Null, StatusCodes.Bad), Sample(12, new Variant("x"), StatusCodes.Good));

            Assert.That(result.StatusCode.CodeBits, Is.Not.EqualTo(StatusCodes.BadAggregateInvalidInputs),
                aggregateName + ": " + AggregateResultComparer.FormatStatus(result.StatusCode));
            Assert.That(StatusCode.IsBad(result.StatusCode), Is.True, aggregateName + ": no data in the interval");
        }

        /// <summary>
        /// With TreatUncertainAsBad = True an Uncertain raw value cannot form a bound (§3.1.7, §3.1.8,
        /// §3.1.9), so an Uncertain String next to a bound is not read; with False it forms the bound
        /// and makes the interval Bad_AggregateInvalidInputs. Raw: 1 at -5 s, 2 at 6 s, 3 at 14 s and
        /// the String before the start bound (-2 s) or after the end bound (12 s); interval
        /// [0 s, 10 s), sloped.
        /// </summary>
        [TestCase("Interpolative", -2)]
        [TestCase("TimeAverage", -2)]
        [TestCase("TimeAverage", 12)]
        [TestCase("Minimum2", -2)]
        [TestCase("Maximum2", 12)]
        [TestCase("DeltaBounds", -2)]
        [TestCase("DeltaBounds", 12)]
        public void AnUncertainStringNextToABoundIsReadOnlyIfItCanFormTheBound(string aggregateName, int stringSeconds)
        {
            DataValue text = Sample(stringSeconds, new Variant("x"), StatusCodes.UncertainDataSubNormal);
            DataValue[] raw = stringSeconds < 0
                ? new[] { Sample(-5, 1), text, Sample(6, 2), Sample(14, 3) }
                : new[] { Sample(-5, 1), Sample(6, 2), text, Sample(14, 3) };

            DataValue read = RunOne(aggregateName, false, false, raw);
            Assert.That(read.StatusCode.CodeBits, Is.EqualTo(StatusCodes.BadAggregateInvalidInputs),
                aggregateName + ", TreatUncertainAsBad = False: " + AggregateResultComparer.FormatStatus(read.StatusCode));

            DataValue notRead = RunOne(aggregateName, false, true, raw);
            Assert.That(notRead.StatusCode.CodeBits, Is.Not.EqualTo(StatusCodes.BadAggregateInvalidInputs),
                aggregateName + ", TreatUncertainAsBad = True: " + AggregateResultComparer.FormatStatus(notRead.StatusCode));
        }

        /// <summary>
        /// The data type check reads the values of an interval only once a value of an unsupported
        /// data type has been queued. A String queued after the first interval was calculated, as on a
        /// MonitoredItem, makes the interval that reads it Bad_AggregateInvalidInputs, and the
        /// intervals before and after it are Good. Average, intervals of 10 s from 0 s.
        /// </summary>
        [Test]
        public void AStringQueuedLaterInvalidatesOnlyTheIntervalThatReadsIt()
        {
            var configuration = new AggregateConfiguration {
                UseServerCapabilitiesDefaults = false,
                TreatUncertainAsBad = true,
                PercentDataBad = 100,
                PercentDataGood = 100
            };
            IAggregateCalculator calculator = Aggregators.CreateStandardCalculator(
                ObjectIds.AggregateFunction_Average, At(0), At(40), 10000, false, configuration, null);

            List<DataValue> first = QueueAndProcess(calculator, Sample(0, 1.0), Sample(5, 2.0), Sample(12, 3.0));
            List<DataValue> second = QueueAndProcess(calculator, Sample(15, new Variant("text"), StatusCodes.Good), Sample(22, 4.0));
            List<DataValue> third = QueueAndProcess(calculator, Sample(33, 5.0));

            Assert.That(first.Count, Is.EqualTo(1), "[0 s, 10 s)");
            Assert.That(first[0].StatusCode.CodeBits, Is.EqualTo(StatusCodes.Good), "[0 s, 10 s)");
            Assert.That(Convert.ToDouble(first[0].Value, CultureInfo.InvariantCulture), Is.EqualTo(1.5).Within(1e-9), "(1 + 2) / 2");
            Assert.That(second.Count, Is.EqualTo(1), "[10 s, 20 s)");
            Assert.That(second[0].StatusCode.CodeBits, Is.EqualTo(StatusCodes.BadAggregateInvalidInputs), "[10 s, 20 s) reads the String");
            Assert.That(third.Count, Is.EqualTo(1), "[20 s, 30 s)");
            Assert.That(third[0].StatusCode.CodeBits, Is.EqualTo(StatusCodes.Good), "[20 s, 30 s)");
            Assert.That(Convert.ToDouble(third[0].Value, CultureInfo.InvariantCulture), Is.EqualTo(4).Within(1e-9), "the value at 22 s");
        }

        /// <summary>
        /// A Bad value is not used, so its data type does not matter: a Bad String sample in a numeric
        /// variable is treated like any other Bad value.
        /// </summary>
        [Test]
        public void BadNonNumericSampleIsIgnored()
        {
            List<DataValue> raw = new List<DataValue> {
                new DataValue(new Variant(10.0), StatusCodes.Good, At(0), At(0)),
                new DataValue(new Variant("text"), StatusCodes.Bad, At(5), At(5)),
                new DataValue(new Variant(20.0), StatusCodes.Good, At(8), At(8)),
                new DataValue(new Variant(30.0), StatusCodes.Good, At(20), At(20))
            };

            DataValue result = Run("Average", raw, 0, 10, 10000)[0];

            Assert.That(result.StatusCode.CodeBits, Is.EqualTo(StatusCodes.UncertainDataSubNormal), "one Bad value of three");
            Assert.That(Convert.ToDouble(result.Value, CultureInfo.InvariantCulture), Is.EqualTo(15).Within(1e-9), "(10 + 20) / 2");
        }

        /// <summary>
        /// The node-level check (Table 50) used for MonitoredItem filters and processed HistoryRead.
        /// </summary>
        [TestCase("Average", "Double", ValueRanks.Scalar, true)]
        [TestCase("Average", "Int32", ValueRanks.Scalar, true)]
        [TestCase("Average", "Number", ValueRanks.Scalar, true)]
        [TestCase("Average", "Duration", ValueRanks.Scalar, true)]
        [TestCase("Average", "Boolean", ValueRanks.Scalar, false)]
        [TestCase("Average", "ServerState", ValueRanks.Scalar, false)]
        [TestCase("Average", "String", ValueRanks.Scalar, false)]
        [TestCase("Average", "UtcTime", ValueRanks.Scalar, false)]
        [TestCase("Average", "BaseDataType", ValueRanks.Scalar, true)]
        [TestCase("Average", "Double", ValueRanks.OneDimension, false)]
        [TestCase("Average", "Double", ValueRanks.ScalarOrOneDimension, true)]
        [TestCase("Interpolative", "Boolean", ValueRanks.Scalar, false)]
        [TestCase("DurationInStateZero", "Boolean", ValueRanks.Scalar, true)]
        [TestCase("DurationInStateZero", "ServerState", ValueRanks.Scalar, true)]
        [TestCase("NumberOfTransitions", "String", ValueRanks.Scalar, false)]
        [TestCase("Count", "String", ValueRanks.Scalar, true)]
        [TestCase("WorstQuality2", "ByteString", ValueRanks.OneDimension, true)]
        [TestCase("Average", "DiagnosticInfo", ValueRanks.Scalar, false)]
        [TestCase("Interpolative", "DiagnosticInfo", ValueRanks.Scalar, false)]
        [TestCase("DurationInStateZero", "DiagnosticInfo", ValueRanks.Scalar, false)]
        [TestCase("NumberOfTransitions", "DiagnosticInfo", ValueRanks.Scalar, false)]
        [TestCase("Count", "DiagnosticInfo", ValueRanks.Scalar, true)]
        [TestCase("Average", "DiagnosticInfoSubtype", ValueRanks.Scalar, false)]
        public void IsSupportedForDataTypeFollowsTable50(string aggregateName, string dataType, int valueRank, bool expected)
        {
            NodeId aggregateId = Aggregators.GetIdForStandardAggregate(new QualifiedName(aggregateName));

            bool supported = AggregateManager.IsSupportedForDataType(aggregateId, DataTypeId(dataType), valueRank, TypeTree());

            Assert.That(supported, Is.EqualTo(expected), aggregateName + " for " + dataType);
        }

        /// <summary>
        /// DiagnosticInfo is not numeric, so a numeric aggregate is not supported for it, with or
        /// without a type tree. With a type tree, TypeInfo.GetBuiltInType passes over DiagnosticInfo to
        /// its supertype BaseDataType, and the check must not take that for "the values decide".
        /// </summary>
        [Test]
        public void IsSupportedForDataTypeRefusesDiagnosticInfoWithOrWithoutATypeTree()
        {
            foreach (ITypeTable typeTree in new ITypeTable[] { null, TypeTree() })
            {
                Assert.That(AggregateManager.IsSupportedForDataType(
                    ObjectIds.AggregateFunction_Average, DataTypeIds.DiagnosticInfo, ValueRanks.Scalar, typeTree),
                    Is.False, typeTree == null ? "without a type tree" : "with a type tree");
            }
        }

        /// <summary>
        /// Aggregates that are not standard aggregates are not checked.
        /// </summary>
        [Test]
        public void IsSupportedForDataTypeAcceptsOtherAggregates()
        {
            Assert.That(AggregateManager.IsSupportedForDataType(new NodeId("Custom", 2), DataTypeIds.String, ValueRanks.Scalar, TypeTree()), Is.True);
        }

        private static List<DataValue> Samples(string kind)
        {
            var raw = new List<DataValue>();

            for (int ii = 0; ii < 4; ii++)
            {
                Variant value = kind switch {
                    "Boolean" => new Variant(ii % 2 == 1),
                    "String" => new Variant(((char)('A' + ii)).ToString()),
                    "NumericString" => new Variant(((ii + 1) * 10).ToString(CultureInfo.InvariantCulture)),
                    "DateTime" => new Variant(s_t0.AddDays(ii)),
                    "DoubleArray" => new Variant(new double[] { ii, ii + 1 }),
                    _ => throw new ArgumentOutOfRangeException(nameof(kind))
                };
                raw.Add(new DataValue(value, StatusCodes.Good, At(ii * 10), At(ii * 10)));
            }

            return raw;
        }

        private static List<DataValue> Run(string aggregateName, List<DataValue> raw, double startSeconds, double endSeconds, double interval)
        {
            NodeId aggregateId = Aggregators.GetIdForStandardAggregate(new QualifiedName(aggregateName));
            var configuration = new AggregateConfiguration {
                UseServerCapabilitiesDefaults = false,
                TreatUncertainAsBad = true,
                PercentDataBad = 100,
                PercentDataGood = 100
            };

            return AggregateCalculatorRunner.Run(aggregateId, raw, At(startSeconds), At(endSeconds), interval, false, configuration);
        }

        /// <summary>
        /// Runs one interval [0 s, 10 s) over Good 10@0, the sample @4 (Good or Uncertain), Good 20@8
        /// and Good 30@10.
        /// </summary>
        private static DataValue RunWithSample(string aggregateName, Variant sample, bool goodSample, bool treatUncertainAsBad)
        {
            List<DataValue> raw = new List<DataValue> {
                new DataValue(new Variant(10.0), StatusCodes.Good, At(0), At(0)),
                new DataValue(sample, goodSample ? StatusCodes.Good : StatusCodes.UncertainDataSubNormal, At(4), At(4)),
                new DataValue(new Variant(20.0), StatusCodes.Good, At(8), At(8)),
                new DataValue(new Variant(30.0), StatusCodes.Good, At(10), At(10))
            };

            NodeId aggregateId = Aggregators.GetIdForStandardAggregate(new QualifiedName(aggregateName));
            var configuration = new AggregateConfiguration {
                UseServerCapabilitiesDefaults = false,
                TreatUncertainAsBad = treatUncertainAsBad,
                PercentDataBad = 100,
                PercentDataGood = 100
            };

            List<DataValue> results = AggregateCalculatorRunner.Run(aggregateId, raw, At(0), At(10), 10000, false, configuration);
            Assert.That(results.Count, Is.EqualTo(1));
            return results[0];
        }

        /// <summary>
        /// Queues the raw values, then returns the intervals that are complete, as a MonitoredItem does.
        /// </summary>
        private static List<DataValue> QueueAndProcess(IAggregateCalculator calculator, params DataValue[] raw)
        {
            foreach (DataValue value in raw)
            {
                Assert.That(calculator.QueueRawValue(value), Is.True);
            }

            var results = new List<DataValue>();

            for (DataValue result = calculator.GetProcessedValue(false); result != null; result = calculator.GetProcessedValue(false))
            {
                results.Add(result);
            }

            return results;
        }

        private static DataValue Sample(double seconds, double value)
        {
            return Sample(seconds, new Variant(value), StatusCodes.Good);
        }

        private static DataValue Sample(double seconds, Variant value, StatusCode status)
        {
            return new DataValue(value, status, At(seconds), At(seconds));
        }

        /// <summary>
        /// Runs one interval [0 s, 10 s) with PercentDataBad = PercentDataGood = 100.
        /// </summary>
        private static DataValue RunOne(string aggregateName, bool stepped, bool treatUncertainAsBad, params DataValue[] raw)
        {
            NodeId aggregateId = Aggregators.GetIdForStandardAggregate(new QualifiedName(aggregateName));
            var configuration = new AggregateConfiguration {
                UseServerCapabilitiesDefaults = false,
                TreatUncertainAsBad = treatUncertainAsBad,
                PercentDataBad = 100,
                PercentDataGood = 100,
                UseSlopedExtrapolation = false
            };

            List<DataValue> results = AggregateCalculatorRunner.Run(
                aggregateId, new List<DataValue>(raw), At(0), At(10), 10000, stepped, configuration);
            Assert.That(results.Count, Is.EqualTo(1), aggregateName);
            return results[0];
        }

        private static readonly int[] s_int32Array = { 1, 2 };
        private static readonly bool[] s_booleanArray = { true, false };
        private static readonly double[] s_matrixElements = { 1, 2, 3, 4 };
        private static readonly byte[] s_byteString = { 1, 2 };

        private static Variant ArrayOrByteStringSample(string kind)
        {
            switch (kind)
            {
                case "Int32Array":
                    return new Variant(s_int32Array);
                case "BooleanArray":
                    return new Variant(s_booleanArray);
                case "DoubleMatrix":
                    return new Variant(new Matrix(s_matrixElements, BuiltInType.Double, 2, 2));
                case "ByteString":
                    return new Variant(s_byteString);
                default:
                    throw new ArgumentOutOfRangeException(nameof(kind));
            }
        }

        private static Variant KindSample(string kind, int seconds)
        {
            return kind == "String"
                ? new Variant("s" + seconds.ToString(CultureInfo.InvariantCulture))
                : new Variant(seconds % 10 == 0);
        }

        private static uint[] Codes(List<DataValue> results)
        {
            var codes = new uint[results.Count];

            for (int ii = 0; ii < results.Count; ii++)
            {
                codes[ii] = results[ii].StatusCode.CodeBits;
            }

            return codes;
        }

        private static DateTime At(double seconds)
        {
            return s_t0.AddMilliseconds(seconds * 1000.0);
        }

        private static NodeId DataTypeId(string name)
        {
            return name switch {
                "Double" => DataTypeIds.Double,
                "Int32" => DataTypeIds.Int32,
                "Number" => DataTypeIds.Number,
                "Duration" => DataTypeIds.Duration,
                "Boolean" => DataTypeIds.Boolean,
                "ServerState" => DataTypeIds.ServerState,
                "String" => DataTypeIds.String,
                "UtcTime" => DataTypeIds.UtcTime,
                "BaseDataType" => DataTypeIds.BaseDataType,
                "ByteString" => DataTypeIds.ByteString,
                "DiagnosticInfo" => DataTypeIds.DiagnosticInfo,
                "DiagnosticInfoSubtype" => s_diagnosticInfoSubtype,
                _ => throw new ArgumentOutOfRangeException(nameof(name))
            };
        }

        /// <summary>
        /// A data type of another namespace derived from DiagnosticInfo.
        /// </summary>
        private static readonly NodeId s_diagnosticInfoSubtype = new(1000, 2);

        /// <summary>
        /// The standard subtypes the cases use: Duration (Double), UtcTime (DateTime) and the
        /// ServerState enumeration; DiagnosticInfo below BaseDataType, as in namespace 0, and a
        /// subtype of it.
        /// </summary>
        private static TypeTable TypeTree()
        {
            var typeTree = new TypeTable(new NamespaceTable());
            typeTree.AddSubtype(DataTypeIds.BaseDataType, NodeId.Null);
            typeTree.AddSubtype(DataTypeIds.DiagnosticInfo, DataTypeIds.BaseDataType);
            typeTree.AddSubtype(s_diagnosticInfoSubtype, DataTypeIds.DiagnosticInfo);
            typeTree.AddSubtype(DataTypeIds.Number, DataTypeIds.BaseDataType);
            typeTree.AddSubtype(DataTypeIds.Double, DataTypeIds.Number);
            typeTree.AddSubtype(DataTypeIds.Duration, DataTypeIds.Double);
            typeTree.AddSubtype(DataTypeIds.DateTime, DataTypeIds.BaseDataType);
            typeTree.AddSubtype(DataTypeIds.UtcTime, DataTypeIds.DateTime);
            typeTree.AddSubtype(DataTypeIds.Enumeration, DataTypeIds.BaseDataType);
            typeTree.AddSubtype(DataTypeIds.ServerState, DataTypeIds.Enumeration);
            return typeTree;
        }
    }
}
