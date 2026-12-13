# Attribution and narrative origin

<span class="status status-inconclusive">Inconclusive</span>

**Question.** Can the system identify where a narrative came from (who published it first), and if not, is the bottleneck the model, the representation, the retrieval, or the rubric?

**Evidence.** `ATTRIBUTION_INVESTIGATION.md` (read-only code-and-artifact investigation); `BACKLOG.md` entry "Attribution evaluation" (24 controlled stories, merged as `de80825`, no production change); `docs/SCIENTIFIC_AUDIT.md` context for SCI-005.

## Two questions that must stay apart

1. **Why did SCI-005's reference-label agreement fail** (alpha 0.4274 / 0.3498)?
2. **What would origin attribution take**, and is the current input adequate?

Mixing them produces the overclaim that "LLMs cannot attribute". The investigation shows that question was never posed. SCI-005 judged whether pre-event evidence *supported a stated trigger claim*; no model was asked who originated a narrative.

## Artifact availability

The SCI-005 artifacts (`units.jsonl`, `analysis.json`, `pilot-report.md`, corpus export) are **not present** in the checkout. `artifacts/` is gitignored and `git log --all -- "artifacts/*"` is empty: they were never committed. The only surviving summary is one backlog row and a paragraph in the execution report. Per-unit causes therefore cannot be ranked from artifacts; the investigation labels its own inferences as such.

## What the reviewer package actually contained

| Available in the frozen case | Shown in the package? | Why it matters |
|---|---|---|
| Article title, source, date | yes | the only article evidence |
| Article description | **no** | already in the data source; costs nothing to include |
| Article URL | **no** | not even modelled in the harness |
| Thread brief summary | **no** | not modelled |
| Thread category basis / rationale | **no** | needed to audit the trigger-support criterion |
| Thread -> article membership | **no** (a count only) | the reviewer cannot see which articles make a thread financial |
| Social posts and counts | **no** | amplification is invisible |
| Arrival map, sentiment, uncertainty, regulatory tiers | **no** | all frozen in the case, none presented |

The package showed the **peak day's** evidence set, not the 20-day pre-peak window, and converted timestamps to `DateOnly`, so a same-day post-move article reads as pre-event evidence. The rubric ordered reviewers never to use post-event items; at day granularity that was impossible to obey.

## The representation cannot support origin

Established from code, not hypothesis:

- Article identity is a SHA-256 of the trimmed URL, per provider, with no canonicalization beyond that.
- Storage deduplicates globally and is **first-fetch-wins**; reads are symbol-partitioned, so a syndicated story is invisible to the second symbol.
- There is **no author field** anywhere in the domain model and no provider supplies one.
- There is no wire credit, canonical link, syndication parent, or publisher first-seen record. `FirstSeen` is when *our pipeline* saw a layer.
- GDELT is queried by symbol, 7 days back, 20 rows/day; MarketAux 20/day; Alpha Vantage limit 50; GDELT Cloud is entity-anchored and starts March 2026.

To identify origin you need canonical identity, author/publisher per version, publisher timestamps, republication links, and the full version set. The system has none in usable form. **This conclusion is independent of model strength.**

## SCI-005 methodology

- Unit: one `HypeCase` plus one fired signal; sampled deterministically by `SHA-256(seed|unitId)` rank, capped at 30.
- Three reviewer **lenses**, all the same model at temperature 0 - one instruction line each, not independent agents.
- Strict JSON parsing; disagreement goes to a fourth adjudicator call; unresolved is a real outcome, never coerced.
- The `confidence` field is the model's self-report, clamped, used only in a summary - not calibrated and not used for the verdict.
- Criteria: (a) a real dated event with a material move, (b) sufficient temporally valid pre-event evidence, (c) the trigger claim supported.
- Krippendorff's alpha is chance-corrected agreement, **not accuracy**; Fleiss kappa tracked it closely (0.4337 / 0.3298), so the low value is not an implementation artifact.

Candidate selection is conditioned on a trigger having fired and units are not independent (one event can contribute several units). Any origin conclusion from such a set would describe the collection, not the narrative.

## Controlled attribution evaluation

A separate harness (`StockTimeMachine.AttributionStudy`) ran a pre-registered study on **24 controlled stories / 66 documents** with fixture-defined truth. Six attribution targets are separate outputs: original author, earliest observed, republication, amplification, independent emergence, unknowable.

Conditions were factorial, not just "more": representation R0-R3 (current package -> descriptions/URLs -> author/canonical/wire credit -> full version chain with timestamps), retrieval Q0-Q1 (symbol-anchored -> cross-symbol/cross-domain), and task M0-M1 (final verdict -> evidence-backed hypothesis with citations and abstain).

### Results

| Finding | Result |
|---|---|
| Corrected pre-registered verdict | **reasoning / rubric** |
| Representation gain | **0.048** - below the 0.05 epsilon; range 0.048-0.619 depending on the same-day tie-break, so neither credited nor cleared |
| Retrieval gain | **0.000** |
| Model F1 at R3+Q1 | **0.800** vs **1.000** for deterministic rules (model - rules = -0.200) |
| Republication | model F1 **1.000** |
| Origin errors | decisions, not missing evidence |
| Earliest-observed | model 11/12 vs rules **24/24** |
| Unknowable stories | every arm abstained (3/3); zero fabricated origins |
| Primary endpoint: FDR <= 25% at coverage >= 50% | point estimate **11.1% at 66.7% coverage** - passes; **Wilson upper bound 43.5%** - not robust |

## Bottleneck verdict

| Factor | Verdict | Confidence | Why |
|---|---|---|---|
| Input quality / representation | **major** for real attribution; likely contributor to SCI-005 | high (code), medium (alpha) | no author/canonical/lineage/amplification; available metadata dropped |
| Metadata completeness | **major** | medium-high | the harness strips fields it already holds |
| Retrieval | **major** for the corpus, upstream of SCI-005 | medium | per-symbol partition, daily caps, first-fetch-wins |
| Attribution methodology / rubric | **major** for SCI-005; **absent** for origin (no method existed) | medium-high | 4-way scale, under-specified boundary, unauditable trigger criterion |
| Model capability | **not demonstrated, not identified** | low | one model family, no human anchor, no manipulation |
| Combination | **yes** - no single factor established | high | artifacts needed to rank them are absent |

## Interpretation

The alpha failure is evidence about the **reliability of a labelling instrument**, not about the limits of LLM attribution. The best-supported bottlenecks are rubric/package design for SCI-005 and data/provenance plus ground truth for genuine origin attribution. Model capability may matter; nothing here shows that it does, and nothing shows that it does not.

## Final decision

**Inconclusive; no production change.** The deterministic provenance layer is the recommended next step (canonicalization, identity fingerprints, timestamp ordering, syndication detection, wire-credit extraction, amplification), followed by a small human-verified binary sample. The LLM should output hypotheses with citations and abstention, not a single unsupported verdict.

## Limitations

- Synthetic/controlled corpus, one model, no human anchor.
- Fixture truth has not been verified against real publisher pages.
- Cached model answers; narrative-identity calls need human judgment.
- Per-unit SCI-005 causes cannot be measured because criteria and quote provenance were not preserved.
- The primary endpoint is not robust to its uncertainty interval.

## Cross-references

- [Signal reference study](signal-reference-study.md) - the SCI-005 record
- [Evaluation framework](../evaluation-framework.md)
- [Threats to validity](../threats-to-validity.md)
- [What we would do next](../what-next.md)
