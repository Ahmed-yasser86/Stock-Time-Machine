# Screenshot gallery

For a single scrolling view of every image, open [GALLERY.md](GALLERY.md).

Real UI captures from the local Stock Time Machine app, backed entirely by the
populated `StockTimeMachineDb` cache. No placeholder, fabricated, or empty
placeholder screens are included; honest empty states are omitted in favour of
windows with data. Screenshots were taken from the running app at a desktop
viewport; long screens are split into several images so charts and tables stay
readable.

All windows use the GDELT news source. The main reconstruction uses
**MSFT as of 2026-06-15**; the hype and sector sweeps use **NVDA as of
2026-06-15**, whose pre-peak legal/regulatory threads fire the `regulatory-overhang`
signal. Compare uses the two-pick maximum (MSFT vs NVDA).

!!! note "Captions describe the captured session"
    Counts in the captions below (filings, admitted news, shared trading days)
    are what the screenshots show at capture time, not current pipeline output.

## Setup and landing

| File | What it shows |
|---|---|
| [01-landing.png](01-landing.png) | Landing page: thesis, example investigation, five-stage journey strip, and the three research uses. |
| [02-investigate-suggestions.png](02-investigate-suggestions.png) | Investigation form with the company combobox open on its popular starting points. |
| [03-investigate-confirm.png](03-investigate-confirm.png) | MSFT + June 15, 2026 selected; explicit cutoff and source confirmation before starting. |

## Snapshot — the point-in-time dossier (MSFT, 2026-06-15)

| File | What it shows |
|---|---|
| [04-snapshot-hero.png](04-snapshot-hero.png) | Company identity, 23:59 US/Eastern cutoff, news-source switch, temporal ruler with selectable days, and the pre-cutoff market card. |
| [05-snapshot-prices-table.png](05-snapshot-prices-table.png) | Raw unadjusted daily OHLCV rows leading to the cutoff, with the 30-day price chart above. |
| [06-snapshot-evidence-filters.png](06-snapshot-evidence-filters.png) | Category filters with counts (3 filings, 7 disclosures, 69 admitted news items) and the relevance-gate census. |
| [07-snapshot-evidence-news.png](07-snapshot-evidence-news.png) | Admitted GDELT news only, with sources, publication dates and `names MSFT` centrality chips. |
| [08-snapshot-evidence-filings.png](08-snapshot-evidence-filings.png) | SEC filings filter above the “HISTORICAL KNOWLEDGE ENDS HERE” boundary rule. |
| [09-snapshot-outcome.png](09-snapshot-outcome.png) | Quarantined post-cutoff panel: 30-day outcome chart, realised move, delayed quote and post-cutoff filings. |
| [10-snapshot-simulation.png](10-snapshot-simulation.png) | Hypothetical outcome calculator using the real June 15 close and subsequent cached closes. |

## Methodology

| File | What it shows |
|---|---|
| [11-methodology-boundary.png](11-methodology-boundary.png) | Section index and the expanded Temporal Boundary section. |
| [12-methodology-moves-uncertainty.png](12-methodology-moves-uncertainty.png) | Expanded Key Moves scoring formula and Decision Uncertainty Index. |
| [13-methodology-hype-sector.png](13-methodology-hype-sector.png) | Expanded Hype Signals, Sector View and Cross-Company Comparison sections. |

## Lens — 100-day moves (MSFT, 2026-06-15)

| File | What it shows |
|---|---|
| [14-moves-uncertainty.png](14-moves-uncertainty.png) | Lens header, decision boundary, navigation links and the transparent uncertainty score with its measured/missing components. |
| [15-moves-timeline.png](15-moves-timeline.png) | 100-day price line with five ranked moves, volatility-regime shading, the decision line, and window statistics. |
| [16-moves-threads.png](16-moves-threads.png) | Narrative threads from 69 relevant articles, including Gemini-generated briefs with citations. |
| [17-moves-thread-articles.png](17-moves-thread-articles.png) | One thread expanded to its actual member articles, with source, date and AI category. |
| [18-moves-drawer.png](18-moves-drawer.png) | Key move #1 (May 29, +5.45%): flags, arrival cascade by layer, and post-move reaction closes. |
| [19-moves-drawer-evidence.png](19-moves-drawer-evidence.png) | Lower drawer: pre-move news, honest social unavailability, copilot shortcuts and disclaimer. |
| [20-moves-next-steps.png](20-moves-next-steps.png) | Suggested next steps linking into compare, hype, and the dossier. |
| [21-moves-conclude.png](21-moves-conclude.png) | Researcher conclusion area with the move and thread citations available for a written note. |

## Compare — two picks, one shared cutoff (MSFT vs NVDA)

| File | What it shows |
|---|---|
| [22-compare-picks-chart.png](22-compare-picks-chart.png) | Pick chips, shared decision date, and both symbols indexed to 100 across 43 shared trading days. |
| [23-compare-stats.png](23-compare-stats.png) | Per-pick window statistics, shared move dates, weekly regime-overlap dots, and the first related-thread pairs. |
| [24-compare-threads.png](24-compare-threads.png) | Cross-company thread pairs with bidirectional best match (BBM), mean similarity, cohesion, shared terms and expandable membership. |

## Hype signals (NVDA, 2026-06-15)

| File | What it shows |
|---|---|
| [25-hype-peaks.png](25-hype-peaks.png) | Form, shared cutoff and the detected peaks, including the peak that fired `regulatory-overhang`. |
| [26-hype-signal-detail.png](26-hype-signal-detail.png) | The trigger rule, concrete LEGAL/REGULATORY threads and tense-regime days, ten prior cases with completeness flags, and the aftermath summary. |
| [27-hype-aftermath.png](27-hype-aftermath.png) | Expanded “what followed” — recorded closes from historical cases, explicitly non-predictive. |

## Sector sweep (MSFT and NVDA, shared cutoff)

| File | What it shows |
|---|---|
| [28-sector-sweep.png](28-sector-sweep.png) | Sweep form, shared cutoff line and the first row evaluated under it. |
| [29-sector-nvda-signal.png](29-sector-nvda-signal.png) | NVDA row with the full `regulatory-overhang` evidence chain and its supporting cases. |
| [30-sector-aftermath.png](30-sector-aftermath.png) | The same signal's aftermath panel expanded inside the sector row. |

## Reusing these images

The files are committed with the repository. Relative paths from the repository
root are `docs/screenshots/<filename>`; from this directory, use
`<filename>` as in the tables above.
