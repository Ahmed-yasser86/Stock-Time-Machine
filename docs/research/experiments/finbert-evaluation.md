# FinBERT evaluation (E1-E3)

<span class="status status-rejected">E1 Rejected</span>
<span class="status status-accepted">E2 Accepted narrowly</span>
<span class="status status-inconclusive">E3 No incremental value</span>

**Question.** Does the local FinBERT model add usable signal to the multi-view similarity architecture - as a stance/polarity view (E1), as a 768-d document view (E2), or as a complementary fused view (E3)?

**Evidence.** `FINBERT_EVALUATION.md` in the research worktree; artifacts `finbert-e1.json`, `finbert-e2.json`, `finbert-e3.json`, `finbert-cls-embeddings.tsv`, `finbert-cls-meta.json`, cached sentiment records. The report is the source for every number below.

## Hypothesis (pre-registered)

- **E1.** FinBERT polarity (sign + confidence per side) adds signal to the stance-flip probe beyond the symbolic event set. Primary contrast: OOF logistic `[event-symbolic, finbert-agree]` minus `event-symbolic`. Non-regression: event-identity AUC/AP with paired CI lower bound >= -0.01.
- **E2.** The 768-d FinBERT `[CLS]` (mean over 512-token chunks, L2-normalized) is at least as good as the raw 3072-d Gemini embedding as a document-similarity score on the same pairs, labels and company-disjoint splits, and/or useful as a reranker. Primary metric: event-identity AUC, paired delta `finbert-cls - raw`, accept only if the company-cluster 95% CI excludes zero.
- **E3.** FinBERT adds usable signal on top of the current architecture (raw, event-symbolic, event-BBM, stance-symbolic, topical) as a *complementary* view rather than duplicating it.

## Data and sample

| Item | Value |
|---|---|
| Corpus | SENTiVENT, 167 articles, 30 companies |
| Pairs | 13,861 non-duplicate pairs (389 same-company, 517 subtype-positive, 11,624 type-related) |
| Labels | Human annotations only: same event = subtype Jaccard >= 0.5; related = type Jaccard > 0; stance flip = shared subtype with opposite one-sided polarity |
| Splits | 5 company-disjoint folds (6 companies each), deterministic from the sorted company list |
| Bootstrap | 1,000 company-cluster resamples, 95% percentile intervals, paired deltas resample the same companies |
| Seed | 20261213 |

E1 also uses two stance probes:

- the **existing** probe: n = 6,824 rows, 24 flips (article-wide one-sidedness);
- the **new** probe `opposite-polarity-same-event`, built from human annotations per shared subtype: n = 351 pairs, 63 flips. The two flip sets are **disjoint** (0 shared pairs): they encode different notions, so the new probe is a complement, not a superset.

## Models

- **FinBERT:** `ProsusAI/finbert`, CPU. E1 used the running sidecar (health-payload revision `0bc2ac1...`). E2 and E3 loaded the cached local snapshot recorded by `scripts/nlp/MODEL_VERSION.txt` (`4556d130...`), because the sidecar does not expose `[CLS]` and the cache's `refs/main` snapshot lacked weights. Both revision strings are reported as the artifacts state them; whether they are the same weight set is not independently verified here.
- **Embeddings:** `gemini-embedding-2-preview`, 3072-d, reused from the durable benchmark store. No Gemini call was made.
- **Sidecar:** started locally, offline, from `scripts/nlp/server.py` with the Hugging Face offline flags set.

## Method

**E1 views.** `finbert-agree` = `min(conf_a, conf_b) * (+1 if sign_a == sign_b else -1)`; `finbert-score-agree` = `1 - |score_a - score_b| / 2`; `finbert-prod`; `event-symbolic`; `stance-symbolic`. Combinations are out-of-fold logistic stacks (`C=1`, standardized), fitted only on rows whose companies are both outside the held-out fold and scored only on rows whose companies are both inside it.

**E2.** `finbert-cls` = last-layer `[CLS]`, mean over chunks of 510 tokens (plus `[CLS]`/`[SEP]`, so every forward pass is <= 512 tokens), L2-normalized, cosine. 286 chunks / 107,265 tokens for 167 articles. OOF Platt scaling per view for Brier and 10-bin ECE.

