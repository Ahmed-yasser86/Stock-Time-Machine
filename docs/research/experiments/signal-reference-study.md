# Signal reference-label study (SCI-005)

<span class="status status-rejected">Rejected</span>

**Question.** The six deterministic triggers fire, but do they detect something? Can a panel of LLM reviewers produce reference labels reliable enough to measure trigger precision and recall?

**Evidence.** `BACKLOG.md` SCI-005 row (30 units; alpha 0.4274 / 0.3498; gate 0.6); `EXECUTION_REPORT.md` Batch 19; `ATTRIBUTION_INVESTIGATION.md` (independent re-reading of the design). The pilot artifacts are not in the checkout.

## Hypothesis

If three reviewer lenses, given the frozen pre-event evidence package for one `(case, fired signal)` unit, agree on a 4-way verdict (`supported | partially-supported | unsupported | insufficient-evidence`) at Krippendorff alpha >= 0.6, those labels can serve as reference truth for per-trigger precision/recall.

## Data and sample

- **30 units**, each one frozen hype case plus one fired signal, sampled deterministically by `SHA-256(seed|unitId)` rank (cap 30).
- **88 labels** in rubric v1, **87** after the single permitted revision.
- Three reviewer lenses: the **same model**, temperature 0, differing only by an instruction line.
- No human labels; no ground truth.

## Method

- Strict JSON parsing; disagreement adjudicated by a fourth call; unresolved is a real outcome.
- Gate statistic: Krippendorff's alpha over the 4-way verdicts. Fleiss kappa reported as a cross-check.
- If the gate passed, labels would feed per-trigger precision/recall. It did not pass, so no metric was computed.

## Results

| Measure | Rubric v1 | After revision | Gate |
|---|---:|---:|---:|
| Krippendorff's alpha | **0.4274** | **0.3498** | 0.6 |
| Fleiss kappa | 0.4337 | 0.3298 | - |
| Units | 30 | 30 | - |
| Labels | 88 | 87 | - |

**Gate failed.** Conventional reading: alpha below ~0.667 is unreliable for tentative conclusions, ~0.8 for firm ones. The revision did not improve reliability; the 0.08 difference is not good evidence of a true change at n=30 with the same model and package structure.

Dominant disagreement (documented): the `insufficient-evidence` boundary.

## Interpretation

- What it diagnoses: this 4-way instrument was not reproducible across lenses on these packages.
- What it cannot diagnose: whether any label was correct (no ground truth); which criterion or unit drove disagreement (artifacts absent); whether model capability is the cause (one model only); whether better metadata or a different rubric would raise reliability (no manipulation); anything about origin-attribution accuracy (never measured).

An independent investigation found the package withheld information the rubric required (descriptions, URLs, thread membership, category basis), showed peak-day items as pre-peak evidence, and lost sub-day ordering. That makes the alpha failure consistent with an instrument-design problem. It does not prove the task is easy.

## Alternatives considered

| Route | Assessment |
|---|---|
| Human reference labels | Expensive but the only independent anchor; not run |
| Binary rather than 4-way verdict | Plausibly more reliable; untested |
| Richer package (descriptions, URLs, membership) | Supported by code review; untested as a manipulation |
| Different model | Not identified - only one family was used |
| **Hybrid (defined)** | structural battery + pre-registered outcome study + a small binary human attribution sample |

## Final decision

**Reject the LLM reference labels.** They are not used. The hybrid alternative is defined; its first two components are implemented, the human sample is not.

## Limitations

- One model family; lenses are not independent agents.
- No ground truth; alpha measures consistency, not correctness.
- n=30 units; prevalence-sensitive with a dominant category.
- Per-unit artifacts were not preserved, so the failure cannot be further decomposed.
- Candidate units are conditioned on a trigger having fired and are not independent.

## Cross-references

- [Attribution and narrative origin](attribution.md) - the full investigation
- [Signals (hs-v1)](../../signals.md) - what the triggers are
- [Decision log](../decision-log.md) R-006
- [What we would do next](../what-next.md) - the hybrid route
