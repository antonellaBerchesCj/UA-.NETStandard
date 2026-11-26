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

namespace Opc.Ua.Server
{
    /// <summary>
    /// Calculates the value of an aggregate.
    /// </summary>
    public class StartEndAggregateCalculator : AggregateCalculator
    {
        /// <summary>
        /// Initializes the aggregate calculator.
        /// </summary>
        /// <param name="aggregateId">The aggregate function to apply.</param>
        /// <param name="startTime">The start time.</param>
        /// <param name="endTime">The end time.</param>
        /// <param name="processingInterval">The processing interval.</param>
        /// <param name="stepped">Whether to use stepped interpolation.</param>
        /// <param name="configuration">The aggregate configuration.</param>
        /// <param name="telemetry">The telemetry context to use to create obvservability instruments</param>
        public StartEndAggregateCalculator(
            NodeId aggregateId,
            DateTime startTime,
            DateTime endTime,
            double processingInterval,
            bool stepped,
            AggregateConfiguration configuration,
            ITelemetryContext telemetry)
            : base(aggregateId, startTime, endTime, processingInterval, stepped, configuration, telemetry)
        {
            SetPartialBit = true;
        }

        /// <summary>
        /// Computes the value for the timeslice.
        /// </summary>
        protected override DataValue ComputeValue(TimeSlice slice)
        {
            uint? id = AggregateId.Identifier as uint?;

            if (id == null)
            {
                return base.ComputeValue(slice);
            }
            switch (id.Value)
            {
                case Objects.AggregateFunction_Start:
                    return ComputeStartEnd(slice, false);
                case Objects.AggregateFunction_End:
                    return ComputeStartEnd(slice, true);
                case Objects.AggregateFunction_Delta:
                    return ComputeDelta(slice);
                case Objects.AggregateFunction_StartBound:
                    return ComputeStartEnd2(slice, false);
                case Objects.AggregateFunction_EndBound:
                    return ComputeStartEnd2(slice, true);
                case Objects.AggregateFunction_DeltaBounds:
                    return ComputeDelta2(slice);
                default:
                    return base.ComputeValue(slice);
            }
        }

        /// <summary>
        /// Calculate the Start and End aggregates for the timeslice.
        /// </summary>
        protected DataValue ComputeStartEnd(TimeSlice slice, bool returnEnd)
        {
            // get the values in the slice.
            List<DataValue> values = GetValues(slice);

            // check for empty slice.
            if (values == null || values.Count == 0)
            {
                return GetNoDataValue(slice);
            }

            // return start value.
            if (!returnEnd)
            {
                return values[0];
            }

            return values[^1];
        }

        /// <summary>
        /// Calculates the Delta aggregate for the timeslice.
        /// </summary>
        /// <remarks>
        /// The standard calculators of this library use the OPC 10000-13 rules of this member. A
        /// class derived from them (a custom calculator) gets its 1.5.378 meaning, so custom
        /// calculators keep their results.
        /// </remarks>
        protected DataValue ComputeDelta(TimeSlice slice)
        {
            return UsesPart13Rules
                ? ComputeDeltaPart13(slice)
                : ComputeDeltaMaster378(slice);
        }

