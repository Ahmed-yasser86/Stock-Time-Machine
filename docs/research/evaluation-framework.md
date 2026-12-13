# Evaluation framework

The harnesses share one design philosophy: **an evaluation is only as good as
its unit of independence, its null, and its statement of what it cannot
measure.** This page documents the common machinery so individual experiment
pages can stay short.

## 1. The unit question comes first

| Level | Unit | When it is the right unit | Known hazard |
|---|---|---|---|
| Document | one article | embedding or event-level checks | articles from one company are not independent |
| Narrative unit | (company, human event type, year) slice | set-to-set mechanism comparison | unit definition is a modelling choice |
| Company | all units of one company | company-level narrative sharing | company identity may be noisy (SENTiFM ties) |
| Pair | two companies or two units | the actual prediction task | pairs share companies, so they are not independent |
| Cluster | connected company group | resampling for inference | effective n is much smaller than pair count |

The benchmark reports **effective n** as the number of distinct companies - a
conservative independent-unit count, explicitly *not* a variance-based design
effect. A pair enters a bootstrap resample only when both companies are
present.

```mermaid
flowchart TB
    D["Documents (articles)"] --> U["Narrative units<br/>(company, event type, year)"]
    U --> C["Company narrative<br/>(weighted set of units)"]
    C --> P["Company pairs<br/>(the prediction task)"]
    P --> CB["Cluster bootstrap<br/>resample companies, keep both sides"]
    CB --> CI["95% percentile CI<br/>+ SE + MDD"]
    P --> JK["Leave-one-company-out<br/>jackknife"]
    P --> SC["Size-controlled subsampling<br/>cap 2/3/5/10 articles"]
    P --> LS["Label sensitivity<br/>5 label definitions"]
    P --> TS["Temporal / event-type strata"]
```

## 2. Labels and their provenance

- **Human event annotations** (SENTiVENT, SENTiFM, EDT) are the ground truth.
- **Pair labels** are derived from human annotations plus text duplicates only.
  An embedding never decides a label.
- **Graded labels** (`Unrelated` < `RelatedButDistinct` < `PartiallyOverlapping`
  < `Equivalent` < `Identical`) are used for Spearman and for label-sensitivity
  checks, because a binary collapse hides disagreements.
- **Duplicate detection is text-only** (exact normalized text globally;
  5-gram Jaccard >= 0.8 within a dataset and company) and is reported
  separately; duplicates never define semantic similarity.

## 3. Splits and leakage control

| Split | Designed by | Used for |
|---|---|---|
| company-train / validation / test | disjoint company sets | generalization to new companies |
| time-train / validation / test | disjoint publication years | generalization forward in time |
| cross | both constraints | strictest check |

Rules: pairs sharing an article are discarded; folds are assigned independently
per dataset; a mechanism never sees test labels during threshold selection
(the F1 threshold is chosen on validation only). Time splits are possible only
where dates exist - SENTiVENT has almost none (26/288), so its time rows are
tiny and descriptive.

## 4. Mechanisms under test

The catalogue: mean-pool, Sinkhorn, partial OT, unbalanced OT, bidirectional
best match (BBM), hybrid refinement, MMD-cosine, weighted Jaccard, Chamfer,
max-pair. The five primary mechanisms in paired analysis are mean-pool,
max-pair, BBM, hybrid refinement and weighted Jaccard.

Each mechanism answers a different question about a set of narrative vectors:
pool everything (mean), find the single strongest link (max-pair), match each
vector to its best counterpart both ways (BBM), combine a coarse and a fine
view (hybrid), or compare support sets (Jaccard).

## 5. Metrics

| Metric | Answers | Does not answer |
|---|---|---|
| AUC | threshold-free ranking of positive vs negative pairs | calibration |
| Average precision (AP) | ranking quality under class imbalance | a fixed operating point |
| Precision / recall / F1 | performance at a validation-chosen threshold | threshold-free quality |
| Spearman against grade | does the score respect the graded label? | absolute correctness |
| ARI / NMI | agreement of a partition with a reference | which partition is *correct* without labels |
| pair precision/recall/F1 | article-pair agreement | cluster-level over/under-merge |
| over-split / over-merge | direction of the clustering error | magnitude in downstream tasks |
| Krippendorff alpha | chance-corrected agreement among coders | accuracy (no ground truth) |
| CAR / AUC / paired test | association of pre-event score with outcome | causation |

