# Limitations and current assessment

The honest state of the system, grouped by how strongly each statement is
supported. Nothing here is a roadmap promise.

## Demonstrated

These are backed by code, tests, or real-corpus measurement:

- **Cutoff integrity.** Instant cutoff (23:59:59 US/Eastern -> UTC) plus a
  calendar-day bound for day-granularity rows; DST, leap days and boundary
  membership are unit-tested.
- **One-directional hindsight separation.** Post-cutoff data is quarantined to
  aftermath panels; the frozen case carries only pre-peak content.
- **Deterministic core.** Clustering given vectors, trigger predicates, regime
  tertiles, sentiment rules and uncertainty math are pure and reproducible.
- **Offline hermetic test suite.** 1,174 tests across four suites (948 backend,
  110 Evaluation, 81 RealBenchmark, 35 frontend) passed on 2026-12-13 with zero
  network.
- **Honest degradation.** Missing provider keys/layers become named empty
  states; triggers requiring missing inputs do not fire.
- **The per-dimension contract is inert by default.** Every similarity flag is
  off and the flag-off JSON payload is byte-identical; this is a safety property,
  proven at the serialization boundary, not a validation of the event layer.
- **Average linkage beats single linkage on the measured NVDA case** (43 vs 9
  threads; blob 164 vs 38 largest; median similarity ~0.79 vs 0.70).
- **Production clustering is stable under 80% subsampling** on every real
  symbol (ARI 0.865-1.000).

## Promising

Evidence points one way but does not close the question:

- **BBM as the pooling default.** It is never significantly worse and is
  significantly better than mean-pool and max-pair on SENTiVENT. On SENTiFM it
  is slightly behind several mechanisms with intervals that include zero.
- **0.75 as an operating point.** It sits in the stable B band, above the real
  article-level null p95, and near C's usable band - but it is not a calibrated
  universal constant.
- **Silhouette-selected average linkage.** The only synthetic method at least
  as good as production on every fixture, with no real-data validation.
- **Market-model aftermath adjustment.** Mathematics is unit-tested; real
  benchmark series are pending.
- **Multiplicity control in pair search.** The machinery is implemented and
  validated; the live family size is not measured.
- **FinBERT `[CLS]` as a companion event view.** Event AUC +0.100 [+0.012,
  +0.192] - a marginal lower bound that needs replication.
- **P5's closed taxonomy for coverage/type-level views.** Family F1 +0.105,
  but at a significant precision cost and without a subtype AUC gain.

## Unresolved

- **Are the triggers valid?** No measured precision/recall. The reference-label
  route failed its reliability gate; the alternative is a hybrid with a small
  human attribution sample.
- **Is 0.75 correct for real narratives?** Requires human thread labels on
  ~250-300 articles.
- **Does any pooling mechanism beat BBM?** Requires 100+ independent companies
  and a pre-registered paired test.
- **Does pre-event shape associate with post-event outcome?** The real event
  study had 5 usable events and no signal claim.
- **Can narrative origin be attributed?** The representation lacks author,
  canonical URL, lineage and amplification; a controlled study is designed but
  not run.
- **Is the relevance gate right?** Blocked: user overrides destroy the machine
  verdict, and the review queue is uncertain-only.
- **Is the production event dimension accurate?** The shipped extractor is a
  lexical proxy with no measured accuracy against human event labels; the
  validated 0.724 result used LLM event cards that production does not have.
- **Does event reranking help in production?** It is implemented behind a
  third flag and unvalidated on the lexical representation.
- **Does FinBERT `[CLS]` replicate as a companion event view?** One dataset,
  one model, marginal CI lower bound +0.012.

## Known limitations (not expected to disappear)

- **Descriptive, not predictive or causal.** Accepted product constraint
  (SCI-014). Aftermath is a description of a small, megacap-skewed registry.
- **Corpus holes are real.** GDELT is title-only; entity-anchored coverage
  starts unevenly (March 2026 for Cloud); small-cap ETFs can be empty upstream.
  Keyword fallback was measured and rejected as substring noise.
- **Relevance scores fit, not narrative.** 1.0 means "about this company in this
  category"; two 1.0 articles can describe different events.
- **One embedding model/snapshot.** Mechanism differences below the measured
  duplicate-text noise floor are not interpreted.
- **Quota-bound live use.** 10-20-minute investigations; ~100 provider-days per
  sweep; the free tier is the binding constraint, not compute.
- **Operational debt.** No frontend E2E harness; schema changes are procedural
  (migrations now exist, but apply with backups); full-suite timing flakes on
  strained machines; exchange codes are display-normalized, not preserved
  verbatim.
- **Similarity-layer debt.** Contracts are computed per request and not
  persisted; null percentiles are coarse with few pairs; stance, negation,
  temporal and framing remain unscored because the schema does not encode them;
  the event extractor's accuracy is unmeasured; the event dimension and rerank
  are not production-ready.
- **Documentation debt.** The tracked reference pages that described max-pair
  ranking were corrected, but residual product copy and comments remain
  (RES-001..RES-003), and Markdown is not committed by policy.

## Current system assessment

```mermaid
flowchart TB
    subgraph D["Demonstrated"]
        D1["cutoff integrity"]
        D2["hindsight separation"]
        D3["deterministic core"]
        D4["hermetic 1,174-test suite"]
        D5["honest degradation"]
        D6["average > single linkage (NVDA)"]
    end
    subgraph P["Promising"]
        P1["BBM default"]
        P2["0.75 operating point"]
        P3["silhouette candidate"]
        P4["market-model aftermath"]
    end
    subgraph U["Unresolved"]
        U1["trigger precision/recall"]
        U2["real human narrative labels"]
        U3["pooling superiority"]
        U4["event-study signal"]
        U5["origin attribution"]
        U6["relevance-gate accuracy"]
    end
    subgraph K["Known limitations"]
        K1["descriptive only"]
        K2["corpus holes"]
        K3["proxy labels"]
        K4["one embedding geometry"]
        K5["quota-bound"]
        K6["no frontend E2E"]
    end
    D --> P --> U
    K -.-> U
    classDef dem fill:#dcfce7,stroke:#166534,color:#14532d;
    classDef prom fill:#dbeafe,stroke:#1e40af,color:#1e3a8a;
    classDef unres fill:#fef3c7,stroke:#92400e,color:#78350f;
    classDef lim fill:#fee2e2,stroke:#991b1b,color:#7f1d1d;
    class D1,D2,D3,D4,D5,D6 dem;
    class P1,P2,P3,P4 prom;
    class U1,U2,U3,U4,U5,U6 unres;
    class K1,K2,K3,K4,K5,K6 lim;
```

The system is much stronger as an **instrument** (reconstruct, bound, stamp,
degrade honestly, test offline) than as an **empirical claim about markets**.
That asymmetry is deliberate and is the central finding of the documentation.

## Cross-references

- [Threats to validity](threats-to-validity.md) - why each limitation matters
- [Experiment index](experiment-index.md) - status per thread
- [What we would do next](what-next.md) - what would resolve each item