        /// <summary>
        /// The OPC 10000-13 implementation of ComputeDelta, used by the standard calculators.
        /// </summary>
        private DataValue ComputeDeltaPart13(TimeSlice slice)
        {
            // get the values in the slice.
            List<DataValue> values = GetValues(slice);

            // check for empty slice.
            if (values == null || values.Count == 0)
            {
                return GetNoDataValue(slice);
            }

            double startValue = double.NaN;
            DataValue startRaw = null;
            TypeInfo originalType = null;
            bool badDataSkipped = false;

            for (int ii = 0; ii < values.Count; ii++)
            {
                // find start value: Part 13 §5.4.3.27 uses Good raw values only, whatever
                // TreatUncertainAsBad is (Mantis 2302, 3302, 11495).
                DataValue start = values[ii];

                if (StatusCode.IsGood(start.StatusCode))
                {
                    try
                    {
                        startValue = CastToDouble(start);
                        startRaw = start;
                        originalType = start.WrappedValue.TypeInfo;
                        break;
                    }
                    catch (Exception)
                    {
                        startValue = double.NaN;
                    }
                }

                badDataSkipped = true;
            }

            double endValue = double.NaN;
            DataValue endRaw = null;

            for (int ii = values.Count - 1; ii >= 0; ii--)
            {
                // find end value.
                DataValue end = values[ii];

                if (StatusCode.IsGood(end.StatusCode))
                {
                    try
                    {
                        endValue = CastToDouble(end);
                        endRaw = end;
                        break;
                    }
                    catch (Exception)
                    {
                        endValue = double.NaN;
                    }

                    break;
                }

                badDataSkipped = true;
            }

            // check if no good data.
            if (double.IsNaN(startValue) || double.IsNaN(endValue))
            {
                return GetNoDataValue(slice);
            }

            var value = new DataValue
            {
                SourceTimestamp = GetTimestamp(slice),
                ServerTimestamp = GetTimestamp(slice)
            };

            // set status code.
            if (badDataSkipped)
            {
                value.StatusCode = StatusCodes.UncertainDataSubNormal;
            }

            value.StatusCode = value.StatusCode.SetAggregateBits(AggregateBits.Calculated);

            // calculate delta: "the difference between the earliest and latest Good raw values"
            // (§5.4.3.27), in their data type (Table 75). Integer raw values are subtracted exactly.
            decimal? exactStart = ToExactInteger(startRaw, originalType, false);
            decimal? exactEnd = ToExactInteger(endRaw, originalType, false);

            value.WrappedValue = exactStart.HasValue && exactEnd.HasValue
                ? CreateIntegerDelta(exactEnd.Value - exactStart.Value, originalType)
                : CreateDeltaValue(endValue - startValue, startValue, endValue, originalType);

            // return result.
            return value;
        }

        /// <summary>
        /// The 1.5.378 implementation of ComputeDelta, for classes derived from the standard calculators.
        /// </summary>
        private DataValue ComputeDeltaMaster378(TimeSlice slice)
        {
            // get the values in the slice.
            List<DataValue> values = GetValues(slice);

            // check for empty slice.
            if (values == null || values.Count == 0)
            {
                return GetNoDataValue(slice);
            }

            double startValue = double.NaN;
            TypeInfo originalType = null;
            bool badDataSkipped = false;

            for (int ii = 0; ii < values.Count; ii++)
            {
                // find start value.
                DataValue start = values[ii];

                if (IsGood(start))
                {
                    try
                    {
                        startValue = CastToDouble(start);
                        originalType = start.WrappedValue.TypeInfo;
                        break;
                    }
                    catch (Exception)
                    {
                        startValue = double.NaN;
                    }
                }

                badDataSkipped = true;
            }

            double endValue = double.NaN;

            for (int ii = values.Count - 1; ii >= 0; ii--)
            {
                // find end value.
                DataValue end = values[ii];

                if (IsGood(end))
                {
                    try
                    {
                        endValue = CastToDouble(end);
                        break;
                    }
                    catch (Exception)
                    {
                        endValue = double.NaN;
                    }

                    break;
                }

                badDataSkipped = true;
            }

            // check if no good data.
            if (double.IsNaN(startValue) || double.IsNaN(endValue))
            {
                return GetNoDataValue(slice);
            }

            var value = new DataValue
            {
                SourceTimestamp = GetTimestamp(slice),
                ServerTimestamp = GetTimestamp(slice)
            };

            // set status code.
            if (badDataSkipped)
            {
                value.StatusCode = StatusCodes.UncertainDataSubNormal;
            }

            value.StatusCode = value.StatusCode.SetAggregateBits(AggregateBits.Calculated);

            // calculate delta.
            double delta = endValue - startValue;

            if (originalType != null && originalType.BuiltInType != BuiltInType.Double)
            {
                object delta2 = TypeInfo.Cast(
                    delta,
                    TypeInfo.Scalars.Double,
                    originalType.BuiltInType);
                value.WrappedValue = new Variant(delta2, originalType);
            }
            else
            {
                value.WrappedValue = new Variant(delta, TypeInfo.Scalars.Double);
            }

            // return result.
            return value;
        }

