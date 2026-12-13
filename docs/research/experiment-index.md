# Experiment index

Every research thread, with its status, the question it addresses, and the
strongest single number it produced. Statuses are assigned conservatively:
"inconclusive" means the evidence did not decide, not that the work failed.

## Status legend

<span class="status status-accepted">Accepted</span> evidence supports adoption (product change may still need owner approval) ·
<span class="status status-rejected">Rejected</span> measured and not adopted ·
<span class="status status-inconclusive">Inconclusive</span> no decisive winner; the incumbent is retained ·
<span class="status status-experimental">Experimental</span> implemented but not validated on real data ·
<span class="status status-diagnostic">Diagnostic</span> measured, no product change ·
<span class="status status-blocked">Blocked</span> waiting on labels, data or a decision.

## Main threads

| ID | Experiment | Question | Data | Status | Headline result |
|---|---|---|---|---|---|
| E-01 | [Thread clustering](experiments/thread-clustering.md) | average vs single linkage | 322 real NVDA vectors, 2 cases | <span class="status status-accepted">Accepted</span> | 43 coherent threads vs a 164-article blob; median similarity ~0.70 -> ~0.79 |
| E-02 | [Clustering quality](experiments/clustering-quality.md) | is 0.75 universally right? | synthetic fixtures + real structural | <span class="status status-inconclusive">Inconclusive</span> | A over-splits (5 threads, 0.333), B-0.85 over-merges (ARI 0.554), C 0.776; optima span 0.62-0.78 |
| E-03 | [Narrative pooling](experiments/narrative-pooling.md) | best set-to-set mechanism | synthetic 12 scenarios + real corpus | <span class="status status-inconclusive">Inconclusive</span> | BBM defensible default (synthetic AUC 0.983); real half-company proxy saturates and cannot rank |
| E-04 | [Real-world benchmark](experiments/real-benchmark.md) | which pooling mechanism matches human narrative labels? | SENTiVENT, SENTiFM, EDT | <span class="status status-inconclusive">Inconclusive</span> | SENTiVENT BBM 0.725 [0.621, 0.821]; no alternative beats BBM on both corpora |
| E-05 | [Adaptive threshold](experiments/adaptive-threshold.md) | can a data-driven cut beat 0.75? | synthetic threshold grid, 10 seeds | <span class="status status-rejected">Rejected</span> | stability Spearman 0.151 vs pair-F1; StabilityFirst 2W/4L, LargestStableK 0W/9L |
| E-06 | [Attribution](experiments/attribution.md) | can origin be attributed? | 24 controlled stories, 66 documents | <span class="status status-inconclusive">Inconclusive</span> | model 0.800 F1 vs rules 1.000; representation gain 0.048 < 0.05 epsilon |
| E-07 | [Signal reference study](experiments/signal-reference-study.md) | do triggers have measured precision/recall? | 30 units, 3 LLM lenses | <span class="status status-rejected">Rejected</span> | Krippendorff alpha 0.4274 / 0.3498, gate 0.6 |
| E-08 | [Event study](experiments/event-study.md) | do pre-event shapes associate with CAR? | planted + null fixtures; real SEC anchors | <span class="status status-experimental">Experimental</span> | planted AUC 0.980 vs null 0.546; real 5 events, no signal claim |
| E-09 | [Aftermath](experiments/aftermath.md) | what followed, benchmark-adjusted? | registry cases + SPY/sector ETF | <span class="status status-experimental">Experimental</span> | fixed 5-day horizon and market model implemented and tested; real series NEEDS-LIVE |
| E-10 | [Statistical audit](experiments/statistical-audit.md) | are the statistical surfaces calibrated? | 1,083 article vectors, 13 symbols, one live window | <span class="status status-diagnostic">Diagnostic</span> | 0.70 = 95.6th null percentile; 11 of 22 regime pairs survive a block null; weights stable |
| E-11 | [Structural invariance](experiments/structural-invariance.md) | is the structure stable under resampling? | real corpus partition | <span class="status status-accepted">Accepted</span> | bootstrap ARI 0.922 (p5 0.779); silhouette 0.762 vs null -0.070 (p=0.005) |
| E-12 | [FinBERT evaluation](experiments/finbert-evaluation.md) | does FinBERT add signal? | 167 SENTiVENT articles, 13,861 pairs | <span class="status status-rejected">E1 Rejected</span> <span class="status status-accepted">E2 Accepted narrowly</span> <span class="status status-inconclusive">E3 No gain</span> | polarity below chance on the existing stance probe; `[CLS]` event AUC +0.100 [+0.012, +0.192]; no fusion gain |
| E-13 | [End-to-end comparison](experiments/end-to-end-comparison.md) | old vs new complete pipeline | 167 articles, 30 companies | <span class="status status-inconclusive">Inconclusive</span> | event +0.194 (p<0.001), P@5 +0.034 (p<0.001), topical equal, company-level +0.065 (CI spans 0) |
| E-14 | [Multi-view architecture](experiments/multiview-architecture.md) | one fused score or per-dimension views? | 167 articles, 11 views + oracle | <span class="status status-inconclusive">Inconclusive</span> <span class="status status-accepted">Event view accepted</span> | symbolic event 0.724 [0.659, 0.788]; retrieval rerank +0.034; no company-level gain |
| E-15 | [Production integration](experiments/production-integration.md) | can the contract ship safely? | production code + 1,174 tests | <span class="status status-experimental">Experimental</span> | flags default off; flag-off payload byte-identical; event extractor accuracy unmeasured |
| E-16 | [Prompt engineering P1-P5](experiments/prompt-engineering.md) | does better prompting improve extraction? | 835 extraction calls, 5 variants | <span class="status status-rejected">Rejected (primary)</span> <span class="status status-accepted">P5 coverage only</span> | P5 family F1 +0.105 [+0.074, +0.138] at precision -0.078; no subtype AUC gain |

