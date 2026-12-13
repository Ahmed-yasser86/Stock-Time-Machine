# Narrative pooling mechanisms

<span class="status status-inconclusive">Inconclusive</span>

**Question.** A company's narrative is a weighted *set* of narrative vectors, not one pooled vector. Which set-to-set mechanism best recovers a human judgement that two companies are telling an overlapping story?

**Evidence.** `REAL_DATA_EVALUATION.md` section 3 (real corpus); `BACKLOG.md` "Validation wave" summary for the synthetic study (the standalone report is not in this checkout); `CLUSTERING_EVALUATION.md` section 4.5 (downstream sensitivity).

## Mechanisms

Mean-pool, Sinkhorn, partial OT, unbalanced OT, bidirectional best match (BBM), hybrid refinement, MMD-cosine, weighted Jaccard, Chamfer, max-pair. Each embeds a different assumption:

- **Mean-pool** treats the narrative as its average topic - one vector.
- **Max-pair** treats it as its single strongest link - blind to coverage.
- **BBM** matches each vector to its best counterpart in both directions, so a shared sub-story must be mutual.
- **Hybrid** combines a coarse and a fine view.
- **Weighted Jaccard** compares support sets.

## Synthetic study (summary only)

The recorded conclusion: BBM was a defensible default with AUC **0.983 [0.972, 0.991]**, tied on AUC, tied-lowest FDR among high-power mechanisms at **10.4%**, no saturation, and a shared/specific decomposition. Mean pooling was structurally wrong (one broad narrative scored as three distinct: 1.000; outlier collapse 1.000 -> 0.03). Unbalanced OT led AUC (0.989) but had 18.7% FDR and saturation.

!!! warning "Provenance"
    These synthetic numbers come from the backlog summary. The full pooling report
    is not present in this checkout, so they are **not independently re-derived here**.
    The real-data numbers below are from a present report.

## Real corpus: what each column can and cannot mean

Real cluster sets: **640 articles, 7 companies**, cluster counts
`AAPL:41 AMZN:15 META:43 MSFT:56 NFLX:15 NVDA:39 TSLA:10`, zero cross-symbol
near-duplicates at cosine >= 0.999.

### Discrimination

| Mechanism | Synthetic pooled AUC (truth oracle) | Real half-company AUC (identity proxy) | Synthetic subsample rho | Real subsample rho |
|---|---:|---:|---:|---:|
| unbalanced-ot | 0.989 | 0.824 [0.778, 0.866] | 0.904 | 0.888 |
| chamfer | 0.985 | 1.000 [1.000, 1.000] | 0.891 | 0.977 |
| bidirectional-best-match | 0.983 | 1.000 [1.000, 1.000] | 0.893 | 0.977 |
| partial-ot | 0.975 | 1.000 [1.000, 1.000] | 0.827 | 0.964 |
| weighted-jaccard | 0.972 | 0.996 [0.989, 1.000] | 0.913 | 0.674 |
| hybrid-refinement | 0.970 | 0.995 [0.988, 1.000] | 0.905 | 0.406 |
| sinkhorn | 0.955 | 1.000 [1.000, 1.000] | 0.792 | 0.960 |
| mean-pool | 0.921 | 1.000 [1.000, 1.000] | 0.836 | 0.994 |
| mmd-cosine | 0.806 | 1.000 [1.000, 1.000] | 0.754 | 0.988 |

**The real column is not an accuracy score.** Two random halves of the same company are compared against halves of different companies; that measures *company identity*, not narrative sharing. Six of nine mechanisms saturate at 1.000 over 140 pairs, so it cannot rank them. It only flags unbalanced OT (0.824) as the one mechanism that fails to separate identities at the ceiling. The synthetic AUC uses a generated shared-mass oracle and is not the same quantity.

### Cross-company score scale (no labels)

