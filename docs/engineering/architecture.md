# Architecture deep dive

How Stock Time Machine is put together, why it has this shape, and where the
seams are. This page is the entry point; the lower-level reference lives in
[Pipelines](../pipelines.md), [Layers and boundaries](../architecture.md),
[Data and provenance](../data.md) and the [API reference](../api.md).

!!! note "Status vocabulary used across this site"
    <span class="status status-accepted">Accepted</span> shipped and
    evidence-backed ·
    <span class="status status-rejected">Rejected</span> measured and not adopted ·
    <span class="status status-inconclusive">Inconclusive</span> no decisive evidence ·
    <span class="status status-experimental">Experimental</span> implemented but
    unvalidated on real data ·
    <span class="status status-diagnostic">Diagnostic</span> measured, no product change.

## 1. Design forces

The architecture follows from one research constraint: **the deterministic
core must stay testable while every nondeterministic, metered or external thing
churns behind an interface.**

| Force | Consequence in the code |
|---|---|
| Hindsight must have no code path into historical state | cutoff math is a pure domain rule; aftermath is a separate read appended after analysis |
| Providers change, quotas bite, models get swapped | provider clients, Gemini, Jina and the FinBERT sidecar sit behind ports |
| Claims must be reproducible | frozen cases carry version stamps (`hcp-v1`, `reg-v1`, `rx-2`) |
| The suite must run offline | InMemory stores, stubbed providers, zero network in tests |
| Long investigations must survive disconnects | jobs persist first; SSE replays and tails |
| Research must not contaminate production | harnesses are separate projects that reference the production primitives read-only |

## 2. System context

Who talks to what, at the level of one investigation:

```mermaid
flowchart TB
    subgraph Actors
        R["Researcher<br/>(browser)"]
        O["Operator<br/>(harvest, backfill)"]
    end

    subgraph STM["Stock Time Machine"]
        UI["React 19 + TypeScript UI<br/>6 pages"]
        API["ASP.NET Core Web API<br/>8 controllers"]
        CORE["Research core<br/>Domain + Application"]
        JOBS["Persisted investigation jobs<br/>SSE streams"]
    end

    subgraph Stores["State"]
        SQL[("SQL Server 2022<br/>cache + registry + jobs")]
        QD[("Qdrant Cloud<br/>threads, cases, structural")]
    end

    subgraph External["External services (metered)"]
        TD["Twelve Data"]
        AV["Alpha Vantage"]
        SEC["SEC EDGAR"]
        GDELT["GDELT Project / Cloud"]
        MA["MarketAux"]
        AS["Arctic Shift"]
        FH["Finnhub"]
        GEM["Gemini<br/>embeddings + generation"]
        JINA["Jina Reader"]
        FB["FinBERT sidecar<br/>(local CPU)"]
    end

    R --> UI --> API --> CORE
    O --> API
    API --> JOBS
    CORE --> SQL
    CORE --> QD
    CORE --> TD & AV & SEC & GDELT & MA & AS & FH & GEM & JINA & FB

    classDef stm fill:#dbeafe,stroke:#1e40af,color:#1e3a8a;
    classDef ext fill:#fef3c7,stroke:#92400e,color:#78350f;
    class UI,API,CORE,JOBS stm;
    class TD,AV,SEC,GDELT,MA,AS,FH,GEM,JINA,FB ext;
```

Every external is optional: without a key the capability degrades to an honest
empty state, never an error page. Only the SQL Server password is strictly
required to boot the stack.

## 3. Layers and the dependency rule

```mermaid
flowchart BT
    subgraph Web["Web (StockTimeMachine.Web)"]
        CTRL["Controllers<br/>validate, delegate, map DTOs, frame SSE"]
        DTO["Models / DTOs"]
    end
    subgraph Infra["Infrastructure (same core assembly)"]
        PROV["Provider clients"]
        STORE["EF Core stores"]
        VEC["Qdrant client"]
        JOBS2["Job runner"]
        SIDE["FinBERT sidecar client"]
    end
    subgraph App["Application (same core assembly)"]
        ORCH["Orchestration services"]
        RULES["Pure rules and calculators<br/>clustering, triggers, regimes,<br/>sentiment, uncertainty"]
        SIM["Similarity layer<br/>per-dimension contract<br/>(flags default off)"]
        PORTS["Narrow ports<br/>IPriceRepository, INewsRepository, ..."]
        METH["Methodology content<br/>(single source for UI + API)"]
    end
    subgraph Dom["Domain (same core assembly)"]
        ENT["Entities + value objects"]
        TIME["TemporalBoundary, HistoricalDate"]
        SECR["SecFiling materiality rule"]
    end

    Web --> App
    Infra --> App
    App --> Dom
```

**The honest limitation:** separation is folder-level plus tests, not
compile-time. Domain, Application and Infrastructure compile into one
assembly (`StockTimeMachine.csproj`), and namespaces are flat, so layering is
not visible in imports. `ArchitectureTests` pin the boundaries that matter:
legacy isolation, no ASP.NET in core, adapter placement, range-search
abstraction, and persistence-port adoption.