        /// <summary>
        /// Calculate the Start2 and End2 aggregates for the timeslice.
        /// </summary>
        /// <remarks>
        /// The standard calculators of this library use the OPC 10000-13 rules of this member. A
        /// class derived from them (a custom calculator) gets its 1.5.378 meaning, so custom
        /// calculators keep their results.
        /// </remarks>
        protected DataValue ComputeStartEnd2(TimeSlice slice, bool returnEnd)
        {
            return UsesPart13Rules
                ? ComputeStartEnd2Part13(slice, returnEnd)
                : ComputeStartEnd2Master378(slice, returnEnd);
        }

        /// <summary>
        /// The OPC 10000-13 implementation of ComputeStartEnd2, used by the standard calculators.
        /// </summary>
        private DataValue ComputeStartEnd2Part13(TimeSlice slice, bool returnEnd)
        {
            // get the values in the slice.
            List<DataValue> values = GetValuesWithSimpleBounds(slice);

            // check for empty slice.
            if (values == null || values.Count == 0)
            {
                return GetNoDataValue(slice);
            }

            DataValue value;

            // return start bound.
            if ((!returnEnd && !TimeFlowsBackward) || (returnEnd && TimeFlowsBackward))
            {
                value = values[0];
            }
            // return end bound.
            else
            {
                value = values[^1];
            }

            // The interpolated bound is a Double. StartBound/EndBound return it in the source type
            // (Tables 76, 77), converted with TypeInfo.Cast as in 1.5.378 (Mantis 11494).
            value = ConvertToSourceType(value, slice);

            // Part 13 Tables 76/77: a Bad bound is Bad_NoData and an Uncertain bound keeps its status
            // ("Bound Uncertain: Same as bound"). TreatUncertainAsBad has already decided which raw
            // values form the bound (§3.1.7).
            if (!IsBoundCandidate(value))
            {
                value.StatusCode = StatusCodes.BadNoData;
            }

            if (returnEnd)
            {
                value.SourceTimestamp = GetTimestamp(slice);
                value.ServerTimestamp = GetTimestamp(slice);

                if (StatusCode.IsNotBad(value.StatusCode))
                {
                    value.StatusCode = value.StatusCode.SetAggregateBits(AggregateBits.Calculated);
                }
            }

            return value;
        }

        /// <summary>
        /// The 1.5.378 implementation of ComputeStartEnd2, for classes derived from the standard calculators.
        /// </summary>
        private DataValue ComputeStartEnd2Master378(TimeSlice slice, bool returnEnd)
        {
            // get the values in the slice.
            List<DataValue> values = GetValuesWithSimpleBounds(slice);

            // check for empty slice.
            if (values == null || values.Count == 0)
            {
                return GetNoDataValue(slice);
            }

            DataValue value;

            // return start bound.
            if ((!returnEnd && !TimeFlowsBackward) || (returnEnd && TimeFlowsBackward))
            {
                value = values[0];
            }
            // return end bound.
            else
            {
                value = values[^1];
            }

            if (!IsGood(value))
            {
                value.StatusCode = StatusCodes.BadNoData;
            }

            if (returnEnd)
            {
                value.SourceTimestamp = GetTimestamp(slice);
                value.ServerTimestamp = GetTimestamp(slice);

                if (StatusCode.IsNotBad(value.StatusCode))
                {
                    value.StatusCode = value.StatusCode.SetAggregateBits(AggregateBits.Calculated);
                }
            }

            return value;
        }

