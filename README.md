# Stock Time Machine

Point-in-time market intelligence for US equities: reconstruct exactly what was knowable on a past date, then measure the narrative around each key move with no look-ahead.

Most market tools answer *"what is happening now"*. This one answers *"what could you have known then"*: every read is as-of, every article carries its publication instant, and anything dated after the cutoff is withheld instead of silently used.

**Full documentation:** [`docs/index.md`](docs/index.md) - a MkDocs Material site (`mkdocs serve`, or validate with `mkdocs build --strict`).

## At a glance

| | |
|---|---|
| **Backend** | .NET 9, ASP.NET Core, EF Core 9, SQL Server 2022 |
| **Frontend** | React 19, Vite, TypeScript, Tailwind v4 |
| **Data** | SEC EDGAR filings; GDELT / Alpha Vantage / MarketAux news; Twelve Data (primary) with Alpha Vantage fallback for prices; Gemini embeddings and briefs; local FinBERT sentiment sidecar |
| **Search** | Qdrant vector store (optional) with an in-memory fallback |
| **Verified** | 948 backend tests, 110 evaluation tests, 81 benchmark tests, 35 frontend tests |

## Engineering highlights

- **Temporal correctness by construction:** explicit cutoff boundaries, as-of reads, day-granularity guards and no look-ahead, pinned by tests.
- **Clean Architecture with enforced boundaries**, private-by-default API (JWT), per-principal rate limiting and adaptive provider pacing.
- **Persistent investigation jobs** streamed over SSE, with concurrency-safe terminal transitions, background reaping/pruning and reconnection-safe replay.
- **An evaluation program, not just tests:** pooling mechanisms, clustering quality, attribution, benchmark-adjusted event studies - each documented with the rejected alternatives and the evidence behind the decision.

## Research highlights

- Generic article embeddings are dominated by **company identity** (37% of variance; 88% nearest-neighbour) - the measurement that motivated our event-focused representations.
- **BBM** is the production company-similarity mechanism, adopted after benchmarking it against mean pooling, max-pair and optimal transport on real, human-annotated corpora (AUC **0.725** vs 0.662 for mean pooling on the real benchmark).
- **Symbolic event matching** is the strongest identity-free event signal we measured, and shortlist + symbolic reranking lifted retrieval **P@5 from 0.820 to 0.855**.
- The complete record - methodology, confidence intervals, ablations and limitations - is under [`docs/research/`](docs/research/).

---

## Product deep dive

> Every price chart is drawn with knowledge no one had at the time.

