# Reproducibility

This page is superseded. See [Reproducibility](engineering/reproducibility.md)
for the four claims kept separate (deterministic algorithms, versioned inputs,
reproducible analytical logic, nondeterministic externals), research commands,
seeds, artifacts and the migrations note.

Schema changes are versioned EF Core migrations on a baselined database;
startup applies them for relational stores and backfills take backups first.
The old content remains in git history before this pointer.

Back to [Overview](overview.md) · [Home](index.md)
