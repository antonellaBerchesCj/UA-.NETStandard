/* ========================================================================
 * OPC UA Part 13 (OPC 10000-13 v1.05.07) aggregate conformance tests.
 *
 * Result data types and the status of intervals without usable data: Delta/DeltaBounds and
 * Range/Range2 return the data type of the raw values (Tables 50, 62, 67, 74, 78), integer
 * values are converted as OPC 10000-4 §7.7.3 describes, and TimeAverage2/Total2 tell an
 * interval whose data was omitted apart from an interval without data (§5.4.3.7, §5.4.3.9).
 * ======================================================================*/

using System;
using System.Collections.Generic;
using System.Globalization;
using NUnit.Framework;

namespace Opc.Ua.Server.Tests.Part13
{
    /// <summary>
    /// Result data types of the aggregates that return the raw data type, and TimeAverage2/Total2
    /// for intervals without usable data.
    /// </summary>
    [TestFixture]
    [Category("Part13")]
    [Category("Part13DataType")]
    [SetCulture("en-us")]
    [SetUICulture("en-us")]
    [Parallelizable]
    public class Part13DataTypeTests
    {
        private static readonly DateTime s_t0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        #region Delta and DeltaBounds (Table 50)
        /// <summary>
        /// Delta and DeltaBounds return the data type of the raw values (Table 50). Raw: start value
        /// at 0 s, end value at 5 s, 10 s and 20 s; interval [0 s, 10 s). Delta uses the first and
        /// last raw values in the interval (0 s, 5 s); DeltaBounds uses the bounds (0 s, 10 s).
        /// </summary>
        [TestCase("Delta", BuiltInType.Byte, 10.0, 20.0, 10.0)]
        [TestCase("Delta", BuiltInType.Int32, 10.0, 25.0, 15.0)]
        [TestCase("Delta", BuiltInType.Int16, 20.0, 10.0, -10.0)]
        [TestCase("Delta", BuiltInType.Double, 10.5, 5.25, -5.25)]
        [TestCase("DeltaBounds", BuiltInType.Byte, 10.0, 20.0, 10.0)]
        [TestCase("DeltaBounds", BuiltInType.Int32, 10.0, 25.0, 15.0)]
        public void DeltaKeepsTheRawDataType(
            string aggregateName,
            BuiltInType sourceType,
            double startValue,
            double endValue,
            double expectedValue)
        {
            List<DataValue> raw = new List<DataValue> {
                Typed(0, sourceType, startValue),
                Typed(5, sourceType, endValue),
                Typed(10, sourceType, endValue),
                Typed(20, sourceType, endValue)
            };

            DataValue result = RunSingle(aggregateName, raw, 0, 10, false, Config(false));

            AssertType(result, sourceType, aggregateName);
            AssertValue(result, expectedValue, aggregateName);
        }

        /// <summary>
        /// A delta that does not fit into the data type of the raw values (a decrease of an unsigned
        /// value, or an overflow) cannot be converted to the result data type (Table 50), which is
        /// Bad_AggregateInvalidInputs (Table 45: errors attempting to perform data conversions).
        /// Interpretation: Part 13 conflicts here. Tables 75 and 78 give Delta and DeltaBounds "Same as
        /// Source", while §5.4.3.27 says that Delta "is negative if the latest value is less than the
        /// earliest value"; for an unsigned source both cannot hold. The calculators keep the source
        /// type. 1.5.378 threw an exception, and upstream master widens the result to the next signed
        /// type instead. No Mantis issue answers this yet.
        /// </summary>
        [TestCase("Delta", BuiltInType.Byte, 20.0, 10.0)]
        [TestCase("Delta", BuiltInType.SByte, -100.0, 100.0)]
        [TestCase("Delta", BuiltInType.UInt16, 20.0, 10.0)]
        [TestCase("Delta", BuiltInType.UInt32, 10.0, 5.0)]
        [TestCase("Delta", BuiltInType.Int32, -2000000000.0, 2000000000.0)]
        [TestCase("Delta", BuiltInType.UInt64, 10.0, 5.0)]
        [TestCase("DeltaBounds", BuiltInType.Byte, 20.0, 10.0)]
        [TestCase("DeltaBounds", BuiltInType.UInt16, 20.0, 10.0)]
        [TestCase("DeltaBounds", BuiltInType.UInt32, 10.0, 5.0)]
        [TestCase("DeltaBounds", BuiltInType.Int32, -2000000000.0, 2000000000.0)]
        [TestCase("DeltaBounds", BuiltInType.UInt64, 10.0, 5.0)]
        [Category("Part13Interpretation")]
        public void DeltaThatDoesNotFitTheRawDataTypeIsAnInvalidInput(
            string aggregateName,
            BuiltInType sourceType,
            double startValue,
            double endValue)
        {
            List<DataValue> raw = new List<DataValue> {
                Typed(0, sourceType, startValue),
                Typed(5, sourceType, endValue),
                Typed(10, sourceType, endValue),
                Typed(20, sourceType, endValue)
            };

            DataValue result = RunSingle(aggregateName, raw, 0, 10, false, Config(false));

            Assert.That(result.StatusCode.CodeBits, Is.EqualTo(StatusCodes.BadAggregateInvalidInputs), aggregateName);
            Assert.That(result.Value, Is.Null, aggregateName);
        }