        /// <summary>
        /// Converts an interpolated (Double) bound to the source data type (Part 13 Table 50).
        /// </summary>
        private DataValue ConvertToSourceType(DataValue value, TimeSlice slice)
        {
            if (StatusCode.IsBad(value.StatusCode) || value.WrappedValue.TypeInfo?.BuiltInType != BuiltInType.Double)
            {
                return value; // exact match/raw/stepped
            }

            // the source type is taken from a raw value from the slice
            LinkedListNode<DataValue> raw = slice.EarlyBound ?? slice.Begin ?? slice.LateBound;

            if (raw == null)
            {
                return value;
            }

            TypeInfo sourceType = GetSourceType(slice);

            if (sourceType == null)
            {
                return value;
            }

            // non-numeric values (Boolean, String) cannot be interpolated with a sloped line.
            if (!TypeInfo.IsNumericType(sourceType.BuiltInType))
            {
                return GetNoDataValue(value.SourceTimestamp);
            }

            if (sourceType.BuiltInType == BuiltInType.Double)
            {
                return value;
            }

            object castValue = TypeInfo.Cast(CastToDouble(value), TypeInfo.Scalars.Double, sourceType.BuiltInType);

            return new DataValue(new Variant(castValue, sourceType), value.StatusCode, value.SourceTimestamp, value.ServerTimestamp);
        }


        private static TypeInfo GetSourceType(TimeSlice slice)
        {
            LinkedListNode<DataValue> node = slice.EarlyBound ?? slice.Begin ?? slice.LateBound;

            if (node?.List == null)
            {
                return null;
            }

            // first real raw value of the bounds in use, from the early bound on, not the oldest
            // value still queued (jump over the BadBoundNotFound placeholders with Value = null and
            // over Bad values). An array sample cannot be interpolated, so its type is not the type
            // of an interpolated bound; casting a scalar to it would throw out of GetProcessedValue.
            for (LinkedListNode<DataValue> ii = node; ii != null; ii = ii.Next)
            {
                DataValue dv = ii.Value;
                TypeInfo typeInfo = dv.WrappedValue.TypeInfo;

                if (dv.Value != null && StatusCode.IsNotBad(dv.StatusCode) &&
                    (typeInfo == null || typeInfo.ValueRank < 0))
                {
                    return typeInfo;
                }
            }

            return null;
        }

        /// <summary>
        /// Calculates the Delta2 aggregate for the timeslice.
        /// </summary>
        /// <remarks>
        /// The standard calculators of this library use the OPC 10000-13 rules of this member. A
        /// class derived from them (a custom calculator) gets its 1.5.378 meaning, so custom
        /// calculators keep their results.
        /// </remarks>
        protected DataValue ComputeDelta2(TimeSlice slice)
        {
            return UsesPart13Rules
                ? ComputeDelta2Part13(slice)
                : ComputeDelta2Master378(slice);
        }

