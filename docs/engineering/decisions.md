# Engineering decision log

A durable record of decisions that shaped the system: the context, the
alternatives actually considered, the evidence, the outcome, and what would
reopen the question. Decisions are numbered and never renumbered; superseded
entries stay visible.

!!! note "Reading the status"
    <span class="status status-accepted">Accepted</span> adopted ·
    <span class="status status-rejected">Rejected</span> measured and not adopted ·
    <span class="status status-inconclusive">Inconclusive</span> not decided by the evidence ·
    <span class="status status-experimental">Experimental</span> implemented, not validated on real data ·
    <span class="status status-diagnostic">Diagnostic</span> measured, no product change ·
    <span class="status status-blocked">Blocked</span> waiting on data or labels.

## Summary

| ID | Decision | Status | Strongest evidence |
|---|---|---|---|
| D-001 | Average linkage for thread clustering | <span class="status status-accepted">Accepted</span> | NVDA A/B: 43 coherent threads vs a 164-article blob |
| D-002 | Keep the 0.75 cosine threshold | <span class="status status-accepted">Accepted</span> | Defensible operating point; per-regime optima span 0.62-0.78 |
| D-003 | Keep BBM; remove max-pair as a mechanism | <span class="status status-accepted">Accepted</span> | BBM beats mean and max-pair on SENTiVENT; no alternative beats it on both corpora |
| D-004 | Reject the adaptive silhouette + stability selector | <span class="status status-rejected">Rejected</span> | Stability Spearman 0.151 vs pair-F1; 2W/4L and 0W/9L vs fixed 0.75 |
| D-005 | Do not use LLM reference labels after the alpha gate failed | <span class="status status-rejected">Rejected</span> | Krippendorff alpha 0.4274 then 0.3498, gate 0.6 |
| D-006 | Adopt EF migrations and a job concurrency token | <span class="status status-accepted">Accepted</span> | Verified backup, baseline no-op, live lost-race test |
| D-007 | Optional shared Redis rate-limit budget | <span class="status status-accepted">Accepted</span> | Live two-pod reservation test; unset = unchanged |
| D-008 | Persist jobs before running; replay SSE history | <span class="status status-accepted">Accepted</span> | Disconnect never stops a run; reattach replays |
| D-009 | Tri-state relevance gate, AI-first with deterministic fallback | <span class="status status-accepted">Accepted</span> | Precedence USER > AI > RULE pinned; census surfaced |
| D-010 | No frontend E2E framework yet | <span class="status status-blocked">Blocked</span> | TEST-008 open: framework not chosen |
| D-011 | Fixed 5-day aftermath horizon; market model with guardrails | <span class="status status-experimental">Experimental</span> | Pure math unit-tested; real-data measurement pending |
| D-012 | Resample companies, not pairs, for inference | <span class="status status-accepted">Accepted</span> | Pairs share companies; pair bootstrap understates dependence |
| D-013 | Do not pool benchmark datasets into one headline | <span class="status status-accepted">Accepted</span> | Label semantics differ (narrative vs event-type agreement) |
| D-014 | Keep article weights; do not reweight duplicates | <span class="status status-accepted">Accepted</span> | Sqrt +0.013 [-0.010, 0.037]; unequal-volume -0.033 [-0.109, 0.016] |
| D-015 | Centered embeddings are not a drop-in fix | <span class="status status-rejected">Rejected</span> | Fragments threads: 77% singletons, lower silhouette |
| D-016 | MkDocs Material for the documentation site | <span class="status status-accepted">Accepted</span> | Installed toolchain; static, accessible, GitHub-readable |
| D-017 | Integrate the per-dimension contract behind default-off flags | <span class="status status-experimental">Experimental</span> | Flag-off payload byte-identical; event extractor accuracy unmeasured |

---

## D-001 · Average linkage for narrative clustering

**Context.** A 166-member NVDA thread (2026-06-23) was suspected of fusing three
distinct stories: China/export controls, GPU/hardware, and general AI.