## Backlog scientific items (SCI-00x)

| ID | Item | Status | Evidence / gap |
|---|---|---|---|
| SCI-001 | Aftermath returns not benchmark-adjusted | <span class="status status-experimental">Experimental</span> | implemented and unit-tested; real SPY/ETF series NEEDS-LIVE (see E-09) |
| SCI-002 | Resemblance thresholds tuned in-sample | <span class="status status-diagnostic">Diagnostic</span> | 0.70 = 95.6th percentile (FPR 4.38%); 0.85 = 99.88th (0.12%) |
| SCI-003 | Variable reaction horizon | <span class="status status-experimental">Experimental</span> | fixed +5 trading-day primary; incomplete cases counted |
| SCI-004 | Registry small and megacap-skewed | <span class="status status-partial">Partial</span> | curated overlay 20 -> 24, 11/11 GICS sectors; >=3y history NEEDS-LIVE |
| SCI-005 | Triggers have no measured precision/recall | <span class="status status-rejected">Rejected</span> | reference-label route failed its gate (see E-07) |
| SCI-006 | Regime overlap has no chance baseline | <span class="status status-diagnostic">Diagnostic</span> | median kappa -0.013; 22 naive-significant vs 11 block-null-significant pairs |
| SCI-007 | Uncertainty weights judgmental | <span class="status status-diagnostic">Diagnostic</span> | live 44.2 reproduced; LHS Spearman min 0.9945; ~1% band changes |
| SCI-008 | z-score detector assumes normality | <span class="status status-diagnostic">Diagnostic</span> | 665 days: 50 classic vs 71 robust flags, 45 overlap; expected false positives 30.26 |
| SCI-009 | Relevance gate unvalidated vs humans | <span class="status status-blocked">Blocked</span> | evaluator exists; USER override destroys the machine verdict; no sampled review set |
| SCI-010 | Sentiment calibration untested | <span class="status status-partial">Partial</span> | calibration diagnostic implemented; live numbers NEEDS-LIVE |
| SCI-011 | No inter-rater or ground-truth study | <span class="status status-blocked">Blocked</span> | needs human raters |
| SCI-012 | Embedding model not pinned | <span class="status status-accepted">Accepted</span> | model id stamped on narrative, cross-thread and hype outputs; config-sensitive tests |
| SCI-013 | Pair search has no multiplicity control | <span class="status status-partial">Partial</span> | m counted before display; fitted null tail; BH q=0.05; live m NEEDS-LIVE |
| SCI-014 | Descriptive, not predictive (accepted constraint) | <span class="status status-accepted">Accepted</span> | product boundary, not a defect |
| SCI-015 | Cosine thresholds not comparable across representations | <span class="status status-diagnostic">Diagnostic</span> | article FPR@0.70 1.82%; thread 6.50%; company-pooled 100% |

## Where the numbers live

Each experiment page names its artifact. The short version:

- Research reports in the repository: `CLUSTERING_EVALUATION.md`,
  `REAL_DATA_EVALUATION.md`, `BENCH_RESUME_REPORT.md`,
  `ATTRIBUTION_INVESTIGATION.md`, `docs/SCIENTIFIC_AUDIT.md`,
  `docs/narrative-similarity-benchmark.md`.
- Research-worktree reports (not committed): `MULTIVIEW_REPORT.md`,
  `ARCHITECTURE_IMPLEMENTATION_REPORT.md`, `ARCHITECTURE_RECOMMENDATION.md`,
  `FINBERT_EVALUATION.md`, `PROMPT_STUDY_REPORT.md`,
  `PRODUCTION_INTEGRATION_REPORT.md`, `E2E_COMPARISON_REPORT.md`.
- Machine artifacts (external, not committed): the benchmark
  `manifest.json`, `report.json`, `units.jsonl`, `pairs.jsonl`,
  `embedding-cache.jsonl` under `<artifacts>/benchmark/`.
- Task-level status: `BACKLOG.md` (single source of truth for items).
