/* ========================================================================
 * OPC UA Part 13 (OPC 10000-13 v1.05.07) aggregate conformance tests.
 *
 * Classes derived from the standard calculators keep the 1.5.378 meaning of the protected members
 * they build on: the standard calculators use the OPC 10000-13 rules through private members.
 * ======================================================================*/

using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace Opc.Ua.Server.Tests.Part13
{
    /// <summary>
    /// A class derived from AggregateCalculator or from a standard calculator (a custom calculator)
    /// gets the 1.5.378 meaning of the protected members of AggregateCalculator and of the standard
    /// calculators, and of the checks that OPC 10000-13 added to GetProcessedValue, so a custom
    /// calculator does not change its results silently. The standard calculators of the library use
    /// the OPC 10000-13 rules.
    /// </summary>
    [TestFixture]
    [Category("Part13")]
    [SetCulture("en-us")]
    [SetUICulture("en-us")]
    [Parallelizable]
    public class Part13DerivedCalculatorTests
    {
        private static readonly DateTime s_t0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        /// <summary>
        /// A custom calculator that returns the protected simple bound at the interval start.
        /// </summary>
        private sealed class SimpleBoundCalculator : AggregateCalculator
        {
            public SimpleBoundCalculator(DateTime startTime, DateTime endTime, AggregateConfiguration configuration)
                : base(new NodeId(1000, 2), startTime, endTime, 10000, false, configuration, null)
            {
            }

            public bool SteppedValue => Stepped;

            protected override DataValue ComputeValue(TimeSlice slice)
            {
                return GetSimpleBound(slice.StartTime, slice);
            }
        }

        /// <summary>
        /// A custom calculator that derives from a standard calculator without changing it.
        /// </summary>
        private sealed class DerivedCountCalculator : CountAggregateCalculator
        {
            public DerivedCountCalculator(NodeId aggregateId, DateTime startTime, DateTime endTime, AggregateConfiguration configuration)
                : base(aggregateId, startTime, endTime, 10000, false, configuration, null)
            {
            }
        }

        /// <summary>
        /// A custom calculator that derives from a standard calculator without changing it.
        /// </summary>
        private sealed class DerivedAverageCalculator : AverageAggregateCalculator
        {
            public DerivedAverageCalculator(NodeId aggregateId, DateTime startTime, DateTime endTime, AggregateConfiguration configuration)
                : base(aggregateId, startTime, endTime, 10000, false, configuration, null)
            {
            }
        }

        /// <summary>
        /// Bounds: 1.5.378 applied TreatUncertainAsBad to them, so the protected GetSimpleBound of a
        /// custom calculator is Bad_NoData next to an Uncertain value with TreatUncertainAsBad = True.
        /// The standard StartBound uses the Uncertain value (Mantis 11462; Part 13 §3.1.9): sloped
        /// 20 @5 s to 30 @15 s gives 25 at 10 s, Uncertain_DataSubNormal.
        /// </summary>
        [Test]
        public void DerivedCalculatorKeepsThe1_5_378SimpleBound()
        {
            List<DataValue> raw = new List<DataValue> {
                Raw(0, 10.0, StatusCodes.Good),
                Raw(5, 20.0, StatusCodes.UncertainLastUsableValue),
                Raw(15, 30.0, StatusCodes.Good)
            };

            DataValue derived = Run(new SimpleBoundCalculator(At(10), At(20), Config(true)), raw)[0];
            Assert.That(derived.StatusCode.CodeBits, Is.EqualTo(StatusCodes.BadNoData), "custom calculator (1.5.378)");

            DataValue standard = RunStandard(ObjectIds.AggregateFunction_StartBound, raw, At(10), At(20), Config(true))[0];
            Assert.That(standard.StatusCode.CodeBits, Is.EqualTo(StatusCodes.UncertainDataSubNormal), "standard StartBound (Part 13)");
            Assert.That(Convert.ToDouble(standard.Value), Is.EqualTo(25.0).Within(1e-9), "standard StartBound (Part 13)");
        }

        /// <summary>
        /// Stepped: a custom calculator gets the configured value (1.5.378); only the standard
        /// calculators treat a series with non-numeric values as stepped.
        /// </summary>
        [Test]
        public void DerivedCalculatorKeepsTheConfiguredStepped()
        {
            var calculator = new SimpleBoundCalculator(At(0), At(20), Config(false));
            calculator.QueueRawValue(new DataValue(new Variant("text"), StatusCodes.Good, At(1), At(1)));

            Assert.That(calculator.SteppedValue, Is.False);
        }

        /// <summary>
        /// AnnotationCount: 1.5.378 counted the raw values, so a custom calculator derived from
        /// CountAggregateCalculator still counts 3. The standard calculator counts the Annotations
        /// (Part 13 §5.4.3.20): none were supplied, so 0.
        /// </summary>
        [Test]
        public void DerivedCalculatorKeepsThe1_5_378AnnotationCount()
        {
            List<DataValue> raw = new List<DataValue> {
                Raw(0, 1.0, StatusCodes.Good),
                Raw(3, 2.0, StatusCodes.Good),
                Raw(6, 3.0, StatusCodes.Good),
                Raw(12, 4.0, StatusCodes.Good)
            };

            DataValue derived = Run(new DerivedCountCalculator(ObjectIds.AggregateFunction_AnnotationCount, At(0), At(10), Config(false)), raw)[0];
            Assert.That(derived.StatusCode.CodeBits, Is.EqualTo(StatusCodes.Good), "custom calculator (1.5.378)");
            Assert.That(Convert.ToInt32(derived.Value), Is.EqualTo(3), "custom calculator (1.5.378) counts the raw values");

            var standardCalculator = (AggregateCalculator)Aggregators.CreateStandardCalculator(
                ObjectIds.AggregateFunction_AnnotationCount, At(0), At(10), 10000, false, Config(false), null);
            standardCalculator.QueueAnnotations(Array.Empty<DateTime>());
            DataValue standard = Run(standardCalculator, raw)[0];
            Assert.That(Convert.ToInt32(standard.Value), Is.EqualTo(0), "standard AnnotationCount (Part 13)");
        }

        /// <summary>
        /// The checks OPC 10000-13 added to GetProcessedValue apply to the standard calculators only:
        /// with PercentDataGood + PercentDataBad below 100 (§4.2.1.2) the standard Average is
        /// Bad_AggregateInvalidInputs, while a custom calculator derived from it calculates the
        /// average as 1.5.378 did.
        /// </summary>
        [Test]
        public void DerivedCalculatorSkipsTheChecksAddedByPart13()
        {
            List<DataValue> raw = new List<DataValue> {
                Raw(0, 1.0, StatusCodes.Good),
                Raw(5, 3.0, StatusCodes.Good),
                Raw(12, 4.0, StatusCodes.Good)
            };
            var configuration = new AggregateConfiguration {
                UseServerCapabilitiesDefaults = false,
                PercentDataGood = 50,
                PercentDataBad = 10
            };

            DataValue derived = Run(new DerivedAverageCalculator(ObjectIds.AggregateFunction_Average, At(0), At(10), configuration), raw)[0];
            Assert.That(derived.StatusCode.CodeBits, Is.EqualTo(StatusCodes.Good), "custom calculator (1.5.378)");
            Assert.That(Convert.ToDouble(derived.Value), Is.EqualTo(2.0).Within(1e-9), "custom calculator (1.5.378)");

            DataValue standard = RunStandard(ObjectIds.AggregateFunction_Average, raw, At(0), At(10), configuration)[0];
            Assert.That(standard.StatusCode.CodeBits, Is.EqualTo(StatusCodes.BadAggregateInvalidInputs), "standard Average (Part 13)");
        }

        /// <summary>
        /// A custom calculator whose calculation throws the exception of a data conversion error.
        /// </summary>
        private sealed class ThrowingCalculator : AggregateCalculator
        {
            private readonly Exception m_exception;

            public ThrowingCalculator(Exception exception, DateTime startTime, DateTime endTime, AggregateConfiguration configuration)
                : base(new NodeId(1000, 2), startTime, endTime, 10000, false, configuration, null)
            {
                m_exception = exception;
            }

            protected override DataValue ComputeValue(TimeSlice slice)
            {
                throw m_exception;
            }
        }

        /// <summary>
        /// Part 13 Table 45: an error attempting to perform a data conversion gives
        /// Bad_AggregateInvalidInputs for the interval, also for a custom calculator; the exception is
        /// logged at Debug and does not escape GetProcessedValue.
        /// </summary>
        [TestCase("InvalidCast")]
        [TestCase("Overflow")]
        [TestCase("ServiceResult")]
        public void AConversionErrorInTheCalculationIsBadAggregateInvalidInputs(string error)
        {
            Exception exception = error == "InvalidCast" ? new InvalidCastException()
                : error == "Overflow" ? new OverflowException()
                : (Exception)new ServiceResultException(StatusCodes.BadTypeMismatch);
            List<DataValue> raw = new List<DataValue> {
                Raw(0, 1.0, StatusCodes.Good),
                Raw(12, 2.0, StatusCodes.Good)
            };

            DataValue result = Run(new ThrowingCalculator(exception, At(0), At(10), Config(false)), raw)[0];

            Assert.That(result.StatusCode.CodeBits, Is.EqualTo(StatusCodes.BadAggregateInvalidInputs), error);
            Assert.That(result.Value, Is.Null, error);
        }

        private static List<DataValue> RunStandard(
            NodeId aggregateId,
            List<DataValue> raw,
            DateTime startTime,
            DateTime endTime,
            AggregateConfiguration configuration)
        {
            return Run(Aggregators.CreateStandardCalculator(aggregateId, startTime, endTime, 10000, false, configuration, null), raw);
        }

        private static List<DataValue> Run(IAggregateCalculator calculator, List<DataValue> raw)
        {
            foreach (DataValue value in raw)
            {
                DataValue copy = new DataValue(value.WrappedValue, value.StatusCode, value.SourceTimestamp, value.ServerTimestamp);
                Assert.That(calculator.QueueRawValue(copy), Is.True);
            }

            List<DataValue> results = new List<DataValue>();

            for (DataValue value = calculator.GetProcessedValue(true); value != null; value = calculator.GetProcessedValue(true))
            {
                results.Add(value);
            }

            return results;
        }

        private static DataValue Raw(double seconds, double value, uint status)
        {
            return new DataValue(new Variant(value), status, At(seconds), At(seconds));
        }

        private static DateTime At(double seconds)
        {
            return s_t0.AddMilliseconds(seconds * 1000.0);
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
    }
}
