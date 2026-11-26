# Additive Historian Aggregate Backport

This backport brings the aggregate corrections and aggregate-focused tests from
`master` into `master378`. It deliberately keeps the
`master378` historian architecture, public API, and wire behavior.

## Compatibility boundary

- `HistoryFile` remains the raw-history implementation of
  `IHistoryDataSource`.
- `IHistoryDataSource` still exposes only `FirstRaw` and `NextRaw`.
- `HistoryRecord` still contains only `RawData` and `Historizing`.
- `HistoryEntry` still contains only `Value` and `IsModified`.
- Existing Int32 archive generation remains oldest value `1000` through newest
  value `0`.
- No async historian provider, registry, client facade, or new public historian
  contract from `master` is introduced.
- Processed reads are added behind the existing synchronous NodeManager
  overrides. Existing clients continue to send the standard OPC UA
  `HistoryRead` request and do not need adapting.

The new `ProcessedHistoryAdapter` reads the existing `HistoryFile` through
`IHistoryDataSource`, feeds those values into the existing aggregate
calculators, and returns standard `HistoryData`. It does not rewrite or append
raw history. A compatibility test fingerprints the record fields and compares
all raw values, status codes, and timestamps before and after a processed read.

Annotations are stored in a separate in-memory timestamp dictionary. They are
never inserted into `HistoryRecord.RawData`, so the raw-history storage layout
and raw-read ordering remain unchanged.

## Processed-read behavior

- Forward and reverse ranges are supported.
- Leading and trailing bounds are supplied from the existing raw source. The raw source is
  positioned by ServerTimestamp, but the bounds are chosen by SourceTimestamp, the time the
  calculator uses: the last value at or before StartTime and the first value beyond EndTime (the
  other way round when time flows backward), also when a StartTime or EndTime falls between the
  ServerTimestamp and the SourceTimestamp of a raw value.
- Aggregate configuration uses an explicit request when supplied; an implicit
  or requested server default is resolved through `AggregateManager`.
- Results are buffered as a stable request snapshot, limited to 100,000
  aggregate outputs, and returned in pages of 1,000.
- A non-empty continuation point is the only “more data” signal; the per-node
  result remains `Good`.
- Continuation points are tied to the session, node, and aggregate, and can be
  released through the existing HistoryRead release operation.
- Index range, data encoding, and `TimestampsToReturn` are applied to every
  result page.
- `AnnotationCount` counts the annotation sidecar timestamps (duplicates
  included), passed to the calculator with `AggregateCalculator.QueueAnnotations`,
  also when there are none. They are passed only for AnnotationCount, and before the raw
  values: an interval that has been calculated is not calculated again, so an Annotation
  queued after it is not counted. `QueueAnnotations` sorts the timestamps once, so their
  order does not matter.
  The raw history decides where the data starts and ends: an interval before or
  after it is Bad_NoData, and an interval at its edge is Partial (Part 13 Table 68).

## Part 13 calculator changes

The aggregate calculators follow OPC 10000-13 v1.05.07 where its text is clear; where it leaves a
point open they keep the 1.5.378 behaviour. No public member of the calculators is removed or
changed (`AggregateCalculator.SlopedInterpolate(timestamp, earlyBound, lateBound)` still returns
Bad_TypeMismatch instead of throwing); `AggregateCalculator.QueueAnnotation` and
`AggregateCalculator.QueueAnnotations` are new, and `IAggregateCalculator` is unchanged; the other
new helpers are private, `private protected` or internal. Inside the
calculators a data conversion error is Bad_AggregateInvalidInputs (Part 13 Table 45), also in the
internal `SlopedInterpolate` overload with `useOriginalType` that they use for bounds, so an interpolated bound
that cannot be converted back to the source type (for example 2^64 for a UInt64) gives
Bad_AggregateInvalidInputs, not Bad_TypeMismatch.
Custom calculators, that is classes derived from `AggregateCalculator` or from one of the standard
calculators, keep the 1.5.378 meaning of the protected members they build on (for example `Stepped`,
`UpdateSlice`, `GetSimpleBound`, `GetValuesWithSimpleBounds`, `GetRegionsInValueSet`, the
value-based and time-based status calculations and the `Compute...` methods) and of the checks of
`GetProcessedValue`: the OPC 10000-13 rules and checks below apply to the standard calculators,
which use them through private members, so a custom calculator does not change its results
silently. A data conversion error in any calculator gives Bad_AggregateInvalidInputs for the
interval instead of an exception, and is logged at Debug. A standard calculator created without a
configuration uses the Part 13 defaults (§4.2.1.2: TreatUncertainAsBad True, PercentDataBad and
PercentDataGood 100, no sloped extrapolation) instead of failing.
The list below ("Changes a client can see") is the list of behaviour changes. Each item is covered by
the normative, data-type and server tests in `Tests/Opc.Ua.Server.Tests` (see
`Tests/Opc.Ua.Server.Tests/Part13/README.md`), and `Part13AnnexATests` checks all 159 Annex A
tables. `Part13Master378BehaviourTests.cs` is a regression check, not this list: it compares the
results of a fixed matrix with the 1.5.378 output and requires a rule naming the clause for every
difference. The matrix only covers the Annex A histories and Int32 copies of them (whole-second
timestamps; Double, Int32 and Boolean values; a Bad_NoData first entry; passed without Annotations), four
requests (5 s and 16 s forward, 16 s backward, ProcessingInterval 0) and the Annex A configurations
with TreatUncertainAsBad also inverted. Changes outside these inputs (for example other data types,
other ProcessingIntervals, Annotations, invalid configurations and MonitoredItems) do not show up there.

