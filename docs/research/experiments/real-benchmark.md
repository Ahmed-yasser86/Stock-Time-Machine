# Real-world narrative benchmark

<span class="status status-inconclusive">Inconclusive</span>

**Question.** Which set-to-set narrative-similarity mechanism best recovers a *human* judgement that two companies are telling overlapping stories - and is any alternative significantly better than the production BBM?

**Evidence.** `docs/narrative-similarity-benchmark.md` (design + results), `BENCH_RESUME_REPORT.md` (quota, cost, geometry), machine artifacts under `<artifacts>/benchmark/` (`manifest.json`, `report.json`, `units.jsonl`, `pairs.jsonl`, `embedding-cache.jsonl`), `BACKLOG.md` entries for the benchmark phases.

## Hypothesis

A company narrative is a set, not a vector. A coverage-aware, bidirectional match (BBM) should rank overlapping narratives above unrelated ones better than mean pooling or max-pair. The pre-registered replacement bar was stricter than "higher AUC": see the decision rule.

## Datasets

| Dataset | Source | Human annotation | Company identity | Time | Role |
|---|---|---|---|---|---|
| SENTiVENT | HF `GillesJacobs/sentivent`, CC-BY-4.0 | expert event, subtype, participant, implicit sentiment | stable id prefix, 30 S&P companies | almost none (26/288 dated) | company-level |
| SENTiFM | OSF `enu2k` brat files (Jacobs et al., ECONLP 2018) | expert company, event, attribute | human `is_about_company` relation, 118 companies | file-name dates, 2004-2013 | company-level |
| EDT | Trade the Event (ACL 2021 Findings), HF mirror | human token-level corporate events | regex ticker (408 of 453 companies have one article) | regex dateline | event-level only |

License note: SENTiVENT is CC-BY-4.0. SENTiFM and EDT declare no license and are used locally for research only, never redistributed or committed.

**Rejected sources** (with reasons): FNSPID (automatic sentiment, no human narrative labels), DocFEE/ChFinAnn/CCKS (Chinese; the product and embedding are English), SEntFiN (headline sentiment, no company sets), StockNet/StockEmotions/Twitter (price/emotion labels), financial-news-multisource (no human narrative annotation).

## Two artifact snapshots - do not conflate them

| Snapshot | Articles | Units | Pairs | What it is |
|---|---:|---:|---:|---|
| Published completed run | 874 | 1,139 | 3,970 | the tables quoted below |
| Current prepared manifest | 1,222 | 1,494 | 4,288 | all three datasets prepared; embedding later stopped by the free-tier quota, so several company-level rows are not computable in the current `report.json` |

The SENTiVENT company-level numbers agree exactly between `report.json` and the published table. Where a row is absent in the current snapshot, this page quotes the published run and says so.

## Preparation

- One article per source document.
- SENTiFM keeps only documents with at least one human `is_about_company` relation (432 of 497). `is_about_target` / `is_about_acquirer` are deal roles, never company identity. Primary company = most `is_about_company` relations (ties by first mention). A small alias table merges spelling/renaming variants only.
- Duplicates found from text alone (exact normalized text globally; 5-gram Jaccard >= 0.8 within a dataset+company). Reported separately; never define semantic similarity.
- A narrative unit is one `(company, human event type, year)` slice.
- Pairs that share an article are discarded.
- Company-disjoint and time-disjoint folds are assigned independently per dataset.

Composition of the published run:

| Dataset | Articles | Companies | Single-article | Median/max per company | Event types/subtypes | Events/article | Mean chars | Dated |
|---|---:|---:|---:|---|---:|---:|---:|---:|
| SENTiVENT | 288 | 30 | 0 | 8 / 17 | 18 / 42 | 21.68 | 3,093 | 26 |
| SENTiFM | 432 | 118 | 91 | 1 / 80 | 10 / 74 | 3.16 | 2,790 | 429 |
| EDT | 154 | 150 | 146 | 1 / 2 | 11 / 11 | 1.01 | 2,591 | 146 |