**E3.** Candidates `finbert-cls`, `finbert-polarity`, `finbert-sent-cls` (mean of per-sentence `[CLS]`, 3,992 sentences, 23.9 per article). Each tested alone, as one-view additions, all three together, and leave-one-view-out from an 8-view fusion. Fusion strategies: late logistic, rank-sum, z-sum, early Hadamard concatenation. Plus permutation importance (3 repeats), per-fold standardized coefficients, redundancy analysis (Spearman, partial AUC, stratified AUC, nearest-neighbour overlap).

## Metrics

AUC with company-cluster CI (primary), average precision, paired AUC deltas, retrieval P@5/P@10/MAP, calibration (Brier, ECE), and field-level proxies. AP intervals are not bootstrapped in E3; only AUC and retrieval P@5 have CIs there.

## Results

### E1 - polarity view

| View | Existing probe (6,824; 24 flips) | New probe (351; 63 flips) |
|---|---:|---:|
| `event-symbolic` | 0.654 [0.558, 0.801] | 0.510 [0.399, 0.650] |
| `stance-symbolic` | **0.746 [0.580, 0.926]** | 0.491 [0.418, 0.610] |
| `finbert-agree` (primary) | 0.442 [0.367, 0.636] | 0.535 [0.388, 0.669] |
| `finbert-score-agree` | 0.517 [0.395, 0.757] | **0.590 [0.430, 0.725]** |

| Contrast vs `event-symbolic` | Existing probe | New probe |
|---|---|---|
| `finbert-agree` | **-0.205 [-0.405, +0.004]**, p = 0.972 | +0.015 [-0.181, +0.192], p = 0.428 |
| `finbert-score-agree` | -0.128 [-0.334, +0.110], p = 0.910 | +0.065 [-0.160, +0.264], p = 0.253 |
| `stance-symbolic` | +0.079 [-0.214, +0.240], p = 0.109 | -0.018 [-0.165, +0.106], p = 0.590 |

The OOF fusion subset has only 5 flips (existing probe, 1,332 rows) and 14 flips (new probe, 73 rows), so the logistic stack is not identifiable. Its contrast `fusion[E+F] - event-symbolic` is -0.343 [-0.580, -0.148] and -0.159 [-0.524, +0.167] - reported for completeness, **not interpretable**. Event identity does not regress in the architecture, but the fusion's non-inferiority bound (lower CI >= -0.01) is **not met** (+0.023 [-0.022, +0.063]).

Interpretation aid: on 56 articles with one-sided human events, FinBERT's document sign matches human orientation only **0.357** of the time against a **0.875** majority baseline; Spearman(score, orientation) = **0.055**. That is not a fairness test of FinBERT (human labels are per-event, FinBERT is document-level), but it is additional evidence that its polarity does not carry the event-level stance signal this probe asks for.

Cost: 167 sidecar calls in 6 batches, **136 s** first run (~0.82 s/article, local CPU), cache hits afterwards, **0 API calls**, no new embeddings.

### E2 - `[CLS]` document view

| Target | Raw AUC | FinBERT `[CLS]` AUC | Paired delta | AP raw -> CLS |
|---|---:|---:|---:|---:|
| **Event identity (primary)** | 0.531 [0.470, 0.607] | **0.637 [0.583, 0.709]** | **+0.100 [+0.012, +0.192]**, p = 0.009 | 0.050 -> 0.082 |
| Company identity | 0.915 [0.895, 0.938] | 0.542 [0.507, 0.572] | -0.374 [-0.417, -0.338] | 0.540 -> 0.036 |
| Topical relatedness | 0.715 [0.688, 0.741] | 0.583 [0.553, 0.622] | -0.130 [-0.163, -0.090] | 0.925 -> 0.883 |

Targeted probes: event vs unrelated 0.695 -> 0.703; event vs **same type** 0.498 -> **0.624**; cross-company event 0.688 -> 0.701.

