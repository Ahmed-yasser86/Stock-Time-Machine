# Statistical calibration audit

<span class="status status-diagnostic">Diagnostic</span>

**Question.** Are the statistical surfaces the product already shows - resemblance thresholds, regime agreement, uncertainty weights, the z-score detector, cosine cuts across representations - calibrated, or merely plausible?

**Evidence.** `docs/SCIENTIFIC_AUDIT.md` (statistics batch); `BACKLOG.md` SCI wave table; reproducible runner `backend/StockTimeMachine.Analysis/` and tests (`ScientificAnalysisPrimitivesTests`, `ScientificAnalysisDetectionTests`, `ScientificAnalysisCalibrationTests`).

## Corpus and reproducibility

Read-only exports of the live corpus, not the database itself:

| File | Content |
|---|---|
| `embeddings.txt` | 1,083 article embeddings, 3,072-d, 9 symbols |
| `prices.csv` | 938 daily closes, 13 symbols |
| `reactions.csv` | 387 reaction closes over 130 cases |
| `moves_live.json` | one live `MovesWindow` (MSFT, cutoff 2026-06-15) |

Each file is pinned by SHA-256 in the audit record; the corpus itself is external and not committed. Every resampling seed is **20261211** (1,000 permutations for nulls, 1,000 Latin-hypercube samples for weights). The report is deterministic: two runs produced identical numbers.

**No production threshold, detector or analytical output was changed.** These are diagnostics.

## Summary of the five studies

| ID | Surface | Headline | Verdict |
|---|---|---|---|
| SCI-002 | resemblance thresholds (0.70 / 0.85) | 0.70 = 95.6th null percentile; 0.85 = 99.88th | in-sample diagnostic, not OOS validation |
| SCI-006 | regime overlap agreement | 22 naive-significant pairs -> 11 under a block null | temporal structure matters |
| SCI-007 | uncertainty weights 0.35/0.35/0.30 | LHS Spearman min 0.9945; ~1% band changes | weights are not the driver |
| SCI-008 | z-score move detector | 50 classic vs 71 robust flags; expected false positives 30.26 | multiplicity ignored |
| SCI-015 | cosine cuts across representations | FPR@0.70: article 1.82%, thread 6.50%, company-pooled 100% | pooling breaks comparability |

---

## SCI-002 · Resemblance thresholds are tuned in-sample

**Hypothesis.** The 0.70 join and 0.85 hybrid/structural cuts are not calibrated to what content similarity admits when membership carries no information.

**Data / split.** 1,083 real article vectors; membership label = company, with marginals preserved by shuffling. Dated split: the 24 MSFT articles of the live window that have cached embeddings, real publication dates, and thread labels from production 0.75 average linkage; split at the median date (12 calibration / 12 evaluation).

**Method.** 20,000 fixed unit pairs; 1,000 seeded membership shuffles; threshold percentile and implied false-positive rate are shares of null same-membership pair cosines. Temporal split: calibrate the null p95 on the earlier half, measure the observed same-thread pair rate above it on the later half.

**Result.** At article level, **0.70 = 95.6th percentile** (implied FPR **4.38%**); **0.85 = 99.88th** (FPR **0.12%**). Null median 0.591, p95 0.694; observed same-company median 0.621. Temporal split: calibrated threshold **0.7822**, earlier-half rate **79.35%**, later-half rate **0%**.

**Limits.** A **diagnostic, not out-of-sample validation**: the null is permutation-based and in-sample, no future-information model is fitted, and the dated split is 24 articles from one company with one clustering realisation. The pair-statistic null is not the case-vector "best match" statistic. The 0% later-half rate is a small-sample warning that thread similarity does not transfer across the split - not a forecast.

---

## SCI-006 · Regime overlap has no chance baseline

**Hypothesis.** The displayed agreement (53% live) over three labels is uninterpretable without a chance baseline, and an i.i.d. shuffle is the wrong null for autocorrelated volatility regimes.

**Data / split.** 13 symbols (938 closes); `RegimeClassifier` labels (trailing vol, window tertiles, warming dropped); every pair with >= 30 usable common days -> **78 pairs**.

**Method.** Cohen's kappa; i.i.d. label permutation and circular block permutation (block = first autocorrelation lag <= 1/e, min 5, max n/4); B = 1,000; empirical `p = (1 + #{null >= observed}) / (1 + B)`; a pair is flagged when the two nulls disagree materially (significance flip or expected-agreement gap > 0.05).

**Result.** Median observed agreement **0.3267**, median kappa **-0.013** (chance level). **22** pairs are significant under the naive null, **11** under the block null; **11** pairs disagree, all naive-only, none block-only. Block lengths 5-15 (median 7). Strongest pair META-TSLA: agreement 77.3%, kappa 0.658, naive p < 0.001, block p = 0.00999.

**Limits.** Windows are 55-100 days and tertiles are window-relative; overlapping dates are used but window lengths differ; agreement is descriptive co-occurrence, not a shared-cause claim.

