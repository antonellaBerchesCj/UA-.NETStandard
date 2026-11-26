# OPC UA Part 13 aggregate conformance tests

Tests the server's aggregate calculators against OPC 10000-13 v1.05.07, independent of the CTT.
Where Part 13 is clear the tests follow the text; where it leaves a point open the 1.5.378
behaviour is kept and the test says so. Bounding values follow 3.1.7, as 1.5.378 and Annex A do:
TreatUncertainAsBad decides whether an Uncertain raw value can form a bound (with False it is used
and makes the bound Uncertain_DataSubNormal); WorstQuality2 ignores it (5.4.3.36).

- `AggregateExamples.csv`: the official Annex A examples (Annex A.1.1), from
  OPCFoundation/UA-Nodeset tag `UA-1.05.07-2026-04-15`, `Schema/AggregateExamples.csv`
  (SHA-256 `917a8d6a6565586765548be21f80f37ed6acad47e86aed2763754c7b4aca2c3d`, unchanged since UA-1.05.02).
  Embedded in the test assembly as `Part13.AggregateExamples.csv`.
- `AnnexAExamples.cs`: parser (5 raw data sets, 159 example tables). The Annotations are read from
  the Notes ("ANNOTATION: ..."; only Historian1 has them) and passed to the calculator.
- `AggregateResultComparer.cs`: runs `Aggregators.CreateStandardCalculator` and compares value,
  StatusCode, aggregate bits (Raw/Calculated/Interpolated, Partial, MultipleValues) and timestamp.
- `Part13Deviations.cs`: Annex A is informative. Rows that contradict an explicit normative clause
  (Kind `AnnexAContradictsNormativeText`) or sit on a clause Part 13 leaves open (Kind
  `SpecificationAmbiguous`: the reading the server implements or the 1.5.378 behaviour) are
  replaced by the normative expectation.
  Every entry names the clause and the reason; related Mantis ids are given.
- `Part13AnnexATests.cs`: one test per Annex A table (`AnnexA.<Aggregate>.<DataSet>`) and
  `WriteAnnexAComparisonReport`, which writes `Part13-AnnexA-report.csv` and
  `Part13-AnnexA-summary.txt` to `%PART13_REPORT_DIR%`.
- `Part13NormativeTests.cs`: hand-computed cases, each derived from the quoted Part 13 sentence:
  WorstQuality2 (Mantis 11422), Minimum/Maximum/ActualTime/Range status and bits (Tables 58-62,
  Mantis 11427), the PercentDataBad/PercentDataGood rules of §4.2.1.2 (tie, invalid settings),
  TimeAverage/Total on Stepped variables, real bounds on integer data, integer bounds, Interpolative
  with a skipped Bad value, also one on the start time of a Stepped variable (§3.1.8, Table 52;
  1.5.378 returned Good there), the Partial bit of a shortened last interval but not of one
  interval of at least the range (§5.3.3.2, Table 49), the
  Good-only aggregates Average, Delta, StandardDeviation and Variance, TimeAverage2/Total2 without
  non-Good data, which includes Uncertain data only with TreatUncertainAsBad = True (§5.4.3.7,
  §5.4.3.2.1, Mantis 6187, 6190), the 1 ms region of the last raw value at the end of data
  (§5.4.2.4, Mantis 5049), Duration
  results rounded to whole milliseconds (Mantis 11499), and AnnotationCount, which counts the queued
  Annotations (§5.4.3.20, Table 68) and is Bad_AggregateNotSupported when the host does not supply
  them (OPC 10000-11 §6.5.4.2). The raw values decide where the data starts and ends, so an
  Annotation before the first raw value is in a Bad_NoData interval and is not counted. It also
  covers: a Bad non-numeric sample does not make a series stepped (§3.1.7), sloped extrapolation
  from values with the same timestamp extends the later value (§3.1.8), TimeAverage2/Total2 of a
  Good sample without a value are Bad_NoData, the end point of a DurationInState region is the next
  value also at sub-millisecond spacing (§5.4.3.2.2), a live interval closed by Publish has the
  status of one closed by the next sample on all-Good data, DurationInState takes its initial value
  from the bound in the raw data type (§5.4.3.22), and a calculator without a configuration uses the
  Part 13 defaults (§4.2.1.2).
