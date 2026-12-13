# Threats to validity

A structured list of what could make a conclusion wrong, what was done about
it, and what remains. Categories follow the standard design taxonomy.

## Construct validity

*Does the measurement mean what its name says?*

| Threat | Where | Mitigation | Residual risk |
|---|---|---|---|
| Event annotations are not narrative-sharing labels | SENTiVENT / SENTiFM pairs | state the proxy explicitly; label-sensitivity table; EDT kept event-level only | a company pair may share events without sharing a narrative |
| Half-company discrimination measures identity, not narrative | Pooling study real column | labelled "not an accuracy score"; saturation treated as non-informative | it cannot rank mechanisms at all |
| Price direction is a noisy proxy for sentiment correctness | SCI-010 calibration | output says "price proxy", never "sentiment accuracy"; Brier + reliability bins | market drift and macro shocks dominate one-day direction |
| ARI against a one-cluster truth is degenerate | Fixture A | A's verdict rests on over-split and pair-F1, not ARI | readers may still over-read the 0.000 |
| Relevance score is entity fit, not narrative identity | Relevance gate | lone single-article threads never vote alone; documented REGULATORY-on-health error | category labels remain coarse |
| Regime labels are window-relative tertiles | Regime overlap | every cross-window surface repeats the warning; block-null analysis | "tense" is not comparable across windows |
| "Origin" is not "earliest row we fetched" | Attribution | five provenance concepts kept separate (author, earliest observed, republication, amplification, independent) | true authorship is often unknowable from the data |

## Internal validity

*Could the effect be an artifact of the design?*

| Threat | Where | Mitigation | Residual risk |
|---|---|---|---|
| Threshold tuned on the data it is judged on | Clustering, resemblance | calibration/evaluation split; temporal split; in-sample diagnostics labelled | real held-out regime only possible for some datasets |
| Duplicates inflate prevalence and similarity | Clustering, BBM | duplicates counted/excluded in display; injection experiment; sqrt-weight ablation | article weights still count copies |
| Article truncation at 400 in input order | Narrative pipeline | disclosed; proposed as future work | which narratives survive depends on order |
| Chunk mean-pooling creates bridge vectors | Long articles | disclosed in audit | not yet re-measured end to end |
| Same-week macro shocks inflate structural resemblance | Hype resemblance | match kind is labelled (trigger-echo), exclusions applied | labelled, not removed |
| One embedding snapshot | All mechanism comparisons | noise floor measured (0.984 duplicate cosine) | model non-determinism not averaged over runs |
| Selection: cases only where a trigger fired | SCI-005 units | stated explicitly | conclusions are about fired cases only |
| Per-symbol storage hides syndicated rows | Attribution / corpus | documented first-fetch-wins | cannot reconstruct cross-symbol provenance |
| Peak-day evidence shown as pre-peak | SCI-005 package | identified in review; recommendation to fix | original alpha cannot be re-diagnosed (artifacts absent) |

## External validity

*Does it generalize beyond the sample?*

| Threat | Where | Mitigation | Residual risk |
|---|---|---|---|
| English-only financial news | Benchmark, product | stated; rejected Chinese corpora rather than assume cross-lingual transfer | non-English results unknown |
| Mostly large caps | Registry, benchmark companies | composition table (single-article shares, median/max per company) | conclusions describe surviving large caps |
| Survivorship bias in the company directory | SCI-004 | explicit paragraph: current filers and tickers only | cannot describe delisted/acquired firms |
| One provider corpus with holes | Production | holes surfaced, never filled; `NEEDS-LIVE` markers | coverage is not completeness |
| Dataset label semantics differ | Benchmark | never pooled; per-dataset reporting | no single generalization claim |
| Time period differs (2004-2013 SENTiFM vs 2026 product) | Benchmark | stated | embedding transfer is assumed, not tested |

## Statistical conclusion validity

*Could the inference be wrong given the data?*

| Threat | Where | Mitigation | Residual risk |
|---|---|---|---|
| Pairs are not independent | Benchmark | company-cluster bootstrap; effective n; paired resampling | effective n is conservative, not a design effect |
| Small test splits | Benchmark | MDD and "inconclusive by design" | 6-10 clusters cannot decide |
| Multiplicity | Pair search, event study | BH over full family `m`; raw and adjusted reported | FDR controls the expected false share, not the chance one pair is wrong |
| Wrong null model | Regime overlap, resemblance | block permutation; decoy null; rotation null rejected when anti-conservative | null choice changes the count (22 -> 11) |
| Permutation resolution | Pair search | fitted null tail validated against permutation | analytic tail is an approximation |
| Underpowered real event study | Event study | planted and null fixtures validate the pipeline; real run labelled underpowered | no real signal claim |
| Multiple comparisons across mechanisms | Benchmark | pre-registered primary mechanisms; paired intervals | 9 mechanisms still invite cherry-picking; decision rule fixed in advance |
| p-hacking by retry | Flaky tests | flakes recorded, not retried away | order-dependent failures remain |

## Conclusion validity and reporting

| Threat | Mitigation | Residual |
|---|---|---|
| Overclaiming in prose | anti-overclaiming table in [Scientific rigor](scientific-rigor.md) | reviewers must keep enforcing it |
| Stale documentation | this site distinguishes snapshots from current verified counts; the flagged max-pair reference pages were corrected | residual product copy and comments (RES-001..RES-003) may still lag |
| Missing artifacts | results marked as sourced only to a summary | some conclusions cannot be independently re-derived |
| Confusing research prototype with production | status badges and isolation diagram | readers may still conflate the harness with the product |
| Reviewer shares the model family | independent reviewer agents + human-verification list | LLM agreement is not independent evidence |

## The one-paragraph summary

The strongest threats are small effective sample sizes, proxy labels, one
embedding geometry, and absent human narrative ground truth. None of them is
hidden; together they are why most conclusions here are "inconclusive" rather
than "accepted". The engineering claims (determinism, cutoff integrity,
hermetic tests) are much better supported than the empirical claims about
markets - which is exactly what the documentation says.

## Cross-references

- [Limitations](limitations.md)
- [Evaluation framework](evaluation-framework.md)
- [Scientific rigor](scientific-rigor.md)