Retrieval (157 queries): raw P@5 **0.820**, P@10 0.798, MAP 0.701; `[CLS]` 0.755 / 0.734 / 0.649; raw-10 -> `[CLS]` rerank 0.828 / 0.798 / 0.701. Paired P@5: `[CLS]` -0.065 [-0.103, -0.032] (p = 1.000); reranker +0.008 [-0.010, +0.026] (p = 0.233) - **not significant**.

Calibration (OOF Platt, 2,714 pairs, 103 positives, base rate 0.038): Brier 0.03649 vs 0.03629, ECE 0.00134 vs 0.00054 (raw vs `[CLS]`). Both are calibrated in aggregate; at such a low base rate Brier/ECE mostly measure it.

Storage/latency: 3072 vs 768 dims (12,288 vs 3,072 bytes, **4x smaller**); `[CLS]` extraction **1.54 s/article CPU** (257.5 s for 167 articles, 286 chunks); pair scoring 4.0 ms vs 4.7 ms; raw embedding latency **NEEDS-LIVE** (Gemini offline, vectors reused).

**E2 verdict:** accept on the pre-registered primary metric, with narrow scope. The lower CI bound is +0.012 - marginal, and it must be replicated before any weight is frozen. It is not a replacement for raw (company and topical regress), the reranker use is not accepted, and it is still below symbolic event matching (0.637 vs 0.724). It is a **companion event view**, not the event primitive.

### E3 - incremental value

Event identity per view (517 positives): `event-symbolic` **0.724 [0.659, 0.788]** (AP 0.135), `finbert-sent-cls` 0.651, `finbert-cls` 0.637, `event-bbm` 0.607, `finbert-polarity` 0.605, `topical` 0.590, `raw` 0.531. No FinBERT view reaches the symbolic layer.

Company-level narrative similarity (435 pairs, 50 positives, size-matched):

| View | Mean AUC | BBM AUC |
|---|---:|---:|
| `event-symbolic` | 0.685 [0.561, 0.809] | **0.700 [0.576, 0.815]** |
| `raw` | 0.677 [0.549, 0.821] | 0.652 [0.519, 0.799] |
| `finbert-cls` | 0.631 [0.497, 0.744] | 0.683 [0.583, 0.798] |
| `finbert-polarity` | **0.477** [0.367, 0.595] | 0.615 [0.467, 0.768] |

Paired company-level deltas: `finbert-cls - raw` -0.054 [-0.217, +0.088] (mean), +0.027 [-0.099, +0.154] (BBM); `finbert-cls - event-symbolic` -0.055 [-0.187, +0.079] / -0.012 [-0.138, +0.134]; `finbert-polarity - raw` **-0.204 [-0.400, -0.018]** and `finbert-polarity - event-symbolic` **-0.205 [-0.364, -0.021]** - significantly worse.

OOF fusion on event identity: baseline 0.749 [0.675, 0.811]; + all three 0.772 [0.719, 0.823], delta **+0.024 [-0.015, +0.065]** - no CI excludes zero. Leave-one-view-out: removing `event-symbolic` costs **-0.077**; `topical` -0.023; `finbert-polarity` -0.017; `raw` -0.009; `finbert-sent-cls` -0.001; `event-bbm` 0.000; `stance-symbolic` +0.003; `finbert-cls` **+0.006** (removing it *improves* the fusion). Permutation importance agrees (symbolic +0.078, topical +0.023, polarity +0.018, raw +0.010, sent-cls +0.001, event-bbm 0.000, cls -0.005, stance -0.004).

Per-dimension addition (12 comparisons): the only CI excluding zero is event `+finbert-sent-cls`, **+0.034 [+0.002, +0.072]** (AUC 0.753 vs 0.719). With 12 comparisons and a lower bound of +0.002 it is marginal and **not claimed as a gain**.

Retrieval: FinBERT rerankers show no significant gain (`[CLS]` +0.008 [-0.010, +0.026], polarity +0.008 [-0.015, +0.030], sent-cls +0.013 [-0.005, +0.033]). The symbolic reranker reproduces its known gain, **+0.034 [+0.018, +0.052]** (p < 0.001); the fused reranker +0.032 [+0.012, +0.054] is no better than symbolic alone.

