# Adaptive clustering threshold

<span class="status status-rejected">Rejected</span>

**Question.** Can a data-driven threshold - silhouette-selected, stabilized by bootstrap resampling - beat the fixed 0.75 cosine cut?

**Evidence.** `BACKLOG.md` entry "Adaptive clustering threshold" (research result, merged as `1e11d17`, no production change). The standalone report is not present in this checkout.

## Hypothesis

A fixed threshold hides two opposite errors (over-split on broad narratives, over-merge on shared vocabulary). If the similarity distribution carries the right cut, selecting it per window should dominate a constant. Bootstrap stability should protect against a noisy silhouette choice.

## Data and sample

- Synthetic threshold grid over the clustering fixtures; 99 threshold cells scored.
- No human labels; truth is the fixture's declared partition.
- Real corpus and human narrative labels absent.

## Methods compared

| Method | Rule |
|---|---|
| Fixed 0.75 | production incumbent |
| Silhouette-only | cut at the best silhouette over the hierarchy |
| Silhouette + bootstrap stability | among high-silhouette cuts, prefer one stable under resampling |
| Stability-first | maximize stability, silhouette as tie-break |
| Largest stable k | take the largest stable cluster count |

Metrics: ARI, pair-F1, over-split, over-merge, stability, and Spearman between each selector's ranking and pair-F1.

## Results

| Measurement | Value |
|---|---|
| Threshold cells with stability >= 0.95 | 82 of 99 |
| Median Spearman(stability, pair-F1) | **0.151** |
| Median Spearman(silhouette, pair-F1) | **0.777** |
| Selections changed by the stability constraint (`s_min = 0.80`) | 2 of 110 (1 win, 1 loss) |
| Stability-first vs fixed 0.75 | **2W / 4L** |
| Largest-stable-k vs fixed 0.75 | **0W / 9L** |
| Silhouette-only vs fixed 0.75 | 3W / 2L / 6T |

Silhouette-only is the only variant that does not lose on balance. It still over-splits single-narrative data and merges all-singleton data, because silhouette is 0 by convention in both cases.

## Interpretation

Stability is nearly uninformative about partition quality here: it is high almost everywhere (82/99 cells), so it cannot discriminate. The stability constraint changed almost nothing and lost more than it won. Silhouette tracks quality much better but is not a reliable selector on its own.

## Alternatives considered

- A two-stage family/thread threshold: the family-level second pass over-fragmented the mixed fixture.
- Density-based cuts: regressions on the mixed fixture.
- Centered representation: rejected as a drop-in because it changes the similarity scale.

## Final decision

**Reject the adaptive silhouette + stability selector.** Silhouette-only remains an offline-trial candidate, not a winner.

## What would reopen it

- 250-300 human-labelled articles (estimated 6-8 h).
- Special handling for k = 1 and all-singleton partitions.
- A stability measure that actually varies across thresholds.

## Limitations

- Synthetic only; no real corpus or labels.
- Fixture geometry is a model, not the Gemini embedding geometry.
- Stability was computed on a finite resample count.
- No per-method timing.

## Cross-references

- [Clustering quality](clustering-quality.md)
- [Decision log](../decision-log.md) R-004
- [Engineering decision log](../../engineering/decisions.md) D-004