        /// <summary>
        /// The OPC 10000-13 implementation of ComputeDelta2, used by the standard calculators.
        /// </summary>
        private DataValue ComputeDelta2Part13(TimeSlice slice)
        {
            // the bounds as Double values; they are converted to the source type below.
            DataValue start = GetSimpleBound(slice.StartTime, slice, useOriginalType: false);
            DataValue end = GetSimpleBound(slice.EndTime, slice, useOriginalType: false);

            // Table 78: a Bad bound gives Bad_NoData and an Uncertain bound makes the result
            // Uncertain_DataSubNormal. TreatUncertainAsBad has already decided which raw values form
            // the bounds (§3.1.7).
            if (!IsBoundCandidate(start) || !IsBoundCandidate(end))
            {
                return GetNoDataValue(slice);
            }

            // convert to double
            double startValue, endValue;
            try
            {
                startValue = CastToDouble(start);
            }
            catch (Exception)
            {
                startValue = double.NaN;
            }

            try
            {
                endValue = CastToDouble(end);
            }
            catch (Exception)
            {
                endValue = double.NaN;
            }

            // check for bad bounds.
            if (double.IsNaN(startValue) || double.IsNaN(endValue))
            {
                return GetNoDataValue(slice);
            }

            var value = new DataValue
            {
                SourceTimestamp = GetTimestamp(slice),
                ServerTimestamp = GetTimestamp(slice)
            };

            if (StatusCode.IsUncertain(start.StatusCode) ||
                StatusCode.IsUncertain(end.StatusCode))
            {
                value.StatusCode = StatusCodes.UncertainDataSubNormal;
            }

            value.StatusCode = value.StatusCode.SetAggregateBits(AggregateBits.Calculated);

            // the source data type is that of the raw values the bounds are taken from.
            TypeInfo originalType = GetSourceType(slice) ?? start.WrappedValue.TypeInfo;

            // the bounds are values of the source data type (StartBound and EndBound, Table 50): a
            // raw bound is used as it is, an interpolated one is rounded to that type. Integer
            // bounds are subtracted exactly.
            decimal? exactStart = ToExactInteger(start, originalType, true);
            decimal? exactEnd = ToExactInteger(end, originalType, true);

            if (exactStart.HasValue && exactEnd.HasValue)
            {
                value.WrappedValue = CreateIntegerDelta(exactEnd.Value - exactStart.Value, originalType);
            }
            else
            {
                double delta =
                    RoundToSourceType(endValue, originalType) -
                    RoundToSourceType(startValue, originalType);

                value.WrappedValue = CreateDeltaValue(delta, startValue, endValue, originalType);
            }

            // return result.
            return value;
        }

        /// <summary>
        /// The 1.5.378 implementation of ComputeDelta2, for classes derived from the standard calculators.
        /// </summary>
        private DataValue ComputeDelta2Master378(TimeSlice slice)
        {
            // get the values in the slice.
            List<DataValue> values = GetValuesWithSimpleBounds(slice);

            // check for empty slice.
            if (values == null || values.Count == 0)
            {
                return GetNoDataValue(slice);
            }

            DataValue start = values[0];
            DataValue end = values[^1];

            // check for bad bounds.
            if (!IsGood(start) || !IsGood(end))
            {
                return GetNoDataValue(slice);
            }

            TypeInfo originalType = default;

            // convert to doubles.
            double startValue;
            try
            {
                startValue = CastToDouble(start);
                originalType = start.WrappedValue.TypeInfo;
            }
            catch (Exception)
            {
                startValue = double.NaN;
            }

            double endValue;
            try
            {
                endValue = CastToDouble(end);
            }
            catch (Exception)
            {
                endValue = double.NaN;
            }

            // check for bad bounds.
            if (double.IsNaN(startValue) || double.IsNaN(endValue))
            {
                return GetNoDataValue(slice);
            }

            var value = new DataValue
            {
                SourceTimestamp = GetTimestamp(slice),
                ServerTimestamp = GetTimestamp(slice)
            };

            if (!IsGood(start) || !IsGood(end))
            {
                value.StatusCode = StatusCodes.UncertainDataSubNormal;
            }

            value.StatusCode = value.StatusCode.SetAggregateBits(AggregateBits.Calculated);

            // calculate delta.
            double delta = endValue - startValue;

            if (originalType != null && originalType.BuiltInType != BuiltInType.Double)
            {
                object delta2 = TypeInfo.Cast(
                    delta,
                    TypeInfo.Scalars.Double,
                    originalType.BuiltInType);
                value.WrappedValue = new Variant(delta2, originalType);
            }
            else
            {
                value.WrappedValue = new Variant(delta, TypeInfo.Scalars.Double);
            }

            // return result.
            return value;
        }