Redundancy: Spearman(`[CLS]`, raw) = 0.281, (`[CLS]`, event-symbolic) = 0.198. `[CLS]` event AUC residualized on raw is 0.623 (standalone 0.637); within raw quintiles 0.632; top-10 cross-company neighbour Jaccard with event-symbolic only 0.083; same-event rate of neighbours 0.087 vs 0.141. So `[CLS]` is **information-complementary** (decorrelated, partially independent event signal) but **decision-redundant** (no measurable gain in fusion).

Fusion strategies on event identity: late logistic **0.772 [0.719, 0.823]**; z-sum 0.742; rank-sum 0.721; early Hadamard 0.739 (paired delta vs late -0.027 [-0.079, +0.032], not better).

## Uncertainty

Every claim above carries a company-cluster 95% CI where one was computed. Wide intervals are the norm: 24 stance flips, 50 company-level positives, 5-14 OOF flips. A point estimate inside the ~0.03 run-to-run consistency floor (family-set Jaccard 0.665-0.833 at temperature 0) is not interpreted.

## Interpretation

- FinBERT polarity is not a stance signal here: below chance on the existing probe and non-significant on the larger one, and its document sign barely tracks human orientation.
- FinBERT `[CLS]` carries real event structure - it is the only view that beats raw on event discrimination and on the harder same-type probe - but it is worse than raw for identity and topic, and worse than symbolic matching for events.
- In information terms `[CLS]` is complementary; in decision terms it is redundant. A non-zero fusion weight is not a gain.
- The remaining event gap is coverage/granularity and schema, not a FinBERT opportunity.

## Alternatives considered

| Alternative | Assessment |
|---|---|
| Use `[CLS]` as the general document view | Rejected: company -0.374, topical -0.130, retrieval -0.065 P@5 |
| Use `[CLS]` as a reranker | Not accepted: +0.008 [-0.010, +0.026] |
| Use `finbert-sent-cls` as a third independent view | Largely the same representation as `[CLS]` (Spearman 0.755) |
| Use polarity as the stance dimension | Rejected: below chance on the existing probe; significantly worse at company level |
| Fuse everything with late logistic | Best strategy on all three targets, but the FinBERT additions are null |

## Decision

- **E1: reject.** No measured improvement over the symbolic event set on either stance probe.
- **E2: accept narrowly** as a companion event view only (4x smaller, event AUC +0.100). Not a replacement, not a reranker, pending replication.
- **E3: no incremental value.** No FinBERT view improves any focus metric with a CI excluding zero.
- The event primitive remains the symbolic family set. No production decision follows from this study.

## Limitations

- One dataset (SENTiVENT), 167 articles, 30 companies; every non-trivial CI is wide.
- Company-level similarity has 50 positives; no company-level fusion was run.
- OOF fusion covers only same-fold company pairs (2,714), not all 13,861.
- AP is a point estimate; only AUC and retrieval P@5 have bootstrap CIs.
- `[CLS]` and `finbert-sent-cls` come from one model on CPU; no other encoder was tested.
- Early concatenation is a Hadamard product plus scalar views, not a full cross-encoder.
- One-time sentence-encoding cost was lost with a crashed run and not re-measured.
- Raw Gemini embedding latency is NEEDS-LIVE.

## Reproduction

```powershell
# terminal 1: sidecar (only E1 needs it); offline HF cache
cd scripts/nlp
$env:HF_HUB_OFFLINE="1"; $env:TRANSFORMERS_OFFLINE="1"
python server.py --port 5252

# terminal 2
cd experiments/event-representation
python finbert_e1.py
python finbert_e2.py
$env:HF_HUB_OFFLINE="1"; $env:TRANSFORMERS_OFFLINE="1"
python -u finbert_e3.py
python -m ruff check finbert_common.py finbert_e1.py finbert_e2.py finbert_e3.py
```

Seeds are fixed (`SEED = 20261213`), folds are deterministic, and caches are content-addressed by text hash, so reruns are free and identical.

## Cross-references

- [Multi-view similarity architecture](multiview-architecture.md)
- [The per-dimension similarity layer](../../engineering/similarity-layer.md)
- [Evaluation framework](../evaluation-framework.md)