??? note "Why not split into three projects?"
    A three-project split was deliberately deferred: at this size the diff noise
    (namespace churn, project-reference plumbing, test fixture moves) outweighed
    the value, while the architecture tests already pin the dependency rule that
    matters. The trigger to revisit is a second consumer of the core, or a
    boundary that tests cannot express.

## 4. Responsibilities by component

| Layer | Component | Owns | Does not own |
|---|---|---|---|
| Domain | `TemporalBoundary`, `HistoricalDate` | cutoff instant, day bound, date validation | provider quirks |
| Domain | `SecFiling`, `NewsRelevance`, verdict models | material-disclosure rule, verdict shape | persistence |
| Application | `TimeMachineService`, `MoveDetectionService` | investigation orchestration, window resolution | HTTP |
| Application | `RelevanceService`, `NarrativeService` | tri-state gate, thread construction | provider transport |
| Application | `HypeSignals`, `HypeCaseProjection`, `HypeSupport` | deterministic triggers, freezing, supporter math | display |
| Application | `EmbeddingClustering`, `TopicClustering` | greedy agglomerative clustering | embeddings themselves |
| Application | `Analysis/*` | calibration, multiplicity, resampling, invariance | product thresholds |
| Infrastructure | `Infrastructure/News`, `MarketData` | provider transport, normalization | relevance |
| Infrastructure | `Infrastructure/Persistence` | EF Core stores, cache rows | domain rules |
| Infrastructure | `Infrastructure/Hype` | Qdrant indexing/retrieval | match semantics |
| Web | `Controllers/*` | validation, DTO mapping, SSE framing | pipeline policy |
| Web | `ControllerHelpers` | shared validation, company mapping, operator gate | business rules |

## 5. Request lifecycle

One moves investigation, the longest common path:

```mermaid
sequenceDiagram
    autonumber
    participant U as Researcher
    participant API as Web API
    participant J as Job store
    participant C as Cache (SQL)
    participant P as Providers
    participant E as Engine
    participant Q as Qdrant

    U->>API: POST /moves/jobs {symbol, date, source}
    API->>J: persist job (60-min deadline)
    J-->>API: jobId
    API-->>U: 200 {jobId}
    U->>API: GET /moves/stream/{jobId} (SSE)
    API->>J: replay stage history
    API->>C: resolve company, prices, filings, news
    alt cache miss
        API->>P: one bounded live fetch (quota-paced)
        P-->>API: rows or typed failure
        API->>C: store rows
    end
    API->>E: detect moves -> attach evidence -> cluster -> brief -> freeze
    E->>Q: index/query case and thread vectors
    E-->>API: stages + payloads
    API-->>U: stage events, then moves + narratives
```

Key properties: disconnecting changes nothing; the job runs on. Terminal
transitions are CAS-guarded. Stale jobs are reaped to `timeout`; finished jobs
are pruned after seven days. The stream replays history first, so a reconnect
is safe.

## 6. The similarity layer

Similarity is a vector of questions, not one number. The production shape is:

```mermaid
flowchart LR
    A["Thread pair<br/>(cached articles)"] --> R["Raw embedding<br/>company threads + retrieval"]
    A --> T["Topical<br/>mean raw cosine"]
    A --> B["Thread BBM<br/>embedded companion"]
    A --> S["Symbolic event families<br/>lexical extractor"]
    R --> C["Per-dimension contract v1"]
    T --> C
    B --> C
    S --> C
    C --> U["Unsupported dimensions:<br/>stance, negation, temporal,<br/>narrative - null + reason"]
    C --> D["CrossThreadPairDto.dimensions<br/>(omitted when flags off)"]

    classDef off fill:#fef3c7,stroke:#92400e,color:#78350f;
    classDef on fill:#dbeafe,stroke:#1e40af,color:#1e3a8a;
    class R,T,B on;
    class S off;
```

- **Candidate retrieval** is the raw article-pair cosine gate (0.70). It is not a similarity verdict.
- **Displayed ranking** is bidirectional best match (BBM) over the threads' raw vectors, then cross-thread mean. `BestMatch` is never a relabelled retrieval cosine.
- **Max-pair is not a similarity mechanism.** It was removed everywhere; ANN remains candidate retrieval only.
- **Symbolic event matching** is a separate dimension: exact Jaccard over closed family sets, with multiset Jaccard and thread BBM as secondaries.
- **The contract** attaches company, event, topical and four honest nulls; it is gated by `Similarity:PerDimensionContract`, `SymbolicEventLayer` and `EventRerank`, all default off.
- The event extractor is a **lexical proxy with unmeasured accuracy**; the event dimension and rerank are **not production-ready**.

Details, readiness table and code paths: [The per-dimension similarity layer](similarity-layer.md). Research evidence: [Multi-view similarity architecture](../research/experiments/multiview-architecture.md).

## 7. Data stores and their contracts

