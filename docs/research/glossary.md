# Glossary

Terms are defined as this project uses them, which is sometimes narrower than
the general literature.

## A-C

**Adjusted p-value** - a p-value after multiplicity correction (Benjamini-Hochberg here), reported alongside the raw value.

**Aftermath** - post-cutoff prices and filings. Quarantined: shown only in aftermath panels, never used as evidence.

**AIMD limiter** - additive-increase/multiplicative-decrease pacing for outbound provider calls. 429s halve the batch and double spacing; sustained success recovers gradually.

**AP (average precision)** - area under the precision-recall curve; threshold-free ranking quality under class imbalance.

**ARI (adjusted Rand index)** - chance-corrected agreement between two partitions. Degenerate for a one-cluster truth: it is 0 for any non-identical split.

**Arrival map** - per-layer first-seen timestamps and lags for one move (regulatory, news, social, market). Silent layers read *unknown*, never zero.

**AUC** - area under the ROC curve; probability a positive pair ranks above a negative one. Threshold-free. 0.5 = chance.

**BBM (bidirectional best match)** - set-to-set similarity that matches each vector to its best counterpart in both directions and combines the directed scores. The production mechanism.

**BH (Benjamini-Hochberg)** - step-up FDR control. It controls the expected share of false discoveries among reported pairs, never the probability that one particular pair is wrong.

**Block permutation** - a null that shuffles contiguous blocks to preserve autocorrelation, used for regime labels. Contrast with an i.i.d. shuffle, which is anti-conservative for autocorrelated series.

**Calibration** - whether predicted probabilities match observed frequencies (reliability bins, Brier score, ECE).

**Chamfer similarity** - event-unit late-interaction score: average of the two directed best-match means. Matches BBM to three decimals on the SENTiVENT event target at higher cost.

**\[CLS\] embedding** - FinBERT's 768-d pooled document vector (mean over 512-token chunks, L2-normalized). A companion event view, not a replacement for raw embeddings.

**Company identity** - in the contract, lexical token Jaccard between two threads' text, with the directory match as a separate `metadata_exact` secondary. Explicitly not a semantic claim.

**Coverage** - 0..1 share of the input that carried a usable representation for a dimension (e.g. articles with a matched event family). Zero coverage is reported, never hidden.

**Case (hype case)** - a frozen dossier for one significant move: pre-peak threads, regime path, sentiment, evidence counts, version stamps.

**Cluster bootstrap** - resampling at the independent-unit level (companies) rather than at the observation level (pairs).

**Cutoff** - T at 23:59:59 US/Eastern converted to UTC. Day-granularity rows additionally get a calendar-day bound.

## D-H

**Decision uncertainty (`dc-v1`)** - 0-100 descriptive composite of coverage (0.35), conflict (0.35) and instability (0.30), renormalized over measured components. A proxy, not modelled risk.

**Dimension score** - one entry of the similarity contract: nullable score, primary matcher, secondary matchers, n, coverage, null percentile, null n, explanation and an optional reason. A null is not a zero.

**Effective n** - number of distinct companies in an evaluation. A conservative independent-unit count, not a variance-based design effect.

**Event family** - one of 16 closed financial event categories (plus `other`, a coverage gap never stored as an event).

**Event-unit BBM** - bidirectional best match over per-event vectors. A companion to the symbolic event score, not the event primitive.

**Evidence hierarchy (L0-L6)** - from assertion (L0) and code fact (L1) through synthetic (L3), real unlabelled (L4), human-labelled (L5) to independent replication (L6).

**FDR** - false discovery rate; expected proportion of false positives among discoveries.

**Fitted null tail** - analytic p-value from a median/MAD normal fit to pooled cross-pair cosines, combined over k article pairs as `1-(1-p)^k`. Used when a permutation count would be too coarse for BH.

**Frozen case** - a stored case with version stamps that survives job pruning and can be re-read later.

**Greedy agglomerative clustering** - repeatedly merge the best pair above a threshold. With average linkage, the merge score is the mean pairwise cosine; the matrix is updated by the Lance-Williams formula.

## I-Q