        /// <summary>
        /// Delta is "the difference between the earliest and latest Good raw values" (§5.4.3.27) and
        /// DeltaBounds "the difference between the StartBound and the EndBound" (§5.4.3.30), in the
        /// data type of the raw values (Tables 75, 78). A Double cannot hold every Int64 or UInt64
        /// value, so integer deltas are exact: 0 to Int64.MaxValue is Int64.MaxValue, which fits and is
        /// not refused, and 2^53 + 1 - 2^53 is 1, not 0. Raw: start value at 0 s, end value at 5 s,
        /// 10 s and 20 s; interval [0 s, 10 s), so the bounds of DeltaBounds are the raw values.
        /// </summary>
        [TestCase("Delta", BuiltInType.Int64, "0", "9223372036854775807", "9223372036854775807")]
        [TestCase("Delta", BuiltInType.Int64, "9007199254740992", "9007199254740993", "1")]
        [TestCase("Delta", BuiltInType.Int64, "-9223372036854775808", "-1", "9223372036854775807")]
        [TestCase("Delta", BuiltInType.UInt64, "0", "18446744073709551615", "18446744073709551615")]
        [TestCase("Delta", BuiltInType.UInt64, "9007199254740992", "9007199254740993", "1")]
        [TestCase("DeltaBounds", BuiltInType.Int64, "0", "9223372036854775807", "9223372036854775807")]
        [TestCase("DeltaBounds", BuiltInType.Int64, "9007199254740992", "9007199254740993", "1")]
        [TestCase("DeltaBounds", BuiltInType.UInt64, "0", "18446744073709551615", "18446744073709551615")]
        public void IntegerDeltaIsExact(
            string aggregateName,
            BuiltInType sourceType,
            string startText,
            string endText,
            string expectedText)
        {
            List<DataValue> raw = new List<DataValue> {
                Integer(0, sourceType, startText),
                Integer(5, sourceType, endText),
                Integer(10, sourceType, endText),
                Integer(20, sourceType, endText)
            };

            DataValue result = RunSingle(aggregateName, raw, 0, 10, false, Config(false));

            Assert.That(
                result.StatusCode.CodeBits,
                Is.EqualTo(StatusCodes.Good),
                aggregateName + ": " + AggregateResultComparer.FormatStatus(result.StatusCode));
            AssertType(result, sourceType, aggregateName);
            Assert.That(
                Convert.ToDecimal(result.Value, CultureInfo.InvariantCulture),
                Is.EqualTo(decimal.Parse(expectedText, CultureInfo.InvariantCulture)),
                aggregateName);
        }