---

## SCI-007 · Uncertainty weights are judgmental

**Hypothesis.** The `dc-v1` composite's 0.35/0.35/0.30 weights may drive the score and its band more than the evidence does.

**Data / split.** One live MSFT window (45 trading days, real prices and evidence); **66 rolling sub-windows** (lengths 20-45, ends 29-44). Coverage and instability are recomputed from real evidence and prices; conflict is held at the live 0.2239 because per-article scores were not exported.

**Method.** Reproduce the production composite; then one-at-a-time +/-25% weight moves (6 perturbations) and a 1,000-sample Latin hypercube over [0.75w, 1.25w]^3 (seeded), renormalized over measured components. Report Spearman rank stability and the share of windows that change the low/medium/high score band.

**Result.** Live score reproduced exactly: **44.2** from 0.4778 / 0.2239 / 0.6536. One-at-a-time Spearman **0.9969-1.0**, band-change share **0-3.03%**. Latin hypercube Spearman min **0.9945**, mean **0.9990**; band-change share **1.01%**; largest per-window score range **8.85 points**. The Confidence grade cannot change because it is a function of measured-component count, not weights.

**Limits.** One company; rolling sub-windows overlap heavily and are not independent; conflict is constant; the low/medium/high bands are an analysis construct (thirds), not the product's Confidence grade; only +/-25% was explored.

---

## SCI-008 · z-score detector assumes normality and ignores multiplicity

**Hypothesis.** `|z| > 2` flags are normal-theory heuristics selected from a long scan, without robust scaling or a multiplicity statement.

**Data / split.** 13 symbols, 938 closes (close-only exports: high = low = close, volume = 1, so volume/range terms are neutral outside MSFT); **665 evaluated days** with index >= 21.

**Method.** Same trailing-20 return window for a classic mean/SD z and a robust median/MAD z (x1.4826, same 0.0005 floor, same `|.| > 2` cut). Compare flagged sets and top-5-by-score sets. Multiplicity family = evaluated days `m`, with expected false positives `m*P(|Z| > 2)` and family-wise error `1-(1-p)^m`.

**Result.** Classic **50** flags, robust **71**, overlap **45**, classic-only **5**, robust-only **26**; top-5 overlap **49 of 65** (16 differ each way). Expected false positives **30.26** over 665 days; family-wise error ≈ **1.0**. Largest divergence: META (7 -> 13), AAPL (7 -> 10), NFLX (7 -> 10).

**Limits.** Close-only series neutralize volume/range terms outside MSFT; 20-day windows overlap so flags are dependent; MAD collapses on near-flat windows (same floor applies); diagnostic only - the production detector is unchanged.

---

## SCI-015 · Cosine thresholds are not calibrated across representations

**Hypothesis.** A fixed raw cosine cut is not comparable across article, thread and case representations.

**Data / split.** 1,083 real article vectors (9 symbols); **496 thread units** from production 0.75 average linkage per symbol; **18 company-half mean-pooled units** (two halves per symbol) as a case-level pooling proxy.

**Method.** Cross-company pair null, 30,000 sampled pairs (seeded); FPR at the current cuts; the 5%-FPR threshold is the null p95; the gap is that threshold minus the current cut.

**Result.**

| Representation | Units | Null median | Null p95 | FPR@0.70 | FPR@0.85 | 5%-FPR threshold | Gap to 0.70 | Gap to 0.85 |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| article | 1,083 | 0.5869 | 0.6729 | 1.82% | 0.00% | 0.6729 | -0.0271 | -0.1771 |
| thread | 496 | 0.5855 | 0.7118 | 6.50% | 0.04% | 0.7118 | +0.0118 | -0.1382 |
| company-half pool | 18 | 0.8920 | 0.9508 | 100% | 93.83% | 0.9508 | +0.2508 | +0.1008 |

At article level 0.70 is already a ~98th-percentile cut; at thread level it admits ~6.5% of the null; once articles are mean-pooled the whole distribution shifts up and 0.85 admits **93.8%** of unrelated pairs. **Pooling, not the threshold, is what breaks comparability.**

**Limits.** Company-half pooling is a proxy for the real 3,168-d case vector, not the case vector itself; the null is cross-company content rather than a full random-rotation null; thread units inherit the embedding model's version dependence. No production threshold was changed.

---

## Overall interpretation

The audit found no bug that changes a headline, but it changed what can honestly be said: several thresholds are operating heuristics with known false-positive rates, regime agreement is near chance once temporal autocorrelation is respected, and the uncertainty weights are not the driver of the score. Each finding is recorded as a diagnostic, and every production threshold was left unchanged pending a separate decision.

## Cross-references

- [Evaluation framework](../evaluation-framework.md)
- [Clustering quality](clustering-quality.md)
- [Threats to validity](../threats-to-validity.md)
- [Reproducibility](../../engineering/reproducibility.md)
