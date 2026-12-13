# End-to-end pipeline comparison (old vs new)

<span class="status status-inconclusive">Inconclusive</span>

**Question.** Running the complete OLD production pipeline and the complete NEW architecture on the same articles, pairs, labels and seed: which dimensions actually improve, which stay equal, and which regress?

**Evidence.** `E2E_COMPARISON_REPORT.md` in the research worktree; machine-readable results `artifacts/mv-e2e-comparison.json`; script `experiments/event-representation/mv_e2e_comparison.py`.

## Hypothesis

The NEW architecture's event layer (symbolic family matching) and its rerank (raw shortlist -> symbolic) should improve event identity and retrieval, while the raw-embedding layers (company, topical) should stay equal. Any company-level gain is an open question, not an assumption.

## Data and sample

| Item | Value |
|---|---|
| Articles | SENTiVENT, the only dataset with embeddings in the durable store; 167-article study subset (up to 6 per company by SHA-256 of id), all 30 companies |
| Pairs | 13,861 non-duplicate pairs: 389 same-company, 517 subtype-positive, 11,624 type-related |
| Labels | Human annotations only (same event = subtype Jaccard >= 0.5; related = type Jaccard > 0; stance flip = shared subtype with opposite one-sided polarity; company positive = subtype-set Jaccard >= 0.5) |
| Splits | 5 company-disjoint folds (6 companies each) |
| Uncertainty | 1,000 company-cluster bootstrap resamples, 95% percentile; paired deltas resample companies once and score both pipelines on the same resample |
| Seed | 20261213 |
| Not evaluated | SENTiFM (6 embedded articles) and EDT (0 embedded): the new event layer also needs extracted cards, which exist only for the SENTiVENT study set |

## The two pipelines

| Stage | OLD (reconstructed at `1e11d17`, parent of the BBM work) | NEW |
|---|---|---|
| Document embedding | 1,000-char chunks, element-wise mean into one vector | same raw embedding for company/thread/retrieval; event cards add a symbolic layer |
| Thread clustering | average linkage @ 0.75 | average linkage @ 0.75 for company threads; symbolic @ 0.39 for the event layer |
| Company vector | mean-pooled article vectors | raw set of narrative vectors |
| Company similarity | **max article pair** (the old single score) | **BBM** over raw vectors, or symbolic family sets |
| Retrieval | raw single-vector ANN, no rerank | raw top-10 shortlist, then symbolic rerank |
| Dimensions | one score per article pair, one per company pair | per-dimension contract: company, event, topical, stance, plus honest nulls |

The old pipeline was **reconstructed from .NET source in Python**, not executed from the binary. Its outputs reproduce the published baselines exactly (raw subtype AUC 0.531, company 0.915, topical 0.715, retrieval P@5 0.820 / MAP 0.701, clustering purity 0.615 at 0.75), which is the evidence that the reconstruction is faithful. The benchmark embeddings are production-compatible by construction (same model, chunking and mean pooling as the production client).

## Results

### Article-level dimensions (13,861 pairs, company-cluster 95% CI)

| Dimension | Matcher | OLD | NEW | Delta | Direction |
|---|---|---|---:|---:|---:|---|
| Company identity (metadata) | metadata exact | 0.915 [0.895, 0.938] | **1.000 [1.000, 1.000]** | +0.085 | trivial - company is known metadata |
| Company identity (semantic) | lexical topical | 0.915 [0.895, 0.938] | **0.946 [0.925, 0.965]** | +0.031 | improved (p < 0.001), but lexical |
| Event identity | symbolic family set | 0.531 [0.470, 0.607] | **0.724 [0.659, 0.788]** | **+0.194** | improved (paired CI [+0.110, +0.250], p < 0.001) |
| Event identity (secondary) | event-unit BBM | 0.531 [0.470, 0.607] | 0.607 [0.533, 0.688] | +0.076 [+0.010, +0.132] | improved (p = 0.02) |
| Topical relatedness | raw cosine | 0.715 [0.688, 0.741] | 0.715 [0.688, 0.741] | 0.000 | equal (same matcher) |
| Stance (24 flips) | polarity Jaccard | 0.544 [0.382, 0.680] | 0.746 [0.580, 0.926] | +0.202 | directionally improved, underpowered |

AP point estimates: event 0.050 -> 0.157, BBM 0.077, topical 0.925 (unchanged). AP is prevalence-sensitive under cluster resampling, so its interval can exclude the full-set point estimate; the AUC intervals are the trustworthy ones.

### Retrieval (157 queries)

| Ranking | P@5 | P@10 | MAP |
|---|---:|---:|---:|
| OLD raw single-vector | 0.820 | 0.798 | 0.701 |
| NEW raw top-10 -> symbolic rerank | **0.855** | 0.798 | 0.703 |
| Delta | **+0.034 [+0.018, +0.052]** | +0.000 | +0.002 |

Paired bootstrap on P@5: **p < 0.001**. P@10 and MAP are not improved: the reranker only permutes the top 10, so it moves precision inside 5 but not much beyond. It is the only retrieval configuration with a CI excluding zero, and it survives a Bonferroni bound over the nine reranker comparisons in the architecture report.

### Clustering (average linkage, threshold matched per layer)

