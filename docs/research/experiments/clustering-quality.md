# Clustering quality and threshold calibration

<span class="status status-inconclusive">Inconclusive</span>

**Question.** Is the production average-linkage partition at 0.75 reliable across narrative geometries, and does any alternative method measurably improve it?

**Evidence.** `CLUSTERING_EVALUATION.md` (synthetic harness, commits `08827ab`, `4143437`), `REAL_DATA_EVALUATION.md` section 4 (real structural run), `BACKLOG.md` entry "Clustering-quality evaluation".

## Data statement

The first evaluation ran **without the real corpus**, so every number in its main tables is **synthetic**. A later run measured *structural* properties on the real corpus (640 articles, 7 companies) **without labels**. The two are never mixed: synthetic tables answer "does the method recover a known truth?", real tables answer "is it stable?".

## Design

**Generative model** (deterministic from a seed, 64-d): each narrative has a center built from shared vocabulary plus an orthogonal narrative axis, so between-narrative cosine is a controlled parameter `rho`. An article is `normalize(center + spread*Gaussian + style*styleVector + event*eventAxis)`.

| Fixture | Declared structure | Pre-declared expectation |
|---|---|---|
| **A** | one narrative, 12 articles, spread 0.2-1.2 | 1 thread; ARI >= 0.7; over-split <= 0.25 |
| **B** | 3 narratives, rho sweep, volume sweep, optional bridge | 3 threads while rho <= 0.75 |
| **C** | mixed: broad family with sub-threads, wire copies, outliers, roundups | thread ARI >= 0.5; family ARI >= thread ARI; duplicates collapse; outliers not absorbed |

Metrics: ARI on the scored subset, article-pair precision/recall/F1, over-split, over-merge, cluster count, singleton/noise share, threshold stability (range where ARI = 1). Cluster count is reported but never used as a verdict.

Ten seeds per scenario, median aggregation, threshold grid 0.55-0.95 step 0.01.

??? note "Metric definitions, exactly as the harness computes them"
    - **ARI:** adjusted Rand index on the scored subset (chance-corrected).
    - **Pair-F1:** article-pair precision/recall/F1, micro over all pairs.
    - **Over-split:** mean per true narrative of `1 - largest predicted share`.
    - **Over-merge:** `1 - size-weighted purity` of predicted clusters.
    - **Singleton share:** predicted clusters of size one / all predicted clusters.
    - **Threshold stability:** length of the interval of thresholds where ARI = 1.

## Results: production at 0.75

<figure class="chart" markdown>
![Average-linkage clustering at 0.75: adjusted Rand index by fixture](../../assets/charts/clustering_ari.svg)
<figcaption>ARI against declared truth. Fixture A has one true cluster, where ARI is degenerate; its 0.000 is not a quality score.</figcaption>
</figure>

| Fixture | ARI @0.75 | pair-F1 | over-split | over-merge | threads | ARI = 1 range | best F1 |
|---|---:|---:|---:|---:|---:|---|---:|
| A | 0.000 | 0.596 | **0.333** | 0 | 5 | none | 0.909 @0.55 |
| B rho 0.65 | 1.000 | 1.000 | 0 | 0 | 3 | 0.59-0.85 | 1.000 |
| B rho 0.75 | 1.000 | 1.000 | 0 | 0 | 3 | 0.68-0.85 | 1.000 |
| B rho 0.80 | 1.000 | 1.000 | 0 | 0 | 3 | 0.72-0.85 | 1.000 |
| B rho 0.85 | **0.554** | 0.730 | 0 | **0.333** | 2 | 0.77-0.85 | 1.000 @0.77 |
| B vol 3 | 1.000 | 1.000 | 0 | 0 | 3 | 0.68-0.86 | 1.000 |
| B vol 30 | 1.000 | 1.000 | 0 | 0 | 3 | 0.67-0.85 | 1.000 |
| B + bridge | 1.000 | 1.000 | 0 | 0 | 3 | 0.69-0.85 | 1.000 |
| C | 0.776 | 0.810 | 0.043 | 0 | 10 | **0.59-0.62** | 1.000 @0.59 |

Two opposite errors in one run: A over-splits (within-narrative median 0.717 is already below 0.75), B-rho0.85 over-merges (cross median 0.772 vs within 0.884, only a 0.112 gap).

<figure class="chart" markdown>
![Threshold ranges where ARI equals one per fixture](../../assets/charts/clustering_threshold_ranges.svg)
<figcaption>The perfect ranges for C (0.59-0.62) and B-rho0.85 (0.77-0.85) are disjoint: no single threshold is optimal everywhere.</figcaption>
</figure>

## Results: held-out calibration

Calibration on B seeds, evaluation on held-out B seeds and a held-out *regime* C:

| Configuration | calibrated t* | held-out F1 @t* | F1 @0.75 | ARI @t* | ARI @0.75 |
|---|---:|---:|---:|---:|---:|
| rho 0.85 vol 10 | 0.78 | 1.000 | **0.576** | 1.000 | **0.222** |
| GLOBAL (one cut for B) | **0.78** | 1.000 | 0.939 | 1.000 | 0.889 |
| **HELD-OUT REGIME C** | 0.78 | **0.750** | 0.810 | **0.710** | 0.776 |

The global cut fixes B-rho0.85 but *degrades* C. One global threshold is not a universal optimum; 0.75 is a compromise.

## Results: alternatives (fixture C, median over 10 seeds)