        /// <summary>
        /// The delta of two finite Float or Double values that overflows the type is not their
        /// difference, so it is Bad_AggregateInvalidInputs (Table 45), as an integer delta that does
        /// not fit, instead of Good with an infinite value. Raw: -MaxValue at 0 s, MaxValue at 5 s,
        /// 10 s and 20 s; interval [0 s, 10 s).
        /// </summary>
        [TestCase("Delta", BuiltInType.Double)]
        [TestCase("Delta", BuiltInType.Float)]
        [TestCase("DeltaBounds", BuiltInType.Double)]
        [TestCase("DeltaBounds", BuiltInType.Float)]
        public void FloatingPointDeltaThatOverflowsIsAnInvalidInput(string aggregateName, BuiltInType sourceType)
        {
            double maximum = sourceType == BuiltInType.Float ? float.MaxValue : double.MaxValue;
            List<DataValue> raw = new List<DataValue> {
                Typed(0, sourceType, -maximum),
                Typed(5, sourceType, maximum),
                Typed(10, sourceType, maximum),
                Typed(20, sourceType, maximum)
            };

            DataValue result = RunSingle(aggregateName, raw, 0, 10, false, Config(false));

            Assert.That(
                result.StatusCode.CodeBits,
                Is.EqualTo(StatusCodes.BadAggregateInvalidInputs),
                aggregateName + ": " + AggregateResultComparer.FormatStatus(result.StatusCode));
            Assert.That(result.Value, Is.Null, aggregateName);
        }

        private static DataValue Integer(double seconds, BuiltInType type, string text)
        {
            object value = type == BuiltInType.Int64
                ? (object)long.Parse(text, CultureInfo.InvariantCulture)
                : ulong.Parse(text, CultureInfo.InvariantCulture);
            Variant variant = new Variant(value, new TypeInfo(type, ValueRanks.Scalar));
            return new DataValue(variant, StatusCodes.Good, At(seconds), At(seconds));
        }
        #endregion

        #region Range and Range2 (Double, as in 1.5.378)
        /// <summary>
        /// Range and Range2 return a Double, as in 1.5.378. Table 50 gives the raw data type; the
        /// result type is kept because changing it would break clients. Stepped raw values: minimum
        /// or maximum at 0 s, the other one at 5 s, the same value again at 20 s, so the bounds of
        /// Range2 equal the raw values. A Double also holds ranges that do not fit the raw type
        /// (SByte -100 to 100: 200).
        /// </summary>
        [TestCase("Range", BuiltInType.Int32, 10.0, 30.0, 20.0)]
        [TestCase("Range", BuiltInType.UInt16, 5.0, 60000.0, 59995.0)]
        [TestCase("Range", BuiltInType.SByte, -100.0, 100.0, 200.0)]
        [TestCase("Range2", BuiltInType.Int32, 10.0, 30.0, 20.0)]
        [TestCase("Range2", BuiltInType.UInt16, 5.0, 60000.0, 59995.0)]
        [TestCase("Range2", BuiltInType.SByte, -100.0, 100.0, 200.0)]
        public void RangeReturnsDoubleAsIn1_5_378(
            string aggregateName,
            BuiltInType sourceType,
            double firstValue,
            double secondValue,
            double expectedValue)
        {
            List<DataValue> raw = new List<DataValue> {
                Typed(0, sourceType, firstValue),
                Typed(5, sourceType, secondValue),
                Typed(20, sourceType, secondValue)
            };

            DataValue result = RunSingle(aggregateName, raw, 0, 10, true, Config(false));

            AssertType(result, BuiltInType.Double, aggregateName);
            AssertValue(result, expectedValue, aggregateName);
        }
        #endregion

