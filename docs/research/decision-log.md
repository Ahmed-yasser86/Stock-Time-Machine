# Research decision log

A chronological ledger of dispositions. Each entry: what was decided, on what
evidence, and what it changed. Engineering decisions (migrations, caching,
rate limits) live in the [engineering decision log](../engineering/decisions.md).

## Ledger

| ID | Date | Decision | Evidence | Consequence |
|---|---|---|---|---|
| R-001 | 2026-09 | Average linkage replaces single linkage at 0.75 | NVDA A/B: 43/39 threads, blob 164 -> 38, median ~0.70 -> ~0.79 | shipped `9237116`; threshold pinned by test |
| R-002 | 2026-09 | Keep 0.75 | A/B: 0.70 under-splits/blobs, 0.80 fragments | operating point, not calibrated constant |
| R-003 | 2026-12-11 | Record the clustering evaluation as inconclusive | no real labels; synthetic A over-split, B-0.85 over-merge, C 0.776 | production unchanged; silhouette is an offline candidate |
| R-004 | 2026-12-11 | Reject the adaptive silhouette+stability selector | stability Spearman 0.151; 2W/4L and 0W/9L vs 0.75 | production unchanged |
| R-005 | 2026-12-11 | Do not center embeddings as a drop-in | real: ARI 0.02-0.25 vs production, 77% singletons, silhouette 0.138 vs 0.260 | representation experiment, not a cleanup |
| R-006 | 2026-12-11 | Reject LLM reference labels | Krippendorff alpha 0.4274 / 0.3498 < 0.6 gate | SCI-005 stays unmeasured; hybrid route defined |
| R-007 | 2026-12-11 | Keep the relevance gate, surface the census | precedence USER>AI>RULE; documented REGULATORY-on-health error | lone singletons never vote alone |
| R-008 | 2026-12-11 | Multiplicity control over all tested pairs | m counted before display; fitted null tail vs permutation; BH q=0.05 | pair search reports raw + adjusted p |
| R-009 | 2026-12-11 | Aftermath: fixed +5-day primary, market model with guardrails | pure math unit-tested; real series absent | SCI-001/003 experimental; NEEDS-LIVE |
| R-010 | 2026-12-11 | BBM remains the default pooling mechanism | 12 synthetic scenarios; real half-company proxy saturated | no production change |
| R-011 | 2026-12-12 | Rebuild the real benchmark on human-labelled corpora | SENTiVENT 288 docs, SENTiFM 432, EDT 502 prepared | RealBenchmark harness; per-dataset reporting |
| R-012 | 2026-12-12 | No pooled benchmark number | label semantics differ across datasets | per-dataset tables only |
| R-013 | 2026-12-12 | BBM not proven; keep it | SENTiVENT BBM 0.725 [0.621,0.821]; no alternative wins on both corpora | "BBM superiority NOT established" |
| R-014 | 2026-12-12 | Remove max-pair as a similarity mechanism | max-pair was a foil, not a winner; ANN is retrieval only | breaking API change; residuals RES-001..006 |
| R-015 | 2026-12-12 | Keep article weights for duplicates | sqrt +0.013 [-0.010,0.037]; unequal -0.033 [-0.109,0.016] | multiplicity fix recorded, not implemented |
| R-016 | 2026-12-13 | Build a two-audience documentation site with MkDocs Material | installed toolchain; static/accessible/GitHub-readable | this site; no production change |
| R-017 | 2026-12-13 | Remove max-pair as a similarity mechanism everywhere | final BBM phase: BBM never worse, max-pair never the winner | raw article-pair cosine is the retrieval gate only; `BestMatch` is BBM; breaking DTO change |
| R-018 | 2026-12-13 | FinBERT: reject E1, accept E2 narrowly as a companion event view, reject E3 | E1 -0.205 [-0.405,+0.004]; E2 event +0.100 [+0.012,+0.192]; E3 +0.024 [-0.015,+0.065] | no production change; symbolic stays the event primitive |
| R-019 | 2026-12-13 | Adopt a dimension-specific multi-view layer, not one fused vector | symbolic event 0.724; retrieval rerank +0.034; company-level CI spans 0 | engineering recommendation; thresholds per view |
| R-020 | 2026-12-13 | Keep P1; consider P5 taxonomy only for coverage/type views; no few-shot | P5 F1 +0.105 at precision -0.078; subtype AUC -0.017; few-shot no transfer | schema work is the next step, not more prompt wording |
| R-021 | 2026-12-13 | Ship the per-dimension contract behind default-off flags | flag-off payload byte-identical; event extractor accuracy unmeasured | contract plumbing ready for design review; event dimension and rerank NOT production-ready |
| R-022 | 2026-12-13 | Never quote a single end-to-end improvement percentage | event/retrieval improved, topical equal, company not demonstrated | a weighted utility is a product choice, not a finding |

## How to read the ledger

- **Status is not implied by the ID order.** R-003 (inconclusive) follows R-001
  (accepted) because the later study tested the earlier decision.
- **No entry is deleted.** If a later result supersedes one, it is added, not
  rewritten (e.g. the withdrawn "-0.068 BBM collapse" measurement is recorded
  as withdrawn in the clustering report).
- **A decision can be "keep".** Retaining the incumbent after a fair test is a
  result, not a lack of one.

## Cross-references

- [Experiment index](experiment-index.md)
- [Engineering decision log](../engineering/decisions.md)
- [Scientific rigor](scientific-rigor.md)