| Mechanism | Raw median (p95) | Centered median (p95) |
|---|---:|---:|
| unbalanced-ot | 1.000 (1.000) | 0.024 (0.053) |
| mean-pool | 0.880 (0.929) | -0.106 (0.062) |
| sinkhorn | 0.843 (0.861) | 0.510 (0.524) |
| mmd-cosine | 0.813 (0.894) | 0.577 (0.755) |
| chamfer | 0.743 (0.797) | 0.162 (0.241) |
| bidirectional-best-match | 0.743 (0.796) | 0.159 (0.240) |
| partial-ot | 0.686 (0.722) | 0.030 (0.052) |
| hybrid-refinement | 0.302 (0.388) | 0.000 (0.007) |
| weighted-jaccard | 0.059 (0.117) | 0.000 (0.007) |

Without narrative labels there is no "correct" direction: a low cross-company score can mean discriminative, or can mean the mechanism returns near-zero for everything. BBM is below mean-pool raw (0.743 vs 0.880) and above it centered (0.159 vs -0.106), so this table crowns no winner.

### Null calibration on real pairs (8 capped company pairs x 99 permutations)

| Mechanism | Decoy-null KS | Decoy-null FPR@5% | Decoy-null median z | Rotation-null KS | Rotation-null median z |
|---|---:|---:|---:|---:|---:|
| bidirectional-best-match | 0.232 | 0.000 | 0.040 | 1.000 | 35.586 |
| mean-pool | 0.340 | 0.000 | 0.650 | 1.000 | 26.897 |
| mmd-cosine | 0.338 | 0.000 | 0.584 | 0.500 | 0.000 |
| unbalanced-ot | 0.250 | 0.000 | 0.201 | 1.000 | 355.055 |
| partial-ot | 0.260 | 0.000 | -0.055 | 1.000 | 87.271 |
| sinkhorn | 0.260 | 0.000 | -0.054 | 1.000 | 27.121 |
| chamfer | 0.232 | 0.000 | 0.039 | 1.000 | 36.511 |
| hybrid-refinement | 0.248 | 0.000 | 0.086 | 0.500 | 0.000 |
| weighted-jaccard | 0.244 | 0.000 | 0.017 | 0.500 | 0.000 |

The **count-matched decoy null is the defensible one**. The **rotation null is anti-conservative** on real embeddings (median z in the tens to hundreds), reproducing a documented negative result. The synthetic calibration (rotation null with truth labels) cannot be transferred: BBM's synthetic KS 0.197 with FPR 0.045 and median positive z 5.42, versus a real decoy null near z=0 with zero false positives. That is a property of the null, not evidence BBM improved.

## Downstream threshold sensitivity

From the clustering study: across 0.60-0.85 BBM moved <= 0.021, mean-pool was flat, hybrid was the most threshold-sensitive (0.479 -> 0.334), and sqrt weights moved opposite to article weights because they discount inflated threads.

## Interpretation

- The synthetic study favors BBM as a robust default; it does not show it is best.
- The real half-company proxy saturates and cannot rank mechanisms. Reporting it as an accuracy score would be misleading.
- The rotation null is invalid on real embeddings; the decoy null is conservative.
- Mean pooling is structurally risky (a broad narrative can look like several distinct ones), but on the real identity proxy it saturates like the rest.

## Final decision

**BBM stays the production default.** No mechanism was shown significantly better on real narratives. The real benchmark (next page) is the human-labelled test of this question.

## Limitations

- No human narrative-sharing labels on the real corpus.
- Half-company identity is not narrative similarity.
- One embedding snapshot; synthetic geometry is not the real geometry.
- The standalone synthetic report is absent from this checkout.

## Reproduction

```powershell
dotnet run --project backend/StockTimeMachine.Evaluation --no-build -- <corpusDir> <out.json> --permutations=99 --bootstrap=200 --seed=20261211
```

## Cross-references

- [Real-world benchmark](real-benchmark.md) - the labelled follow-up
- [Clustering quality](clustering-quality.md)
- [Decision log](../decision-log.md) R-010