**Alternatives considered.** Single linkage at 0.75 (the incumbent); average
linkage at 0.70/0.75/0.80; single linkage plus a coherence post-pass; single
linkage at 0.80.

**Evidence.** Of 164 members with retrievable titles, zero were off-topic, but
three sub-narratives were fused. 39% of blob members averaged below 0.70
similarity to the rest - quantified chaining. The A/B on 322 cached vectors
(172 + 150) showed average @0.75 producing 43/39 threads with median internal
similarity ~0.79 and 10-20% sub-threshold pairs; single @0.75 produced 9/10
threads with a 164/140-member largest cluster and 81%/79% pairs below threshold.

**Decision.** Adopt average linkage at the same 0.75 threshold.

**Cost.** One function changed (`ClusterSimilarity`: max -> mean). Merge update
uses the Lance-Williams formula, so cost stays O(n^2 d) after the initial
matrix rather than recomputing cross-pairs.

**What would reopen it.** A real labelled corpus showing average linkage
over-splits broad narratives materially more than an adaptive method.

---

## D-002 · Keep the 0.75 cosine threshold

**Context.** The threshold is a single global constant applied to every symbol,
sector, volume and time window.

**Alternatives considered.** Lower cuts (0.55-0.70), higher cuts (0.80-0.85),
Otsu, silhouette-selected cuts, two-stage family/thread thresholds, centered
representations.

**Evidence.** Synthetic fixtures: A (one narrative) has a within-narrative
median of 0.717, already below 0.75, and over-splits into 5 threads. B at
rho 0.85 has cross-narrative median 0.772 against within 0.884 and over-merges
(ARI 0.554, 2 threads). Per-configuration calibration optima span 0.62-0.78;
the ARI = 1 ranges for C (0.59-0.62) and B-rho0.85 (0.77-0.85) are disjoint.
On the real article corpus, 0.70 sits at the ~95.6th percentile of the
permutation null (implied FPR 4.38%) and 0.85 at the 99.88th (0.12%).

**Decision.** Keep 0.75 as an operating point. Do **not** describe it as a
calibrated universal constant. Any change requires re-measurement; the test
`EmbeddingClustering_ThresholdIs075` pins it.

**What would reopen it.** A labelled real corpus where an adaptive cut beats
0.75 out of sample.

---

## D-003 · Keep bidirectional best match; remove max-pair

**Context.** A company narrative is a weighted set of narrative vectors, not
one pooled vector. Which set-to-set mechanism best recovers a human judgement
that two companies tell an overlapping story?

**Alternatives considered.** Mean-pool, Sinkhorn, partial OT, unbalanced OT,
BBM, hybrid refinement, MMD-cosine, weighted Jaccard, Chamfer, max-pair.

**Evidence.** On SENTiVENT company pairs (n = 435, 102 positives, effective
n = 30), BBM AUC 0.725 [0.621, 0.821] is significantly above mean pooling
(+0.064 [0.022, 0.118]) and max-pair (+0.024 [0.002, 0.050]); hybrid is 0.010
above BBM but the interval includes zero and the jackknife flips sign for 4 of
30 companies. On SENTiFM (n = 351, only 4 positives, effective n = 27), mean,
max-pair and OT variants are 0.005-0.013 above BBM but every interval includes
zero. No mechanism is significantly better than BBM on both corpora.

**Decision.** Keep BBM (`NarrativeBestMatch`) in production. Remove max-pair as
a similarity mechanism everywhere; ANN remains candidate retrieval only.
`BestMatch` is nullable and never a relabelled retrieval cosine.

**What would reopen it.** A company-level dataset with 100+ independent
companies, a pre-registered BBM-vs-hybrid paired test, and a company-pair label
that is not a proxy for event-type agreement.

---

## D-004 · Reject the adaptive silhouette + stability selector

**Context.** A fixed threshold hides opposite errors. Could an adaptive cut do better?

