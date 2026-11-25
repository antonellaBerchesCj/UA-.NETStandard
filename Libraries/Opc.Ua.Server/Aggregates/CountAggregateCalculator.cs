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
    public class CountAggregateCalculator : AggregateCalculator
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
        public CountAggregateCalculator(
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
                case Objects.AggregateFunction_Count:
                    return ComputeCount(slice);
                case Objects.AggregateFunction_AnnotationCount:
                    return ComputeAnnotationCount(slice);
                case Objects.AggregateFunction_DurationInStateZero:
                    return ComputeDurationInState(slice, false);
                case Objects.AggregateFunction_DurationInStateNonZero:
                    return ComputeDurationInState(slice, true);
                case Objects.AggregateFunction_NumberOfTransitions:
                    return ComputeNumberOfTransitions(slice);
                default:
                    return base.ComputeValue(slice);
            }
        }

        /// <summary>
        /// Calculates the Count aggregate for the timeslice.
        /// </summary>
        /// <remarks>
        /// The standard calculators of this library use the OPC 10000-13 rules of this member. A
        /// class derived from them (a custom calculator) gets its 1.5.378 meaning, so custom
        /// calculators keep their results.
        /// </remarks>
        protected DataValue ComputeCount(TimeSlice slice)
        {
            return UsesPart13Rules
                ? ComputeCountPart13(slice)
                : ComputeCountMaster378(slice);
        }

        /// <summary>
        /// The OPC 10000-13 implementation of ComputeCount, used by the standard calculators.
        /// </summary>
        private DataValue ComputeCountPart13(TimeSlice slice)
        {
            // get the values in the slice.
            List<DataValue> values = GetValues(slice);

            if (values == null || values.Count == 0)
            {
                var status = CurrentSlice.OutOfDataRange ? StatusCodes.BadNoData : StatusCodes.Good;
                var noData = new DataValue
                {
                    StatusCode = status,
                    SourceTimestamp = GetTimestamp(slice),
                    ServerTimestamp = GetTimestamp(slice),
                    WrappedValue = new Variant(0, TypeInfo.Scalars.Int32)
                };

                if (!StatusCode.IsBad(noData.StatusCode))
                {
                    noData.StatusCode = noData.StatusCode.SetAggregateBits(noData.StatusCode.AggregateBits | AggregateBits.Calculated);
                }
                return noData;
            }

            // count the values.
            int count = 0;

            for (int ii = 0; ii < values.Count; ii++)
            {
                // Mantis 11495: the Count definition (5.4.3.21) overrides the
                // general rule of 4.2.1.2. Only Good values are counted, whatever TreatUncertainAsBad
                // is; non-Good values only affect the StatusCode (value-based, 5.4.3), where an
                // Uncertain value is not Good. A count of 0 means that there is no Good data.
                if (StatusCode.IsGood(values[ii].StatusCode))
                {
                    count++;
                }
            }

            // set the timestamp and status.
            var value = new DataValue
            {
                WrappedValue = new Variant(count, TypeInfo.Scalars.Int32),
                SourceTimestamp = GetTimestamp(slice),
                ServerTimestamp = GetTimestamp(slice)
            };
            value.StatusCode = GetValueBasedStatusCode(slice, values, value.StatusCode);

            if (!StatusCode.IsBad(value.StatusCode))
            {
                // set aggregate bits fon non Bad values
                value.StatusCode = value.StatusCode.SetAggregateBits(value.StatusCode.AggregateBits | AggregateBits.Calculated);
            }
            // return result.
            return value;
        }

        /// <summary>
        /// The 1.5.378 implementation of ComputeCount, for classes derived from the standard calculators.
        /// </summary>
        private DataValue ComputeCountMaster378(TimeSlice slice)
        {
            // get the values in the slice.
            List<DataValue> values = GetValues(slice);

            // check for empty slice.
            if (values == null)
            {
                return GetNoDataValue(slice);
            }

            // count the values.
            int count = 0;

            for (int ii = 0; ii < values.Count; ii++)
            {
                if (StatusCode.IsGood(values[ii].StatusCode))
                {
                    count++;
                }
            }

            // set the timestamp and status.
            var value = new DataValue
            {
                WrappedValue = new Variant(count, TypeInfo.Scalars.Int32),
                SourceTimestamp = GetTimestamp(slice),
                ServerTimestamp = GetTimestamp(slice)
            };
            value.StatusCode = GetValueBasedStatusCode(slice, values, value.StatusCode);

            if (!StatusCode.IsBad(value.StatusCode))
            {
                // set aggregate bits fon non Bad values
                value.StatusCode = value.StatusCode.SetAggregateBits(AggregateBits.Calculated);
            }
            // return result.
            return value;
        }

        /// <summary>
        /// Calculates the AnnotationCount aggregate for the timeslice: the number of Annotations in
        /// the interval (Part 13 §5.4.3.20), which the history layer passes to
        /// <see cref="AggregateCalculator.QueueAnnotations"/>. Raw values are not counted; they only
        /// decide whether the interval is before the start or after the end of data, which is
        /// Bad_NoData (Table 68). If no Annotations were supplied, the calculator returns
        /// Bad_AggregateNotSupported before this is called.
        /// </summary>
        /// <remarks>
        /// The standard calculators of this library use the OPC 10000-13 rules of this member. A
        /// class derived from them (a custom calculator) gets its 1.5.378 meaning, so custom
        /// calculators keep their results.
        /// </remarks>
        protected DataValue ComputeAnnotationCount(TimeSlice slice)
        {
            return UsesPart13Rules
                ? ComputeAnnotationCountPart13(slice)
                : ComputeAnnotationCountMaster378(slice);
        }

        /// <summary>
        /// The OPC 10000-13 implementation of ComputeAnnotationCount, used by the standard calculators.
        /// </summary>
        private DataValue ComputeAnnotationCountPart13(TimeSlice slice)
        {
            // check for an interval before the start or after the end of data.
            if (IsBeyondData(slice))
            {
                return GetNoDataValue(slice);
            }

            // count the Annotations.
            int count = CountAnnotations(slice);

            // set the timestamp and status.
            var value = new DataValue
            {
                WrappedValue = new Variant(count, TypeInfo.Scalars.Int32),
                SourceTimestamp = GetTimestamp(slice),
                ServerTimestamp = GetTimestamp(slice)
            };
            value.StatusCode = value.StatusCode.SetAggregateBits(AggregateBits.Calculated);

            // return result.
            return value;
        }

        /// <summary>
        /// The 1.5.378 implementation of ComputeAnnotationCount, for classes derived from the standard calculators.
        /// </summary>
        private DataValue ComputeAnnotationCountMaster378(TimeSlice slice)
        {
            // get the values in the slice.
            List<DataValue> values = GetValues(slice);

            // check for empty slice.
            if (values == null)
            {
                return GetNoDataValue(slice);
            }

            // count the values.
            int count = 0;

            for (int ii = 0; ii < values.Count; ii++)
            {
                count++;
            }

            // set the timestamp and status.
            var value = new DataValue
            {
                WrappedValue = new Variant(count, TypeInfo.Scalars.Int32),
                SourceTimestamp = GetTimestamp(slice),
                ServerTimestamp = GetTimestamp(slice)
            };
            value.StatusCode = value.StatusCode.SetAggregateBits(AggregateBits.Calculated);

            // return result.
            return value;
        }

        /// <summary>
        /// Calculates the DurationInStateZero and DurationInStateNonZero aggregates for the timeslice.
        /// </summary>
        /// <remarks>
        /// The standard calculators of this library use the OPC 10000-13 rules of this member. A
        /// class derived from them (a custom calculator) gets its 1.5.378 meaning, so custom
        /// calculators keep their results.
        /// </remarks>
        protected DataValue ComputeDurationInState(TimeSlice slice, bool isNonZero)
        {
            return UsesPart13Rules
                ? ComputeDurationInStatePart13(slice, isNonZero)
                : ComputeDurationInStateMaster378(slice, isNonZero);
        }

        /// <summary>
        /// The OPC 10000-13 implementation of ComputeDurationInState, used by the standard calculators.
        /// </summary>
        private DataValue ComputeDurationInStatePart13(TimeSlice slice, bool isNonZero)
        {
            // get the values in the slice. The Simple Bounding Values give the initial and the ending
            // value (§5.4.3.22), in the data type of the raw values, as StartBound returns them.
            List<DataValue> values = GetValuesWithSourceTypeSimpleBounds(slice);

            // check for empty slice.
            if (values == null)
            {
                return GetNoDataValue(slice);
            }

            // get the regions.
            List<SubRegion> regions = GetRegionsInValueSet(values, false, true);

            double duration = 0;

            // only Good regions count for the duration.
            for (int ii = 0; ii < regions.Count; ii++)
            {
                if (StatusCode.IsNotGood(regions[ii].StatusCode))
                {
                    continue;
                }

                if (isNonZero ? regions[ii].StartValue != 0 : regions[ii].StartValue == 0)
                {
                    duration += regions[ii].Duration;
                }
            }

            // Part 13 §5.4.3.2.2: with SlopedInterpolation (Stepped = False) a region that ends in a Bad
            // or Uncertain value is Uncertain. This affects the status only; the duration is counted
            // above. GetTimeBasedStatusCode then applies TreatUncertainAsBad (§5.4.3.2.1).
            if (!Stepped)
            {
                // the regions are built from these values without leaving Bad data out, one region
                // from each value to the next, so the end point of regions[ii] is values[ii + 1]. The
                // region at the end of data lasts 1 ms (§5.4.2.4): the value after it is the
                // Bad_NoData bound beyond the last raw value, which is not an end point.
                for (int ii = 0; ii < regions.Count && ii + 1 < values.Count; ii++)
                {
                    SubRegion region = regions[ii];
                    DataValue endPoint = values[ii + 1];

                    if (!StatusCode.IsGood(region.StatusCode))
                    {
                        continue;
                    }

                    bool endOfData = ii + 1 == values.Count - 1 &&
                        endPoint.StatusCode == StatusCodes.BadNoData &&
                        IsGood(region.DataPoint);

                    if (!endOfData && StatusCode.IsNotGood(endPoint.StatusCode))
                    {
                        region.StatusCode = StatusCodes.UncertainDataSubNormal;
                    }
                }
            }

            // the duration is rounded to whole milliseconds, half to even (Mantis 11499: Part 13 will
            // say that Duration values are rounded, without fixing the algorithm).
            duration = Math.Round(duration, MidpointRounding.ToEven);

            // set the timestamp and status.
            var value = new DataValue
            {
                WrappedValue = new Variant(duration, TypeInfo.Scalars.Double),
                SourceTimestamp = GetTimestamp(slice),
                ServerTimestamp = GetTimestamp(slice)
            };
            value.StatusCode = GetTimeBasedStatusCode(regions, value.StatusCode);
            value.StatusCode = value.StatusCode.SetAggregateBits(AggregateBits.Calculated);

            // return result.
            return value;
        }

        /// <summary>
        /// The 1.5.378 implementation of ComputeDurationInState, for classes derived from the standard calculators.
        /// </summary>
        private DataValue ComputeDurationInStateMaster378(TimeSlice slice, bool isNonZero)
        {
            // get the values in the slice.
            List<DataValue> values = GetValuesWithSimpleBounds(slice);

            // check for empty slice.
            if (values == null)
            {
                return GetNoDataValue(slice);
            }

            // get the regions.
            List<SubRegion> regions = GetRegionsInValueSet(values, false, true);

            double duration = 0;

            for (int ii = 0; ii < regions.Count; ii++)
            {
                if (StatusCode.IsNotGood(regions[ii].StatusCode))
                {
                    continue;
                }

                if (isNonZero)
                {
                    if (regions[ii].StartValue != 0)
                    {
                        duration += regions[ii].Duration;
                    }
                }
                else if (regions[ii].StartValue == 0)
                {
                    duration += regions[ii].Duration;
                }
            }

            // set the timestamp and status.
            var value = new DataValue
            {
                WrappedValue = new Variant(duration, TypeInfo.Scalars.Double),
                SourceTimestamp = GetTimestamp(slice),
                ServerTimestamp = GetTimestamp(slice)
            };
            value.StatusCode = GetTimeBasedStatusCode(regions, value.StatusCode);
            value.StatusCode = value.StatusCode.SetAggregateBits(AggregateBits.Calculated);

            // return result.
            return value;
        }

        /// <summary>
        /// Calculates the Count aggregate for the timeslice.
        /// </summary>
        /// <remarks>
        /// The standard calculators of this library use the OPC 10000-13 rules of this member. A
        /// class derived from them (a custom calculator) gets its 1.5.378 meaning, so custom
        /// calculators keep their results.
        /// </remarks>
        protected DataValue ComputeNumberOfTransitions(TimeSlice slice)
        {
            return UsesPart13Rules
                ? ComputeNumberOfTransitionsPart13(slice)
                : ComputeNumberOfTransitionsMaster378(slice);
        }

        /// <summary>
        /// The OPC 10000-13 implementation of ComputeNumberOfTransitions, used by the standard calculators.
        /// </summary>
        private DataValue ComputeNumberOfTransitionsPart13(TimeSlice slice)
        {
            // get the values in the slice.
            List<DataValue> values = GetValues(slice);

            // check for empty slice.
            if (values == null)
            {
                return GetNoDataValue(slice);
            }

            // Part 13 §5.4.3.24 compares "the earliest non-Bad value in the interval to the previous
            // non-Bad value". The definition says nothing about Uncertain values, so §4.2.1.2 applies
            // to both: with TreatUncertainAsBad = True an Uncertain value is Bad, it is not counted
            // and it is not the previous value either (IsGood). Choosing both the same way keeps the
            // count independent of where the interval boundaries fall, as Annex A Historian2 to 4
            // [12:01:20, 12:01:36) shows (3: the previous value is the Good 60, not the Uncertain 70).
            // The first usable value is a transition when no previous value exists.
            DataValue previousValue = GetLastUsableValueBefore(slice);
            bool hasLastValue = previousValue != null;
            object lastValue = previousValue?.Value;

            // count the transitions.
            int count = 0;

            for (int ii = 0; ii < values.Count; ii++)
            {
                if (!IsGood(values[ii]))
                {
                    continue;
                }

                object nextValue = values[ii].Value;

                if (!hasLastValue || !Utils.IsEqual(lastValue, nextValue))
                {
                    count++;
                }

                hasLastValue = true;
                lastValue = nextValue;
            }

            // set the timestamp and status.
            var value = new DataValue
            {
                WrappedValue = new Variant(count, TypeInfo.Scalars.Int32),
                SourceTimestamp = GetTimestamp(slice),
                ServerTimestamp = GetTimestamp(slice)
            };
            value.StatusCode = value.StatusCode.SetAggregateBits(AggregateBits.Calculated);
            value.StatusCode = GetValueBasedStatusCode(slice, values, value.StatusCode);

            // return result.
            return value;
        }

        /// <summary>
        /// The 1.5.378 implementation of ComputeNumberOfTransitions, for classes derived from the standard calculators.
        /// </summary>
        private DataValue ComputeNumberOfTransitionsMaster378(TimeSlice slice)
        {
            // get the values in the slice.
            List<DataValue> values = GetValues(slice);

            // check for empty slice.
            if (values == null)
            {
                return GetNoDataValue(slice);
            }

            // The first non-bad value is a transition when no previous non-bad value exists.
            LinkedListNode<DataValue> previousValue = slice.NonBadEarlyBound;
            bool hasLastValue = previousValue != null;
            object lastValue = previousValue?.Value.Value;

            // count the transitions.
            int count = 0;

            for (int ii = 0; ii < values.Count; ii++)
            {
                if (StatusCode.IsBad(values[ii].StatusCode))
                {
                    continue;
                }

                object nextValue = values[ii].Value;

                if (!hasLastValue || !Utils.IsEqual(lastValue, nextValue))
                {
                    count++;
                }

                hasLastValue = true;
                lastValue = nextValue;
            }

            // set the timestamp and status.
            var value = new DataValue
            {
                WrappedValue = new Variant(count, TypeInfo.Scalars.Int32),
                SourceTimestamp = GetTimestamp(slice),
                ServerTimestamp = GetTimestamp(slice)
            };
            value.StatusCode = value.StatusCode.SetAggregateBits(AggregateBits.Calculated);
            value.StatusCode = GetValueBasedStatusCode(slice, values, value.StatusCode);

            // return result.
            return value;
        }
    }
}
