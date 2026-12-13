# Timeline

Reconstructed from git history (287 commits across all branches, 2026-09-02
to 2026-12-13), the build history, and the dated reports. Dates are the
repository's own dates. The shape is three phases, not a straight line.

```mermaid
flowchart LR
    subgraph P1["Phase 1 - September 2026 (144 commits)"]
        A["Foundation<br/>snapshot engine"] --> B["Moves lens<br/>arrival, regimes,<br/>uncertainty, sentiment"]
        B --> C["Narratives<br/>embeddings, briefs"]
        C --> D["Compare, identity,<br/>jobs, SSE, adaptive<br/>rate limiting"]
    end
    subgraph P2["Phase 2 - November 2026 (2 commits)"]
        E["Screenshot gallery<br/>and visual showcase"]
    end
    subgraph P3["Phase 3 - December 2026 (141 commits)"]
        F["Backlog audit<br/>and execution waves"] --> G["Security, perf,<br/>migrations, auth"]
        G --> H["Scientific audit<br/>SCI-001..015"]
        H --> I["Clustering, pooling,<br/>attribution, adaptive<br/>threshold studies"]
        I --> J["BBM production changes<br/>and real-world benchmark"]
        J --> K["Documentation<br/>(this site)"]
    end
    P1 --> P2 --> P3
```

## Dated log

| Date | Milestone | Evidence |
|---|---|---|
| 2026-09-02 | Phase 0+1 foundation; repository reorganization; Phase 2 data ingestion; Phase 3 snapshot engine (22 tests); milestones M1-M6; Docker and E2E acceptance | first commits (`4beb5e4` ... `e40faa9`) |
| 2026-09-03 | Backend layout with legacy quarantine and deploy consolidation; CI and verify script; frontend rebuilt on the shadcn design system | `f7d8a8e`, `df70322`, `477fbb3` |
| 2026-09-04 | Deterministic 100-day moves lens with per-move evidence; MarketAux; arrival map; perspective/identity; journey spine phase 1; cross-company compare sections | `c63c890`, `043b3cb`, `43aa100`, merges `276a239`... |
| 2026-09-05 | Batch merges: source-filtered reads, embedding cache and pacing, sentiment persistence, smart GDELT throttling, global adaptive rate limiting, live moves stream, persisted jobs, interval-complete retrieval, full-window evidence, dedupe/MarketAux traversal, news read depth, "no silent caps" | merge series `aa8810f` ... `b5dceba` |
| 2026-09-06 | AI relevance filter; Decision Context Engine; hype-cycle intelligence plus shared relevance gate | `14d6d5c`, `3e930db`, `a4da30d` |
| 2026-09-10 | Documentation set (cache, rate limiting, API, product vision); SSE transport fixes; Docker context slimming | `8092288`, `0ca012b`, `ac9d625`, `8b416ef` |
| 2026-09-11 | Serilog retention cap; Docker log exclusion | `83c02de`, `4473424` |
| 2026-11-20 | Screenshot gallery and one-scroll gallery (the only November commits) | `7ecc719`, `e94a64c` |
| 2026-12-10 | `BACKLOG.md` created from a read-only evaluation. Execution waves: GDELT fix, compression, no-tracking reads, inbound throttling, job capacity, single news read, signal index, AI-cache batching, Redis shared budget, EF migrations + rowversion, JWT auth, provider failure investigation | `30344ad` ... `cf58c17`, reports `EXECUTION_REPORT.md` |
| 2026-12-11 | Final review residuals; scientific audit (SCI-002/006/007/008/015 plus aftermath items); clustering evaluation; pooling evaluation; attribution harness; adaptive-threshold study; BBM production/runtime work; frontend metrics review; docs overhaul branch | merges `83dced7`...`9a624f0`, reports in the repository root and `docs/` |
| 2026-12-12 | Real-world benchmark rebuilt (SENTiVENT, then SENTiFM and EDT), quota-aware embedding, paired cluster inference, max-pair removed, BBM kept, durable benchmark artifacts moved to a shared location | `d9e7987`...`54badc2`, `BENCH_RESUME_REPORT.md`, `docs/narrative-similarity-benchmark.md` |
| 2026-12-13 | Per-dimension similarity contract and symbolic event layer integrated behind default-off flags (`cfec348`); documentation site merged to main (`05577c3`) and made the README entry point; site extended with the similarity-layer reference and five new experiment records; suites re-run (948 / 110 / 81 / 35) | `62fca84`, this site |

## What the timeline says about the work

- **Two bursts, not steady output.** September built the product; December
  built the evidence. November is essentially a documentation pause.
- **Research followed engineering.** The scientific audit and benchmark wave
  came only after the product was stable enough to export real corpora.
- **Most December conclusions are negative or inconclusive.** That is a sign
  the evaluation was designed to be able to fail, not that the work failed.
- **The branch structure is a record.** `evolution/*` branches document
  feature-by-feature development; `batch/*` branches document parallel research
  and review waves; the worktree's `backup/pre-docs-cleanup` preserves the
  pre-overhaul state.

## Cross-references

- [Research program](program.md)
- [Decision log](decision-log.md)
- [Experiment index](experiment-index.md)