Changes a client can see:

- No result data type changes. Range and Range2 still return a Double, as in 1.5.378. Table 50
  gives them the data type of the raw values, but that would break clients, so it is not applied.
  Delta and DeltaBounds keep the data type of the raw values (Tables 75, 78: "Same as Source"). A
  delta that type cannot hold, a decrease of an unsigned value (Byte, UInt16, UInt32, UInt64) or an
  overflow, is Bad_AggregateInvalidInputs (Table 45: errors attempting to perform data
  conversions). Integer deltas are calculated exactly, not through a Double, which cannot hold
  every Int64 or UInt64 value: an Int64 or UInt64 delta is not rounded, and one that fits (0 to
  Int64.MaxValue) is not refused. A Float or Double delta of two finite values that overflows to
  infinity is not their difference and is Bad_AggregateInvalidInputs as well, instead of Good with
  an infinite value. 1.5.378 threw an exception there, and upstream master widens the result to the
  next signed type instead. This is an interpretation: §5.4.3.27 also says that Delta "is negative
  if the latest value is less than the earliest value", and for an unsigned source both rules
  cannot hold.
  Minimum2 and Maximum2 round an interpolated bound to the raw data type before the extremes are
  selected (Tables 63, 64: "Same as Source"); a raw value is compared and returned as it is, also
  when it has another numeric type or would not survive the conversion (an Int64 near its limit).
  The source data type of a calculated bound is that of the raw values the bounds are taken from,
  not of an older value still queued that is Bad or of another type. DurationInStateZero/NonZero
  take the initial and ending value from the Simple Bounding Values in that type (§5.4.3.22), as
  StartBound and EndBound return them, so an interpolated bound of an integer 0/1 signal is 0 or 1.
  Minimum, Maximum, their ActualTime variants and Minimum2/Maximum2 return a raw minimum or
  maximum as it is, in its own data type (Tables 58-61, 63, 64), and compare integer raw values
  exactly: a Double cannot hold every Int64 or UInt64 value, so 1.5.378 rounded such a value above
  2^53 and refused one at the limit (Bad_AggregateInvalidInputs).