The current manifest (all prepared data) reports SENTiFM 432 articles / 118 companies and EDT 502 articles / 453 companies; EDT's company-level rows are explicitly not evidence because almost every company has one article.

## Inference

- **Company-cluster bootstrap** (500 resamples) for every 95% interval; a pair enters only when both companies are present.
- **Effective n** = distinct companies (conservative independent-unit count, not a design effect).
- **Paired** cluster bootstrap for every mechanism contrast: same resampled companies score both mechanisms. Report difference, CI, relative effect, SE and MDD (2.8 x SE at 80% power).
- **No pooled number across datasets.** Label semantics differ: SENTiVENT company pairs compare multi-article narratives; EDT company pairs are effectively event-type agreement because 90% of companies have one article.

??? note "The full robustness battery"
    - **Jackknife:** leave one company out; does a contrast flip sign?
    - **Size-controlled subsampling:** cap each company at 2/3/5/10 articles,
      20 repeats; does a mechanism only win on unequal set sizes?
    - **Article-count strata:** balanced / moderate / unequal pairs.
    - **Label sensitivity:** five alternative label definitions, rank stability.
    - **Temporal and event-type strata:** where does a mechanism generalize?
    - **Embedding noise floor:** duplicate texts embed at cosine 0.984, so
      differences below ~0.02 AUC are not interpreted.
    - **Ablations:** weighting, combination, matching, floor and medoid variants,
      none significant (see the BBM ablation chart below).

## Results: SENTiVENT company pairs (n = 435, 102 positives, effective n = 30)

<figure class="chart" markdown>
![SENTiVENT company-level AUC with cluster confidence intervals](../../assets/charts/sentivent_auc_ci.svg)
<figcaption>All nine mechanisms are above chance; hybrid, Sinkhorn and partial OT are nominally highest (0.735), BBM is 0.725, mean pooling is lowest among the primary mechanisms (0.662). Intervals overlap heavily.</figcaption>
</figure>

| Mechanism | AUC | 95% cluster CI | AP |
|---|---:|---:|---:|
| Hybrid refinement | **0.735** | [0.630, 0.832] | 0.442 |
| Sinkhorn | 0.735 | [0.621, 0.829] | 0.440 |
| Partial OT | 0.735 | [0.621, 0.829] | 0.440 |
| BBM | 0.725 | [0.621, 0.821] | 0.424 |
| Chamfer | 0.725 | [0.621, 0.821] | 0.424 |
| Max-pair | 0.702 | [0.597, 0.797] | 0.391 |
| Weighted Jaccard | 0.670 | [0.558, 0.762] | 0.359 |
| Mean pooling | 0.662 | [0.559, 0.757] | 0.357 |
| MMD-cosine | 0.642 | [0.533, 0.741] | 0.337 |

Held-out test split (n = 15, positives = 3, effective n = 6): hybrid 0.556, max-pair 0.528, BBM 0.500, mean 0.472. **Inconclusive by design** - MDD is 0.35-0.40 AUC.

## Results: SENTiFM company pairs (n = 351, only 4 positives, effective n = 27)

!!! note "Snapshot"
    These rows are from the published completed run. The current machine snapshot has
    no computable SENTiFM company pairs because its embedding run was stopped by
    the free-tier quota; it reports `NaN`, not zero.

| Mechanism | AUC | 95% cluster CI | AP |
|---|---:|---:|---:|
| Unbalanced OT | **0.764** | [0.636, 0.891] | 0.028 |
| MMD-cosine | 0.759 | [0.630, 0.890] | 0.028 |
| Mean pooling | 0.758 | [0.629, 0.890] | 0.028 |
| Max-pair | 0.756 | [0.624, 0.890] | 0.028 |
| BBM | 0.751 | [0.614, 0.890] | 0.027 |
| Hybrid refinement | 0.642 | [0.338, 0.911] | 0.024 |

