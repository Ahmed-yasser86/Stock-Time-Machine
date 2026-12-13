# The per-dimension similarity layer

**Status:** <span class="status status-experimental">Implemented behind default-off flags</span>
<span class="status status-inconclusive">Not production-ready for the event dimension or rerank</span>

A thread pair is not one kind of question. Two threads can be about the same
company, the same kind of event, the same topic, or the same stance - and a
single fused cosine answers none of them cleanly. The per-dimension contract
returns a **vector of separately named scores**, each with its matcher, sample
size, coverage and a label-free percentile. It never returns one fused number.

!!! warning "The honest boundary"
    Every flag is **default off** (`Similarity:PerDimensionContract`,
    `SymbolicEventLayer`, `EventRerank`). With the defaults the existing
    company-thread, BBM and raw-retrieval behaviour is byte-identical. The event
    extractor is a **lexical proxy whose accuracy is unmeasured**. The event
    dimension and the rerank are **not production-ready**.

## What each dimension is

Contract version `similarity-contract-v1`. Seven dimensions, always present in
the record; four are honestly unsupported.

| Dimension key | Label | Primary matcher | What it measures | Readiness |
|---|---|---|---|---|
| `company_identity` | Company identity | `lexical_token_jaccard` | token overlap over the threads' title+description; company-directory match is a **secondary** `metadata_exact` value | Ready for design review - explicitly lexical, not semantic |
| `event_identity` | Event identity | `symbolic_family_jaccard` | exact overlap of closed event-family sets extracted per article; secondary `multiset_jaccard` and `thread_bbm` | Research-ready (0.724 AUC); **not production-ready** |
| `topical_relatedness` | Topical relatedness | `raw_embedding_mean_cosine` | mean cosine over distinct-id article pairs | Ready to keep - best measured topical view |
| `stance` | Stance | `unsupported` | no stance field exists in the article schema; a cosine cannot measure it | Not ready |
| `negation` | Negation | `unsupported` | no negation field exists | Not ready |
| `temporal_status` | Temporal status | `unsupported` | no temporal-status field exists for a compared pair | Not ready |
| `narrative_framing` | Narrative / framing | `unsupported` | no human narrative label exists; no framing view beat symbolic event matching | Not ready |

Each `DimensionScore` carries: `score` (nullable), `primary`, `secondary`
(map), `n`, `coverage`, `nullPercentile`, `nullN`, `explanation`, and a
`reason` when the score is null. A null is never a zero.

### The null percentile is a rank, not a probability

`nullPercentile` is the score's **mid-rank** inside the comparison's own
population of scored thread pairs (ties count half), and `nullN` is that
population's size. It is null when fewer than two pairs were scored. The UI
phrases it as "higher than X% of random pairs" and says explicitly that it is
not a confidence score.

## How the layer is assembled

```mermaid
flowchart TB
    A["Cached articles<br/>title + description + raw 3072-d embedding"] --> B["Company thread clustering<br/>average linkage @ 0.75 (raw)"]
    B --> C["Thread-pair candidates<br/>raw article-pair cosine gate 0.70"]
    A --> D["Symbolic event extraction<br/>ordered lexical family rules"]
    D --> E["Event-family set per article<br/>16 real families + 'other' as a gap"]
    C --> F["Topical dimension<br/>mean raw cosine over distinct-id pairs"]
    C --> G["Thread BBM<br/>BBM over raw member vectors"]
    E --> H["Event dimension<br/>family-set Jaccard (+ multiset, thread BBM)"]
    F --> I["Per-dimension contract v1"]
    G --> I
    H --> I
    I --> J["CrossThreadPairDto.dimensions<br/>omitted from JSON when flags are off"]
    J --> K["DimensionScores.tsx<br/>7 rows, unsupported ones show their reason"]

    classDef off fill:#fef3c7,stroke:#92400e,color:#78350f;
    classDef on fill:#dbeafe,stroke:#1e40af,color:#1e3a8a;
    class B,C,F,G on;
    class D,E,H off;
```

The event path (amber) is gated and unvalidated. The company-thread, retrieval,
topical and thread-BBM paths (blue) are the existing measured behaviour.

## Flags and wiring

| Flag | Default | Effect |
|---|---|---|
| `Similarity:PerDimensionContract` | `false` | attaches the dimension vector to each displayed pair |
| `Similarity:SymbolicEventLayer` | `false` | extracts families and scores event identity |
| `Similarity:EventRerank` | `false` | reorders the **displayed shortlist** by event identity; requires both other flags |

`RerankEnabled` is `PerDimensionContract && SymbolicEventLayer && EventRerank`.
Turning every flag off restores the previous response exactly: the DTO property
is annotated `JsonIgnore(WhenWritingNull)`, so `dimensions` is absent rather
than an empty object. This is pinned by
`SimilarityContractSerializationTests.FlagOff_OmitsDimensionsEntirely`.

