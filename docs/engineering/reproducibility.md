# Reproducibility

Four distinct claims are kept separate. Conflating them is the usual way a
"reproducible" claim becomes false.

## 1. Deterministic algorithms

Greedy agglomerative merging, tertile regime computation, trigger predicates
and cutoff math are deterministic: same inputs, same outputs, no randomness.
The production backend contains no random seeds because there is nothing to
seed - no Louvain, no permutation testing, no sampling. The research harnesses
are the opposite: they are seeded explicitly (`20261211` by default), and a
seed is always recorded with a result.

!!! warning "Do not document seeds that do not exist"
    A seed belongs to a research run, not to the production pipeline. This page
    distinguishes them.

## 2. Versioned inputs and methodology

Frozen cases stamp their methodology versions:

| Stamp | Meaning |
|---|---|
| `hcp-v1` | hype case projection |
| `reg-v1` | regulatory 30-day window |
| `rx-2` | relevance prompt version |
| embedding model id | stamped on every embedding-dependent output; empty when disabled |
| FinBERT revision | recorded in the NLP model version file |
| brief model | recorded per generated brief |

A result is reproducible **for a stated version set**, not in general. The
embedding cache is keyed by `(article id, model)`, so vector spaces never mix
in storage even when a model changes.

## 3. Reproducible analytical logic

The offline suites pin trigger math, boundary rules, counting rules and merge
behaviour. Byte-identical clustering reruns were verified. Research runners are
deterministic given a corpus and seed; the scientific audit reports that two
runs produced identical numbers.

## 4. Nondeterministic external dependencies

Gemini wording and categories, provider responses, quota-dependent degradation
paths and cache growth legitimately change outputs. A recomputation months
later with new cache rows is **new input**, not nondeterminism. The frozen
registry row is the reproducible artifact, labelled when live results diverge
from it.

---

## Reproducing the research

### Environment

| Item | Value |
|---|---|
| Runtime | .NET SDK 9.0.308, Windows |
| Node | 25.2.1 (frontend only) |
| Database | SQL Server 2022 |
| Vector store | Qdrant Cloud |
| Benchmark embedding | `gemini-embedding-2-preview` (3072-d; routes to `gemini-embedding-2` from 2026-11-06, same space) |

### Seed and resampling

- Default research seed: **20261211**.
- Pooling study: 99 permutations, 200 bootstrap resamples.
- Event study: 10,000 permutations, 2,000 bootstrap resamples.
- Real benchmark: 500 company-cluster bootstrap resamples.
- Scientific audit: 1,000 permutations for nulls, 1,000 Latin-hypercube samples for weights.

### Commands (abridged; each experiment page lists its own)

```powershell
# production suites
dotnet test backend/StockTimeMachine.Tests/StockTimeMachine.Tests.csproj
dotnet test backend/StockTimeMachine.Evaluation.Tests/StockTimeMachine.Evaluation.Tests.csproj
dotnet test backend/StockTimeMachine.RealBenchmark.Tests/StockTimeMachine.RealBenchmark.Tests.csproj

# scientific analyses (corpus external; hashes pin it)
dotnet run --project backend/StockTimeMachine.Analysis -- <corpusDir> <out.json>

# clustering study
dotnet run --project backend/StockTimeMachine.Evaluation -c Release -- --clustering
dotnet run --project backend/StockTimeMachine.Evaluation -c Release -- --clustering-real <corpusDir>

# real benchmark
python scripts/fetch-datasets.py
dotnet run --project backend/StockTimeMachine.RealBenchmark -c Release -- prepare --edt-max=150
Set the Gemini API key in your environment before running live embedding steps.
dotnet run --project backend/StockTimeMachine.RealBenchmark -c Release -- embed --resume --tpm=20000 --batch-size=8 --max-chunks=3200 --requests-per-day=3000 --attempts-before-daily=1
dotnet run --project backend/StockTimeMachine.RealBenchmark -c Release -- evaluate --bootstrap=500
```

### Artifacts and their locations

| Artifact | Location (placeholder) | Committed? |
|---|---|---|
| Real benchmark embeddings, pairs, units, report | `<artifacts>/benchmark/` | no (gitignored) |
| Benchmark raw datasets | `<artifacts>/benchmark/raw/` | no |
| Scientific audit corpus exports | `<artifacts>/sci005/real/` | no |
| Analysis runner JSON | outside the repository, path passed on the command line | no |
| Frozen production cases | SQL Server `HypeCases` | durable |
| Screenshots | `docs/screenshots/` | yes |

### Corpus pinning

The scientific audit's real corpus is external and not committed. Its files
are pinned by SHA-256 prefixes in the audit record (embeddings, prices,
reactions, one live moves window), so a rerun can prove it used the same
inputs. Exact hashes are in the source report, not duplicated here.

### Benchmark datasets

| Dataset | Source | Version | License |
|---|---|---|---|
| SENTiVENT | Hugging Face `GillesJacobs/sentivent` | pinned HF revision | CC-BY-4.0 |
| SENTiFM | OSF `enu2k` brat files | downloaded snapshot | not declared - local research use only |
| EDT | HF mirror of Trade the Event (ACL 2021 Findings) | pinned HF revision | not declared - local research use only, not redistributed |

Dataset files are never committed or redistributed where the license is
undeclared.

## What cannot currently be reproduced

These are stated because the artifact is absent, not because the result is doubted:

- **SCI-005 reference-label study.** The pilot outputs (`units.jsonl`,
  `analysis.json`, `pilot-report.md`) and the corpus export are not in the
  checkout. Only the summary rows survive in the backlog and execution report.
- **Synthetic pooling study full report.** The backlog records its conclusion
  (BBM defensible default, AUC 0.983 [0.972, 0.991]); the standalone report is
  not present in this checkout. The real-data pooling evaluation is present
  and is what the [pooling page](../research/experiments/narrative-pooling.md) relies on.
- **Original 166-member NVDA vectors.** The A/B numbers are recorded; the cached
  vector export is not part of the repository.
- **Benchmark embedding snapshot for every dataset.** The durable cache holds
  embedded chunks, but the free tier's 1,000 content items/day per key bounds
  what can be re-embedded; SENTiFM/EDT rows can be `NaN` when unembedded, and
  the report shows them as not computable rather than zero.

## Honest limits

- The embedding model is non-deterministic across runs; one snapshot is used, so mechanism differences are measured within one geometry. The measured duplicate-text cosine spread (mean 0.984, min 0.981 on SENTiFM) is the noise floor; differences below ~0.02 AUC are not interpreted.
- SENTiVENT has almost no dates (26/288), so time-disjoint evaluation is only possible for EDT and SENTiFM.
- Quota, not compute, bounds how much can be re-embedded in a day.

## 5. Schema and migrations

Schema changes are versioned EF Core migrations on a baselined database
(`backend/StockTimeMachine/Infrastructure/Persistence/Migrations`). Startup
calls `MigrateAsync` for relational stores and `EnsureCreated` for non-relational
test providers. Applying migrations is procedural: take a verified backup first.
Backfill endpoints also ship with table backups, so re-running history is logged,
never silent.

## Cross-references

- [Testing and QA](testing.md)
- [Evaluation framework](../research/evaluation-framework.md)
- [Scientific rigor](../research/scientific-rigor.md)