- `Part13DataTypeTests.cs`: result data types (Table 50): Delta/DeltaBounds keep the raw data type,
  a delta that does not fit it is Bad_AggregateInvalidInputs (Table 45), integer deltas are exact
  (Int64/UInt64 are not rounded through a Double), a Float/Double delta of finite values that
  overflows is Bad_AggregateInvalidInputs too, Range/Range2 return a Double
  as in 1.5.378 (Table 50 gives the raw data type; kept to avoid a breaking change), integer
  interpolation keeps the 1.5.378 TypeInfo.Cast conversion (Mantis 11494, 11499, 11518), and
  Minimum2/Maximum2/Range2 convert only interpolated bounds, not raw values (Int64/UInt64 near the
  limit, mixed numeric types; Tables 63, 64), and a raw minimum or maximum is returned as it is,
  with integer raw values compared exactly (Tables 58-61, 63, 64). The source data type comes from
  the raw values the bounds are taken from, not from an older Bad value or one of another type.
- `Part13ValidDataTypeTests.cs`: the valid source data types of Table 50 (§5.4.2.3). Numeric
  aggregates on Boolean, String (also a String holding a number), DateTime or array values give
  Bad_AggregateInvalidInputs (Table 45); DurationInStateZero/NonZero and NumberOfTransitions also
  accept Boolean; the other aggregates accept every data type. A non-numeric sample in a numeric
  variable invalidates only the intervals that read it (not, for example, a value between the first
  and last Good values of Delta, or an Uncertain value with TreatUncertainAsBad = True), and
  `AggregateManager.IsSupportedForDataType`
  gives the node-level answer (Bad_AggregateNotSupported), also for DiagnosticInfo and its subtypes
  with a type tree, where DiagnosticInfo is a subtype of BaseDataType. The live checks for processed
  HistoryRead and MonitoredItem AggregateFilters, and the check with the server's own type tree,
  are in `ReferenceServerTest`; `CustomNodeManagerTests` checks that a stored durable MonitoredItem
  whose AggregateFilter is now refused is not restored.
- `Part13SteppedDataTypeTests.cs`: stepped versus sloped interpolation per data type (Int32, Float,
  Double, Boolean, String), a DeltaBounds example calculated by hand from §3.1.9, and
  `AggregateManager.CreateCalculator` with the Stepped of the node's HA Configuration.
- `Part13DerivedCalculatorTests.cs`: custom calculators (classes derived from `AggregateCalculator`
  or from a standard calculator) keep the 1.5.378 meaning of the protected members they build on and
  of the checks of `GetProcessedValue`, while the standard calculators use the OPC 10000-13 rules;
  a data conversion error in any calculator gives Bad_AggregateInvalidInputs (Table 45).
- `AggregateBehaviourMatrix.cs`, `Master378AggregateResults.txt.gz` and
  `Part13Master378BehaviourTests.cs`: a regression check that compares the results of a fixed matrix
  with the 1.5.378 release branch (see below). It is not the list of behaviour changes; that list is
  "Changes a client can see" in `Docs/HistorianAggregateBackport.md`, covered by the tests above.

Tests marked `Category=Part13Interpretation` pin a reading where Part 13 is silent or open: the
NumberOfTransitions handling of Uncertain values (in the interval and as the previous value, with
TreatUncertainAsBad = True), the integer rounding of a bound at .5 (Mantis 11518), a Delta or
DeltaBounds that the source type cannot hold (Tables 75 and 78 say "Same as Source", §5.4.3.27 says
the delta is negative when the value decreases; the calculators keep the type and return
Bad_AggregateInvalidInputs, upstream master widens it) and the half-to-even
rounding of Duration values (the WG answer to Mantis 11499 asks for rounding without an algorithm;
each value is rounded on its own, so DurationGood + DurationBad can differ by 1 ms with
sub-millisecond timestamps). They check that
the calculators apply that reading consistently, not that Part 13 requires it, and change if the WG
decides otherwise. The configuration rules of §4.2.1.2 are explicit text and are not marked.

## Comparison with 1.5.378

`AggregateBehaviourMatrix` runs all 37 standard aggregates over the five Annex A histories and Int32
copies of the four numeric ones, for 5 s and 16 s intervals forward, 16 s backward and one interval
for the whole range, each with TreatUncertainAsBad as configured and inverted (23,310 results).