The rerank is a reorder of the shortlist only - it never changes the candidate
index or the multiplicity family.

## The symbolic event layer

- **Closed taxonomy:** 16 real financial event families (`financial_result`,
  `guidance_outlook`, `market_price`, `analyst_rating`, `sales_volume`,
  `product_service`, `merger_acquisition`, `deal_partnership`,
  `legal_regulatory`, `leadership_governance`, `employment_labor`,
  `financing_capital`, `expense_cost`, `facility_operations`, `macro_economy`,
  `brand_csr`) plus `other`, which is a coverage gap and is never stored as an
  event.
- **Extractor:** `LexicalEventFamilyExtractor` applies ordered keyword rules
  (first match wins per field), unions title and description, and marks an
  article uncovered when nothing matches. It is deterministic, offline and
  free.
- **What it is not:** the validated P5 card representation. The rules were
  tuned on card `event_type` strings, not headlines, and the implementation
  **has not been benchmarked against SENTiVENT**. Its accuracy is unmeasured.
  The interface `IEventFamilyExtractor` exists so a card-backed extractor can
  replace it without touching the contract.

## What the research showed

From the multi-view study (see [Multi-view similarity architecture](../research/experiments/multiview-architecture.md)):

| Dimension | Best view | AUC |
|---|---|---:|
| Event identity (517 positives) | symbolic family set | **0.724 [0.659, 0.788]** |
| Company identity (389 positives) | topical TF-IDF (lexical) | **0.946 [0.925, 0.965]** |
| Topical relatedness (11,624 positives) | raw embedding | **0.715 [0.688, 0.741]** |
| Stance (24 flips) | symbolic polarity | **0.746 [0.580, 0.926]** - underpowered |

Retrieval: raw shortlist P@5 **0.820**; symbolic rerank of the top 10 **0.855**,
paired delta **+0.034 [+0.018, +0.052]**, p < 0.001. That is a research result,
not a production readiness claim.

## What is explicitly not claimed

- That the event dimension is accurate on real headlines (unmeasured).
- That the rerank improves the product (research-only evidence; flag off).
- That company identity is semantic (it is lexical; the metadata is exact).
- That stance, negation, temporal status or framing are measured (they are
  unsupported with reasons).
- That a fused score would be better (there is deliberately no fused score).

## Tests and code paths

| Area | File |
|---|---|
| Options and flags | `backend/StockTimeMachine/Application/Analysis/SimilarityOptions.cs` |
| Contract records | `Application/Analysis/SimilarityContract.cs` |
| Contract implementation | `Application/Analysis/PerDimensionSimilarity.cs`, `IPerDimensionSimilarity.cs` |
| Event taxonomy and set math | `Domain/Events/EventFamilies.cs`, `EventFamilySet.cs` |
| Event extractor port/implementation | `Application/Events/IEventFamilyExtractor.cs`, `LexicalEventFamilyExtractor.cs` |
| Wiring and attachment | `Application/Moves/NarrativeService.cs`, `backend/StockTimeMachine.Web/Program.cs` |
| DTO | `backend/StockTimeMachine.Web/Models/Dto/MoveDtos.cs` |
| UI | `frontend/src/components/DimensionScores.tsx`, `frontend/src/types.ts` |
| Tests | `PerDimensionSimilarityTests`, `EventFamilyExtractorTests`, `SimilarityContractSerializationTests`, `PerDimensionSimilarityPerformanceTests`, `DimensionScores.test.tsx` |

Current suites (verified 2026-12-13): **948** backend, **110** Evaluation,
**81** RealBenchmark, **35** frontend - see [Testing and QA](testing.md).

## Reproduction

```powershell
# backend suites
dotnet test backend/StockTimeMachine.Tests/StockTimeMachine.Tests.csproj

# frontend (the default parallel run could not spawn workers in this environment)
cd frontend
npm ci
npx vitest run --pool=forks --no-file-parallelism
npm run build

# turn the layer on locally (never commit a filled secrets file)
# appsettings.Development.json or environment:
$env:Similarity__PerDimensionContract = "true"
$env:Similarity__SymbolicEventLayer = "true"
# $env:Similarity__EventRerank = "true"   # requires both above
```

## Cross-references

- [Architecture deep dive](architecture.md) - where the layer sits
- [Multi-view similarity architecture](../research/experiments/multiview-architecture.md)
- [Production integration](../research/experiments/production-integration.md)
- [FinBERT evaluation](../research/experiments/finbert-evaluation.md)
- [Limitations](../research/limitations.md)
