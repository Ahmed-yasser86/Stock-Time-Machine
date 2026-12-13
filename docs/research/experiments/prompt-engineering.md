# Prompt engineering study (P1-P5)

<span class="status status-rejected">Primary question rejected</span>
<span class="status status-accepted">P5 supported for family coverage only</span>

**Question.** Before blaming the oracle-to-LLM gap on model extraction limits: does the LLM extract better under better prompting? Five prompt variants, same model, schema, articles and labels.

**Evidence.** `PROMPT_STUDY_REPORT.md` in the research worktree; artifacts under `artifacts/prompt-study/` (`ps-quality.json`, `ps-downstream.json`, `ps-consistency.json`, `ps-costs.json`, `ps-attribution.json`, `examples.json`, extractions, event embeddings).

## Hypothesis

If the gap is an extraction limit, richer instructions (P2), curated few-shot examples (P3), diverse examples (P4) or a strict structured-output contract with a closed taxonomy (P5) should improve fine-grained event discrimination over the current production prompt (P1).

## Data and sample

| Item | Value |
|---|---|
| Corpus | The same 167 SENTiVENT study articles, 30 companies |
| Pairs | 13,861 non-duplicate (517 subtype-positive, 389 same-company) |
| Splits | 127 train / 23 validation / 17 test articles; 5 company-disjoint folds |
| Extraction calls | **835** (5 variants x 167 articles), **0 failures**; a 12-article repeat per variant for consistency |
| Embedded texts | 3,659 for the embedded event views |
| Bootstrap | 1,000 company-cluster resamples, 95% percentile; paired deltas resample the same companies |
| Seed | 20261213 |

## Models

- Extraction: `gemini-3.5-flash-lite`, temperature **0**, identical JSON schema and `maxOutputTokens = 2048` for all variants.
- Embeddings for the embedded views: `gemini-embedding-2-preview`, 3072-d.
- Taxonomy normalizer: the same closed family mapping for every variant.

## The five prompts

| Variant | Prompt | Examples | Mean prompt tokens | x P1 |
|---|---|---|---:|---:|
| P1 | current production `event-card-v3` | none | 1,246 | 1.00 |
| P2 | improved zero-shot: field contract, extraction rules, coverage, negation, polarity/status semantics, quote rules | none | 1,994 | 1.60 |
| P3 | P2 + 2 curated examples (positive/negative) + 1 counter-example with reasons | 2 full + 1 negative | 5,436 | 4.36 |
| P4 | P2 + 5 diverse examples (legal/negative, macro/M&A/rating, multi-family, temporal, multi-event earnings) | 5 full | 9,353 | 7.51 |
| P5 | strict structured-output contract + closed 17-family taxonomy with definitions, enum semantics, validation checklist | none | 1,872 | 1.50 |

## Method

- Only the prompt text differs; model, temperature, schema, articles, pairs, labels, normalizer and seed are identical.
- Few-shot examples come only from SENTiVENT train/validation articles whose company never appears in the held-out test split and which are not evaluation articles. Five qualified: `dis12`, `goog07`, `ge01`, `ge09`, `fb05`, covering six families.
- Example cards were extracted with P1, then curated (keep human families, canonicalize types, drop polarity contradictions and non-verbatim quotes, generalize names). They are teaching artifacts and are never scored; they are model-derived, which is a stated limitation.
- Metrics: family precision/recall/F1 against human family sets with permutation nulls, subtype-parent coverage, downstream symbolic/BBM/pooled AUC on the same pairs, targeted probes, per-fold stability, consistency on a repeat, token/latency cost.

## Results

### Event counts

| Variant | Events | Events/article | Ratio to human mentions | Spearman count | Max events |
|---|---:|---:|---:|---:|---:|
| P1 | 437 | 2.62 | 0.124 | 0.336 | 6 |
| P2 | 598 | 3.58 | 0.169 | 0.366 | 8 |
| P3 | 578 | 3.46 | 0.164 | 0.405 | 7 |
| P4 | 498 | 2.98 | 0.141 | 0.409 | 6 |
| P5 | 713 | 4.27 | 0.202 | 0.419 | 8 |

Prompting moves the count from 2.62 to 4.27 (+63%) but every variant stays an order of magnitude below the mention-level human annotation (21.16/article).

### Family classification

