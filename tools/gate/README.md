# S0a quality gate

`quality.yml` checks out the exact revision. `collect` discovers tracked projects below
`src/`, `tests/` and `tools/` independently of the solution, restores all eligible projects
in locked mode, builds them, and retains original TRX, OpenCover and a runner receipt.
`src/Windows` is built and measured on all three runners; `Windows.Tests` runs only on
Windows and exercises the native code there. Empty project scaffolds have no product
source or tests; they are built but are not a 0/0 coverage pass. Test implementations
and test doubles are test code, not product code.

`verify` checks receipt identity, test results, report ownership and completeness, and
reconciles branch slots by identity rather than combining percentages. It writes the
merged coverage import, raw integer counts, product-file inventory and runner attribution.
For each runner, `raw-counters.json` lists only files backed by coverage points under
`measuredByRunner`. Each missing file must have a separate `noExecutableLines` proof
with its path, runner and reason. The C# parser from the pinned .NET SDK proves only
enums, delegates, signature-only interfaces and static classes containing only constants
of primitive keyword types other than `decimal`. Files with syntax diagnostics,
unrecognised declarations, or directives other than regions and `#nullable enable` do
not qualify. Constant and default values must be simple expressions without member
access or calls; attribute arguments are not executable source. Ordinary empty classes,
records and abstract classes do not qualify. A project containing only declarations can
still fail report validation if Coverlet emits a module without sequence points.

`verify` also rejects source-level suppression and generated-code markers in tracked
non-test C# files, including inactive conditional branches. It checks reserved identifiers
(including alias targets), suppression comments, generated headers and filenames,
warning/nullable disabling directives, and line remapping. String literals are not markers.
The source check does not audit project settings such as `NoWarn` or `.editorconfig`.

`sonar` scans once per checkout. A PR analysis must expose both overall and `new_`
integer counters from the same PR scope. The scanner task binds the analysis ID to
the project and PR; the PR's revision and analysis timestamp bracket the measure
reads, and the quality gate is queried by analysis ID. For S0a all product files
are new; PR-scoped issue and duplication checks therefore cover them. Later changes
also need main-branch analysis for findings in unchanged files. A zero PR denominator
is reported as not measurable, never 100%; overall denominators must be positive.
Proofs do not add coverage points or Sonar exclusions. Reconciliation still compares
the raw and imported aggregate counters exactly; if Sonar counts additional executable
lines, the mismatch fails the gate.

## Disposable controls (not part of the delivery tree)

These refs were used for S0a. The results are recorded in Issue 3; PRs 24 through 31
are closed and the disposable branches were deleted. The table documents the original
control designs, not active branches or instructions to recreate them.

| Ref | Single change at the disposable head | Expected result |
| --- | --- | --- |
| `control/s0a-line` | Add one executable, uncalled member to `BridgeBuildInfo`; no conditional | `verify`: missed lines > 0; no new missed branches |
| `control/s0a-branch` | Isolate one untested ternary arm on a covered line (no uncovered statement), confirmed from OpenCover | `verify`: missed conditions > 0; zero missed lines |
| `control/s0a-duplication` | Add two matching C# blocks long enough for Sonar CPD and tests for both; raw coverage must pass | `sonar`: duplicated lines > 0 and the final check fails |
| `control/s0a-report-missing` | No product change; use a distinct empty commit; verifier reads an absent copy | `coverage report missing` |
| `control/s0a-report-empty` | No product change; distinct empty commit; verifier reads a zero-byte copy | `coverage report empty` |
| `control/s0a-report-incomplete` | No product change; distinct empty commit; verifier removes one sequence point from a copy | `coverage report incomplete` |
| `control/s0a-report-misassigned` | No product change; distinct empty commit; verifier replaces the module name in a copy | `coverage report misassigned` |
| `control/s0a-off-solution` | Materialize `Probe.csproj` and `Probe.cs` under `tools/probe/`, and `Probe.Tests.csproj` and `ProbeTests.cs` under `tests/Probe.Tests/` from `fixtures/off-solution`; generate both locks in that checkout with `dotnet restore tests/Probe.Tests/Probe.Tests.csproj -p:RestoreLockedMode=false --use-lock-file`; commit both projects, sources and locks, never touch the solution | Build and TRX on all three runners; product file present in merged raw coverage and Sonar |

The four report controls altered only a verifier-side copy of the Linux Contracts report.
The original collection artifacts remained unmodified.
