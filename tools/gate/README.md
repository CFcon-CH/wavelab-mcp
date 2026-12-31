# S0a quality gate

`quality.yml` checks out the exact revision. `collect` discovers tracked projects below
`src/`, `tests/` and `tools/` independently of the solution, restores all eligible projects
in locked mode, builds them, and retains original TRX, OpenCover and a runner receipt.
Windows also builds the Windows-bound projects. Empty project scaffolds have no product
source or tests; they are built but are not a 0/0 coverage pass. Test implementations
and test doubles are test code, not product code.

`verify` checks receipt identity, test results, report ownership and completeness, and
reconciles branch slots by identity rather than combining percentages. It writes the
merged coverage import, raw integer counts, product-file inventory and runner attribution.
`sonar` scans once per checkout. A PR analysis must expose both overall and `new_`
integer counters from the same PR scope. The scanner task binds the analysis ID to
the project and PR; the PR's revision and analysis timestamp bracket the measure
reads, and the quality gate is queried by analysis ID. For S0a all product files
are new; PR-scoped issue and duplication checks therefore cover them. Later changes
also need main-branch analysis for findings in unchanged files. A zero PR denominator
is reported as not measurable, never 100%; overall denominators must be positive.

## Disposable controls (not part of the delivery tree)

These are proposed refs. The broker checks new branches against `main`; it cannot create
refs with the unpublished workflow in their history. If Cee approves, the operator seeds
these refs at the independently reviewed S0a head. The broker can then fast-forward them
with only the named non-workflow control commits. Use separate draft PRs targeting `main`,
never merge them; record each exact head and its intended failure before disposing of the
PR/branch. Run controls only after the unmodified candidate reaches the corresponding
stage. Successful failures cannot be inferred from earlier job failures.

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

The four report controls alter only a verifier-side copy of the Linux Contracts report.
Original collection artifacts remain unmodified. If Sonar does not return the overall
counters at the PR revision, keep S0a open and report the exact provider response.