**Alternatives considered.** Silhouette-only cut; silhouette + bootstrap
stability; stability-first; largest-stable-k.

**Evidence.** Over 99 threshold cells, stability was >= 0.95 in 82, yet its
median Spearman with pair-F1 was only 0.151 (silhouette 0.777). The stability
constraint changed only 2 of 110 selections (1 win, 1 loss). Against fixed 0.75:
StabilityFirst was 2W/4L and LargestStableK 0W/9L. Silhouette-only was
3W/2L/6T - a candidate, not a winner - and it over-splits single-narrative data
and merges all-singleton data because silhouette is 0 by convention there.

**Decision.** Reject the adaptive selector for production. Silhouette-only stays
an offline-trial candidate.

**What would reopen it.** 250-300 human-labelled articles (6-8 h of work) and
special handling of k = 1 and all-singleton partitions.

---

## D-005 · Do not use the LLM reference labels

**Context.** SCI-005 needed reference labels for trigger precision/recall. Three
LLM reviewer lenses judged frozen evidence packages.

**Evidence.** Krippendorff alpha was 0.4274 on rubric v1 and 0.3498 after the
single permitted revision (Fleiss kappa 0.4337/0.3298; 30 units; 88/87 labels),
below the pre-declared 0.6 gate. The dominant disagreement was the
`insufficient-evidence` boundary. Agreement would not have proven correctness
anyway: one model family, no human anchor.

**Decision.** The labels are not used. The alternative defined in the backlog is
a hybrid: structural battery + pre-registered outcome study + a small binary
human attribution sample.

**Follow-up investigation.** A code-and-artifact review found the package
withheld information the rubric required (descriptions, URLs, thread
membership, category basis), presented peak-day items as pre-peak evidence,
and lost sub-day ordering. The alpha failure is therefore evidence about the
*instrument*, not about LLM attribution in general. The full analysis is in
[Attribution and narrative origin](../research/experiments/attribution.md).

---

## D-006 · Adopt EF migrations and a job concurrency token

**Context.** The app created its schema with `EnsureCreated`, so a new
concurrency token could not be applied without hand-editing the live database.
`PERF-007` had been blocked on this.

**Alternatives considered.** Keep `EnsureCreated` plus documented manual ALTER;
adopt migrations; add a shadow token without schema change.

**Evidence.** A verified backup (`RESTORE VERIFYONLY` valid) preceded the change.
A baseline migration was generated from the unchanged model and its history row
inserted manually so `Migrate()` was a no-op on the existing schema; three drift
indexes were repaired with guarded SQL; the rowversion column was applied. A
live lost-race test set a job to `timeout` directly in SQL while the runner
tried to write: the runner logged "changed concurrently; this write lost the
race" and the row stayed `timeout`. A fresh database was migrated from zero to
12 tables and 10 indexes, then dropped.

**Decision.** Adopt migrations (relational stores use `MigrateAsync`;
non-relational test providers keep `EnsureCreated`) and the rowversion CAS.
Owner approved.

---

## D-007 · Optional shared Redis rate-limit budget

**Context.** The AIMD limiter is per process. With N replicas, provider rate multiplies by N.

**Alternatives considered.** Per-pod config divisor (rejected: silently disables
AIMD recovery when `MinDelayMs = 0`); no shared budget; Redis with atomic Lua scripts.

**Evidence.** With `STM_REDIS_TESTS=1` against a live Redis, pod A reserves, pod B
receives a wait >= 500 ms, and after the wait B is granted. Three hermetic tests
cover delegation and retry. An unreachable store degrades that process to its
local rhythm rather than failing the call. `RateLimits:Shared:Connection` is
empty by default, so behaviour without Redis is unchanged.

**Decision.** Ship the optional shared budget. `StackExchange.Redis` 2.8.16 was
chosen because 3.5.0 required `Logging.Abstractions` 10, incompatible with the
pinned 9.0.8.

---

## D-008 · Persist jobs before running; replay SSE history