![Tests](https://img.shields.io/badge/tests-passing-green)
![Backend](https://img.shields.io/badge/backend-NET_9-blue)
![Frontend](https://img.shields.io/badge/frontend-React_TS-blue)
![Database](https://img.shields.io/badge/database-SQL_Server-blue)
![Vectors](https://img.shields.io/badge/vectors-Qdrant-blue)
![Status](https://img.shields.io/badge/status-proof_of_concept-lightgrey)

Stock Time Machine reconstructs the information environment available up to
a historical cutoff, detects significant price moves and the evidence
available before each one, and checks whether each move's pre-event
information shape occurred before — reporting what followed, descriptively.
It detects patterns and surfaces resemblances. It never predicts, never
recommends, never claims causation.

## The problem: hindsight corrupts retrospective analysis

Financial analysis almost always reasons backward from outcomes. Prices,
filings, threads, and aftermath collapse into a single story told from
today — but nobody standing at any historical date could see what came
next. Explanations written after the fact silently borrow later knowledge:
the filing everyone cites arrived after the decision; the "obvious"
narrative formed weeks later; the empty news day is read as calm instead
of as a coverage gap.

The methodological problem is therefore prior to any model: **before asking
what a historical moment means, establish what was knowable then, with
proof, and keep everything afterward strictly separated.** Most tooling
answers "what happened" from today's vantage point. This system is built to
answer the harder prior question.

## What the system does

Given a company and a historical date, it rebuilds prices, filings, news,
and discussion as knowable up to 23:59 US/Eastern — each item timestamped,
each section cutoff-filtered, each gap marked rather than filled. It detects
the significant moves in the prior window, attaches only the evidence
available before each move, clusters coverage into inspectable narrative
threads, and freezes each move with its information state. It then evaluates
deterministic trigger predicates over those frozen states and compares each
case against stored precedent by structural and semantic resemblance. What
followed precedent cases is reported as recorded closes with aggregates,
collapsed behind a click, disclaimed on every surface.

## Core framework: three moments that must never mix

- **What happened** — recorded prices, filed documents, published coverage.
  The raw material, timestamped per item.
- **What was knowable** — the subset source-timestamped at or before the
  cutoff. Instant cutoffs for true-timestamp rows; calendar-day bounds for
  day-granularity rows (a story dated after the investigation date is
  excluded even when its midnight timestamp precedes the instant cutoff).
- **What followed afterward** — realized prices and later filings, appended
  to quarantined aftermath panels only, never fed back into analysis.

Threads vote only with members dated on or before each peak. Resemblance
pools exclude post-peak members. Supporters must have peaked no later than
the explained peak. The design goal is simple to state and expensive to
implement: hindsight has no code path into the historical state.

```mermaid
flowchart LR
    T[T: investigation date] --> K[Knowable by T:\ncutoff-filtered evidence]
    K --> A[After T:\nquarantined aftermath]
    A -.->|never flows back| K
```

Details: [methodology](docs/methodology.md).

## What a researcher can inspect

Not features — the research outputs the system produces, each with its
provenance attached:

- A historical information snapshot at date T, per section, with named
  gaps instead of silent empties
- Significant historical moves with deterministic scores, flags, and
  per-move evidence bounded by that move's own date
- Information-arrival cascades: which layer carried what first, with lags
- Narrative threads with member lists, categories, stored basis, and
  canonical URLs — expandable to the actual articles
- Regulatory evidence with filing dates, proximity tiers, and methodology
  version stamps
- Signal triggers with named evidence (thread titles, sizes, regime spans)
- Historically resembling cases with labeled match kind and supporter lists
- Descriptive aftermath: recorded closes, median/high/low aggregates
- Cross-company thread pairs with cohesion, shared terms, and full
  membership on both sides
- Timestamps, version stamps, and methodology references on everything shown

## Visual showcase

Every image below is a real capture from the running app, backed by the local
cached corpus (MSFT and NVDA as of June 15, 2026). Long screens are split into
several shots so the charts and evidence remain readable. The full catalogue is
in [docs/screenshots](docs/screenshots/README.md), or browse every image in one
scroll in the [full gallery](docs/screenshots/GALLERY.md).

### Start and reconstruct

| | |
|---|---|
| ![Landing page](docs/screenshots/01-landing.png) | ![Investigation setup](docs/screenshots/03-investigate-confirm.png) |
| Landing — the pre-decision thesis | Setup — explicit company, date and source |

| | |
|---|---|
| ![Snapshot dossier](docs/screenshots/04-snapshot-hero.png) | ![Evidence filters](docs/screenshots/06-snapshot-evidence-filters.png) |
| Snapshot — cutoff, temporal ruler and market context | Evidence — every admitted item with provenance |

| | |
|---|---|
| ![Outcome after cutoff](docs/screenshots/09-snapshot-outcome.png) | ![Hypothetical calculator](docs/screenshots/10-snapshot-simulation.png) |
| Reveal — quarantined post-cutoff prices | Simulation — a clearly labelled hypothetical, never evidence |

### Lens, comparison, signals and sector

| | |
|---|---|
| ![100-day lens](docs/screenshots/15-moves-timeline.png) | ![Decision uncertainty](docs/screenshots/14-moves-uncertainty.png) |
| Lens — five ranked moves on the 100-day line | Uncertainty — transparent, completeness-gated components |

| | |
|---|---|
| ![Narrative threads](docs/screenshots/16-moves-threads.png) | ![Move evidence drawer](docs/screenshots/18-moves-drawer.png) |
| Threads — AI briefs and article membership | Move drawer — arrival cascade and reaction closes |

| | |
|---|---|
| ![Relative performance](docs/screenshots/22-compare-picks-chart.png) | ![Window statistics](docs/screenshots/23-compare-stats.png) |
| Compare — both picks indexed to 100 | Compare — stats, shared moves, regime overlap |

| | |
|---|---|
| ![Hype signal](docs/screenshots/26-hype-signal-detail.png) | ![Sector row signal](docs/screenshots/29-sector-nvda-signal.png) |
| Hype — a fired trigger with named evidence | Sector — one row evaluated under a shared cutoff |

## Methodology at a glance

**Relevance as gatekeeping, not ranking.** Cached articles pass a tri-state
verdict (relevant / irrelevant / uncertain, AI-first with deterministic
fallback, user verdicts final); only admitted material becomes evidence,
with a full census surfaced. A score of 1.0 means "about this company in
this category" — never "same narrative," which is why lone single-article
threads stay visible but cast no trigger vote.

**Narratives as inspectable clusters.** Admitted articles embed once
(cached per article per model), merge by average linkage, and carry TF-IDF
labels plus majority-vote categories with stored basis. Labels name shared
vocabulary; member lists carry the meaning.

**Patterns as deterministic predicates.** Six triggers over frozen hard
fields (thread categories, price flags, regime paths, sentiment direction),
completeness-gated so missing inputs never read as signal. Detections are
re-derivable by hand from the registry.

**Resemblance as retrieval.** Hybrid case vectors (structural pattern +
content meaning) queried twice — pattern regardless of topic, pattern plus
content — merged with exclusions for same rows, window overlap, future
peaks, and duplicate content. Similarity ranks candidates for researcher
judgment; it proves nothing by itself.

Details: [signals](docs/signals.md) · [analytics](docs/analytics.md) ·
[pipelines](docs/pipelines.md).

## Research and analysis pipeline

```mermaid
flowchart LR
    R[Reconstruct:\nknowable by T] --> D[Detect:\nscored moves]
    D --> E[Attach:\ncutoff-bound evidence]
    E --> N[Narrate:\nthreads + arrival]
    N --> F[Freeze:\nversioned cases]
    F --> M[Match:\nresemblance + supporters]
    M --> A[Describe:\nquarantined aftermath]
```

Each stage reads the previous stage's stored rows — never re-fetching,
never re-deciding. Full stage-by-stage treatment with rules, formulas, and
failure behavior: [pipelines](docs/pipelines.md).

## Technical architecture

Domain (pure rules: temporal math, windows, triggers, clustering) →
Application (orchestration across interfaces) → Infrastructure (providers,
stores, vectors, jobs) → Web (DTOs). Boundaries are enforced by tests;
nondeterministic or metered externals — model wording, provider responses,
quota states — sit behind interfaces so the deterministic core stays
testable offline. Long runs persist as disconnect-safe jobs and stream
stages over SSE. Details: [architecture](docs/architecture.md) ·
[data](docs/data.md) · [providers](docs/providers.md).

```mermaid
flowchart LR
    P[Providers:\nTwelve Data, Alpha Vantage\nSEC EDGAR, GDELT\nMarketAux, Arctic Shift, Finnhub] --> C[Cache tables:\nprices, filings, news\nsentiment, embeddings]
    C --> E[Engine:\nmoves → evidence →\nnarratives → hype cases]
    E --> Q[Qdrant:\nthreads, cases, structural]
    E --> API[Controllers → DTOs]
    API --> UI[Snapshot · Moves · Hype\nCompare · Sector]
```

## Request flow (single investigation)

```mermaid
sequenceDiagram
    participant U as Researcher
    participant API as Backend
    participant DB as Cache
    participant P as Providers
    U->>API: symbol + date + source
    API->>DB: resolve company, read cache
    alt cache miss
        API->>P: bounded live fetch (quota-paced)
        P-->>API: rows (or typed failure)
        API->>DB: store
    end
    API->>API: detect moves → attach evidence → cluster → freeze → match
    API-->>U: stages over SSE, then payload
```

## Engineering properties

These exist to support the methodology, not as ends in themselves: cache
reads before metered fetches with one live retry path per investigation;
adaptive per-provider pacing with typed backoff; vector-store fallback
chain; version-stamped frozen rows; idempotent backfills with table backups;
company resolution that never burns quota on unknown symbols. Each is
documented where it serves the research design, not as a headline.

## Research applications

Retrospective diligence with proof; cited reconstructions of what was
knowable when; compliance review of information boundaries; training that
distinguishes evidence from outcome; pattern libraries of pre-event
conditions; re-running frozen windows as corpora grow (version stamps exist
for exactly this). Empirical claims beyond the observed remain future work —
see [limitations](docs/research/limitations.md).

## Limitations (abridged)

Corpus holes are real and surfaced, not filled; relevance scores fit, not
narrative; uncertainty is a descriptive proxy, not modeled risk; regimes are
window-relative; AI outputs are labeled and versioned; investigations take
minutes under provider pacing. Full account: [limitations](docs/research/limitations.md).

## Stack

| Layer | Technology |
|---|---|
| Backend | .NET 9, ASP.NET Core, Entity Framework Core 9 |
| Database | SQL Server 2022 (cache store; Qdrant Cloud for vectors) |
| AI / ML | FinBERT sidecar (PyTorch, Transformers), Google Gemini (embeddings + generation), Jina Reader |
| Market & news providers | Twelve Data, Alpha Vantage, SEC EDGAR, GDELT, MarketAux, Arctic Shift, Finnhub |
| Frontend | React 19, TypeScript, Vite, Tailwind CSS, nginx |
| Testing | xUnit, Moq, EF InMemory, WebApplicationFactory; Vitest + Testing Library (frontend) |
| Observability | Serilog (console + rolling file, 14-day retention) |
| Deploy | Docker Compose, Kubernetes manifests |

## Run (plug and play)

The fastest path is Docker — one command brings up SQL Server, the FinBERT
sidecar, the API, and the frontend. Qdrant Cloud is configured through `.env`
(there is no local Qdrant container; without credentials resemblance falls
back to the in-memory store). The API applies EF Core migrations on first
start (with retries while SQL Server warms up) and reports readiness at
`/health/db`, so there is nothing to provision by hand.

Prerequisites: Docker Desktop running.

```powershell
Copy-Item .env.example .env   # fill in MSSQL_SA_PASSWORD + Qdrant Cloud (see "API keys" below)
docker compose up --build
```

Then open:

| What      | Where                                                                                |
| --------- | ------------------------------------------------------------------------------------ |
| Frontend  | [http://localhost:5173](http://localhost:5173)                                       |
| API       | [http://localhost:8080](http://localhost:8080) (`/` lists the API, `/health` is live) |
| DB health | [http://localhost:8080/health/db](http://localhost:8080/health/db) (200 = ready)     |

First-start notes: FinBERT downloads ~440MB of weights once (cached in a
volume); SQL Server takes ~30s to accept connections (the API waits).
Stop with `docker compose down` (add `-v` to also drop the database and
caches).

## API keys

The app boots without any provider key, but each key unlocks a capability —
without it that capability degrades honestly (empty states, never errors).
Get keys from the sources below and put them in `.env` (Docker),
user-secrets (local dev), or the `stocksapp-secret` Secret (Kubernetes).
Keys stay server-side: never logged, never returned to browsers.

| Key (env)            | Get it at                        | Unlocks                                              |
| -------------------- | -------------------------------- | ---------------------------------------------------- |
| `QDRANT_HOST` + `QDRANT_API_KEY` | [Qdrant Cloud](https://cloud.qdrant.io) (free-tier cluster; host has no scheme) | Hype resemblance (vector index); without it, in-memory fallback |
| `GEMINI_API_KEY`     | [Google AI Studio](https://aistudio.google.com) | AI briefs, embeddings, AI relevance verdicts (else deterministic rule fallback) |
| `JINA_API_KEY`       | [Jina AI](https://jina.ai/reader) | Full article bodies for briefs (else titles only)   |
| `FINNHUB_TOKEN`      | [Finnhub](https://finnhub.io) (free tier) | Live delayed quotes + company-profile fallback      |
| `ALPHAVANTAGE_API_KEY` | [Alpha Vantage](https://www.alphavantage.co) (free tier) | Price history + Alpha Vantage news source |
| `GDELT_API_KEY`      | Required for the Cloud tier (Bearer auth; missing key fails loudly with 503, never falls back) | `gdelt-cloud` news source (`gdelt` is the separate keyless Project source) |
| `MARKETAUX_API_KEY`  | [MarketAux](https://www.marketaux.com) | MarketAux news source                               |

No key is needed for SEC EDGAR — only a contact `SEC_USER_AGENT`, which
defaults sensibly. `MSSQL_SA_PASSWORD` is the one truly required value
(SQL Server refuses to start without it).

Test-only stack (SQL Server + API, NLP off) for backend integration runs:

```powershell
docker compose -f deploy/docker-compose.test.yml up --build
```

Kubernetes: edit the Qdrant host, image names, and secrets under
`deploy/k8s/` (see the header of `deploy/k8s/apply.ps1`), then run
`.\deploy\k8s\apply.ps1` from that directory. The API pod runs a FinBERT
sidecar (no `Nlp:Endpoint` override needed) and is only marked ready when
`/health/db` passes.

## Run (local dev, no Docker)

```powershell
$env:ASPNETCORE_ENVIRONMENT = "Development"
dotnet run --project backend/StockTimeMachine.Web/StockTimeMachine.Web.csproj  # :5251
npm --prefix frontend run dev -- --port 5173 --strictPort
dotnet test backend/StockTimeMachine.Tests/StockTimeMachine.Tests.csproj
```

Keys via user-secrets (never committed); SQL Server local; degrades honestly
without providers. Never overlap `dotnet run` with `dotnet test`. Full
guide: [development](docs/development.md).

**Status: Proof of Concept.**

## Documentation index

| Document | What it covers |
|---|---|
| [Overview](docs/overview.md) | What the system reconstructs and why hindsight separation matters |
| [Product vision](docs/product-vision.md) | Thesis, genuine extensions, and permanent constraints |
| [Methodology](docs/methodology.md) | Knowable-vs-aftermath framework, cutoffs, relevance, resemblance rules |
| [Pipelines](docs/pipelines.md) | Stage-by-stage research pipeline: rules, formulas, failure behavior |
| [Signals](docs/signals.md) | Deterministic trigger catalog (`hs-v1`) and firing conditions |
| [Analytics](docs/analytics.md) | Moves scoring, regimes, uncertainty, sentiment math |
| [Architecture](docs/architecture.md) | Layer responsibilities, boundaries, and honest limitations |
| [Data](docs/data.md) | Cache tables, schemas, retention, frozen rows |
| [Providers](docs/providers.md) | External providers, keys, pacing, degradation behavior |
| [Rate limiting](docs/rate-limiting.md) | AIMD limiter, per-scope quotas, token weights, call-site caps |
| [Caching](docs/caching.md) | Cache patterns, invalidation story, quotas, limitations |
| [API](docs/api.md) | Endpoint reference: routes, payloads, SSE events, throttling |
| [Reproducibility](docs/engineering/reproducibility.md) | Version stamps, re-runs, byte-identical guarantees |
| [Testing](docs/engineering/testing.md) | 948 backend / 110 evaluation / 81 benchmark / 35 frontend tests: invariants pinned per area, conventions |
| [Thread clustering](docs/thread-clustering.md) | Average-linkage decision: A/B evidence, traceability, verification |
| [Limitations](docs/research/limitations.md) | Corpus holes, uncertainty scoping, what the system does not claim |
| [Development](docs/development.md) | Local setup, secrets, scripts, contributor notes |
| [Screenshots](docs/screenshots/README.md) | Real UI captures of every screen and subview |
| [Full image gallery](docs/screenshots/GALLERY.md) | Every screenshot in one scroll |