| Method | ARI | pair-F1 | over-split | over-merge | threads |
|---|---:|---:|---:|---:|---:|
| silhouette + avg | **1.000** | **1.000** | 0.000 | 0.000 | 7 |
| average @0.65 | 0.923 | 0.936 | 0.014 | 0.000 | 8 |
| **average @0.75 (production)** | 0.776 | 0.810 | 0.043 | 0.000 | 10 |
| single @0.75 | 0.677 | 0.746 | 0.014 | 0.138 | 7 |
| complete @0.75 | 0.657 | 0.701 | 0.071 | 0.000 | 12 |
| two-stage 0.65/0.80 | 0.651 | 0.696 | 0.071 | 0.000 | 12 |
| average @0.85 | 0.562 | 0.611 | 0.121 | 0.000 | 15 |
| centered + avg @0.75 | 0.521 | 0.571 | 0.129 | 0.000 | 17 |
| Otsu + avg | 0.228 | 0.449 | 0.000 | **0.448** | 4 |
| density-MST k5 min3 | 0.209 | 0.421 | 0.000 | **0.517** | 1 |

No method wins everywhere. Silhouette is the only one at least as good as production on every fixture and strictly better on A and C - but it is an adaptive cut with its own failure modes (0 by convention for k=1 and all-singletons), and it had no real validation.

## Results: real corpus, structural only

No human labels exist, so the production partition is the reference and only self-consistency is reported:

| Symbol | Articles | Production clusters | Subsample ARI | Split | Merge | Centered ARI | Density ARI | Two-stage ARI |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| AAPL | 104 | 41 | 0.972 | 0.009 | 0.035 | 0.152 | 0.000 | 0.628 |
| AMZN | 38 | 15 | 1.000 | 0.000 | 0.000 | 0.129 | 1.000 | 0.711 |
| META | 138 | 43 | 0.954 | 0.017 | 0.035 | 0.068 | 1.000 | 0.731 |
| MSFT | 148 | 56 | 0.875 | 0.036 | 0.052 | 0.059 | 0.000 | 0.542 |
| NFLX | 33 | 15 | 1.000 | 0.000 | 0.000 | 0.246 | 1.000 | 0.793 |
| NVDA | 152 | 39 | 0.865 | 0.027 | 0.080 | 0.020 | 0.000 | 0.519 |
| TSLA | 27 | 10 | 0.923 | 0.028 | 0.021 | 0.082 | 0.000 | 0.479 |

What this supports: production is stable to 80% subsampling (ARI >= 0.865); centering fragments threads (77% singletons at 0.75, lower silhouette); density and two-stage produce materially different partitions. What it cannot support: which partition is *correct*. That needs labels.

## Pre-declared expectations vs actual

| Fixture | Declared | Actual | Verdict |
|---|---|---|---|
| A | 1 thread; ARI >= 0.7; over-split <= 0.25 | 5 threads; ARI 0.000; over-split 0.333 | **Deviation** |
| B rho <= 0.75 | 3 threads | 3 threads, ARI 1.000 | pass |
| C | thread ARI >= 0.5 | 0.776 | pass |
| C | family ARI >= thread ARI | 0.533 < 0.776 | **Deviation (ill-posed)** |
| C | duplicates collapse; outliers not absorbed | over-split 0.043, over-merge 0 | pass at aggregate |

Both deviations are kept rather than rewritten. A's expectation was too optimistic for its spread distribution; family ARI is ill-posed because family truth is deliberately coarser.

## Downstream: does threshold placement move BBM?

| Threshold | threads | BBM (articles) | BBM (sqrt) | BBM (wire duplicates added) | Mean-pool |
|---|---:|---:|---:|---:|---:|
| truth | 7 | 0.722 | 0.669 | 0.774 | 0.866 |
| 0.65 | 7 | 0.728 | 0.679 | 0.776 | 0.860 |
| **0.75** | 10 | **0.721** | 0.689 | 0.772 | 0.859 |
| 0.85 | 15 | 0.710 | 0.705 | 0.766 | 0.860 |

BBM moves within 0.021 across 0.60-0.85 and is within 0.001 of the truth-clustering value at 0.75. Duplicate mass, not threshold, is the bigger downstream issue (+0.051 when wire copies are added).

## Interpretation

- 0.75 is **defensible as an operating point**, not as a calibrated constant.
- The two dominant failures are over-splitting broad narratives and over-merging shared-vocabulary narratives.
- Chaining is not the current problem (average linkage resists it); residual error is threshold/spread.
- Representation admits a perfect threshold per fixture (best F1: A 0.909, B 1.000, C 1.000), so most error is threshold placement - but no single threshold works across regimes because geometry scale changes.

## Final decision

**Production unchanged.** Silhouette-cut average linkage is the only measured improvement worth an offline real-corpus trial, and it was not adopted. Centered representations were rejected as a drop-in. Duplicate multiplicity handling is recommended but not implemented.

## Limitations

- All main results synthetic; the generative model is plausible but not the Gemini geometry.
- No real company/sector/time held-out split with labels.
- ARI is degenerate for single-narrative truth.
- No timing measured for alternatives; costs are asymptotic.
- BBM impact uses one synthetic company pair - a mechanism demonstration, not a magnitude.

## Reproduction

```powershell
dotnet run --project backend/StockTimeMachine.Evaluation -c Release -- --clustering
dotnet test backend/StockTimeMachine.Evaluation.Tests/StockTimeMachine.Evaluation.Tests.csproj --filter "FullyQualifiedName~Clustering"
```

Config: seed 20261211, 64-d, 10 seeds/scenario, threshold grid 0.55-0.95 step 0.01, min cluster size 3, kNN 5, two-stage 0.65/0.80.

## Cross-references

- [Thread clustering](thread-clustering.md)
- [Adaptive threshold](adaptive-threshold.md)
- [Structural invariance](structural-invariance.md)