        /// <summary>
        /// Returns the Delta/DeltaBounds result of non-integer values in the data type of the raw
        /// values (Part 13 Tables 75, 78: "Same as Source"). A delta that does not fit into that
        /// type cannot be represented, which GetProcessedValue reports as Bad_AggregateInvalidInputs
        /// (Table 45): also a delta of two finite Float or Double values that overflows to
        /// infinity, which is not their difference. An infinite raw value keeps the infinite result.
        /// </summary>
        /// <exception cref="OverflowException">The delta does not fit into the data type.</exception>
        private static Variant CreateDeltaValue(double delta, double startValue, double endValue, TypeInfo originalType)
        {
            bool finiteValues = !double.IsInfinity(startValue) && !double.IsInfinity(endValue);

            if (finiteValues && double.IsInfinity(delta))
            {
                throw new OverflowException("The delta does not fit into the data type of the raw values.");
            }

            if (originalType != null && originalType.BuiltInType != BuiltInType.Double)
            {
                object delta2 = TypeInfo.Cast(
                    delta,
                    TypeInfo.Scalars.Double,
                    originalType.BuiltInType);

                if (finiteValues && delta2 is float single && float.IsInfinity(single))
                {
                    throw new OverflowException("The delta does not fit into the data type of the raw values.");
                }

                return new Variant(delta2, originalType);
            }

            return new Variant(delta, TypeInfo.Scalars.Double);
        }

        /// <summary>
        /// Returns the value as an exact integer if the source data type is an integer type: an
        /// integer value as it is and, if <paramref name="roundOtherValues"/> is set, another
        /// numeric value (an interpolated Double bound) rounded to the source type as
        /// <see cref="AggregateCalculator.RoundToSourceType"/> rounds it. A Double cannot hold every
        /// Int64 or UInt64 value, so integer deltas are not calculated with Doubles. Null if the
        /// source type or the value is not an integer.
        /// </summary>
        /// <exception cref="OverflowException">A rounded value does not fit into the source type.</exception>
        private static decimal? ToExactInteger(DataValue value, TypeInfo sourceType, bool roundOtherValues)
        {
            if (value == null ||
                sourceType == null ||
                sourceType.ValueRank >= 0 ||
                !IsIntegerType(sourceType.BuiltInType))
            {
                return null;
            }

            TypeInfo typeInfo = value.WrappedValue.TypeInfo;

            if (typeInfo != null && typeInfo.ValueRank < 0 && IsIntegerType(typeInfo.BuiltInType))
            {
                return Convert.ToDecimal(value.Value, CultureInfo.InvariantCulture);
            }

            if (!roundOtherValues)
            {
                return null;
            }

            object rounded = TypeInfo.Cast(CastToDouble(value), TypeInfo.Scalars.Double, sourceType.BuiltInType);
            return Convert.ToDecimal(rounded, CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Returns an exact integer delta in the integer source data type (Tables 75, 78). A delta
        /// that type cannot hold, for example a decrease of an unsigned value, throws
        /// <see cref="OverflowException"/>, which GetProcessedValue reports as
        /// Bad_AggregateInvalidInputs (Table 45).
        /// </summary>
        /// <exception cref="OverflowException">The delta does not fit into the data type.</exception>
        private static Variant CreateIntegerDelta(decimal delta, TypeInfo originalType)
        {
            object result;

            switch (originalType.BuiltInType)
            {
                case BuiltInType.SByte:
                    result = (sbyte)delta;
                    break;
                case BuiltInType.Byte:
                    result = (byte)delta;
                    break;
                case BuiltInType.Int16:
                    result = (short)delta;
                    break;
                case BuiltInType.UInt16:
                    result = (ushort)delta;
                    break;
                case BuiltInType.Int32:
                    result = (int)delta;
                    break;
                case BuiltInType.UInt32:
                    result = (uint)delta;
                    break;
                case BuiltInType.Int64:
                    result = (long)delta;
                    break;
                default:
                    result = (ulong)delta;
                    break;
            }

            return new Variant(result, originalType);
        }

        private static bool IsIntegerType(BuiltInType type)
        {
            switch (type)
            {
                case BuiltInType.SByte:
                case BuiltInType.Byte:
                case BuiltInType.Int16:
                case BuiltInType.UInt16:
                case BuiltInType.Int32:
                case BuiltInType.UInt32:
                case BuiltInType.Int64:
                case BuiltInType.UInt64:
                    return true;
                default:
                    return false;
            }
        }
    }
}