        #region Integer conversion of interpolated values (Mantis 11494, 11499)
        /// <summary>
        /// Interpolative returns the raw data type (Table 50) and rounds an interpolated value of an
        /// integer variable instead of truncating it (Mantis 11494, 11499). Int32 raw 0@0 and 8@10
        /// give 4.8 at 6 s, which is 5 (truncation would give 4). A value away from .5 is used because
        /// Part 13 does not fix the rule at .5 (Mantis 11518).
        /// </summary>
        [Test]
        public void InterpolativeRoundsInsteadOfTruncating()
        {
            List<DataValue> raw = new List<DataValue> {
                Typed(0, BuiltInType.Int32, 0),
                Typed(10, BuiltInType.Int32, 8),
                Typed(20, BuiltInType.Int32, 8)
            };

            DataValue result = RunSingle("Interpolative", raw, 6, 7, false, Config(false));

            AssertType(result, BuiltInType.Int32, "Interpolative");
            AssertValue(result, 5, "4.8 rounded, not truncated");
        }
        /// <summary>
        /// Part 13 does not define how an interpolated value of an integer variable is rounded at .5
        /// (Mantis 11518, no answer; Mantis 11499: "values should be rounded (without specifying the
        /// algorithm)"), so the 1.5.378 conversion is kept: TypeInfo.Cast rounds to the nearest value
        /// and a tie to the even value. Raw 0 at 0 ms and the given value at 1024 ms give exactly half
        /// of it at 512 ms (a power-of-two range keeps the tie exact): 2.5 gives 2 (round half up: 3),
        /// 1.5 gives 2 (truncation: 1).
        /// </summary>
        [TestCase(5.0, 2.0)]
        [TestCase(-5.0, -2.0)]
        [TestCase(3.0, 2.0)]
        [TestCase(7.0, 4.0)]
        public void StartBoundKeepsTheTypeInfoCastRuleAtHalf(double valueAt1024Milliseconds, double expected)
        {
            List<DataValue> raw = new List<DataValue> {
                Typed(0, BuiltInType.Int32, 0),
                Typed(1.024, BuiltInType.Int32, valueAt1024Milliseconds),
                Typed(2.048, BuiltInType.Int32, valueAt1024Milliseconds)
            };

            // ProcessingInterval 0: one interval for the whole range [512 ms, 768 ms).
            List<DataValue> results = AggregateCalculatorRunner.Run(
                ObjectIds.AggregateFunction_StartBound, raw, At(0.512), At(0.768), 0, false, Config(false));

            Assert.That(results.Count, Is.EqualTo(1));
            AssertType(results[0], BuiltInType.Int32, "StartBound");
            AssertValue(results[0], expected, "ties to even, as in 1.5.378");
        }
       #endregion

        #region TimeAverage2 and Total2 without usable data (§5.4.3.7, §5.4.3.9)
        /// <summary>
        /// With Simple Bounding Values the non-Good data is omitted. An interval whose data is all
        /// omitted (Uncertain values with TreatUncertainAsBad = True) holds data, so the result is
        /// not Bad_NoData but the PercentTime status: Bad, Calculated, without a value.
        /// Raw: Good 1@0, Uncertain 2@10, Uncertain 3@15, Good 4@20, Good 5@30; interval [10 s, 20 s).
        /// </summary>
        [TestCase("TimeAverage2")]
        [TestCase("Total2")]
        public void OmittedUncertainDataGivesBadNotBadNoData(string aggregateName)
        {
            List<DataValue> raw = new List<DataValue> {
                Typed(0, BuiltInType.Double, 1),
                Typed(10, BuiltInType.Double, 2, StatusCodes.UncertainSubstituteValue),
                Typed(15, BuiltInType.Double, 3, StatusCodes.UncertainSubstituteValue),
                Typed(20, BuiltInType.Double, 4),
                Typed(30, BuiltInType.Double, 5)
            };

            DataValue result = RunSingle(aggregateName, raw, 10, 20, false, Config(true));

            Assert.That(
                result.StatusCode.CodeBits,
                Is.EqualTo(StatusCodes.Bad),
                aggregateName + ": " + AggregateResultComparer.FormatStatus(result.StatusCode));
            Assert.That(
                result.StatusCode.AggregateBits & AggregateBits.Calculated,
                Is.EqualTo(AggregateBits.Calculated),
                aggregateName + ": Calculated");
            Assert.That(result.Value, Is.Null, aggregateName + ": no value with a Bad status");
        }

        /// <summary>
        /// An interval that holds only Bad raw values has no usable data: Bad_NoData.
        /// Raw: Bad 2@10, Bad 3@15, Good 4@20, Good 5@30 (no data before 10 s); interval [10 s, 20 s).
        /// </summary>
        [TestCase("TimeAverage2")]
        [TestCase("Total2")]
        public void OnlyBadDataGivesBadNoData(string aggregateName)
        {
            List<DataValue> raw = new List<DataValue> {
                Typed(10, BuiltInType.Double, 2, StatusCodes.BadDataUnavailable),
                Typed(15, BuiltInType.Double, 3, StatusCodes.BadDataUnavailable),
                Typed(20, BuiltInType.Double, 4),
                Typed(30, BuiltInType.Double, 5)
            };

            DataValue result = RunSingle(aggregateName, raw, 10, 20, false, Config(false));

            Assert.That(
                result.StatusCode.CodeBits,
                Is.EqualTo(StatusCodes.BadNoData),
                aggregateName + ": " + AggregateResultComparer.FormatStatus(result.StatusCode));
        }
        #endregion