**Context.** Long investigations (10-20 min, quota-bound) outlive browsers and connections.

**Alternatives considered.** In-memory background tasks; request-scoped runs;
persisted jobs with SSE replay and tail.

**Evidence.** Adversarial live battery: mid-run disconnect still completed;
3 concurrent jobs; reattach replayed history and heartbeats; reaper emitted a
timeout event; a non-persisted disconnect wrote zero rows. Later, `GetAsync`
was made `AsNoTracking`, because a tracked job never observed the runner's
completion from another scope and the page stayed on the progress card until a
manual refresh (red test, then live browser reached results without refresh
after 363 s).

**Decision.** Jobs are rows first: 60-minute deadline, CAS terminal
transitions, 7-day prune, SSE replay + tail with heartbeats.

---

## D-009 · Tri-state relevance gate

**Context.** Cached coverage is broad and noisy, but nothing may be silently dropped.

**Alternatives favoured.** Keyword rules only; model only; model with rule fallback.

**Evidence.** Gemini classifies headlines in batches of 25 with a 0.65 floor.
Omitted ids and failed batches fall back to deterministic RULE keywords, never
unknowns. Precedence is USER > AI > RULE and user verdicts are final. The
response carries a full census (considered / relevant / irrelevant /
uncertain). A documented failure: a high-confidence REGULATORY verdict landed
on a health story about an AI appointee - which is why lone single-article
threads never vote alone.

**Decision.** Keep the tri-state gate and the census. Scores measure
entity/category fit; 1.0 never means "same narrative".

---

## D-010 · No frontend E2E framework yet

**Context.** The frontend had no test harness for a long time; UI items were
type-checked and manually inspected.

**Status.** <span class="status status-blocked">Blocked</span> - TEST-008 is an
open decision, not an implementation. A Vitest + Testing Library suite now
exists (29 frontend tests after the UX metrics review, up from 22), but there is
still no E2E/browser harness. Contract safety comes from shared `types.ts`
shapes and backend `ApiContractTests` pinning the payloads the UI consumes.

**Decision (provisional).** Do not add Playwright or similar until an owner
chooses the framework and the CI budget. Manual browser validation remains an
explicit gap.

---

## D-011 · Aftermath: fixed horizon and benchmark adjustment

**Context.** The original aftermath median mixed cases measured over different
numbers of recorded closes, and raw returns mostly measure market drift.

**Alternatives considered.** Keep the variable first->last window; fix +1/+5/+20
and report each; subtract SPY; subtract a sector ETF; fit a market model.

**Evidence.** Implemented in pure math and unit-tested: estimation-window
recovery of a known beta, exact market-model abnormal return (6.5%, pinning
`5*alpha + beta*Rm` rather than `alpha + beta*Rm`), 59/60 and 19/20 pair
boundaries, inner-join/no-forward-fill, unreliable flags for low R^2,
out-of-range beta or high SE(beta), and no post-peak rows in estimation. The
primary figure is the fifth post-peak trading-day close; incomplete cases are
counted, never padded. Real SPY/ETF series over the registry are
**NEEDS-LIVE**.

**Decision.** Fixed 5-day horizon is primary; the variable window is retained
as a labelled secondary. Adjustment status is explicit:
`market-model | market-adjusted | unadjusted | unreliable`.

---

## D-012 · Resample companies, not pairs

**Context.** Benchmark pairs share companies, so pair-level bootstrap intervals
understate dependence.

**Evidence.** Pair counts vastly exceed independent units: SENTiVENT has 435
company pairs from 30 companies; the test split has 15 pairs from 6 companies.
A pair enters a resample only when both companies are present. Effective n is
reported as the distinct-company count - a conservative independent-unit
count, not a variance-based design effect.

**Decision.** Company-cluster bootstrap for every interval; paired cluster
bootstrap for mechanism contrasts; report SE, minimum detectable difference
(2.8 x SE at 80% power) and relative effect. A jackknife and size-controlled
subsampling accompany the main table.