| Variant | Threshold | Clusters | Largest | Effective | Company purity | Subtype-disjoint merge | Type-disjoint merge |
|---|---:|---:|---:|---:|---:|---:|---:|
| OLD raw | 0.75 | 31 | 17 | 20.1 | **0.615** | 0.355 | 0.088 |
| NEW event-symbolic | 0.39 | 30 | 25 | 21.2 | 0.291 | **0.215** | **0.052** |
| Delta | | -1 | +8 | +1.2 | **-0.324** | **-0.140 (-39.5%)** | **-0.036 (-40.5%)** |

This is a **layer change, not a like-for-like regression**. The event layer exists to group events across companies, so it merges far fewer subtype-disjoint articles while deliberately giving up company purity. The architecture keeps raw for company/thread clustering; comparing the symbolic layer's purity against raw's would be a category error in either direction.

### Company-level similarity (435 pairs, 50 positives, size-matched, 10 draws)

| Mechanism | Pipeline | AUC [95% CI] | Spearman vs grade |
|---|---|---:|---:|
| Mean-pooled company cosine | OLD | 0.641 [0.520, 0.777] | +0.305 |
| Max-pair (the old single score) | OLD | 0.635 [0.512, 0.768] | +0.367 |
| Raw BBM | NEW | 0.652 [0.519, 0.799] | +0.412 |
| **Symbolic BBM** | NEW | **0.700 [0.576, 0.815]** | +0.361 |
| Event-unit BBM | NEW | 0.609 [0.474, 0.727] | +0.316 |

Paired deltas for symbolic BBM: vs max-pair **+0.065 [-0.090, +0.209], p = 0.47**; vs mean-pool **+0.059 [-0.117, +0.208], p = 0.46**. The point estimate favours the new pipeline, but the interval spans zero: **no company-level improvement is demonstrated** at 30 companies / 50 positives.

### Document-similarity separation (mean cosine by cell)

| Representation | Same-co same-event | Same-co diff-event | Cross same-event | Cross diff-event | Same-diff event gap | Within-company gap |
|---|---:|---:|---:|---:|---:|---:|
| OLD raw | 0.794 | 0.805 | 0.723 | 0.718 | **+0.006** | **-0.011** |
| NEW event-symbolic | 0.317 | 0.186 | 0.367 | 0.120 | **+0.243** | **+0.131** |
| NEW event-unit BBM | 0.748 | 0.739 | 0.736 | 0.721 | +0.015 | +0.009 |

The raw embedding does not separate same from different events (gap ~0, negative within a company); the symbolic family set does (+0.243); event-unit BBM barely does (+0.015).

## Uncertainty

- Company-level: 50 positives, 30 clusters - the paired CI spans [-0.09, +0.21] or wider. Underpowered.
- Stance: 24 flips, CI [0.58, 0.93].
- Event and retrieval gains have CIs excluding zero and a paired design; they are the strongest results.
- AP intervals are prevalence-sensitive and are not used for claims.

## Interpretation

- **Improved with CI evidence:** event identity (symbolic and BBM), retrieval P@5, company identity via the lexical matcher, document separation.
- **Equal:** topical relatedness, P@10, MAP.
- **Not demonstrated:** company-level similarity, stance.
- **Regressed by design:** company purity of the event-clustering layer.

There is no single end-to-end percentage. A weighted utility would need product weights that the owner has not given and the data cannot derive. For illustration only, equal weights over three shared article-level metrics give 0.689 -> 0.765 (+11.0%), but that drops company identity and company level entirely and would change under different weights. It must not be quoted as "the" improvement.

## Alternatives considered

| Alternative | Assessment |
|---|---|
| Quote a single weighted percentage | Rejected: weights are a choice, not a finding |
| Use company purity to judge the event layer | Rejected: category error - the layer is not for company threads |
| Treat max-pair as the new company score | Rejected: BBM has better point estimate and coverage-aware matching; max-pair was later removed |
| Use event-unit BBM as the event score | Rejected: 0.607 vs symbolic 0.724 |
| Evaluate SENTiFM/EDT end to end | Not possible without embeddings and extracted cards |

## Decision

No production change follows from this comparison. The measured conclusions feed the multi-view recommendation: keep raw for company/thread/retrieval; symbolic family set for event identity; event-unit BBM as embedded companion; no company-level mechanism change.

## Limitations

- One dataset (SENTiVENT); no temporal split (26 dated articles).
- The old pipeline is a reconstruction, not the .NET binary.
- Small samples: 167 articles, 30 companies, 517 subtype positives, 24 stance flips, 50 company-level positives.
- The company "semantic" matcher is lexical (0.946 drops to 0.809 when company names are removed).
- Negation/temporal are text-cue proxies; stance has 24 flips.
- Embeddings are production-compatible but generated by the research harness.
- No company-level gain; no ranking should be frozen from it.

## Reproduction

```powershell
cd experiments/event-representation
python mv_e2e_comparison.py
# -> artifacts/mv-e2e-comparison.json
```

No environment variable is needed; durable caches are read-only.

## Cross-references

- [Multi-view similarity architecture](multiview-architecture.md)
- [Narrative pooling](narrative-pooling.md)
- [Real-world benchmark](real-benchmark.md)
- [The per-dimension similarity layer](../../engineering/similarity-layer.md)