Four positives make this descriptive. Every paired interval includes zero.

## Paired company-cluster contrasts (AUC difference A - B)

| Dataset | Contrast | Difference | 95% CI | SE | MDD | Significant |
|---|---|---:|---:|---:|---:|---|
| SENTiVENT | BBM - hybrid | -0.010 | [-0.100, 0.065] | 0.042 | 0.117 | no |
| SENTiVENT | BBM - max-pair | +0.024 | [0.002, 0.050] | 0.013 | 0.035 | **yes** |
| SENTiVENT | BBM - mean | +0.064 | [0.022, 0.118] | 0.024 | 0.068 | **yes** |
| SENTiVENT | hybrid - max-pair | +0.033 | [-0.055, 0.144] | 0.051 | 0.143 | no |
| SENTiVENT | hybrid - mean | +0.073 | [-0.029, 0.201] | 0.060 | 0.167 | no |
| SENTiFM | BBM - hybrid | +0.110 | [-0.067, 0.308] | 0.117 | 0.326 | no |
| SENTiFM | BBM - max-pair | -0.004 | [-0.013, 0.000] | 0.004 | 0.011 | no |
| SENTiFM | BBM - mean | -0.006 | [-0.021, 0.000] | 0.006 | 0.017 | no |

The BBM-hybrid difference has **opposite signs** across datasets (hybrid +0.010 on SENTiVENT, BBM +0.110 on SENTiFM), neither excludes zero, and the SENTiVENT jackknife flips the sign for 4 of 30 companies. Hybrid's lead does not generalize.

## Robustness

- **Jackknife.** BBM vs mean and BBM vs max-pair keep their sign under every single-company removal on SENTiVENT (0/30 flips).
- **Size control (20 capped subsamples).** On SENTiFM mean is +0.004 at caps 3 and 5 and +0.002 at cap 10 over BBM; hybrid is negative at every cap (-0.015 to -0.064). On SENTiVENT BBM is best at caps 2 and 5; hybrid is +0.001 at cap 3 and +0.010 at cap 10, inside the subsample spread.
- **Article-count strata.** SENTiVENT: hybrid leads balanced (0.759 vs 0.730) and moderate pairs (0.706 vs 0.672); BBM leads unequal pairs (0.786 vs 0.745).
- **Label sensitivity (mean rank over five definitions).** SENTiVENT: BBM 1.75, max-pair 2.25, mean 3.00, hybrid 3.25. SENTiFM: mean 1.00, max-pair 2.00, BBM 3.00, hybrid 4.00.
- **Embedding noise.** Duplicate texts embed at mean cosine 0.984 (min 0.981) over 2 comparisons, so differences below ~0.02 AUC are not interpreted.

## BBM ablations (same run, SENTiVENT, n = 435)

<figure class="chart" markdown>
![BBM ablations: AUC difference versus production BBM with confidence intervals](../../assets/charts/bbm_ablation_ci.svg)
<figcaption>Ten variants. None is significant: every interval includes zero. The medoid variant is the only one clearly worse in point estimate (-0.038); sqrt weighting is the best (+0.013).</figcaption>
</figure>

This is why article weights were kept (D-014): the improvement is inside the noise band.

## Event-level (unit) results

Unit pairs are kept separate from company-level evidence. On `unit-company-all`, no paired contrast among the five primary mechanisms is significant:

| Contrast | Dataset | Difference | 95% CI |
|---|---|---:|---:|
| BBM - hybrid | SENTiVENT | -0.008 | [-0.034, 0.015] |
| BBM - hybrid | SENTiFM | +0.002 | [-0.004, 0.006] |
| BBM - mean | SENTiVENT | +0.002 | [-0.004, 0.007] |

EDT event-level AUCs are 0.72-0.73 for every mechanism except weighted Jaccard. EDT is the only source with enough dated, single-article companies to be an event-level check, and it does not separate the mechanisms. In the company-disjoint unit test on SENTiVENT (n = 340, 201 positives, effective n = 6), BBM was 0.529 [0.402, 0.638], mean 0.528, max-pair 0.529 and hybrid 0.565 [0.434, 0.707] - all overlapping.