| Variant | Precision [CI] | Recall [CI] | F1 [CI] | Permutation null P / R | Subtype coverage |
|---|---|---|---|---|---|
| P1 | 0.771 [0.711, 0.827] | 0.332 [0.290, 0.373] | 0.434 [0.388, 0.479] | 0.365 / 0.144 | 0.512 |
| P2 | 0.671 [0.624, 0.722] | 0.357 [0.327, 0.388] | 0.442 [0.411, 0.472] | 0.339 / 0.175 | 0.575 |
| P3 | 0.702 [0.646, 0.748] | 0.360 [0.326, 0.393] | 0.448 [0.412, 0.484] | 0.346 / 0.172 | 0.569 |
| P4 | 0.726 [0.677, 0.772] | 0.346 [0.311, 0.379] | 0.444 [0.410, 0.479] | 0.350 / 0.159 | 0.562 |
| P5 | 0.692 [0.645, 0.734] | 0.482 [0.443, 0.521] | **0.540 [0.503, 0.573]** | 0.327 / 0.217 | **0.677** |

All variants are far above their permutation null. Paired deltas vs P1:

| Variant | F1 | Precision | Recall |
|---|---:|---:|---:|
| P2 | +0.008 [-0.029, +0.045] | -0.101 [-0.150, -0.047] | +0.025 [-0.009, +0.059] |
| P3 | +0.014 [-0.014, +0.041] | -0.074 [-0.118, -0.030] | +0.028 [+0.007, +0.051] |
| P4 | +0.009 [-0.020, +0.036] | -0.047 [-0.088, -0.009] | +0.014 [-0.008, +0.035] |
| **P5** | **+0.105 [+0.074, +0.138]** | **-0.078 [-0.125, -0.033]** | **+0.150 [+0.120, +0.179]** |

Only P5's F1, precision and recall deltas exclude zero - and the F1 gain comes with a significant precision **loss**. P2/P3/P4 buy small recall increases at significant precision losses.

!!! warning "P5's information advantage"
    P5's 17-family taxonomy is a superset of the human type families the scorer uses, so P5 is told the vocabulary the evaluation rewards. It is a legitimate general financial-event taxonomy, but the comparison is not symmetric, and part of P5's recall gain may be vocabulary leakage into the metric rather than better extraction.

### Downstream subtype AUC (517 positives)

| Variant | Symbolic | Event-BBM | Event-pooled | Event-text TF-IDF | Pooled-text TF-IDF |
|---|---:|---:|---:|---:|---:|
| P1 | **0.732 [0.676, 0.792]** | **0.595 [0.534, 0.668]** | 0.628 [0.573, 0.694] | 0.544 | 0.592 |
| P2 | 0.696 [0.639, 0.761] | 0.581 | 0.592 | 0.573 | 0.610 |
| P3 | 0.719 [0.660, 0.781] | 0.566 | 0.607 | 0.544 | 0.600 |
| P4 | 0.707 [0.649, 0.769] | 0.580 | **0.629 [0.565, 0.698]** | 0.547 | 0.599 |
| P5 | 0.715 [0.665, 0.774] | 0.565 | 0.564 | 0.557 | 0.588 |

Paired symbolic deltas vs P1: P2 -0.035 [-0.068, +0.000]; P3 -0.012 [-0.045, +0.019]; P4 **-0.026 [-0.053, -0.001]**; P5 -0.017 [-0.062, +0.025]. P4's stored CI is borderline: an independent 2,000-draw bootstrap gives [-0.053, +0.000] with 2.8% of draws >= 0, inside the ~0.03 run-to-run noise floor. It is evidence against a P4 gain, not proof of a reliable loss.

**No variant improves the fine-grained event score.** P5 raises coarse type-relatedness (0.632 -> 0.687) and the broad event-vs-unrelated probe (0.803 -> 0.832) but is not better at the hard same-type/different-subtype discrimination (0.718 -> 0.692).

### Generalization and stability

- Held-out test companies (17 articles): subtype coverage P1 0.526, P2 0.589, P3 0.589, P4 0.611, **P5 0.811**; P5 family recall 0.516.
- Families never shown in examples: coverage P2 0.215, P3 0.202, P4 0.181, **P5 0.368**. Few-shot prompts shift output toward their example families without transferring to unseen ones.
- Per-fold symbolic AUC means: P1 0.748, P5 0.749 - equal from opposite strengths (P1 wins folds 0, 1, 4; P5 wins 2, 3). No variant is consistently better.
- Repeat consistency at temperature 0 (12 articles): family-set Jaccard 0.665-0.833. The between-variant AUC differences (mostly < 0.03) are the same order as this noise for several variants.

### Cost