## 6. Inference: intervals, power and multiplicity

- **Cluster bootstrap** (95% percentile): resample companies with replacement,
  score both mechanisms on the *same* resample (paired), keep pairs whose two
  companies are present.
- **SE and MDD**: minimum detectable difference = 2.8 x paired SE at 80% power.
  When MDD is 0.35-0.40 AUC, the row is inconclusive by design, not a null result.
- **Jackknife**: remove one company at a time; a sign flip means one company
  drives the contrast.
- **Size-controlled subsampling**: cap 2/3/5/10 articles, 20 repeats - does a
  mechanism only win on unequal set sizes?
- **Article-count strata**: balanced / moderate / unequal pairs.
- **Label sensitivity**: repeat the ranking under five label definitions.
- **Multiplicity**: Benjamini-Hochberg at q = 0.05 over the full family `m`,
  counted **before** any display threshold. Raw and adjusted p-values are both
  reported.
- **Permutation nulls**: 1,000 shuffles by default. For autocorrelated series
  (regime overlap), an i.i.d. shuffle is the wrong null; a circular block
  permutation with block length from the first autocorrelation lag <= 1/e is
  used, and pairs where the two nulls disagree are listed.
- **Fitted null tail**: when a permutation count would need B > ~20m to stay
  resolvable under BH, a median/MAD normal tail is fitted to pooled cross-pair
  cosines and combined over a pair's k article pairs as
  `1 - (1 - p_single)^k`. It is analytic, deterministic, has no resolution
  floor, and is conservative under the positive dependence created by shared
  articles. It is validated against an empirical permutation-style tail in
  `MultiplicityTests`.

## 7. Pre-registration and deviations

Decision rules and expectations are written before a run. Two examples:

- Real benchmark: a mechanism replaces BBM only if its paired interval excludes
  zero in the same direction on two independent datasets, the jackknife does not
  flip, the direction survives label sensitivity and size capping, and the gain
  is >= 0.03 AUC or consistently significant.
- Event study: the analysis plan is SHA-256 verified before execution; windows
  are purged for overlap; the family is BH-adjusted.

Deviations are kept in the report with their reason. The clustering study, for
example, records that a pre-declared expectation for fixture A (ARI >= 0.7) was
too optimistic, and that one expectation (family ARI >= thread ARI) was
ill-posed, rather than rewriting either after the fact.

## 8. Safeguards against misleading results

1. **Never mix synthetic and real numbers** in one column without saying so.
2. **Never call a proxy the target.** Half-company discrimination measures
   company identity, not narrative sharing; it is labelled as such even when it
   looks impressive (1.000).
3. **Treat saturation as failure to discriminate**, not success.
4. **Treat `NaN` as not computable**, never as zero.
5. **Report the null model's validity.** The rotation null is anti-conservative
   on real embeddings (median z in the tens to hundreds); the decoy null is the
   defensible one.
6. **Do not retry flakiness away.** A test that passes only in isolation is
   recorded as an order/parallelism flake.
7. **Distinguish in-sample diagnostics from out-of-sample validation.** The
   0.70 threshold percentile is a diagnostic, not a validation.
8. **State effective n next to every interval.**
9. **Keep the failed gate.** SCI-005's alpha failure is a result.
10. **No pooled headline** across datasets with different label semantics.

## 9. What this framework cannot do

- It cannot create human labels that do not exist. Several questions are
  blocked, not unanswered.
- It cannot make a company-level sample of 6-10 companies powerful.
- It cannot validate a mechanism on one embedding snapshot against embedding
  non-determinism.
- It cannot turn a descriptive co-occurrence into a causal estimate.
- It cannot rank the causes of an alpha failure when the per-unit artifacts
  were not preserved.

## Cross-references

- [Scientific rigor](scientific-rigor.md) - how reviews and ablations are run
- [Threats to validity](threats-to-validity.md) - the limits in taxonomy form
- [Real benchmark](experiments/real-benchmark.md) - the framework applied
- [Statistical audit](experiments/statistical-audit.md) - the framework auditing itself
