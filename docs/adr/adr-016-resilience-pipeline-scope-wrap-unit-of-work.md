# ADR-016: Resilience Pipeline Scope — Wrap Unit of Work, Not Individual Commands

## Status
Accepted

## Date
2026-09-04

## Context
When combining transactional operations with resilience pipelines, there are two possible scoping strategies:

**Strategy A — Retry individual commands inside an active transaction (WRONG):**
```csharp
await using var uow = await connection.BeginUnitOfWorkAsync();

// BAD: Retrying inside an active transaction corrupts the transaction state (e.g. PostgreSQL 25P02).
// If the first attempt partially executes, the retry runs against a poisoned transaction.
IResiliencePipeline resilientPipeline = SqlResilienceDefaults.ForPostgreSqlPipeline();
await connection.ExecuteWithResilienceAsync(insertSql, resilientPipeline, param: orderParams, transaction: uow.Transaction);
```

**Strategy B — Wrap connection acquisition and the entire Unit of Work in the resilience pipeline (CORRECT):**
```csharp
IResiliencePipeline resilientPipeline = SqlResilienceDefaults.ForPostgreSqlPipeline();

await resilientPipeline.ExecuteAsync(async ct =>
{
    await using var connection = await connectionFactory(ct);
    await using var uow = await connection.BeginUnitOfWorkAsync(cancellationToken: ct);
    await connection.ExecuteAsync(new CommandDefinition(insertOrderSql, orderParams, uow.Transaction, cancellationToken: ct));
    await connection.ExecuteAsync(new CommandDefinition(insertLinesSql, linesParams, uow.Transaction, cancellationToken: ct));
    await uow.CommitAsync(ct);
}, cancellationToken);
```

In Strategy B, if a transient error occurs, the entire `UnitOfWork` is disposed (triggering automatic rollback via `DisposeAsync`), the connection is re-established, and the entire atomic unit is retried from scratch — which is the only correct behavior.

## Decision

**All retry policies must wrap the entire transactional unit, never individual statements inside an active transaction.**

Specifically:
1. Do not apply `SqlResilienceExtensions` methods (`ExecuteWithResilienceAsync`, `QueryWithResilienceAsync`, etc.) to individual commands within a `BeginUnitOfWorkAsync` / `WithUnitOfWorkAsync` scope.
2. When retrying transactional operations, use `pipeline.ExecuteAsync(ct => { ... BeginUnitOfWorkAsync ... CommitAsync }, ct)` pattern.
3. The `WithUnitOfWorkAsync` helper can be used inside the pipeline delegate:
   ```csharp
   await pipeline.ExecuteAsync(async ct =>
       await connection.WithUnitOfWorkAsync(async (uow, token) =>
       {
           await connection.ExecuteAsync(new CommandDefinition(insertOrderSql, orderParams, uow.Transaction, cancellationToken: token));
       }, cancellationToken: ct),
   cancellationToken);
   ```

## CancellationToken Note

As of v1.2.0, `CancellationToken` correctly flows through the pipeline `ct` parameter to the underlying `CommandDefinition` in all `SqlResilienceExtensions` methods (ADR-004). This ensures true end-to-end cancellation: canceling the token will abort both the pipeline AND the active database command on the server, preventing orphan server-side executions.

## Ecosystem Convergence Note (ADR-017)

As of the convergence milestone documented in ADR-017, the preferred pipeline API is `IResiliencePipeline`
from `EricksonLopez.Resilience.Abstractions`, obtained via `SqlResilienceDefaults.For*Pipeline()` methods.
The `Polly.ResiliencePipeline` overloads are retained as first-class compatibility APIs and are **NOT** marked `[Obsolete]`. See ADR-017 for the full decision.

> **Revision (ADR-017):** An earlier draft of this document stated the Polly overloads "are deprecated".
> ADR-017 supersedes that statement: the Polly overloads remain as permanent, non-deprecated compatibility
> APIs. `IResiliencePipeline` is the **canonical preferred** API, but Polly overloads will not be removed
> or marked `[Obsolete]` without a new ADR and a SemVer-major version bump.

## Consequences

- Transient-error retry operates at the correct atomic unit boundary: the full transaction.
- Automatic rollback via `IAsyncDisposable` ensures no dirty state leaks between retry attempts.
- CancellationToken propagation ensures server-side query abortion on cancellation, reducing database server resource consumption.
- The `ISqlTransientErrorDetector` implementations detect serialization failures and deadlocks (SQLSTATE 40001, 40P01) which are natural candidates for UoW-level retry.
