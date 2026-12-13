# Research program

Stock Time Machine is a research-driven project with a real product
implementation. The product asks a practical question; the research asks
whether the answer can be trusted. This page states the questions, the
principles that govern the work, and where each question currently stands.

## Research questions

| ID | Question | Type | Where it is studied |
|---|---|---|---|
| RQ1 | Can an information environment be reconstructed with provable temporal integrity - knowable vs aftermath, per item? | Engineering / methods | [Architecture](../engineering/architecture.md), [Pipelines](../pipelines.md) |
| RQ2 | Does average-linkage clustering of article embeddings produce coherent narrative threads better than single linkage? | Applied ML | [Thread clustering](experiments/thread-clustering.md) |
| RQ3 | Is 0.75 a defensible global clustering threshold, or does the optimum depend on the corpus regime? | Applied ML | [Clustering quality](experiments/clustering-quality.md) |
| RQ4 | Which set-to-set mechanism best recovers human judgement that two company narratives overlap? | Representation learning | [Narrative pooling](experiments/narrative-pooling.md), [Real benchmark](experiments/real-benchmark.md) |
| RQ5 | Can deterministic information-shape triggers be validated against human judgement? | Measurement | [Signal reference study](experiments/signal-reference-study.md) |
| RQ6 | Do pre-event information shapes have measurable post-event outcomes once benchmark-adjusted? | Causal inference (descriptive) | [Event study](experiments/event-study.md), [Aftermath](experiments/aftermath.md) |
| RQ7 | Can narrative origin (who said it first) be attributed from available document metadata? | NLP / provenance | [Attribution](experiments/attribution.md) |
| RQ8 | Are the system's own statistical surfaces calibrated - nulls, thresholds, multiplicity, weights? | Meta-science | [Statistical audit](experiments/statistical-audit.md) |
| RQ9 | Which representation serves each similarity dimension, and does per-dimension scoring beat one fused vector? | Representation learning | [Multi-view](experiments/multiview-architecture.md), [FinBERT](experiments/finbert-evaluation.md), [End-to-end](experiments/end-to-end-comparison.md) |
| RQ10 | Can better prompting close the extraction gap? | NLP extraction | [Prompt engineering](experiments/prompt-engineering.md) |

RQ1 is answered by construction and tests; RQ2-RQ8 are answered (or explicitly
left unanswered) by the experiments.

## Principles

1. **Temporal separation first.** Before asking what a historical moment means,
   establish what was knowable then, with proof, and keep everything afterward
   strictly separated.
2. **Labels come from humans, not models.** LLM labels are allowed only if they
   pass a pre-declared reliability gate - and the gate is reported when failed.
3. **Resample the independent unit.** Company pairs share companies; the
   bootstrap resamples companies, reports effective n, and states that it is a
   conservative count, not a design effect.
4. **Pre-register, then report deviations.** Decision rules and expectations are
   written before runs; deviations are kept, not rewritten (`CLUSTERING_EVALUATION` §4.6).
5. **Report the negative result with the same care as the positive one.** BBM's
   0.80 AUC target was not established and is recorded as such.
6. **Never mix synthetic and real numbers in one table.** Where they appear
   together, the column says which is which and whether the quantity is the same.
7. **Say what cannot be measured.** "Not computable with this data" is a result;
   `NaN` is not zero.
8. **One snapshot is one geometry.** Embedding non-determinism bounds what any
   mechanism comparison can claim.
9. **No pooled headline across incompatible datasets.** SENTiVENT, SENTiFM and
   EDT measure different things.
10. **Production changes need evidence, an owner, and a rollback.** Research
    merges into isolated harnesses; adoption is a separate decision.

## How the work runs

```mermaid
flowchart LR
    H["Question or defect"] --> P["Pre-register:<br/>hypothesis, metric, decision rule"]
    P --> C["Build isolated harness<br/>or export corpus"]
    C --> R["Run with fixed seed<br/>and pinned inputs"]
    R --> A["Analyse: point estimate,<br/>cluster CI, power, robustness"]
    A --> D{"Decision bar met?"}
    D -- yes --> AD["Adopt (owner approves)<br/>+ production change"]
    D -- no --> RR["Record rejection or<br/>inconclusive + reason"]
    D -- "cannot tell" --> NL["Mark NEEDS-LIVE / blocked<br/>with exact next command"]
    AD --> L["Decision log + experiment index"]
    RR --> L
    NL --> L
```

## Status dashboard

