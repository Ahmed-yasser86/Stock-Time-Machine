# Testing and QA

The suite is built to pin **invariants**, not to chase a coverage number. The
guiding rule: a test that needs the network is a bug in the test.
Nondeterministic or metered externals sit behind interfaces precisely so the
science can be pinned offline.

## Verified counts (2026-12-13)

Running the three suites in this worktree:

| Project | Result | Command |
|---|---|---|
| `StockTimeMachine.Tests` | **948 passed, 0 failed** (26 s) | `dotnet test backend/StockTimeMachine.Tests/StockTimeMachine.Tests.csproj` |
| `StockTimeMachine.Evaluation.Tests` | **110 passed, 0 failed** (7 s) | `dotnet test backend/StockTimeMachine.Evaluation.Tests/...` |
| `StockTimeMachine.RealBenchmark.Tests` | **81 passed, 0 failed** (1 s) | `dotnet test backend/StockTimeMachine.RealBenchmark.Tests/...` |
| Frontend (Vitest) | **35 passed, 0 failed** (10 files) | `npx vitest run --pool=forks --no-file-parallelism` |
| **Total** | **1,174 passed, 0 failed** | |

!!! note "Frontend invocation caveat"
    The default parallel Vitest run failed in this environment with worker
    `spawn` errors (2 files / 7 tests completed, 8 errors), not test failures.
    The serial fork pool passed all 10 files / 35 tests. This is recorded as an
    environment limitation, not retried away or hidden.

!!! note "Older snapshots are not the current count"
    The reference page `docs/testing.md` was written at **461 tests / 38
    classes** and is kept as a snapshot of the suite's shape and conventions.
    The suite has since grown past 900 tests (the research wave added project
    and audit coverage). Trust the verified table above for counts; use the
    snapshot for the per-area intent.

## What the suite pins

| Area | Representative classes | Invariant |
|---|---|---|
| Temporal integrity | `TemporalBoundaryTests`, `ArrivalMapTests`, `RegulatoryEvidenceTests` | DST, leap days, cutoff membership, silent layer = unknown not zero |
| Analyticals | `HypeTests`, `DecisionContextTests`, `RegimeClassifierTests`, `SentimentDivergenceTests` | trigger predicates, renormalization, determinism |
| Clustering | `TopicClusteringTests`, `AiNarrativeTests` | average-linkage chaining fixture, 0.75 pinned, 400-article ceiling, TF-IDF fallback |
| Missing data | `HypeSectorTests`, arrival-map tests | absent layers named; completeness-gated triggers |
| Comparison | `ThreadArticlesTests`, `HypeSectorTests` | member/URL preservation, duplicate exclusion counted, 8-symbol cap |
| Provider failure | `GdeltResilienceTests`, `ProviderFixtureTests`, `GdeltCoverageTests` | timeout degrades to empty, 429/backoff paths, `IsConfigured` gates |
| Rate limiting | `RateLimiterTests`, `SharedRateLimitTests` | pacing, batching, backoff, recovery, per-investigation caps |
| Persistence | `HistoricalDataRepositoryTests`, `CompanyRepositoryTests`, `JsonCompanyDirectoryTests` | normalization/clamping at the write path, exchange mapping |
| Services and pipeline | `TimeMachineServiceTests`, `InvestigationBehaviorTests`, `InvestigationJobTests`, `RelevanceGateTests` | source normalization, factory selection, job CAS, verdict precedence |
| API contracts | `ApiContractTests` (WebApplicationFactory) | health, snapshot warnings, methodology copy pins (e.g. the 0.5/0.3/0.2 formula) |
| Architecture | `ArchitectureTests` | legacy isolation, no ASP.NET in core, adapter placement, port adoption |

## Conventions

- **Fakes over mocks where behaviour matters** (`FixedNewsProviderFactory`,
  `StubMoves`, `FuncGeminiStub`, `Disabled*` stubs); Moq only for boundary
  verification.
- **InMemory database per test class instance** (GUID-named). The job-runner
  harness shares one store name but creates a fresh context per scope, mirroring
  production scoping.
- **Thresholds are pinned and require re-measurement to change** (embedding
  cosine 0.75 is the canonical example). Version stamps are compared, not just
  shapes.
- **Hermetic by construction:** stubbed Gemini and providers; zero quota spend.

## QA methodology used on changes

The project's execution reports show a repeated discipline:

1. **Red first.** A failing test is observed before a fix (e.g. GDELT endpoint
   404 -> red assertion; `AsNoTracking` -> non-empty change tracker;
   compression -> empty encoding list; capacity gate -> missing type).
2. **Targeted regression.** The impacted area is run as a group, not just the
   new test.
3. **Full gate.** The whole suite runs; a failure is investigated, never
   retried away.
4. **Isolation rerun.** A suspected flake is rerun alone; if it passes only in
   isolation, it is recorded as an order/parallelism flake.
5. **Real-data validation where possible.** Live API responses and database
   queries are captured as evidence, not just mocks.
6. **Honest leaves.** Items that cannot be validated (no cluster, no browser
   harness, no participants) are marked BLOCKED or NOT RUN.

## Known flakes and gaps (documented, not hidden)

- Timing-sensitive provider tests can fail under parallel load on a strained
  machine and pass in isolation. The 2026-12-12 real-data evaluation reported
  one such failure in each of two consecutive full runs; the present run was
  clean.
- No frontend E2E/browser harness. CI enforces `oxlint` and `tsc -b && vite build`;
  a Vitest + Testing Library suite exists (29 tests reported after the UX
  metrics review), backed by `ApiContractTests` for payload shapes. CI runs
  only the main backend suite with coverage - the Evaluation and RealBenchmark
  suites are run locally, which is a reproducibility gap worth naming.
- InMemory stores ignore SQL column widths, so truncation classes are pinned at
  the code-contract level, not the SQL level.
- Kubernetes manifest fixes are syntax-checked only where no cluster exists.

## Frontend QA

- Chart and metrics review traced every displayed number to its DTO field and
  computing code, then fixed 23 findings (uncertainty contributions that now sum
  to the score, labelled medians with `n`, indexed chart anchored at 100,
  multiplicity copy spanning all tested pairs, raw-close disclosures, ARIA
  dates, marker lists including markers without a price bar).
- Reported before/after: 7 test files / 22 tests -> 9 files / 29 tests,
  `tsc -b && vite build` clean, no new lint warnings.
- Remaining gap: no manual browser validation with real API data in that
  session; Playwright/browse walkthroughs were not performed.

## Cross-references

- Test inventory at code level: [Layers and boundaries](../architecture.md)
- Research harness tests: [Evaluation framework](../research/evaluation-framework.md)
- Reproducibility guarantees: [Reproducibility](reproducibility.md)
