# Structural invariance battery

<span class="status status-accepted">Accepted</span>

**Question.** Is the narrative partition a stable property of the corpus, or an artifact of one clustering run - and do duplicates, thresholds or representation choices change the structure more than resampling does?

**Evidence.** `BACKLOG.md` entry "Structural invariance battery" (isolated, merged); code `backend/StockTimeMachine/Application/Analysis/StructuralInvariance.cs`; tests in the main suite.

## What was measured

The battery runs on the real corpus partition (production average linkage at 0.75) and asks five questions:

| Component | Method | Question |
|---|---|---|
| Bootstrap stability | 50 subsamples at 80% of articles, recluster, ARI vs full partition | does the partition survive resampling? |
| Split/merge invariance | compare partitions under controlled splits and merges | is the structure hierarchical or arbitrary? |
| Threshold sweep | thresholds across the grid | how many threads at each cut? |
| Duplicate impact | exact and near-duplicate dedup (cosine 0.9995), compare mass and target similarity | how much does repetition inflate prevalence and similarity? |
| Cross-company separation | mean silhouette of company labels vs 200 label permutations | are companies separated better than chance? |

Code constants verified in source: seed **20261211**, threshold **0.75**, near-duplicate cosine **0.9995**, **50** stability samples, **200** separation permutations, 80% subsample.

## Results

| Measure | Result |
|---|---|
| Bootstrap ARI | **mean 0.922**, 5th percentile **0.779** |
| Split/merge | invariant |
| Threshold sweep | 3 -> 33 threads across the sweep |
| Duplicate similarity inflation | **x2.46** |
| Silhouette separation | **0.762** observed vs **-0.070** null mean, **p = 0.005** |
| Reruns | byte-identical |

The bootstrap ARI says the partition is stable under losing 20% of articles. The separation test says company labels are far better separated than a permutation of the same labels - the clusters are not random with respect to company. Duplicates, by contrast, move similarity far more than resampling does.

## Interpretation

- The partition is **stable**, and it is **company-associated** beyond chance.
- Stability is not correctness: a consistently wrong partition is still stable. No human labels exist, so this battery cannot say the threads are semantically right.
- Duplicate mass is the largest measured distortion (x2.46 similarity inflation), which is why multiplicity handling is the top recorded follow-up.

## Final decision

The battery is accepted as an isolated research result and merged. Production clustering was not changed by it.

## Limitations

- No human ground truth; company labels are a proxy for semantic separation.
- Duplicate identity depends on a threshold, and the codebase uses more than one constant (0.999 in cross-thread display, 0.9995 here). "Duplicate" is therefore not one definition - a genuine source of inconsistency.
- Threshold sweep counts clusters; it does not score them.
- One embedding snapshot.

## Reproduction

The battery is part of the isolated analysis tooling; it is exercised through the main test suite. The reported aggregate numbers are recorded in `BACKLOG.md`; the full report is not part of this checkout.

## Cross-references

- [Clustering quality](clustering-quality.md)
- [Thread clustering](thread-clustering.md)
- [Threats to validity](../threats-to-validity.md)
