// Copyright © Erickson Lopez. MIT License.
using System;
using System.Data;
using System.Data.Common;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace EricksonLopez.DapperExtensions.UnitOfWork;

/// <summary>
/// Default implementation of <see cref="IUnitOfWork"/>.
/// Creates a database transaction and provides async-first transaction management
/// with automatic rollback on disposal if <see cref="CommitAsync"/> was not called.
/// </summary>
internal sealed class UnitOfWork : IUnitOfWork
{
    private static readonly Regex _savepointNameRegex = new(
        @"\A[a-zA-Z_][a-zA-Z0-9_]*\z",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromMilliseconds(250));

    private readonly IDbTransaction _transaction;
    private readonly IDbConnection? _ownedConnection;
    private readonly bool _ownsConnection;
    private bool _committed;
    private bool _rolledBack;
    private bool _disposed;

    internal UnitOfWork(IDbTransaction transaction, IDbConnection? ownedConnection = null, bool ownsConnection = false)
    {
        _transaction = transaction ?? throw new ArgumentNullException(nameof(transaction));
        _ownedConnection = ownedConnection;
        _ownsConnection = ownsConnection;
    }

    /// <inheritdoc/>
    public IDbTransaction Transaction => _transaction;

    /// <inheritdoc/>
    public IsolationLevel IsolationLevel => _transaction.IsolationLevel;

    internal bool IsCompleted => _committed || _rolledBack;

    internal static bool IsValidSavepointName(string name)
        => !string.IsNullOrWhiteSpace(name) &&
           !name.Contains('\0', StringComparison.Ordinal) &&
           _savepointNameRegex.IsMatch(name);

    /// <inheritdoc/>
    public async Task CommitAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_committed)
        {
            throw new InvalidOperationException("The transaction has already been committed.");
        }

        if (_rolledBack)
        {
            throw new InvalidOperationException("Cannot commit a transaction that has already been rolled back.");
        }

        if (_transaction is DbTransaction dbTx)
        {
            await dbTx.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        else
        {
            cancellationToken.ThrowIfCancellationRequested();
            _transaction.Commit();
        }

        _committed = true;
    }

    /// <inheritdoc/>
    public async Task RollbackAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_committed)
        {
            throw new InvalidOperationException("Cannot roll back a transaction that has already been committed.");
        }

        if (_rolledBack)
        {
            return;
        }

        if (_transaction is DbTransaction dbTx)
        {
            await dbTx.RollbackAsync(cancellationToken).ConfigureAwait(false);
        }
        else
        {
            cancellationToken.ThrowIfCancellationRequested();
            _transaction.Rollback();
        }

        _rolledBack = true;
    }

    /// <inheritdoc/>
    public async Task<ISavepoint> CreateSavepointAsync(string name, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("Savepoint name must not be empty.", nameof(name));
        }

        if (!IsValidSavepointName(name))
        {
            throw new ArgumentException("Savepoint name must be a valid SQL identifier matching '^[a-zA-Z_][a-zA-Z0-9_]*$'.", nameof(name));
        }

        EnsureActiveTransaction();
        cancellationToken.ThrowIfCancellationRequested();

        if (_transaction is DbTransaction dbTx)
        {
            await dbTx.SaveAsync(name, cancellationToken).ConfigureAwait(false);
            return new Savepoint(this, dbTx, name);
        }

        throw new NotSupportedException($"The underlying transaction type '{_transaction.GetType().FullName}' does not support savepoints because it does not inherit from System.Data.Common.DbTransaction.");
    }

    private void EnsureActiveTransaction()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_committed)
        {
            throw new InvalidOperationException("Cannot perform savepoint operations on a transaction that has already been committed.");
        }

        if (_rolledBack)
        {
            throw new InvalidOperationException("Cannot perform savepoint operations on a transaction that has already been rolled back.");
        }
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;

        try
        {
            if (!_committed && !_rolledBack)
            {
                try
                {
                    if (_transaction is DbTransaction dbTx)
                    {
                        using var cleanupCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                        await dbTx.RollbackAsync(cleanupCts.Token).ConfigureAwait(false);
                    }
                    else
                    {
                        _transaction.Rollback();
                    }

                    _rolledBack = true;
                }
                catch (Exception)
                {
                    // Swallow rollback errors during disposal — the connection may already be closed.
                    // The original exception (if any) is already propagating.
                }
            }
        }
        finally
        {
            try
            {
                try
                {
                    if (_transaction is IAsyncDisposable asyncDisposable)
                    {
                        await asyncDisposable.DisposeAsync().ConfigureAwait(false);
                    }
                    else
                    {
                        _transaction.Dispose();
                    }
                }
                catch (Exception)
                {
                    // Best-effort transaction disposal so connection closure always runs and primary exceptions are never masked.
                }
            }
            finally
            {
                if (_ownsConnection && _ownedConnection is not null)
                {
                    try
                    {
                        if (_ownedConnection is DbConnection dbConn)
                        {
                            await dbConn.CloseAsync().ConfigureAwait(false);
                        }
                        else
                        {
                            _ownedConnection.Close();
                        }
                    }
                    catch (Exception)
                    {
                        // Best-effort connection closure on disposal so primary exceptions are preserved.
                    }
                }
            }
        }
    }

    private sealed class Savepoint : ISavepoint
    {
        private readonly UnitOfWork _owner;
        private readonly DbTransaction _transaction;

        public Savepoint(UnitOfWork owner, DbTransaction transaction, string name)
        {
            _owner = owner;
            _transaction = transaction;
            Name = name;
        }

        public string Name { get; }

        public Task RollbackAsync(CancellationToken cancellationToken = default)
        {
            _owner.EnsureActiveTransaction();
            return _transaction.RollbackAsync(Name, cancellationToken);
        }

        public async Task ReleaseAsync(CancellationToken cancellationToken = default)
        {
            _owner.EnsureActiveTransaction();
            try
            {
                await _transaction.ReleaseAsync(Name, cancellationToken).ConfigureAwait(false);
            }
            catch (NotSupportedException)
            {
                // Providers like SQL Server (SAVE TRANSACTION) and Oracle do not support releasing savepoints.
            }
        }
    }
}
