# What we would do next

Each item is a concrete study that would move a status, with the decision rule
written before the work. Ordered by how much it would change.

## 1. Human narrative labels for clustering

**Resolves.** Is 0.75 correct for real narratives? Does silhouette beat it?

**Design.** ~250-300 relevance-admitted articles sampled across symbols,
labelled into narrative threads by at least two annotators; measure
inter-rater agreement first; evaluate production @0.75, silhouette-cut,
average @0.65/0.85 and complete linkage against the human partition with ARI,
pair-F1, over-split and over-merge. Special-case k=1 and all-singleton
partitions, where silhouette is 0 by convention.

**Decision rule.** A replacement must beat 0.75 on pair-F1 with a cluster-level
interval excluding zero and must not increase over-merge.

**Cost.** 6-8 hours of annotation plus harness time. **Blocker.** None beyond
annotator time.

## 2. Company-level pooling benchmark with 100+ independent companies

**Resolves.** Is any mechanism better than BBM?

**Design.** A dataset or annotation set with >= 100 independent companies and
company pairs that are not proxies for event-type agreement; five primary
mechanisms; paired company-cluster bootstrap; pre-registered BBM-vs-hybrid
primary contrast; repeated embedding runs to average over model
non-determinism.

**Decision rule.** Replace BBM only if the paired interval excludes zero in
the same direction on two independent datasets, the jackknife does not flip,
and the gain exceeds the embedding noise floor.

**Cost.** Dataset acquisition is the constraint; embedding quota bounds volume.
**Blocker.** No suitable dataset yet (SENTiVENT has 30 companies, EDT has one
article per company).

## 3. Confirmatory outcome-anchored event study

**Resolves.** Does pre-event information shape associate with post-event CAR?

**Design.** SPY (or another benchmark) in the price store; earnings and
SEC-filing anchors with platform scores recorded on anchor dates; 125+
pre-event trading days per symbol; purged windows; cluster-robust bootstrap;
BH family. Pre-register the SHA-256 plan.

**Decision rule.** Report the effect size with its interval; a p-value alone is
not a result. The planted fixture already validates the pipeline.

**Cost.** Historical price backfill (provider quota) plus anchor export.
**Blocker.** Stored price history starts in April 2026 for most symbols.

## 4. Attribution: a small binary human sample

**Resolves.** Is origin attribution feasible, and where is the bottleneck?

**Design.** ~50-100 stories stratified by knowable/unknowable, with document-
level truth (canonical URL, byline, wire credit, publisher timestamp). Binary
question per story: is the claimed origin correct? Include an oracle-documents
arm and a cross-symbol retrieval arm. Pre-register FDR at >= 50% coverage.

**Decision rule.** If the model is not better than deterministic rules on
canonical cases, ship the provenance DAG and keep the model as a hypothesis
generator only.

**Cost.** 1-2 expert days for ground truth. **Blocker.** Human verification.

## 5. A sampled relevance-review queue

**Resolves.** SCI-009: does the AI/RULE gate agree with users?

**Design.** Sample reviewed articles uniformly (not only uncertain ones), keep
the machine verdict immutable before the user override, and compute precision
by source with n >= 20 per source. Add a second rater for a subset to measure
inter-rater agreement (SCI-011).

**Decision rule.** Report the confusion matrix and a selection-bias note; do
not alter verdicts.

**Cost.** Small schema/audit change plus reviewer time. **Blocker.** Product
decision on a review queue.

## 6. Trigger validation without LLM labels

**Resolves.** SCI-005: do the six triggers carry signal?

**Design.** Treat a trigger as a detector and build positives (fired cases) and
negatives (matched non-fired windows from the same symbol/date distribution).
Use outcome-anchored labels (did a significant move follow?) and a small human
adjudication of 30-50 cases. Report per-trigger precision/recall with Wilson
intervals and the base rate.

**Decision rule.** A trigger with precision indistinguishable from the base
rate is evidence the predicate names co-occurrence, not signal.

**Cost.** Case export + human adjudication. **Blocker.** Labeled non-events.

## 7. Repeat embeddings and stability

**Resolves.** How much do mechanism rankings move across embedding runs?

**Design.** Re-embed the same prepared corpus 3-5 times (quota permitting) and
repeat the primary contrasts. Report the rank range per mechanism.

**Cost.** Embedding quota. **Blocker.** Free-tier daily limits.

## 8. Fix the documented residuals

Small, high-value cleanups:

- Update max-pair wording in `MethodologyContent.cs`, `HypeResemblanceService`
  comments, `Compare.tsx` and tracked reference docs (RES-001..RES-004).
- Quote one bootstrap source for the headline BBM interval (RES-006).
- Release note for the breaking `CrossThreadPair` change (RES-005).
- Regenerate the stale test-count snapshot in the reference testing page.

**Blocker.** Markdown/docs commit policy and owner approval.

## 9. Frontend E2E harness

**Resolves.** TEST-008: can the UI be tested end to end?

**Design.** Playwright against a running stack, covering the six pages and the
honest-empty/error states; seeded data; axe checks. CI budget is the decision.

**Blocker.** Framework choice and owner approval.

## What is explicitly *not* next

- Chasing a higher BBM AUC by threshold tweaking (rejected as thrash).
- Adding an LLM judge to decide correctness (the SCI-005 gate showed why).
- Pooling the three benchmark datasets into one score.
- Turning the descriptive system into a forecaster.

## Cross-references

- [Experiment index](experiment-index.md)
- [Limitations](limitations.md)
- [Decision log](decision-log.md)
