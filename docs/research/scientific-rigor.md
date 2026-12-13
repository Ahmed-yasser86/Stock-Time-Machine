# Scientific rigor

What makes a claim in this project trustworthy is not the confidence of its
prose. It is the chain: a stated question, a design that could fail, an
artifact that can be re-read, a result that includes its uncertainty, and a
decision that records what was rejected.

## Evidence hierarchy

Not all evidence is equal. Pages label which level they stand on.

| Level | Evidence | Example |
|---|---|---|
| L0 | Assertion, no artifact | "the system predicts moves" (never claimed) |
| L1 | Code fact | the cutoff is computed in `TemporalBoundary` |
| L2 | Offline unit test | bridge fixture splits under average linkage |
| L3 | Synthetic experiment with truth | fixture ARI at 0.75 |
| L4 | Real-corpus measurement without labels | structural stability ARI 0.865-1.000 |
| L5 | Real-corpus measurement against human labels | SENTiVENT company-pair AUC |
| L6 | Independent replication / external review | not yet attained for the headline results |

Most results here are L3-L5. The documentation never presents L3 as L5, and
never presents L1 as empirical evidence.

## Independent review

- **Reviewer agents.** Multi-agent waves run a worker and a separate reviewer
  agent in an isolated worktree. The reviewer independently reruns the suite.
  In the recorded waves the first verdict was sometimes DO-NOT-MERGE for real
  defects (a progress writer sharing the pipeline's scoped DbContext; nginx CSP
  blocking API/SSE; a half-open circuit breaker that could wedge), which were
  fixed red-first and re-reviewed to APPROVE-MERGE.
- **Scientific audit.** A read-only audit recomputes reported numbers from
  exported data. It found no mismatch in the rerun of the five statistical
  analyses; it did find that the registry's >=3-year history requirement could
  not be checked from the worktree and marked it NEEDS-LIVE.
- **Attribution investigation.** A separate code-and-artifact review corrected
  the framing of SCI-005 (it is an evidence-sufficiency study, not an
  attribution study) and showed the package withheld information the rubric
  required. This is review working as intended: it changed the interpretation,
  not just the formatting.
- **BBM final review.** An independent reviewer verified every number twice
  before APPROVE-MERGE; residual wording issues were recorded as non-blocking.

## Reproducibility practice

- Fixed seed (`20261211`) recorded with every research run.
- Corpus pinned by SHA-256 where it is external.
- Exact commands, resample counts and tool versions recorded per report.
- Machine artifacts kept outside the repository; the durable embedding cache
  survives worktree deletion so paid embeddings are not lost.
- Where artifacts are absent, the result is labelled as such rather than
  reconstructed from memory.

## Ablations and robustness

A result is not a single row. The standard battery:

- **Leave-one-cluster-out jackknife** - does one company drive it?
- **Size-controlled subsampling** - is it an artifact of unequal set sizes?
- **Article-count strata** - does it hold in balanced pairs?
- **Label sensitivity** - does it survive five label definitions?
- **Temporal and event-type strata** - where does it generalize?
- **Mechanism ablations** - e.g. BBM with sqrt/equal/unequal weights, geometric
  vs arithmetic combination, one-to-one vs many-to-one, medoid vs best match,
  floor variants. Nine alternative changes were rejected for lack of CI evidence.
- **Null-model sensitivity** - i.i.d. vs block permutation; rotation vs decoy.
- **Embedding noise floor** - duplicate texts embed at mean cosine 0.984, so
  differences below ~0.02 AUC are not interpreted.

## Statistical testing discipline

- Intervals, not stars: AUC with 95% cluster CI, paired differences with SE and
  MDD, explicit `significant` flags only when the interval excludes zero.
- Multiplicity is controlled over the full family, counted before display.
- Power is stated: a 15-pair, 3-positive test split with MDD 0.35-0.40 is called
  inconclusive, not negative.
- Nulls are validated: a permutation tail is checked against the analytic tail;
  a rotation null that inflates z is rejected as invalid rather than used.
- p-values are never reported without the test that produced them and the
  family they belong to.

## Limitations stated up front

Every experiment page has a limitations section. The recurring ones:

- One embedding snapshot; model non-determinism bounds mechanism differences.
- Human narrative labels are scarce; several questions are blocked.
- Company-level samples have few independent clusters.
- Labels are proxies (event annotations for narrative sharing; price direction
  for sentiment calibration).
- The corpus is English financial news, mostly large caps, with provider-driven holes.
- Synthetic fixtures are a model of the geometry, not the geometry.

## Anti-overclaiming

Specific examples of claims that were **not** made, and why:

| Tempting claim | Status | Why not |
|---|---|---|
| "BBM is the best pooling mechanism" | Not established | no alternative is significantly worse on both corpora; BBM loses on SENTiFM point estimates |
| "BBM reaches 0.80 AUC" | Rejected | measured 0.725 [0.621, 0.821] on SENTiVENT company pairs |
| "The benchmark proves the production system" | Overclaim | the benchmark measures mechanisms on public corpora, not the product |
| "0.75 is the optimal threshold" | Withdrawn | optima span 0.62-0.78 and perfect ranges are disjoint |
| "Duplicates are harmless" | Rejected | they inflate BBM by +0.051 at 0.75 in the synthetic study |
| "The LLM study invalidates attribution" | Corrected | it invalidated a labelling instrument; origin attribution was never posed |
| "Regime agreement is real" | Qualified | median kappa -0.013; only 11 of 22 naive-significant pairs survive the block null |
| "The aftermath panel shows excess return" | Experimental | market-model code is tested, but real benchmark series are NEEDS-LIVE |
| "The triggers are validated" | Not measured | the reference-label gate failed; no precision/recall exists |
| "Centering embeddings improves clustering" | Rejected | it fragments threads on real data (77% singletons) |

## Claim verification

Every technical claim in this documentation was checked against an artifact:

1. Code claims were read in the source (thresholds, caps, dimensions,
   constants).
2. Numeric claims were traced to a report table, a JSON artifact, or a test
   run.
3. Test counts were re-run in this worktree rather than quoted (948 + 110 + 81 backend suites, 35 frontend).
4. Where two artifacts disagreed (e.g. an older documented benchmark snapshot
   vs the current `report.json`), the documentation states which snapshot it
   quotes and why.
5. Where no artifact exists (e.g. the standalone synthetic pooling report), the
   page says so and marks the claim as sourced only to the backlog summary.

This process is itself part of the research record: it is the difference
between documenting a project and marketing it.

## Cross-references

- [Evaluation framework](evaluation-framework.md)
- [Threats to validity](threats-to-validity.md)
- [Experiment index](experiment-index.md)
- [Reproducibility](../engineering/reproducibility.md)