        #region Minimum2, Maximum2 and Range2 keep the raw values (Tables 63, 64, 67)
        /// <summary>
        /// Tables 63 and 64: Minimum2/Maximum2 return the source data type, and a raw minimum
        /// (maximum) is returned as it is (Raw: "If a raw value is the Minimum"); Range2 is the
        /// difference of the Maximum2 and Minimum2 values (§5.4.3.19). Only a calculated bound is
        /// converted to the source type, so a raw value near the Int64/UInt64 limit that is not the
        /// result does not make the interval Bad_AggregateInvalidInputs (Table 45). Raw: 5@0, the
        /// limit @4, 10@8, 20@10; interval [0 s, 10 s).
        /// </summary>
        [TestCase(BuiltInType.Int64)]
        [TestCase(BuiltInType.UInt64)]
        public void Minimum2AndRange2AreNotRefusedForARawValueNearTheLimit(BuiltInType type)
        {
            object limit = type == BuiltInType.Int64 ? (object)long.MaxValue : ulong.MaxValue;
            List<DataValue> raw = new List<DataValue> {
                Typed(0, type, 5),
                new DataValue(new Variant(limit), StatusCodes.Good, At(4), At(4)),
                Typed(8, type, 10),
                Typed(10, type, 20)
            };

            DataValue minimum2 = RunSingle("Minimum2", raw, 0, 10, false, Config(false));
            Assert.That(minimum2.StatusCode.CodeBits, Is.EqualTo(StatusCodes.Good), "Minimum2: " + AggregateResultComparer.FormatStatus(minimum2.StatusCode));
            AssertType(minimum2, type, "Minimum2 returns the source data type");
            AssertValue(minimum2, 5, "Minimum2: the raw value 5");

            DataValue range2 = RunSingle("Range2", raw, 0, 10, false, Config(false));
            Assert.That(range2.StatusCode.CodeBits, Is.EqualTo(StatusCodes.Good), "Range2: " + AggregateResultComparer.FormatStatus(range2.StatusCode));
            AssertType(range2, BuiltInType.Double, "Range2 returns a Double, as in 1.5.378");
            Assert.That((double)range2.Value, Is.EqualTo(Convert.ToDouble(limit, CultureInfo.InvariantCulture) - 5));
        }

        /// <summary>
        /// A raw value of another numeric type keeps its type and value, as in 1.5.378: in an Int32
        /// series with a raw Double 2.4, Minimum2 is the raw 2.4 (rounding it to the Int32 2 would
        /// change a raw value); with a raw Double 1e20, Minimum2 is the Int32 5, Maximum2 the raw
        /// Double 1e20 and Range2 1e20 - 5, instead of Bad_AggregateInvalidInputs for a value that
        /// does not fit an Int32. Raw: Int32 5@0, the Double @4, Int32 10@8, Int32 20@10.
        /// </summary>
        [Test]
        public void Minimum2AndMaximum2KeepARawValueOfAnotherNumericType()
        {
            DataValue minimum2 = RunSingle("Minimum2", MixedSeries(2.4), 0, 10, false, Config(false));
            AssertType(minimum2, BuiltInType.Double, "Minimum2: the raw Double keeps its type");
            AssertValue(minimum2, 2.4, "Minimum2: the raw value 2.4");

            minimum2 = RunSingle("Minimum2", MixedSeries(1e20), 0, 10, false, Config(false));
            AssertType(minimum2, BuiltInType.Int32, "Minimum2: the raw Int32 5");
            AssertValue(minimum2, 5, "Minimum2: the raw value 5");

            DataValue maximum2 = RunSingle("Maximum2", MixedSeries(1e20), 0, 10, false, Config(false));
            AssertType(maximum2, BuiltInType.Double, "Maximum2: the raw Double keeps its type");
            Assert.That((double)maximum2.Value, Is.EqualTo(1e20), "Maximum2: the raw value 1e20");

            DataValue range2 = RunSingle("Range2", MixedSeries(1e20), 0, 10, false, Config(false));
            Assert.That(range2.StatusCode.CodeBits, Is.EqualTo(StatusCodes.Good), "Range2: " + AggregateResultComparer.FormatStatus(range2.StatusCode));
            Assert.That((double)range2.Value, Is.EqualTo(1e20 - 5), "Range2 = Maximum2 - Minimum2");
        }