The matrix only shows differences for these inputs: whole-second timestamps; Double, Int32 and
Boolean values; histories that start with a Bad_NoData entry, passed without Annotations; the four
requests (ProcessingInterval 0 is the only one-interval request); and the Annex A configurations. It
does not cover, for example, Int64/UInt64 or mixed numeric series, String/DateTime/array samples, a
ProcessingInterval of at least the range or a negative, NaN or infinite one, a Bad value on the start
of a stepped interval, sub-second timestamps, Annotations, invalid PercentDataGood/PercentDataBad
settings or MonitoredItems. Those changes are covered by `Part13NormativeTests`, `Part13DataTypeTests`,
`Part13ValidDataTypeTests`, the calculator tests and `ReferenceServerTest`, and are listed in
`Docs/HistorianAggregateBackport.md`.
`Master378AggregateResults.txt.gz` is its output on the 1.5.378 release branch (`master378`
359abe68b; the later `master378` commits do not touch the aggregates). The uncompressed file has
SHA-256 `2197c56809f8ad36f7c8ef28d6ad8b7ea2ad79263e3fbb537d71071a190972e5`, which
`GoldenFileIsThe1_5_378Output` checks.

`EveryDifferenceFrom1_5_378IsExplainedByAPart13Rule` runs the matrix on the current build and requires
every result that differs from 1.5.378 to be explained by one of its rules. Each rule names the
Part 13 clause (or Mantis answer, or upstream commit) that requires the change and, where it can,
computes the expected result from the raw data, from the aggregate definition or from another 1.5.378
result. The rules are applied to the unchanged results as well, so a rule that is too broad fails, and
a rule that explains no difference fails, so the list cannot keep stale entries.

Where a rule cannot compute a field, it leaves the field open: it is not compared in the results the
rule applies to (changed or not), so a change there is not detected.

| Rule | Field left open |
|---|---|
| TIME-BASED-UNCERTAIN-AS-BAD, VALUE-BASED-UNCERTAIN-AS-BAD (`MayGetWorse`) | code (only checked to be no better than 1.5.378), data type of a non-Bad result (a Bad one must have no value); bits for Count |
| EQUAL-PERCENT-NEVER-BAD | value, data type, bits |
| TA-ALWAYS-SLOPED-EXTRAPOLATED | value |
| TA2-TOTAL2-GOOD-DATA-ONLY | bits of a result without Good data; code where 1.5.378 was Bad |
| GOOD-ONLY, DELTABOUNDS-FROM-BOUNDS | bits of a Bad_NoData result; value of a Boolean result |
| BOUND-SIMPLE-BOUNDING-VALUE | bits when the result or the bound is Bad_NoData |
| WORSTQUALITY2-IGNORES-TUAB | bits of a backward request |
| REVERSE-PARTIAL, TABLE-50-NUMERIC-ONLY | the Partial bit (and the info-type bits) |

The test output lists the number of results each rule explains and, per rule, the number of results
in which it leaves each field open, so the size of the unchecked part is visible.

A new difference in a compared field therefore fails the test until it is either reverted or added as
a rule with its reason. The golden file is regenerated only from the 1.5.378 release branch, never from
this branch:

1. Check out `master378` in a separate worktree and build `Libraries/Opc.Ua.Server` (Release, net10.0).
2. Create a console project that compiles `Tests/Opc.Ua.Server.Tests/Part13/AggregateBehaviourMatrix.cs`
   (linked) and references `Opc.Ua.Core.dll`, `Opc.Ua.Types.dll` and `Opc.Ua.Server.dll` of that build.
   Its `Main` loads the data sets with `AggregateBehaviourMatrix.LoadDataSets` from
   `AggregateExamples.csv` and writes one line `Key<TAB>Index<TAB>Result` (LF, UTF-8 without BOM) per
   `AggregateBehaviourMatrix.Run` result.
3. Compress the output with gzip to `Master378AggregateResults.txt.gz` and update the SHA-256 here and
   in `Part13Master378BehaviourTests`.

Run:

```
dotnet test Tests\Opc.Ua.Server.Tests\Opc.Ua.Server.Tests.csproj -f net10.0 /p:CustomTestTarget=net10.0 --filter "Category=Part13"
```
