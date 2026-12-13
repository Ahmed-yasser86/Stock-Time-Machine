# Aftermath returns and reaction horizons

<span class="status status-experimental">Experimental</span>

**Question.** "What followed" a similar information shape should not mostly be market drift, and it must not mix 1-day and 5-day reactions. Can the aftermath panel report a fixed-horizon, benchmark-adjusted figure with honest uncertainty?

**Evidence.** `docs/SCIENTIFIC_AUDIT.md` entries SCI-001 and SCI-003; `BACKEND` code `AftermathAnalysis`, `AftermathService`, `BenchmarkPriceService`, `BenchmarkPriceStore`; `BACKLOG.md` SCI-001/SCI-003.

## Hypotheses

- **H1.** Subtracting a benchmark over the identical horizon shrinks the aftermath figure toward the part associated with the pattern rather than the market. A market model (alpha/beta) separates the two explicitly.
- **H2.** Aggregating moves measured over different numbers of recorded closes mixes horizons and makes the median incomparable. A fixed, disclosed horizon should be primary; the variable window stays as a labelled secondary.

## Data

- Supporting registry cases: same trigger, peak no later than the explained peak, with frozen post-peak closes.
- Stock closes: `PricePoints`.
- Benchmark closes: the `IPriceProvider` chain (Twelve Data primary, Alpha Vantage fallback), cached in `BenchmarkPrices`.
- Market leg: SPY. Sector leg: the SPDR ETF matching the directory sector (`XLK`, `XLC`, `XLY`, `XLP`, `XLF`, `XLV`, `XLE`, `XLI`, `XLB`, `XLU`, `XLRE`).
- Estimation is strictly pre-event; the event window is never used to fit.

## Method

- **Primary move:** last close at/before the peak -> close 5 trading days later (fixed horizon; `HorizonTradingDays = 5`).
- **Market-adjusted:** `r_stock - r_SPY` over the same dates; sector-adjusted (`r_stock - r_sector`) reported alongside.
- **Market model:** OLS `r_stock = alpha + beta*r_SPY + epsilon` over return start days `[peak-125, peak-6]` (realized returns `[peak-124, peak-5]`, 120 returns, 5-day gap). The 5-day expected return is `5*alpha + beta*r_SPY`; the abnormal return is `r_stock - (5*alpha + beta*r_SPY)`. A guard checks the gap by trading-day index, not only by date.
- **Alignment:** inner join on trading date. Missing benchmark days are dropped, never forward-filled.
- **Minimum data:** market model needs >= 60 valid return pairs and >= 3 event-window benchmark days; market-adjusted needs >= 20 pairs; otherwise the raw number is returned labelled unadjusted.
- **Adjustment status:** `market-model`, `market-adjusted`, `unadjusted`, `unreliable`.
- **Reliability flags:** median R^2 < 0.05, beta outside [0.3, 3], or SE(beta) > 0.5*|beta| -> `unreliable` (numbers still shown, reason in `adjustmentNote`).
- **No label leakage:** a sector-adjusted figure appears only alongside a market-adjusted one, so no adjusted number can hide under an `unadjusted` label.

## Results: what was actually run

| Evidence | Status |
|---|---|
| Estimation-window recovery of a known beta | passed (unit test) |
| Exact market-model abnormal return, pinning `5*alpha + beta*Rm` (6.5%) | passed |
| Market- and sector-adjusted arithmetic | passed |
| Exactly 30-pair degradation to market-adjusted, asserted via exposed pair count | passed |
| 59/60 and 19/20 pair boundaries | passed |
| < 20 pairs degrades to unadjusted | passed |
| Unavailable benchmark, inner join / no forward fill | passed |
| Low R^2, out-of-range beta, high SE(beta) unreliable flags | passed |
| Sector mapping for every GICS sector in the directory | passed |
| 120-return convention (`[126 pre-days -> 120 pairs]`, `[125 -> 119]`) | passed |
| No post-peak rows used for estimation | passed |
| Real SPY/ETF series over the registry | **NEEDS-LIVE** - no provider credentials or live database were used, and the migration was not applied in that session |

The fixed-horizon DTO carries `horizonTradingDays`, `casesAtHorizon`, `medianHorizonMovePct`, `horizonObservedHighPct/LowPct`, `casesIncompleteHorizon`, and the retained variable-window fields. Cases with fewer than five post-peak closes are excluded from the primary figure and counted, never padded.

## Interpretation

The mathematics and the safeguards are tested. What is not yet measured is whether real adjusted aftermath figures differ meaningfully from raw ones. Until SPY and sector series are fetched for the registry, the panel remains a descriptive raw figure with a tested-but-unexercised adjustment path.

## Alternatives considered

| Alternative | Assessment |
|---|---|
| Keep variable first->last window | mixes horizons; rejected as primary |
| Report +1/+5/+20 separately | +5 chosen as one disclosed horizon; +1/+20 not aggregated yet |
| SPY only | sector leg added because sector drift is a distinct confound |
| Cross-sectional equal-weight market proxy | used in the exploratory event study when SPY was absent; not a substitute for a traded benchmark |

## Final decision

**Experimental.** Fixed +5-day horizon is primary; market model with guardrails is implemented. The variable window is retained as a labelled secondary. Real-data measurement is pending.

## Limitations

- The registry is small and megacap-skewed: medians are anecdotes, not base rates.
- Raw prices ignore splits and dividends in parts of the pipeline.
- Estimation needs ~125 trading days of stored history before each peak; older cases fall back to market-adjusted or unadjusted.
- A sector ETF exists only for sectors the directory labels.
- `unreliable` still reports numbers.
- Excluding incomplete cases biases toward cases with more recorded prices (stated by the counts).

## Cross-references

- [Event study](event-study.md) - the inferential counterpart
- [Analytics: aftermath](../../analytics.md#aftermath)
- [Engineering decision log](../../engineering/decisions.md) D-011