        /// <summary>
        /// Tables 58 to 61, 63 and 64: a raw minimum or maximum is returned as it is, in the raw data
        /// type ("If a raw value is the Maximum"). A Double cannot hold every Int64 or UInt64 value,
        /// so the raw value is neither converted through a Double (which refused the limit as
        /// Bad_AggregateInvalidInputs) nor compared as one (2^53 and 2^53 + 1 are different values).
        /// Raw: 5@0, the large value @4, 10@8, 20@12; interval [0 s, 10 s).
        /// </summary>
        [TestCase("Maximum", BuiltInType.UInt64, "18446744073709551615")]
        [TestCase("MaximumActualTime", BuiltInType.UInt64, "18446744073709551615")]
        [TestCase("Maximum2", BuiltInType.UInt64, "18446744073709551615")]
        [TestCase("MaximumActualTime2", BuiltInType.UInt64, "18446744073709551615")]
        [TestCase("Maximum", BuiltInType.Int64, "9223372036854775807")]
        [TestCase("Maximum2", BuiltInType.Int64, "9223372036854775807")]
        [TestCase("Maximum", BuiltInType.Int64, "9007199254740993")]
        [TestCase("Maximum2", BuiltInType.Int64, "9007199254740993")]
        public void MaximumReturnsTheRawValueAsItIs(string aggregateName, BuiltInType type, string maximumText)
        {
            List<DataValue> raw = new List<DataValue> {
                Integer(0, type, "5"),
                Integer(4, type, maximumText),
                Integer(8, type, "10"),
                Integer(12, type, "20")
            };

            DataValue result = RunSingle(aggregateName, raw, 0, 10, false, Config(false));

            Assert.That(
                result.StatusCode.CodeBits,
                Is.EqualTo(StatusCodes.Good),
                aggregateName + ": " + AggregateResultComparer.FormatStatus(result.StatusCode));
            AssertType(result, type, aggregateName);
            Assert.That(
                Convert.ToDecimal(result.Value, CultureInfo.InvariantCulture),
                Is.EqualTo(decimal.Parse(maximumText, CultureInfo.InvariantCulture)),
                aggregateName + ": the raw value");
        }

        /// <summary>
        /// Two Int64 raw values that one Double cannot tell apart are compared exactly: the maximum of
        /// 2^53 and 2^53 + 1 is 2^53 + 1, and there are no duplicate maximums (MultipleValues). Raw
        /// 2^53 @0, 2^53 + 1 @4, 2^53 @10; interval [0 s, 10 s), so the bounds of Maximum2 are raw
        /// values too.
        /// </summary>
        [TestCase("Maximum")]
        [TestCase("Maximum2")]
        public void MaximumComparesIntegerValuesExactly(string aggregateName)
        {
            List<DataValue> raw = new List<DataValue> {
                Integer(0, BuiltInType.Int64, "9007199254740992"),
                Integer(4, BuiltInType.Int64, "9007199254740993"),
                Integer(10, BuiltInType.Int64, "9007199254740992")
            };

            DataValue result = RunSingle(aggregateName, raw, 0, 10, false, Config(false));

            Assert.That(result.Value, Is.EqualTo(9007199254740993L), aggregateName);
            Assert.That(result.StatusCode.AggregateBits & AggregateBits.MultipleValues, Is.EqualTo((AggregateBits)0), aggregateName);
        }

        /// <summary>
        /// The result data type of DeltaBounds, Minimum2 and Maximum2 is that of the raw values the
        /// bounds are taken from, not of an older value still queued that is Bad or of another type.
        /// A Bad Int32 value (with a value) @0 s before a Double series 1.25 @1 s, 2.0 @9 s; interval
        /// [2 s, 8 s), which holds only the interpolated bounds 1.34375 and 1.90625.
        /// </summary>
        [TestCase("DeltaBounds", 0.5625)]
        [TestCase("Minimum2", 1.34375)]
        [TestCase("Maximum2", 1.90625)]
        public void TheSourceTypeComesFromTheBoundsInUseNotFromABadValue(string aggregateName, double expected)
        {
            List<DataValue> raw = new List<DataValue> {
                new DataValue(new Variant(5), StatusCodes.Bad, At(0), At(0)),
                Typed(1, BuiltInType.Double, 1.25),
                Typed(9, BuiltInType.Double, 2.0)
            };

            DataValue result = RunSingle(aggregateName, raw, 2, 8, false, Config(false));

            AssertType(result, BuiltInType.Double, aggregateName);
            AssertValue(result, expected, aggregateName);
        }