- Aggregates are limited to the data types of Part 13 Table 50. The numeric aggregates
  (Interpolative, Average, TimeAverage, Total, the Minimum/Maximum/Range family, Delta, DeltaBounds,
  StandardDeviation and Variance) no longer calculate Boolean, String, DateTime or array values: an
  interval that uses such a value is Bad_AggregateInvalidInputs, wherever these calculators are
  used. A node manager can also refuse the request for the variable before any interval is
  calculated, with `AggregateManager.IsSupportedForDataType` (Bad_AggregateNotSupported, OPC
  10000-11 §6.5.4.2: the Aggregate is not valid for the Node). In this repository a processed
  HistoryRead is refused this way only by the Quickstart `ReferenceNodeManager` and
  `TestDataNodeManager`; another node manager implements its own processed read and refuses it
  only if it makes the same check (the `CustomNodeManager2` default returns
  Bad_HistoryOperationUnsupported). A MonitoredItem AggregateFilter is refused this way by the node
  managers derived from `CustomNodeManager2` that do not override `ValidateMonitoringFilter`. The
  other node managers here do not calculate MonitoredItem aggregates: the `SampleNodeManager`-based
  ones (for example MemoryBuffer) refuse every AggregateFilter with
  Bad_MonitoredItemFilterUnsupported, and `CoreNodeManager` creates the item without an aggregate
  calculator, as in 1.5.378. The check decides from the variable's DataType and ValueRank: an array
  (ValueRank 0 or more, also when an IndexRange selects one element) is refused, and so is a
  DataType that resolves to a built-in type the aggregate does not allow. DiagnosticInfo, or a
  subtype of it, is not numeric either and is refused in the same way, also when the check uses the
  server's type tree, where DiagnosticInfo is a subtype of BaseDataType. A variable of
  BaseDataType, of a DataType the type tree does not resolve, or without a DataType is accepted,
  and its values decide. ValueRank Any or ScalarOrOneDimension is not taken as an array: the
  DataType decides, and an array value makes only the intervals that use it
  Bad_AggregateInvalidInputs.
  DurationInStateZero/NonZero and NumberOfTransitions also accept Boolean
  and enumerations; the other aggregates accept every data type. A value the aggregate does not read
  is not an input and does not make the interval invalid (Table 45: the value "could not be
  derived"): Delta reads only its first and last Good values, Average, StandardDeviation and
  Variance only the Good values, and with TreatUncertainAsBad = True no aggregate reads an Uncertain
  value inside the interval. The raw values the bounds are calculated from are always read, except
  where the bound is Bad_NoData because no value (or, for a Simple Bounding Value, a value that
  cannot form it: Bad, or Uncertain with TreatUncertainAsBad = True) precedes it (§3.1.8, §3.1.9):
  then the value after it is not read, so an interval before the data is Bad_NoData for every
  aggregate, whatever the data type. The intervals are checked only after a
  non-Bad value of an unsupported data type has been queued, so data of supported types costs no
  extra work per interval.
- Bounding values apply TreatUncertainAsBad, as 1.5.378 and Annex A do: "In all cases the
  TreatUncertainAsBad (see 4.2.1.2) flag is used to determine whether Uncertain values are Bad or
  non-Bad" (§3.1.7). With True an Uncertain raw value is skipped for an Interpolated Bounding Value
  (§3.1.8), and as the value before a Simple Bounding Value it gives Bad_NoData (§3.1.9); with
  False it is used and makes the bound Uncertain_DataSubNormal. A non-Bad raw value exactly on the
  timestamp is returned as it is, as in 1.5.378. An Uncertain StartBound or EndBound is returned
  with its status (Tables 76, 77). WorstQuality2 ignores TreatUncertainAsBad (§5.4.3.36), also for
  the raw value its start bound is formed from. Mantis 11462 on this point is open.
- Interpolative on a Stepped variable is Uncertain_DataSubNormal when a Bad raw value lies exactly
  on the interval start: the Bad value is skipped to calculate the Interpolated Bounding Value
  (§3.1.8; Table 52: "Uncertain if Bad values skipped"). 1.5.378 returned Good there, although it
  returned Uncertain for a Bad value just before the start, and for a sloped variable in both cases
  (Annex A Historian1, 12:00:40). The other aggregates do not use stepped Interpolated Bounding Values.
- TimeAverage and Total always use a sloped line (§5.4.3.6, §5.4.3.8) and real-valued bounds.
- With UseSlopedExtrapolation = True, two last values with the same timestamp do not define a
  line: the later one is extended, as when only one value is found before the timestamp
  (SteppedExtrapolation, §3.1.8), Uncertain_DataSubNormal. Before, TimeAverage, Total and
  Interpolative returned infinity, NaN or no value with a non-Bad status there.
- A series with a non-Bad non-numeric value (Boolean, String) is calculated with stepped
  interpolation by the aggregates that accept such values, because only numbers can be
  interpolated with a sloped line (§3.1.5). A Bad value does not count: its value is not used
  (§3.1.7). The calculator only sees the values; the Stepped of the variable is the one the host
  passes, from the HA Configuration.
- Average, Delta, StandardDeviation and Variance use Good raw values only. Minimum, Maximum, Range
  and the ActualTime variants are Uncertain_DataSubNormal when the interval holds a Bad value (with
  TreatUncertainAsBad = True also an Uncertain one) or an Uncertain value beyond the Good result
  (Tables 58-62), and then carry the Calculated bit. The ActualTime variants are Raw otherwise
  (Tables 60, 61: Calculated is set only when non-Good values made the status
  Uncertain_DataSubNormal); Annex A keeps the Raw bit there (Mantis 11427).
- DurationGood/DurationBad use the status of each data point (§5.4.3.31-34), and the first region
  has the status of the data point at or before the start of the interval (explicit in
  §5.4.3.31-34). That an Uncertain region counts for neither, and that TreatUncertainAsBad = True
  does not make it Bad for DurationBad and PercentBad, follows the answer in Mantis 11425 (open),
  not explicit Part 13 text; Annex A counts it as Bad. WorstQuality2 ignores TreatUncertainAsBad
  (§5.4.3.36).
- With TreatUncertainAsBad = True Uncertain data counts as Bad in the StatusCode calculation
  (§4.2.1.2, §5.4.3.2.1); with PercentDataGood = 100 - PercentDataBad a result is never Bad, and
  invalid PercentDataGood/PercentDataBad settings give Bad_AggregateInvalidInputs (§4.2.1.2).
- The Partial bit is also set for backward reads and for a shortened last interval (§5.3.3.2):
  the "rest" of a range the ProcessingInterval does not divide evenly, when data exists beyond the
  end time. A ProcessingInterval of at least the range gives one interval [Start, End), as 0 does
  (Table 49), and that interval is not Partial for this reason.
- TimeAverage2 and Total2 leave the non-Good data out of the value (§5.4.3.7). Uncertain data is
  non-Good only with TreatUncertainAsBad = True; with False it is used and counts as Good for the
  status, as in 1.5.378 (§5.4.3.2.1; Tables 55, 57; Mantis 6187, 6188, 6190, 6192). An interval
  left without data to use (only Uncertain data with TreatUncertainAsBad = True) is Bad without a
  value. A Good sample without a value cannot be used either: an interval that holds only such
  data is Bad_NoData, as for TimeAverage and Average.
- NumberOfTransitions does not count an Uncertain value in the interval when TreatUncertainAsBad =
  True (§4.2.1.2, §5.4.3.24), and the previous value it compares with ("a non-Bad value prior to
  the interval", Table 72) is chosen the same way: with True the last Good value before the
  interval. The count therefore does not depend on where the interval boundaries fall, as in Annex
  A Historian2 to 4.
- NumberOfTransitions sets the Calculated bit also on a Bad result (Table 72: Calculated "Set
  Always"); Annex A omits it there (Historian1, 12:00:32). Average, Range2, TimeAverage2 and Total2
  keep the Calculated bit when PercentDataBad makes the result Bad, and Minimum2 and Maximum2 keep
  the bits of their value; Average without a Good value is Bad_NoData, without the bit.
- At the end of data the region that starts at the last raw value lasts 1 ms, one unit of the
  time resolution (§5.4.2.4), as in 1.5.378 and Annex A (Mantis 5049). This applies to
  DurationGood, DurationBad, PercentGood, PercentBad, DurationInState, TimeAverage2 and Total2.
- DurationGood, DurationBad, DurationInStateZero and DurationInStateNonZero are rounded to whole
  milliseconds. The WG answer to Mantis 11499 is to "clarify in Part 13 for Duration, values should
  be rounded (without specifying the algorithm)"; half to even, the rule `TypeInfo.Cast` uses for
  integer bounds, is this implementation's choice. Each value is rounded on its own, so
  DurationGood + DurationBad can differ by 1 ms from the rounded total of their regions (Good 1.5 ms
  and Bad 1.5 ms give 2 + 2). This happens only with sub-millisecond timestamps, so millisecond data
  and Annex A are not affected, and Part 13 does not make Good + Bad a total anyway: Uncertain counts
  for neither (Mantis 11425). PercentGood and PercentBad use the unrounded durations.
- AnnotationCount counts the Annotations in the interval (§5.4.3.20) instead of the raw values. Only
  the history layer has them, so it passes them with `AggregateCalculator.QueueAnnotations`, also
  when there are none (then an interval within the data is 0). A host that does not pass them, for
  example one that only calls `QueueRawValue`, gets Bad_AggregateNotSupported for every interval
  (OPC 10000-11 §6.5.4.2: the Aggregate is not valid for the Node) instead of a Good 0 that looks
  like a count. An interval before the start or after the end of data is Bad_NoData (Table 68).
  The start and end of data are those of the raw history (§3.1.8, §3.1.9: "the first data point
  in history"); an Annotation is metadata, not a data point (OPC 10000-11 §3.1.1), so it does not
  move them. An Annotation before the first or after the last raw value is therefore not counted:
  its interval is Bad_NoData. Table 68 does not say this itself; it is this implementation's
  reading. A MonitoredItem AggregateFilter with AnnotationCount is refused with
  Bad_AggregateNotSupported by the node managers derived from `CustomNodeManager2` (see the Table 50
  item above), because Annotations never reach a MonitoredItem. A host that creates such an item
  in another way gets Bad_AggregateNotSupported for every interval, as any host that does not pass
  the Annotations.
- A processed HistoryRead with a negative or NaN ProcessingInterval returns Bad_InvalidArgument for
  every aggregate (Part 13 §5.4.2.2, Table 49; Part 11 §6.5.4.2 define intervals only for 0 or
  more), as StartTime = EndTime does; before, the calculator never completed. An AggregateFilter
  with a NaN ProcessingInterval is revised like one that is too small (to the sampling interval or
  the minimum processing interval), as a negative one already was.
- A ProcessingInterval too long for a DateTime (+Infinity, 1e300) is one interval, like any interval
  of at least the range (Table 49); before, the calculator threw ArgumentOutOfRangeException.
- A MonitoredItem interval that Publish closes before the next sample arrives is calculated with
  the data available then: no data exists after the last raw value (§5.4.2.4), so the region of
  that value lasts 1 ms and the interval is Partial. Its value can differ from the one calculated
  after a later sample; on all-Good data its status is Good in both cases.
- The AggregateFilterResult returns the revised filter the Server uses (OPC 10000-4 Table 147):
  the revised ProcessingInterval, StartTime and AggregateConfiguration, instead of the requested
  values. The Server returns it for ModifyMonitoredItems, and for CreateMonitoredItems only when
  the item is refused.
- A durable MonitoredItem stored by an earlier version (for example 1.5.378) with an
  AggregateFilter that CreateMonitoredItems now refuses (AnnotationCount, or an aggregate that
  Table 50 does not allow for the variable's DataType) is not restored after an upgrade:
  `CustomNodeManager2.RestoreMonitoredItem` checks the filter as CreateMonitoredItems does, logs a
  warning and leaves the item out, as it does for an item whose node or attribute is no longer
  valid. A restore cannot return a StatusCode to the client, so the item is missing after the
  restart. Before, it was restored and returned Bad_AggregateNotSupported (AnnotationCount) or
  Bad_AggregateInvalidInputs (Table 50) for every interval. Restored items keep their stored
  revised filter.

## Seeded Reference Server data

The Reference Server adds deterministic historizing scalar nodes for Boolean,
Int32, Float, Double, and String. Selected pre-existing static scalar nodes are
also made historizing. Each record has 1,001 samples at ten-second intervals
with deterministic Good, Bad, and Uncertain status codes. Historical
configuration metadata is linked with `HasHistoricalConfiguration`.

## Source commit ledger in plain language

Times are the commits' recorded ISO timestamps.

| Source commit | Time | What it means for this backport |
| --- | --- | --- |
| `64ca85fce304` | 2026-04-14 13:32:10 +02:00 | Added more tests around existing behavior. Relevant aggregate tests were inventoried. |
| `14e995c1d061` | 2026-05-24 06:23:16 +02:00 | Added aggregate history integration tests while reorganizing the test projects. The tests are mapped to the older project layout. |
| `c89bc92e7cdd` | 2026-05-26 10:45:32 +02:00 | Added processed-history and annotation scenarios as part of a new historian framework. The framework is not copied; the observable behavior is adapted to the old historian. |
| `b2b4dbb13f4f` | 2026-06-10 08:34:09 +02:00 | Added the main Part 13 aggregate correctness fixes and broad tests. This is the central calculator backport. |
| `e1c734438458` | 2026-06-28 12:29:11 +02:00 | Changed general StatusCode equality rules. The broad API change is not copied; aggregate tests compare the intended code and aggregate bits explicitly. |
| `ed090304986f` | 2026-07-06 08:48:56 +02:00 | Added calculator, manager, edge-case, and regression tests that exposed additional aggregate defects. |
| `b26be47a487a` | 2026-07-08 16:24:19 +02:00 | Added tests for processed-historian branches and error paths. |
| `d7cb170b86e4` | 2026-07-09 09:08:27 +02:00 | Added CTT facets, deterministic history nodes, configuration metadata, and continuation fixes. These are implemented through the legacy NodeManager path. |
| `7f409657ade9` | 2026-07-11 04:47:25 +02:00 | Fixed which timestamp Min/Max aggregates return when the chosen value comes from a raw sample. |
| `70f2e0557a88` | 2026-07-11 20:43:06 +02:00 | Added processed-read configuration coverage, including server-default resolution. |
| `0da85b9d8988` | 2026-07-13 19:14:19 +02:00 | Fixed reverse reads, bounds, quality handling, status results, and aggregate configuration behavior. |
| `84fa8e8906c7` | 2026-07-18 05:01:03 +02:00 | Fixed bound markers, transition counting, and aggregate behavior for nonnumeric values. |
