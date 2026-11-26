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

namespace Opc.Ua.Server
{
    /// <summary>
    /// Calculates the value of an aggregate.
    /// </summary>
    public class StatusAggregateCalculator : AggregateCalculator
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
        public StatusAggregateCalculator(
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
                case Objects.AggregateFunction_DurationGood:
                    return ComputeDurationGoodBad(slice, false, false);
                case Objects.AggregateFunction_DurationBad:
                    return ComputeDurationGoodBad(slice, true, false);
                case Objects.AggregateFunction_PercentGood:
                    return ComputeDurationGoodBad(slice, false, true);
                case Objects.AggregateFunction_PercentBad:
                    return ComputeDurationGoodBad(slice, true, true);
                case Objects.AggregateFunction_WorstQuality:
                    return ComputeWorstQuality(slice, false);
                case Objects.AggregateFunction_WorstQuality2:
                    return ComputeWorstQuality(slice, true);
                default:
                    return base.ComputeValue(slice);
            }
        }

        /// <summary>
        /// Calculates the DurationGood and DurationBad aggregates for the timeslice.
        /// </summary>
        /// <remarks>
        /// The standard calculators of this library use the OPC 10000-13 rules of this member. A
        /// class derived from them (a custom calculator) gets its 1.5.378 meaning, so custom
        /// calculators keep their results.
        /// </remarks>
        protected DataValue ComputeDurationGoodBad(TimeSlice slice, bool isBad, bool usePercent)
        {
            return UsesPart13Rules
                ? ComputeDurationGoodBadPart13(slice, isBad, usePercent)
                : ComputeDurationGoodBadMaster378(slice, isBad, usePercent);
        }

        /// <summary>
        /// The OPC 10000-13 implementation of ComputeDurationGoodBad, used by the standard calculators.
        /// </summary>
        private DataValue ComputeDurationGoodBadPart13(TimeSlice slice, bool isBad, bool usePercent)
        {
            // get the values in the slice.
            List<DataValue> values = GetValuesWithSimpleBounds(slice);

            // check for empty slice.
            if (values == null || values.Count == 0)
            {
                return GetNoDataValue(slice);
            }

            // get the regions.
            List<SubRegion> regions = GetRegionsInValueSet(values, false, true);

            // Part 13 §5.4.3.31/32: the status of the first region is the status of the raw
            // value at or before the start of the interval (Bad if there is none), not the
            // status of the simple bound, which also depends on the value after the start.
            if (regions.Count > 0)
            {
                DataValue firstPoint;
                regions[0].StatusCode = TryGetRawValueAtOrBefore(slice.StartTime, out firstPoint)
                    ? firstPoint.StatusCode
                    : new StatusCode(StatusCodes.BadNoData);
            }

            double duration = 0;
            double total = 0;

            // Part 13 §5.4.3.31-34: a region is Good if its data point is Good and Bad if it is
            // Bad; an Uncertain region counts for neither, and TreatUncertainAsBad does not apply
            // (Mantis 11425, answer ~0025847). The data type does not matter: only the status of
            // the raw data point is used. GetRegionsInValueSet already applies TreatUncertainAsBad
            // to the region status, so the status of the raw data point is used after the first
            // region.
            for (int ii = 0; ii < regions.Count; ii++)
            {
                total += regions[ii].Duration;

                StatusCode status = ii == 0 || regions[ii].DataPoint == null
                    ? regions[ii].StatusCode
                    : regions[ii].DataPoint.StatusCode;

                if (isBad ? StatusCode.IsBad(status) : StatusCode.IsGood(status))
                {
                    duration += regions[ii].Duration;
                }
            }

            // Mantis 11499: Part 13 will say that Duration values are rounded,
            // without fixing the algorithm. DurationGood/DurationBad are rounded to whole milliseconds,
            // half to even as TypeInfo.Cast rounds; PercentGood/PercentBad use the unrounded durations.
            if (usePercent)
            {
                duration = duration / total * 100;
            }
            else
            {
                duration = Math.Round(duration, MidpointRounding.ToEven);
            }

            // set the timestamp and status.
            var value = new DataValue
            {
                WrappedValue = new Variant(duration, TypeInfo.Scalars.Double),
                SourceTimestamp = GetTimestamp(slice),
                ServerTimestamp = GetTimestamp(slice)
            };
            value.StatusCode = value.StatusCode.SetAggregateBits(AggregateBits.Calculated);

            // return result.
            return value;
        }

        /// <summary>
        /// The 1.5.378 implementation of ComputeDurationGoodBad, for classes derived from the standard calculators.
        /// </summary>
        private DataValue ComputeDurationGoodBadMaster378(TimeSlice slice, bool isBad, bool usePercent)
        {
            // get the values in the slice.
            List<DataValue> values = GetValuesWithSimpleBounds(slice);

            // check for empty slice.
            if (values == null || values.Count == 0)
            {
                return GetNoDataValue(slice);
            }

            // get the regions.
            List<SubRegion> regions = GetRegionsInValueSet(values, false, true);

            double duration = 0;
            double total = 0;

            for (int ii = 0; ii < regions.Count; ii++)
            {
                total += regions[ii].Duration;

                if (isBad)
                {
                    if (StatusCode.IsBad(regions[ii].StatusCode) ||
                        (Configuration.TreatUncertainAsBad &&
                            StatusCode.IsUncertain(regions[ii].StatusCode)))
                    {
                        duration += regions[ii].Duration;
                    }
                }
                else if (StatusCode.IsGood(regions[ii].StatusCode) ||
                    (!Configuration.TreatUncertainAsBad &&
                        StatusCode.IsUncertain(regions[ii].StatusCode)))
                {
                    duration += regions[ii].Duration;
                }
            }

            if (usePercent)
            {
                duration = duration / total * 100;
            }

            // set the timestamp and status.
            var value = new DataValue
            {
                WrappedValue = new Variant(duration, TypeInfo.Scalars.Double),
                SourceTimestamp = GetTimestamp(slice),
                ServerTimestamp = GetTimestamp(slice)
            };
            value.StatusCode = value.StatusCode.SetAggregateBits(AggregateBits.Calculated);

            // return result.
            return value;
        }

        /// <summary>
        /// Calculates the DurationGood and DurationBad aggregates for the timeslice.
        /// </summary>
        /// <remarks>
        /// The standard calculators of this library use the OPC 10000-13 rules of this member. A
        /// class derived from them (a custom calculator) gets its 1.5.378 meaning, so custom
        /// calculators keep their results.
        /// </remarks>
        protected DataValue ComputeWorstQuality(TimeSlice slice, bool includeBounds)
        {
            return UsesPart13Rules
                ? ComputeWorstQualityPart13(slice, includeBounds)
                : ComputeWorstQualityMaster378(slice, includeBounds);
        }

        /// <summary>
        /// The OPC 10000-13 implementation of ComputeWorstQuality, used by the standard calculators.
        /// </summary>
        private DataValue ComputeWorstQualityPart13(TimeSlice slice, bool includeBounds)
        {
            // get the values in the slice.
            List<DataValue> values = GetValues(slice);

            // Part 13 §5.4.3.36: WorstQuality2 includes the start bound only and ignores
            // TreatUncertainAsBad, also for the raw values its start bound is formed from. §5.4.2.2: a
            // backward interval is calculated like the forward interval covering the same time
            // range, so the start bound is always taken at the early time of the slice and the
            // values (always chronological) keep their order.
            if (includeBounds && values != null)
            {
                DateTime startTime = slice.StartTime;
                DataValue startBound = GetSimpleBound(startTime, slice, false);

                if (startBound != null &&
                    (values.Count == 0 || values[0].SourceTimestamp != startTime))
                {
                    values.Insert(0, startBound);
                }
            }

            // check for empty slice.
            if (values == null || values.Count == 0)
            {
                return GetNoDataValue(slice);
            }

            // get the regions.
            _ = GetRegionsInValueSet(values, false, true);

            StatusCode worstQuality = values[0].StatusCode.CodeBits;
            int badQualityCount = 0;
            int uncertainQualityCount = 0;
            int goodQualityCount = 0;

            for (int ii = 0; ii < values.Count; ii++)
            {
                StatusCode quality = values[ii].StatusCode;

                if (StatusCode.IsBad(quality))
                {
                    badQualityCount++;

                    if (StatusCode.IsNotBad(worstQuality))
                    {
                        worstQuality = quality.CodeBits;
                    }

                    continue;
                }

                if (StatusCode.IsUncertain(quality))
                {
                    uncertainQualityCount++;

                    if (StatusCode.IsGood(worstQuality))
                    {
                        worstQuality = quality.CodeBits;
                    }
                }
                else
                {
                    goodQualityCount++;
                }
            }

            // set the timestamp and status.
            var value = new DataValue
            {
                WrappedValue = new Variant(worstQuality, TypeInfo.Scalars.StatusCode),
                SourceTimestamp = GetTimestamp(slice),
                ServerTimestamp = GetTimestamp(slice)
            };
            value.StatusCode = value.StatusCode.SetAggregateBits(AggregateBits.Calculated);

            if ((StatusCode.IsBad(worstQuality) && badQualityCount > 1) ||
                (StatusCode.IsUncertain(worstQuality) && uncertainQualityCount > 1) ||
                (StatusCode.IsGood(worstQuality) && goodQualityCount > 1))
            {
                value.StatusCode = value.StatusCode.SetAggregateBits(
                    value.StatusCode.AggregateBits | AggregateBits.MultipleValues);
            }

            // return result.
            return value;
        }

        /// <summary>
        /// The 1.5.378 implementation of ComputeWorstQuality, for classes derived from the standard calculators.
        /// </summary>
        private DataValue ComputeWorstQualityMaster378(TimeSlice slice, bool includeBounds)
        {
            // get the values in the slice.
            List<DataValue> values = GetValues(slice);

            if (includeBounds && values != null)
            {
                DateTime startTime = GetTimestamp(slice);
                DataValue startBound = GetSimpleBound(startTime, slice);
                int startIndex = TimeFlowsBackward ? values.Count - 1 : 0;

                if (startBound != null &&
                    (values.Count == 0 || values[startIndex].SourceTimestamp != startTime))
                {
                    if (TimeFlowsBackward)
                    {
                        values.Add(startBound);
                    }
                    else
                    {
                        values.Insert(0, startBound);
                    }
                }
            }

            // check for empty slice.
            if (values == null || values.Count == 0)
            {
                return GetNoDataValue(slice);
            }

            // get the regions.
            _ = GetRegionsInValueSet(values, false, true);

            int firstIndex = TimeFlowsBackward ? values.Count - 1 : 0;
            StatusCode worstQuality = values[firstIndex].StatusCode.CodeBits;
            int badQualityCount = 0;
            int uncertainQualityCount = 0;
            int goodQualityCount = 0;

            for (int index = 0; index < values.Count; index++)
            {
                int ii = TimeFlowsBackward ? values.Count - 1 - index : index;
                StatusCode quality = values[ii].StatusCode;

                if (StatusCode.IsBad(quality))
                {
                    badQualityCount++;

                    if (StatusCode.IsNotBad(worstQuality))
                    {
                        worstQuality = quality.CodeBits;
                    }

                    continue;
                }

                if (StatusCode.IsUncertain(quality))
                {
                    uncertainQualityCount++;

                    if (StatusCode.IsGood(worstQuality))
                    {
                        worstQuality = quality.CodeBits;
                    }
                }
                else
                {
                    goodQualityCount++;
                }
            }

            // set the timestamp and status.
            var value = new DataValue
            {
                WrappedValue = new Variant(worstQuality, TypeInfo.Scalars.StatusCode),
                SourceTimestamp = GetTimestamp(slice),
                ServerTimestamp = GetTimestamp(slice)
            };
            value.StatusCode = value.StatusCode.SetAggregateBits(AggregateBits.Calculated);

            if ((StatusCode.IsBad(worstQuality) && badQualityCount > 1) ||
                (StatusCode.IsUncertain(worstQuality) && uncertainQualityCount > 1) ||
                (StatusCode.IsGood(worstQuality) && goodQualityCount > 1))
            {
                value.StatusCode = value.StatusCode.SetAggregateBits(
                    value.StatusCode.AggregateBits | AggregateBits.MultipleValues);
            }

            // return result.
            return value;
        }
    }
}
