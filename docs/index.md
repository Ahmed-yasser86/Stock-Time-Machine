# Stock Time Machine

**Point-in-time market intelligence.** Reconstruct what was knowable about a
company at a historical date, detect the significant moves in the window,
attach only the evidence available before each move, and ask whether that
information shape occurred before - reporting what followed, descriptively.

!!! warning "What this is not"
    Not investment advice. Not a trading system. Not a predictor. The system
    detects repeating information patterns and reports what co-occurred with
    them in the past. Every page here keeps that boundary.

## Two ways in

<div class="grid cards" markdown>

-   **For engineers and hiring managers**

    ---

    How the system is built and why: the four-layer architecture, the
    reconstruct -> detect -> attach -> narrate -> freeze -> match -> describe
    pipeline, the engineering decision log, and the testing discipline.

    [:octicons-arrow-right-24: Architecture deep dive](engineering/architecture.md)
    · [:octicons-arrow-right-24: Engineering decisions](engineering/decisions.md)
    · [:octicons-arrow-right-24: Testing and QA](engineering/testing.md)

-   **For researchers and reviewers**

    ---

    What was studied and what it actually showed: the research program, an
    experiment index with explicit statuses, per-experiment hypotheses and
    results (including the failed ones), the evaluation framework, and the
    threats to validity.

    [:octicons-arrow-right-24: Research program](research/program.md)
    · [:octicons-arrow-right-24: Experiment index](research/experiment-index.md)
    · [:octicons-arrow-right-24: Scientific rigor](research/scientific-rigor.md)

</div>

## The central distinction

Three moments never mix. The design goal is expensive to implement: hindsight
has no code path into the historical state.

```mermaid
flowchart LR
    T["T: investigation date"] --> K["Knowable by T<br/>cutoff-filtered evidence"]
    K --> A["After T<br/>quarantined aftermath"]
    A -. "never flows back" .-> K
    classDef know fill:#dbeafe,stroke:#1e40af,color:#1e3a8a;
    classDef after fill:#fee2e2,stroke:#991b1b,color:#7f1d1d;
    class K know;
    class A after;
```

- **What happened** - recorded prices, filed documents, published coverage.
- **What was knowable** - the subset source-timestamped at or before the
  cutoff (T at 23:59:59 US/Eastern, converted to UTC), with a second
  calendar-day bound for day-granularity rows.
- **What followed** - realized prices and later filings, quarantined to
  aftermath panels and never fed back.

## What is actually demonstrated

| Question | Status | Honest answer |
|---|---|---|
| Does the pipeline reconstruct cutoff-bounded evidence? | <span class="status status-accepted">Implemented</span> | Yes, with deterministic cutoff math and version stamps; corpus holes are surfaced, not filled. |
| Is average-linkage clustering better than single linkage? | <span class="status status-accepted">Accepted</span> | Yes on the measured NVDA A/B: 43 coherent threads instead of a 164-article blob. |
| Is 0.75 the right universal clustering threshold? | <span class="status status-inconclusive">Inconclusive</span> | It is a defensible operating point; per-regime optima span 0.62-0.78. |
| Is bidirectional best match (BBM) the best pooling mechanism? | <span class="status status-inconclusive">Not established</span> | BBM is kept because no alternative is significantly better on both real corpora. |
| Do the six triggers have measured precision/recall? | <span class="status status-inconclusive">Not measured</span> | The LLM reference-label route failed its reliability gate (alpha < 0.6). |
| Is aftermath benchmark-adjusted? | <span class="status status-experimental">Experimental</span> | Market-model adjustment is implemented and unit-tested; real-data measurement is pending. |
| Is the per-dimension similarity layer validated? | <span class="status status-experimental">Experimental</span> | The contract is inert by default and the flag-off payload is unchanged. The symbolic event view is the best measured event representation (0.724), but the production extractor is a lexical proxy with unmeasured accuracy, and the event dimension and rerank are not production-ready. |

The full picture, including failures, is in the
[experiment index](research/experiment-index.md).

## Current system

- .NET 9 / ASP.NET Core backend, React 19 + TypeScript frontend, SQL Server
  2022 cache, Qdrant Cloud vectors, FinBERT sidecar, Gemini embeddings.
- Similarity is layered: raw embeddings for company threads and retrieval,
  bidirectional best match (BBM) for displayed ranking, and an optional
  symbolic event dimension behind default-off flags.
- 10 .NET projects (2 production, 5 research harnesses, 3 test suites) beside
  a quarantined legacy tree, and 8 frontend page components.
- Verified test suites on 2026-12-13: **948** backend tests, **110** Evaluation
  tests, **81** RealBenchmark tests and **35** frontend tests - **1,174 passed,
  0 failed**.

<span class="status status-experimental">Proof of concept</span>
<span class="status status-accepted">Real product implementation</span>

## Documentation status

This site is organised as a two-audience documentation experience:

- **Engineering** - architecture, decisions, testing, reproducibility.
- **Research** - program, experiments, evaluation design, validity
  threats, limitations, next steps.

Every number on the research pages is traced to an artifact (a report, a
JSON run, a test result). Where an artifact is absent, the page says so
rather than filling the gap. See
[how claims are verified](research/scientific-rigor.md#claim-verification).
