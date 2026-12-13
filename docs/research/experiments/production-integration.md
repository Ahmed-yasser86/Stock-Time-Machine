# Production integration of the per-dimension contract

<span class="status status-experimental">Experimental - shipped behind default-off flags</span>

**Question.** Can the research per-dimension contract be integrated into the real comparison endpoint without changing any existing behaviour, and what is honestly production-ready afterward?

**Evidence.** `PRODUCTION_INTEGRATION_REPORT.md` in the research worktree; the integrated code in `backend/StockTimeMachine/{Domain/Events,Application/Events,Application/Analysis}` and `backend/StockTimeMachine.Web`; `frontend/src/components/DimensionScores.tsx`; the test suites re-run in this worktree on 2026-12-13.

## Hypothesis

The contract can be attached additively to `GET /api/timemachine/compare/threads`:

- with every flag off, the response is byte-identical;
- a failure in the experimental layer never costs the stable pairs;
- the contract reports each dimension separately, with honest nulls for what the schema cannot measure;
- no schema, storage or migration change is needed.

## Data and sample

- Production corpus: cached SENTiVENT-era comparison articles, 30 per symbol cap, 2 symbols.
- Research evidence behind the views: 167 SENTiVENT articles, 30 companies, 13,861 pairs (see [Multi-view similarity architecture](multiview-architecture.md)).
- Microbenchmark: 200 thread pairs x 30 members per side = 12,000 article extracts, one machine, one run.

## Models and components

| Component | Implementation |
|---|---|
| Event taxonomy | `Domain/Events/EventFamilies.cs`: 16 real families + `other` (never an event) |
| Event set math | `Domain/Events/EventFamilySet.cs`: set Jaccard, multiset Jaccard, coverage |
| Extractor seam | `Application/Events/IEventFamilyExtractor.cs` |
| Extractor | `Application/Events/LexicalEventFamilyExtractor.cs`: ordered keyword rules, first match per field, title+description union |
| Contract records | `Application/Analysis/SimilarityContract.cs`: `DimensionScore`, `SimilarityContract` (`similarity-contract-v1`) |
| Calculator | `Application/Analysis/IPerDimensionSimilarity.cs`, `PerDimensionSimilarity.cs` |
| Flags | `Application/Analysis/SimilarityOptions.cs` |
| Attachment | `Application/Moves/NarrativeService.cs` (`CrossThreadSimilarity`), after BBM and BH |
| DTO | `backend/StockTimeMachine.Web/Models/Dto/MoveDtos.cs` |
| UI | `frontend/src/components/DimensionScores.tsx`, `frontend/src/types.ts`, `Compare.tsx` |

## Method

1. Add optional trailing dependencies to `NarrativeService` (17 positional test call sites keep working) and an optional trailing `Dimensions` parameter to `CrossThreadPairDto`.
2. Capture member indices/text and cross-pair cosines inside `CrossThreadSimilarity`, where the `NewsArticle` rows are in scope.
3. Build the contract in its own `try/catch`: on failure, log and keep the pairs unchanged.
4. Compute null percentiles over the whole batch of tested pairs (a rank needs the population).
5. Bind options and register services in `Program.cs`; add a `Similarity` section to `appsettings.json` with all flags false.
6. Render the contract in the UI only when present.
7. Pin flag-off serialization and contract shape with tests.

## The three flags

| Flag | Default | Effect |
|---|---|---|
| `Similarity:PerDimensionContract` | `false` | attach the dimension vector to each displayed pair |
| `Similarity:SymbolicEventLayer` | `false` | extract families and score event identity |
| `Similarity:EventRerank` | `false` | reorder the displayed shortlist by event identity; requires both above |

`RerankEnabled = PerDimensionContract && SymbolicEventLayer && EventRerank`.

## Results

### Flag-off guarantee

`CrossThreadPairDto.Dimensions` is `JsonIgnore(WhenWritingNull)`, so the property is **absent from the JSON** when off, not `null`. Pinned by `SimilarityContractSerializationTests.FlagOff_OmitsDimensionsEntirely`, which also asserts `bestMatch` is still serialized. `SimilarityContract.All()` and `DimensionScore.IsScored()` are methods, not properties, so they are not serialized - pinned by `FlagOn_SerializesTheContractAsData`.

### What each dimension reports

| Dimension | Primary | Secondary | Status |
|---|---|---|---|
| Company identity | `lexical_token_jaccard` | `metadata_exact` | measured but lexical, not semantic |
| Event identity | `symbolic_family_jaccard` | `multiset_jaccard`, `thread_bbm` | lexical extractor; **accuracy unmeasured** |
| Topical relatedness | `raw_embedding_mean_cosine` | - | measured best topical view |
| Stance | `unsupported` | - | null + reason: no schema field |
| Negation | `unsupported` | - | null + reason: no schema field |
| Temporal status | `unsupported` | - | null + reason: no field for a compared pair |
| Narrative / framing | `unsupported` | - | null + reason: no human label; no framing view beat symbolic |