## Geometry: why SENTiVENT looks company-like and EDT event-like

| Dataset | Predicted clusters | ARI vs company | ARI vs event signature |
|---|---:|---:|---:|
| SENTiVENT | 35 | **0.522** | 0.009 |
| EDT | 50 | 0.002 | **0.090** |

SENTiVENT has repeated per-company coverage, so company is a learnable structure. In EDT the company reference is almost an article id (453 clusters for 502 items), so low company ARI is expected even for a perfect embedding. Annotation density differs too: 21.68 events/article vs 1.04.

An earlier backlog summary recorded different values for the same diagnostic (SENTiVENT company 0.637 / event 0.013; EDT company 0.006 / event 0.421). Both are single embedding snapshots on different corpus preparations. The diagnostic is directional, not a stable constant; the published table above is what this page quotes.

## Decision rule (pre-registered)

A mechanism replaces BBM only if its paired company-cluster interval against BBM excludes zero in the same direction on **at least two independent company-level datasets**, the jackknife does not flip its sign for any single company, the direction is stable under alternative labels and size capping, and the gain is at least 0.03 AUC (or smaller but consistently significant on both). Otherwise BBM stays and the report states which condition failed.

## Final decision

**Keep BBM. No production change.** No mechanism met the bar. BBM is significantly better than mean pooling and max-pair on SENTiVENT; on SENTiFM several mechanisms are numerically above BBM with intervals that include zero. Max-pair was removed as a *similarity mechanism* everywhere; ANN remains candidate retrieval only. `BestMatch` is BBM and never a relabelled retrieval cosine (in the hype-resemblance DTO it is nullable, and null when no full-set match exists; in the cross-thread pair DTO it is a non-null BBM score).

## Reviewer corrections (kept, not rewritten)

- The original claim "BBM is the only mechanism that is never significantly worse" was wrong: hybrid is also never significantly worse. Correct statement: **no alternative is significantly better than BBM, and BBM is significantly better than mean pooling and max-pair on SENTiVENT**.
- OT wording corrected: on SENTiFM unbalanced OT is +0.013 above BBM; Sinkhorn and partial OT are -0.003; MMD +0.007; mean +0.0065; max-pair +0.0043. No paired interval was computed for the OT variants.
- SENTiFM BBM intervals touch zero at the upper bound ([ -0.021, 0.000 ] vs mean, [ -0.013, 0.000 ] vs max-pair): marginal, not comfortable evidence for BBM.

## Limitations

- Only one dataset is company-level with many multi-article companies (SENTiVENT, 30 companies).
- SENTiFM has 4 positives at company level and noisy company identity (159 of 432 documents tie for the most-related company).
- EDT is event-level only.
- The embedding model is non-deterministic; one snapshot.
- SENTiVENT has almost no dates; time-disjoint evaluation is EDT/SENTiFM only.
- The aggregate subtype-Jaccard label is a proxy derived from human event annotations, not a direct human narrative label.
- Quota bounds the sample: the free tier allows 1,000 content items per key per day.

## Reproduction

```powershell
python scripts/fetch-datasets.py
dotnet run --project backend/StockTimeMachine.RealBenchmark -c Release -- prepare --edt-max=150
Set the Gemini API key in your environment before running live embedding steps.
dotnet run --project backend/StockTimeMachine.RealBenchmark -c Release -- embed --resume --tpm=20000 --batch-size=8 --max-chunks=3200 --requests-per-day=3000 --attempts-before-daily=1
dotnet run --project backend/StockTimeMachine.RealBenchmark -c Release -- evaluate --bootstrap=500
```

## Cross-references

- [Narrative pooling](narrative-pooling.md) - the unlabelled precursor
- [Evaluation framework](../evaluation-framework.md)
- [Decision log](../decision-log.md) R-011..R-015