Prompt tokens 1,246 / 1,994 / 5,436 / 9,353 / 1,872 (P1-P5). Latency is flat (2.68-3.17 s mean; 3.68-3.91 s p95). P4 costs 7.5x P1's input tokens for no measured gain. Retry counts reflect when each variant ran against rate limits, not the prompt.

### Identity and schema honesty

- Identity leaks rise with event count: P1 24, P2 47, P3 52, P4 41, **P5 85** across 15/29/32/25/46 articles. After the deterministic role-replacement post-pass, clean cards converge to 151-160/167. The post-pass is doing real work; prompting did not solve it.
- `status=denied` is emitted 0 times by P1/P2/P5 and twice by P3/P4. Negation-context probes are at chance for every variant (0.516-0.540) **and for the oracle** (0.498). Temporal-context probes are 0.456-0.489, oracle 0.473. The schema has no negation field and only free-text time: a **schema gap, not a prompt gap**.

## Uncertainty

- One extraction per variant (except the repeat); differences below ~0.03 AUC are not separable from run-to-run variance.
- Company-cluster CIs for the main views; several embedded TF-IDF views have no CIs.
- 24 stance flips; CIs span ~0.5-0.8.
- AP is a point estimate; not bootstrapped.

## Interpretation

- Better instructions changed what the model writes, not how well it discriminates.
- Few-shot examples are not supported: ~0 F1/AUC change at 2.7-7.5x prompt cost, a mild family bias, and no unseen-family transfer.
- P5's closed taxonomy is the only prompt that moves field-level quality: it is a coverage and vocabulary-control intervention. It does not improve subtype identity.
- The residual is not a prompt residual: best subtype AUC 0.732 vs oracle 0.828; best broad probe 0.832 vs 0.987; P5 emits 63% more events but ranks same-event pairs no better.

## Alternatives considered

| Alternative | Assessment |
|---|---|
| Keep P1 | Chosen: best subtype AUC, BBM and pooled views among variants |
| Adopt P5 broadly | Rejected as the subtype identity score: -0.017 AUC (CI includes 0), 53 cards with a hard error (114/167 clean), 85 identity leaks, outcome completeness 0.719 |
| P5 for coverage/type views only | Supported: F1 +0.105, coverage +0.165, type AUC 0.687, unseen-family coverage 0.368 |
| More few-shot examples | Not supported by the evidence |
| Rely on prompt wording for negation/temporal | Rejected: at chance even for the oracle; needs a schema change |

## Decision

- **Keep P1** as the event-identity extraction prompt.
- **Consider P5's closed taxonomy** only for coverage/coarse-relatedness views, paired with the identity post-pass.
- **Do not add few-shot examples** for this task.
- Fix the **schema/granularity** (negation, temporal status, mention-level profile) before more prompt work.

## Limitations

- One dataset (SENTiVENT), one model, one prompt family; no SENTiFM/EDT transfer, no cross-model check.
- P3 vs P4 confounds example count and diversity.
- Example cards are curated from P1 output on dev articles (model-derived teaching artifacts).
- The P5 taxonomy overlaps the scorer's human type vocabulary (information advantage).
- Negation/temporal are text-cue proxies; stance has 24 negatives; the test split has 17 study articles.
- One extraction per variant; run-to-run consistency is only moderate.
- No USD pricing was available; cost is tokens and latency.

## Reproduction

Run from `experiments/event-representation` (Python 3.14, numpy 2.5, scikit-learn 1.9, scipy 1.17):

```powershell
python ps_examples.py      # select + curate examples (dev-only) -> examples.json
python ps_extract.py       # P1-P5 over 167 articles, cached/resumable
python ps_evaluate.py      # field/card level -> ps-quality.json
python ps_embed.py         # embedded event views (study-local cache)
python ps_downstream.py    # similarity benchmarks -> ps-downstream.json
python ps_consistency.py   # 12-article repeat -> ps-consistency.json
python ps_costs.py         # tokens/latency -> ps-costs.json
python ps_attribution.py   # factor attribution -> ps-attribution.json
```

Keys come from `Gemini__ApiKey` or `GEMINI_API_KEY` in the environment, are never written or printed, and are not needed for analysis. Extraction is cached by `sha256(model + variant + temperature + full prompt)`.

## Cross-references

- [Multi-view similarity architecture](multiview-architecture.md)
- [FinBERT evaluation](finbert-evaluation.md)
- [The per-dimension similarity layer](../../engineering/similarity-layer.md)
- [What we would do next](../what-next.md)