`thread_bbm` is the existing BBM over the threads' raw member vectors - thread-level, not event-unit. It is reported separately and is never the event score.

### Test evidence (re-verified 2026-12-13)

| Suite | Result |
|---|---|
| Backend `StockTimeMachine.Tests` | **948 passed, 0 failed** |
| Evaluation | **110 passed, 0 failed** |
| RealBenchmark | **81 passed, 0 failed** |
| Frontend (Vitest) | **35 passed, 0 failed** (10 files; serial fork pool) |

The integration report recorded one pre-existing timing-sensitive failure in its first parallel run (`GdeltCoverageTests.Cloud_ThrottleMidWindow_AbortsAndPropagates`), which passed in isolation and on the final full run. In this worktree's full run the suite was clean. The frontend's default parallel invocation failed in this environment with worker spawn errors; the serial run passed all 35. Neither is retried away or hidden.

### Microbenchmark (one machine, one run)

| Path | Latency | Allocated |
|---|---:|---:|
| Flag off (company + topical only) | 52.5 ms | 13.4 MB |
| Flag on (event layer included) | 211.4 ms | 26.1 MB |
| Event-layer marginal | **158.9 ms** | **12.7 MB** |

That is ~0.8 ms and ~65 KB per thread pair at 30 members/side, ~13 us and ~1 KB per article extract. The assertions are loose regression guards, not a performance target. No provider call, embedding or database read is involved.

## Uncertainty

- The microbenchmark is one machine and one run; timings vary.
- The event extractor's quality has no measurement at all against human event labels. The research 0.724 AUC was measured on LLM event cards and **does not transfer** to the lexical extractor.
- The null percentile is coarse with few pairs and null below two scored pairs.
- No browser E2E or manual exploratory session was run; frontend verification is jsdom tests plus a type-checked build.

## Interpretation

The integration is **production-safe because it is inert by default**. The contract plumbing is a design-review artifact: versioned, additive, fail-soft, with n, coverage, null percentile and reasons. The event dimension is a lexically extracted proxy with no measured accuracy. The rerank is implemented but unvalidated on this representation.

## Alternatives considered

| Alternative | Assessment |
|---|---|
| Persist contracts to the database | Not needed; derived per request from cached rows. Would add schema and migration risk for no current benefit |
| Make dependencies required | Would break 17 positional test call sites and force the layer on in every test |
| Let contract exceptions bubble | Could lose the stable pairs; rejected in favour of a logged fail-soft |
| Compute null percentile per pair | Impossible: a rank needs the batch population |
| Use the validated LLM card representation | Not available in the production schema; would require an extraction service, storage and cost |
| Enable rerank by default | Unvalidated on the lexical representation; rejected |

## Decision

- Keep all flags **off** by default.
- Treat the contract plumbing as ready for design review.
- Treat the event dimension and rerank as **NOT production-ready**; they must stay behind flags and be described as experimental.
- Do not add a database migration unless a future requirement needs persisted contracts.

## Limitations

1. The production event representation is a deterministic lexical proxy, not the validated LLM `EventCard`; its event-identity quality is unmeasured.
2. One dataset (SENTiVENT) supports the architecture; no SENTiFM/EDT replication here.
3. Stance, negation, temporal and framing are unscored because the schema does not encode them.
4. Null percentiles are per-comparison ranks, coarse with few pairs.
5. The reranker is unvalidated on this representation.
6. Company identity is trivially distinct cross-company; the lexical score is token overlap, not semantics.
7. Contracts are not persisted, so there is no historical record of what was shown.
8. No browser E2E or manual exploratory session.
9. A pre-existing timing flake remains possible in the full backend run.

## Reproduction

```powershell
dotnet test backend/StockTimeMachine.Tests/StockTimeMachine.Tests.csproj
dotnet test backend/StockTimeMachine.Evaluation.Tests/StockTimeMachine.Evaluation.Tests.csproj
dotnet test backend/StockTimeMachine.RealBenchmark.Tests/StockTimeMachine.RealBenchmark.Tests.csproj
cd frontend
npm ci
npx vitest run --pool=forks --no-file-parallelism
npm run build

# enable locally (never commit a filled secrets/config file)
$env:Similarity__PerDimensionContract = "true"
$env:Similarity__SymbolicEventLayer = "true"
# $env:Similarity__EventRerank = "true"
```

## Cross-references

- [The per-dimension similarity layer](../../engineering/similarity-layer.md)
- [Multi-view similarity architecture](multiview-architecture.md)
- [FinBERT evaluation](finbert-evaluation.md)
- [Testing and QA](../../engineering/testing.md)
- [Limitations](../limitations.md)