---

## D-013 · No pooled benchmark headline

**Context.** SENTiVENT, SENTiFM and EDT measure different things.

**Evidence.** SENTiVENT company pairs compare multi-article narratives (median
8 articles/company). EDT company pairs are effectively event-type agreement
because 408 of 453 companies have one article. SENTiFM company identity has
ties for 159 of 432 documents.

**Decision.** Report per dataset, never a combined row. Pooling would mix label
semantics and produce a misleading number.

---

## D-014 · Keep article weights; no duplicate reweighting

**Context.** Syndicated duplicates inflate narrative prevalence and BBM scores
(+0.051 at 0.75 in the synthetic clustering study).

**Alternatives considered.** Article weights (incumbent), sqrt weights, equal
weights, unequal-volume weighting.

**Evidence.** Paired intervals on SENTiVENT: sqrt +0.013 [-0.010, 0.037];
equal +0.009 [-0.048, 0.065]; unequal-volume -0.033 [-0.109, 0.016]. Sqrt was
worse on separate duplicate clusters. None excludes zero.

**Decision.** Keep article weights. The deeper fix - multiplicity on a unique
narrative rather than N duplicate members - is recorded as a recommendation,
not implemented, because it needs a duplicate identity model.

---

## D-015 · Centered embeddings are not a drop-in fix

**Context.** Uncentered embeddings are anisotropic; a shared mean direction inflates every cosine.

**Evidence.** Synthetic: centering at the same 0.75 over-splits catastrophically
(B: 27-30 threads, A: 12). Real: centered ARI against production 0.020-0.246;
at 0.75 the centered partition has 90 threads vs 39, 77% singletons vs 19%, and
silhouette 0.138 vs 0.260.

**Decision.** Do not replace the representation without recalibrating the threshold. Centering changes the similarity scale; it is a representation experiment, not a cleanup.

---

## D-016 · MkDocs Material for this documentation site

**Context.** The deliverable must satisfy engineers and researchers, be extensible, and add no heavy infrastructure.

**Alternatives considered.** VitePress; Docusaurus; plain Markdown; a custom HTML site.

**Evidence.** MkDocs 1.6.1, Material 9.7.7 and pymdown-extensions 11.0.1 were already
installed. Material gives admonitions, content tabs, footnotes, search, and Mermaid
through a `superfences` custom fence with no extra plugin. VitePress would add a
Node package tree and an SPA runtime; Docusaurus adds more still. The Markdown
source stays readable in the repository and on GitHub.

**Decision.** MkDocs Material, with a custom stylesheet for status badges and
static SVG charts generated by `docs/assets/generate_charts.py`.

---

## D-017 · Integrate the per-dimension contract behind default-off flags

**Context.** The multi-view research recommended a dimension-specific similarity layer. The production article schema has no event card, and the validated event representation was an LLM card that does not exist in production.

**Alternatives considered.** Keep research-only; ship a fused score; ship the event layer on by default; ship the contract behind flags.

**Evidence.** Flag-off serialization is byte-identical (`dimensions` is omitted, not null), pinned by `SimilarityContractSerializationTests.FlagOff_OmitsDimensionsEntirely`. Contract failures are caught and logged so they cannot cost the stable pairs. The event extractor is a lexical proxy ported from the research normalizer; it has **not** been benchmarked against SENTiVENT and its accuracy is unmeasured. The research event AUC 0.724 used LLM cards and does not transfer to it. The symbolic reranker's +0.034 P@5 was also measured on the card representation.

**Decision.** Ship the contract, symbolic layer and rerank behind `Similarity:PerDimensionContract`, `SymbolicEventLayer` and `EventRerank`, all default false. No schema or storage change. The contract plumbing is ready for design review; the event dimension and rerank are **not production-ready** and must be described as experimental.

**What would reopen it.** A measured accuracy for the lexical extractor against human event labels, a retrieval evaluation with the flags on, and owner approval for a production Web change.