As of 2026-12-13, across the sixteen documented experiment threads:

| Status | Count | Examples |
|---|---:|---|
| <span class="status status-accepted">Accepted</span> | 2 | average linkage; structural invariance battery |
| <span class="status status-rejected">Rejected</span> | 3 | adaptive threshold selector; LLM reference labels; prompt-engineering primary |
| <span class="status status-inconclusive">Inconclusive</span> | 7 | clustering threshold; BBM superiority; attribution origin; real benchmark; FinBERT (mixed); end-to-end; multi-view |
| <span class="status status-experimental">Experimental</span> | 3 | aftermath adjustment; event study; production contract integration |
| <span class="status status-diagnostic">Diagnostic</span> | 1 | statistical calibration audit |

Mixed outcomes are counted once under the status that best describes the whole
thread (FinBERT is counted as inconclusive: E1 rejected, E2 narrowly accepted,
E3 no gain), and the sub-statuses are kept on the experiment page and index row.

The distribution is the point: most of the evidence did not produce a decisive winner,
and the documentation says so.

## Lessons from failed experiments

1. **A gate that can fail is worth more than a metric that looks good.** The
   SCI-005 reference-label study failed its alpha gate (0.43 / 0.35 vs 0.6), so
   the labels were never used. That is a better outcome than plausible labels
   silently driving a trigger evaluation.
2. **Saturation is not success.** The real half-company discrimination proxy hit
   1.000 for six of nine mechanisms. It could not rank them - a perfect score
   that carries no information. It was reported as a non-result.
3. **The wrong null manufactures significance.** A rotation null gave median
   z-scores of 27-355 on real embeddings; a circular-block null cut significant
   regime pairs from 22 to 11. The null is part of the result.
4. **In-sample calibration looks like validation.** 0.70 sitting at the 95.6th
   percentile of a permutation null is a diagnostic. The dated split that could
   test transfer was 24 articles from one company and did not transfer (0%).
5. **One threshold hides opposite errors.** In the same run, 0.75 over-split a
   broad narrative and over-merged a vocabulary-sharing one. Reporting a single
   "reasonably good" number would have hidden both.
6. **Proxy labels can reverse the ranking.** EDT company pairs are effectively
   event-type agreement because 90% of companies have one article. Treating
   them as company-level evidence would have been wrong.
7. **Preserve the artifacts that explain the failure.** SCI-005's per-unit outputs
   were not kept, so the alpha failure could not be decomposed by cause. A
   zero-cost change to the harness would fix this next time.
8. **Numbers get withdrawn.** An earlier "-0.068 BBM collapse" was a wrong-cluster
   measurement and is recorded as withdrawn. The corrected figure is a +0.051
   duplicate-mass inflation. A wrong number corrected in public is more
   trustworthy than a clean-looking table.
9. **Quota is part of the design.** Unembedded rows are `NaN`, not zero. The
   SENTiFM and EDT company rows in the current snapshot are absent for that
   reason, and the published run is quoted separately.
10. **Better prompting can raise what is written without raising what is
    discriminated.** P5 improved family F1 by +0.105 and coverage by +0.165, yet
    subtype AUC moved -0.017 (CI includes 0) and precision fell significantly.
11. **A narrow interval is not a replication.** FinBERT `[CLS]` was accepted on
    +0.100 [+0.012, +0.192] - a lower bound of +0.012 is marginal and is
    labelled as such rather than frozen into a weight.
12. **A non-zero fusion weight is not a gain.** FinBERT views got real weight in
    the logistic stack while every AUC delta's interval included zero, and
    removing `[CLS]` slightly *improved* the fusion.
13. **Inert by default is a safety property, not a validation.** The
    per-dimension contract is production-safe because every flag is off and the
    payload is byte-identical; the event dimension behind the flag remains
    unvalidated.

## What this program is not

- It is not a prediction program. No experiment tests forecasting.
- It is not a causal-identification program. Event studies here are descriptive
  association with explicit confounders, not causal claims.
- It is not a leaderboard. No mechanism is declared a universal winner, and no
  pooled score exists.

## Cross-references

- [Experiment index](experiment-index.md) - every thread with status and evidence
- [Evaluation framework](evaluation-framework.md) - how measurements are designed
- [Scientific rigor](scientific-rigor.md) - independent review, ablations, anti-overclaiming
- [Threats to validity](threats-to-validity.md) - construct, internal, external, statistical
- [What we would do next](what-next.md) - the studies that would settle open questions