| Store | Holds | Contract |
|---|---|---|
| SQL Server | prices, filings, news, sentiment, relevance verdicts, embeddings cache, frozen hype cases, jobs | source rows are durable; analytical outputs are derived or frozen with version stamps |
| Qdrant Cloud | thread vectors, case vectors, structural vectors | fallback chain Qdrant -> in-memory -> empty, each degrading loudly |
| Filesystem (local/volume) | FinBERT weights cache, Serilog logs, exported research corpora | never a source of truth for analysis |

Article identity is a URL hash: one row per URL globally, first fetch wins.
Reads are symbol-partitioned, which is also a documented provenance limitation:
a syndicated story belongs to the symbol that fetched it first.

## 8. Research harnesses are isolated by construction

Five separate research projects exist so research can never change production
behaviour:

```mermaid
flowchart LR
    PROD["StockTimeMachine<br/>(production core)"]
    WEB["StockTimeMachine.Web"]
    T["StockTimeMachine.Tests"]
    EV["StockTimeMachine.Evaluation<br/>+ .Tests"]
    RB["StockTimeMachine.RealBenchmark<br/>+ .Tests"]
    AN["StockTimeMachine.Analysis"]
    AS["StockTimeMachine.AttributionStudy"]
    SRS["StockTimeMachine.SignalReferenceStudy"]

    WEB --> PROD
    T --> PROD
    T --> WEB
    EV --> PROD
    RB --> PROD
    AN --> PROD
    AS --> PROD
    SRS --> PROD
    PROD -. "never references" .-> EV & RB & AN & AS & SRS

    classDef prod fill:#dbeafe,stroke:#1e40af,color:#1e3a8a;
    classDef res fill:#dcfce7,stroke:#166534,color:#14532d;
    class PROD,WEB,T prod;
    class EV,RB,AN,AS,SRS res;
```

The arrow is one-way: harnesses read production primitives; production never
references a harness. `backend/legacy/` quarantines old contacts/stocks
projects and is excluded from the research core.

## 9. Deployment topology

```mermaid
flowchart TB
    subgraph Client
        B["Browser"]
    end
    subgraph Compose["Docker Compose (dev)"]
        FE["Frontend<br/>nginx + Vite build"]
        API2["API<br/>:8080"]
        DB[("SQL Server 2022")]
        NLP["FinBERT sidecar"]
    end
    QD2[("Qdrant Cloud<br/>external, no local container")]
    subgraph K8s["Kubernetes (deploy/k8s)"]
        FE2["Frontend deployment"]
        API3["API deployment"]
        DB2[("SQL Server deployment")]
        NLP2["FinBERT deployment<br/>+ ClusterIP service"]
        HPA2["HPA"]
    end
    B --> FE --> API2 --> DB
    API2 --> QD2
    API2 --> NLP
    FE2 --> API3 --> DB2
    API3 --> NLP2
    HPA2 -.-> API3
```

FinBERT runs as a single-replica deployment behind a ClusterIP service because
a ReadWriteOnce model volume cannot be shared safely across API replicas. The
API reaches it through `Nlp:Endpoint`; Kubernetes readiness uses `/health/db`,
not `/health`. Qdrant Cloud is external to both topologies: there is no local
Qdrant container (the Compose services are `sqlserver`, `finbert`, `api`,
`frontend`).

## 10. Configuration and secrets

Configuration is layered: `appsettings.json` (rhythms, defaults) ->
environment variables (Docker) -> user-secrets (local) -> Kubernetes Secret
(cluster). No key is ever logged or returned to a browser. The repository ships
`.env.example` with empty placeholders only.

## 11. Documentation stack

This site is built with **MkDocs Material** (MkDocs 1.6.1, Material 9.7.7,
pymdown-extensions 11.0.1 - all already available in the environment). The
decision record:

| Criterion | MkDocs Material | VitePress | Why it mattered here |
|---|---|---|---|
| GitHub compatibility | Markdown + fenced Mermaid render natively on GitHub | Markdown + Mermaid via plugin | the source must stay readable in the repo |
| Accessibility | static HTML per page, semantic headings, keyboard navigation, no hydration | Vue SPA; good, but requires JS to render content | reviewers may use screen readers or constrained browsers |
| Performance | no Node build, small JS, static pages | fast SPA, but ships a Vue runtime | docs should load on a thin machine |
| Maintainability | one YAML nav + Markdown; Python toolchain already installed | needs a Node package tree | no new heavy infrastructure |
| Interactivity | Mermaid, tabs, admonitions, collapsible details, search | Mermaid, Vue components | enough for diagrams and expandable detail |

No analytics, no external fonts, no third-party scripts beyond the Mermaid
bundle Material ships.

## Cross-references

- Stage-by-stage pipeline rules: [Pipelines](../pipelines.md)
- Layer responsibilities and vector layout: [Layers and boundaries](../architecture.md)
- Tables, provenance and storage: [Data and provenance](../data.md)
- Route reference: [API](../api.md)
- How the research harnesses are used: [Research program](../research/program.md)