        /// <summary>
        /// The same with a Good String value @0 s before the Double series: StartBound and EndBound are
        /// Doubles (the series is stepped because of the String, so both are 1.25), not Bad_NoData,
        /// and DeltaBounds is a Double, not a String.
        /// </summary>
        [TestCase("StartBound", 1.25)]
        [TestCase("EndBound", 1.25)]
        [TestCase("DeltaBounds", 0.5625)]
        public void TheSourceTypeComesFromTheBoundsInUseNotFromAnOlderValueOfAnotherType(string aggregateName, double expected)
        {
            List<DataValue> raw = new List<DataValue> {
                new DataValue(new Variant("text"), StatusCodes.Good, At(0), At(0)),
                Typed(1, BuiltInType.Double, 1.25),
                Typed(9, BuiltInType.Double, 2.0)
            };

            DataValue result = RunSingle(aggregateName, raw, 2, 8, false, Config(false));

            Assert.That(
                result.StatusCode.CodeBits,
                Is.EqualTo(StatusCodes.Good),
                aggregateName + ": " + AggregateResultComparer.FormatStatus(result.StatusCode));
            AssertType(result, BuiltInType.Double, aggregateName);
            AssertValue(result, expected, aggregateName);
        }

        private static List<DataValue> MixedSeries(double value)
        {
            return new List<DataValue> {
                Typed(0, BuiltInType.Int32, 5),
                Typed(4, BuiltInType.Double, value),
                Typed(8, BuiltInType.Int32, 10),
                Typed(10, BuiltInType.Int32, 20)
            };
        }
        #endregion

        #region Helpers
        private static DateTime At(double seconds)
        {
            return s_t0.AddMilliseconds(seconds * 1000.0);
        }

        private static DataValue Typed(double seconds, BuiltInType type, double value)
        {
            return Typed(seconds, type, value, StatusCodes.Good);
        }

        private static DataValue Typed(double seconds, BuiltInType type, double value, uint status)
        {
            object typed = TypeInfo.Cast(value, TypeInfo.Scalars.Double, type);
            Variant variant = new Variant(typed, new TypeInfo(type, ValueRanks.Scalar));
            return new DataValue(variant, status, At(seconds), At(seconds));
        }

        private static AggregateConfiguration Config(bool treatUncertainAsBad)
        {
            return new AggregateConfiguration {
                UseServerCapabilitiesDefaults = false,
                TreatUncertainAsBad = treatUncertainAsBad,
                PercentDataBad = 100,
                PercentDataGood = 100,
                UseSlopedExtrapolation = false
            };
        }

        private static DataValue RunSingle(
            string aggregateName,
            List<DataValue> raw,
            double startSeconds,
            double endSeconds,
            bool stepped,
            AggregateConfiguration configuration)
        {
            NodeId aggregateId = Aggregators.GetIdForStandardAggregate(new QualifiedName(aggregateName));
            List<DataValue> results = AggregateCalculatorRunner.Run(
                aggregateId,
                raw,
                At(startSeconds),
                At(endSeconds),
                (endSeconds - startSeconds) * 1000.0,
                stepped,
                configuration);

            Assert.That(results.Count, Is.EqualTo(1), "one interval expected for " + aggregateName);
            TestContext.Out.WriteLine("{0}: {1}", aggregateName, AggregateResultComparer.FormatActual(results[0], s_t0));
            return results[0];
        }

        private static void AssertType(DataValue result, BuiltInType expected, string because)
        {
            Assert.That(result.Value, Is.Not.Null, because + ": value expected, status " +
                AggregateResultComparer.FormatStatus(result.StatusCode));
            Assert.That(result.WrappedValue.TypeInfo.BuiltInType, Is.EqualTo(expected), because + ": data type");
        }

        private static void AssertValue(DataValue result, double expected, string because)
        {
            Assert.That(Convert.ToDouble(result.Value, CultureInfo.InvariantCulture), Is.EqualTo(expected).Within(1e-9), because);
        }
        #endregion
    }
}
