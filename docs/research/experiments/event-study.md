# Outcome-anchored event study

<span class="status status-experimental">Experimental</span>

**Question.** Does the platform's pre-event signal score associate with the cumulative abnormal return (CAR) after a real dated event - or does the pipeline only look convincing on synthetic data?

**Evidence.** `REAL_DATA_EVALUATION.md` section 5; `BACKLOG.md` entry "Outcome-anchored event study" (isolated, pre-registered, merged); `backend/StockTimeMachine.Analysis/EventStudy/`.

## Hypothesis

**H1.** Higher pre-event platform score -> higher post-event CAR. The study is pre-registered (analysis plan SHA-256 verified before execution), with purged overlapping windows, clustered bootstrap and BH adjustment.

## Design

- **Anchors:** SEC filing dates (accession), with real prices.
- **Estimation:** 125 pre-event trading days, then a 5-day gap, then the event window. Overlapping events are purged.
- **Outcome:** CAR over the event window.
- **Inference:** 10,000 permutations and 2,000 bootstrap resamples, seed 20261211, clustered bootstrap, BH across the test family.
- **Fixtures:** a planted-signal corpus and a null corpus, each 251 included events, to prove the pipeline can find a signal when one exists and not find one when none does.

## Results: fixture validation

| Metric | Synthetic planted | Synthetic null | Real (SEC anchors, real prices) |
|---|---:|---:|---:|
| Included events | 251 | 251 | **5** (2 development, 3 confirmatory; split 2026-04-13) |
| AUC | **0.980** | **0.546** | n/a - no scored events / one class |
| Precision@5 / @10 | 1.000 / 1.000 | 0.600 / 0.700 | n/a |
| Spearman(score, CAR) | **0.937** | **-0.009** | n/a |
| CAR all: mean / median / share positive | -0.0006 / 0.0032 / 0.538 | -0.0006 / 0.0032 / 0.538 | -0.0509 / -0.0000 / 0.400 |
| CAR confirmatory: mean / median / share positive | 0.0009 / 0.0038 / 0.548 | 0.0009 / 0.0038 / 0.548 | -0.0849 / -0.1040 / 0.333 |
| Paired anchor vs control: pairs / mean diff / raw p | 225 / -0.0014 / 0.696 | 225 / -0.0014 / 0.696 | 3 / 0.0067 / 0.504 |
| BH-adjusted family p (AUC / paired) | 0.0002 / 0.696 | 0.639 / 0.696 | n/a / 0.504 (not significant) |

The planted fixture is detected (AUC 0.980, BH p 0.0002) and the null is not (0.546, BH p 0.639). The pipeline is therefore capable of finding an effect and capable of reporting none.

## Why the real run is underpowered

Real exclusions: `duplicate-anchor:122, insufficient-estimation-pairs:31, insufficient-event-benchmark-days:1, missing-signal-score:5, no-price-history:1, purged-overlap:14`.

- Only MSFT has enough pre-event history (from 2024-08); the other six symbols start in April 2026.
- 125 pre-event trading days plus the 5-day gap are required.
- The platform score is keyed to the detected peak date, not the filing anchor, so no event carried a score and H1 could not be computed.
- The paired test (score-free) is not significant (3 pairs, p = 0.504).

**No signal claim is supported.**

## Exploratory reaction check (not H1)

Peak dates, not anchors; placeholder trailing momentum, **not** the platform score: 14 of 60 cases had a computable CAR; mean -0.0097, median -0.0171, share positive 0.286; AUC withheld because there are fewer than 20 usable pairs. This is an exploration, not a result about the product.

## Interpretation

- The event-study machinery is validated on planted and null fixtures.
- The real corpus cannot answer H1 yet: too few usable events, no score on anchor dates, and insufficient price history for most symbols.
- The negative real CAR is not evidence of anything - it is a small, selected, underpowered sample.

## Alternatives considered

| Alternative | Why not used |
|---|---|
| Event windows around detected peaks instead of filings | circular: the peak is chosen using post-event prices |
| Shorter estimation window | would trade bias for sample size without a power analysis |
| Cross-sectional market proxy when SPY is absent | used in the exploratory pooling work; event study kept benchmark requirements explicit |
| Earnings anchors | no export available |

## Final decision

**Experimental; no production claim.** The harness is merged and reproducible. A confirmatory run needs SPY (or another benchmark), earnings/filing anchors with scores recorded on anchor dates, and much longer pre-event price history.

## Limitations

- Five included events; one class in the real run.
- Score-to-anchor mismatch: the signal is keyed to a peak, the anchor is a filing.
- Price history starts at different dates per symbol.
- Raw closes are unadjusted for splits/dividends in parts of the pipeline.
- The planted fixture shares structure with the analysis code; it validates mechanics, not real-world transportability.

## Reproduction

```powershell
dotnet run --project backend/StockTimeMachine.Analysis --no-build -- eventstudy --fixture planted --out <out>.json --seed 20261211 --permutations 10000 --bootstrap 2000
dotnet run --project backend/StockTimeMachine.Analysis --no-build -- eventstudy --fixture null    --out <out>.json --seed 20261211 --permutations 10000 --bootstrap 2000
dotnet run --project backend/StockTimeMachine.Analysis --no-build -- eventstudy --corpus <corpusDir> --anchors <corpusDir>/anchors.csv --scores <corpusDir>/scores.csv --out <out>.json --seed 20261211 --permutations 10000 --bootstrap 2000
```

## Cross-references

- [Aftermath](aftermath.md) - the descriptive alternative that works on the registry
- [Evaluation framework](../evaluation-framework.md)
- [What we would do next](../what-next.md)