**Inconclusive** - the evidence does not decide. Not the same as "no effect".

**Jackknife** - leave-one-cluster-out re-estimation. A sign flip means one company drives the contrast.

**Krippendorff's alpha** - chance-corrected agreement for any number of coders and categories. A reliability measure, not an accuracy measure.

**Knowable** - every item whose source timestamp is at or before the cutoff (plus the calendar-day bound for day-granularity rows). Never asserted to be complete.

**Market model** - OLS `r_stock = alpha + beta*r_market + epsilon` over a pre-event estimation window. The 5-day expected return is `5*alpha + beta*r_market`.

**MDD (minimum detectable difference)** - the smallest effect detectable at 80% power, taken as 2.8 x paired SE. Large MDD means the test split cannot decide.

**Mermaid** - text-to-diagram syntax rendered by GitHub and by this documentation site.

**NEEDS-LIVE** - a result that requires the live database or provider credentials; recorded with the exact command that would measure it rather than asserted.

**NMI** - normalized mutual information between partitions; not chance-corrected the way ARI is.

**Null percentile** - a score's mid-rank inside the comparison's own population of scored thread pairs (ties count half). A rank, not a probability; null below two scored pairs.

**Over-merge** - `1 - size-weighted purity`: how much a predicted cluster mixes true narratives.

**Over-split** - mean per-narrative `1 - largest predicted share`: how much a true narrative is fragmented.

**Out-of-fold (OOF)** - an estimate on held-out folds only: a model is fitted on pairs whose companies are both outside the fold and scored on pairs whose companies are both inside it. Prevents a fitted view from being evaluated on its own training rows.

**Permutation null** - the distribution of a statistic under relabelling. Its validity depends on the exchangeability assumed.

**Point-in-time** - the state as knowable at a defined past instant, with later information excluded by construction.

**Pre-registration** - writing the hypothesis, primary metric and decision rule before running. The event-study plan is SHA-256 verified.

**Purged windows** - removing overlapping train/event observations so the same price path is not counted twice.

## R-Z

**Regime** - window-relative volatility tertile (`calm`, `normal`, `tense`) plus `warming` when too few priors exist. Not comparable across windows.

**Relevance gate** - tri-state triage (relevant / irrelevant / uncertain) with precedence USER > AI > RULE. Admission to the evidence set.

**Resemblance** - vector retrieval of historically similar cases. Discovery, not proof; match kind is labelled (strong / pattern / narrative).

**Retrieval gate** - the raw article-pair cosine threshold (0.70) that decides which thread pairs enter the candidate set. It is not a similarity verdict; displayed pairs are ranked by BBM.

**Rotation null** - a random-rotation null. Anti-conservative on real embeddings; rejected as the calibration null.

**SCI-xxx** - backlog IDs for scientific-validity items (see [experiment index](experiment-index.md)).

**SE (standard error)** - spread of an estimate across resamples; the paired SE is used for AUC differences.

**Seed** - the PRNG seed for a research run (`20261211` by default). Production has none because it has no randomness.

**Silhouette** - a cluster-separation score. Zero by convention for k=1 and all-singleton partitions, which makes it misleading there.

**Single linkage** - merge by maximum pairwise similarity. Chains distinct narratives through bridge articles; retired.

**Symbolic event layer** - exact set arithmetic over closed event families per article (Jaccard + multiset Jaccard), with thread BBM as the embedded companion. Behind `Similarity:SymbolicEventLayer`, default off; its production extractor is lexical and unmeasured.

**Supporter** - a previously frozen case with the same trigger and a peak no later than the explained peak, used in aftermath aggregation.

**TemporalBoundary** - the pure domain rule that computes the cutoff instant and the day bound.

**Thread (narrative thread)** - a cluster of relevance-admitted articles judged to tell one story. Members are inspectable; the label names shared vocabulary, not meaning.

**Trigger (`hs-v1`)** - one of six deterministic predicates over frozen hard fields (thread categories, price flags, regime path, sentiment direction). Completeness-gated.

**Uncertainty** - in this project, a descriptive proxy for information constraint, not a probability distribution over outcomes.
