# Thread clustering: average linkage

<span class="status status-accepted">Accepted</span>

**Question.** Does greedy agglomerative clustering with average linkage separate distinct narratives better than single linkage, at the same 0.75 cosine threshold?

**Evidence.** `docs/thread-clustering.md` (technical record), live NVDA/MSFT audits, `EmbeddingClustering_BridgePairDoesNotChainClusters`, `EmbeddingClustering_ThresholdIs075`.

## Hypothesis

Single linkage merges by *maximum* pairwise cosine. One bridge article above the bar can fuse otherwise weakly related subgroups, producing a mega-thread that is not one narrative. Average linkage merges by *mean pairwise* cosine, so every member must be reasonably close on average.

## Data and sample

- Two real NVDA windows: 2026-06-23 (172 cached vectors) and 2026-06-15 (150 vectors) - **322 vectors total**.
- The suspicious thread: 166 members in `nvidia · chip · china` on 2026-06-23. 164 of 166 members had retrievable titles.
- Audit of those 164 titles found **zero off-topic** articles but **three fused sub-narratives**: China/export controls (~42), GPU/hardware (~40), general AI (~72).
- Vectors came from the cached Gemini embeddings; no new embedding calls.

## Method

1. Reproduce the production merge (single linkage, 0.75).
2. Run strategies offline on the same cached vectors: single @0.75 (baseline), average @0.70/0.75/0.80, single @0.75 + coherence post-pass, single @0.80.
3. Measure cluster count, largest cluster, median internal pairwise similarity, share of pairs below 0.75, singleton rate, and whether the three known sub-narratives separate.
4. Rerun the harness in separate processes to check determinism.

## Metrics and results

| Strategy | Clusters (case 1 / 2) | Largest | Blob median | Pairs < 0.75 | Singletons | Separates the 3 sub-narratives? |
|---|---:|---:|---:|---:|---:|---|
| Single @0.75 (old) | 9 / 10 | 164 / 140 | 0.70 / 0.71 | 81% / 79% | 8 / 8 | No |
| Average @0.70 | 15 / 15 | 99 / 78 | 0.72 / 0.73 | 68% / 66% | 7 / 7 | No - still blobs |
| **Average @0.75** | **43 / 39** | **38 / 37** | **~0.79** | **~10-20%** | **22 / 18 (12-13%)** | **Yes, both cases** |
| Average @0.80 | 77 / 69 | 24 / 24 | ~0.82 | ~0-4% | 51 / 48 (30%+) | Yes, but fragmented |
| Single + post-pass | = average .75 | = | = | = | = | Redundant (bit-identical) |
| Single @0.80 | 45 / 41 | 114 / 97 | 0.73 | 66% / 63% | 35 / 32 | No - blob persists, members shed |

Supporting measurements:

- **Bridges:** 64 of 164 blob members (39%) averaged < 0.70 similarity to the rest - quantified chaining, not a hunch.
- **Merge log:** 165 merges descending 1.000 -> ~0.75; strongest rejected pairs at 0.747 / 0.739 / 0.732 - the old boundary was razor-thin.
- **Determinism:** harness rerun byte-identical across processes.
- **Runtime:** similarity matrix ~8 s per 174 articles in throwaway Python; clustering ~1 s. Experiment cost only, not a language comparison.

## Uncertainty and what it does not establish

- There is **no human ground truth** for these threads. The A/B measures whether the known sub-narratives separate and how coherent clusters are; it does not prove the clusters are *correct*.
- One company, two windows, one embedding snapshot.
- The singleton rate rose from 8 to 22. That is accepted honest output - articles with no above-threshold partner - not an error metric to minimize.
- Coherence is not meaning: a tight cluster can still be one narrative told twice.

## Alternatives considered

| Alternative | Why not chosen |
|---|---|
| Single linkage @0.75 | Measured chaining: 164-member blob, 81% of pairs below threshold |
| Single linkage + coherence post-pass | Bit-identical to average linkage, extra machinery |
| Average @0.70 | Under-splits into blobs |
| Average @0.80 | Fragments (30%+ singletons) |
| Complete linkage | Later synthetic evaluation: fixes rho-0.85 merge but fragments A and C |
| Adaptive/silhouette cut | Later evaluated; not adopted (see [adaptive threshold](adaptive-threshold.md)) |

## Final decision

Adopt **average linkage at 0.75**. One function changed (`ClusterSimilarity`: max -> mean). The threshold is pinned by `EmbeddingClustering_ThresholdIs075`; the chaining fixture fails on the old code by construction.

## Limitations

- No labelled ground truth; conclusions are structural.
- Two NVDA windows only.
- Downstream effects (sharper case vectors, better briefs) were *expected*, not separately measured. The one observed downstream effect is signal voting: the old blob cast one STRATEGY vote for three stories; isolated threads vote their own categories.

## Reproduction

```powershell
dotnet test backend/StockTimeMachine.Tests/StockTimeMachine.Tests.csproj --filter "FullyQualifiedName~EmbeddingClustering"
```

The original A/B harness was an offline throwaway script over cached vectors; its numbers are recorded in `docs/thread-clustering.md` because the vector export is not part of the repository.

## Cross-references

- [Clustering quality](clustering-quality.md) - the later, broader evaluation
- [Adaptive threshold](adaptive-threshold.md) - whether a data-driven cut is better
- [Reference: thread clustering](../../thread-clustering.md)
