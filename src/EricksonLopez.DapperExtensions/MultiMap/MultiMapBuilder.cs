// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using EricksonLopez.SqlBuilder.Abstractions;

namespace EricksonLopez.DapperExtensions.MultiMap;

/// <summary>
/// Provides a fluent builder for configuring and executing multi-mapping queries with Native AOT support.
/// </summary>
/// <typeparam name="TReturn">The root entity type to map.</typeparam>
public sealed class MultiMapBuilder<
    [DynamicallyAccessedMembers(
        DynamicallyAccessedMemberTypes.PublicMethods |
        DynamicallyAccessedMemberTypes.PublicParameterlessConstructor |
        DynamicallyAccessedMemberTypes.PublicProperties |
        DynamicallyAccessedMemberTypes.PublicConstructors)]
TReturn> where TReturn : class, new()
{
    private const DynamicallyAccessedMemberTypes _mappedEntityMemberTypes =
        DynamicallyAccessedMemberTypes.PublicMethods |
        DynamicallyAccessedMemberTypes.PublicParameterlessConstructor |
        DynamicallyAccessedMemberTypes.PublicProperties |
        DynamicallyAccessedMemberTypes.PublicConstructors;

    private readonly ISqlQuery? _query;
    private readonly SqlResult? _compiledQuery;
    private readonly List<(Type Type, string SplitOn, Func<IDataReader, object>? Parser)> _mappings = new();
    private readonly List<Func<object[], TReturn, TReturn>> _combiners = new();
    private readonly List<Func<object?, TReturn, TReturn>> _directCombiners = new();

    private MultiMapBuilder(ISqlQuery? query, SqlResult? compiledQuery)
    {
        _query = query;
        _compiledQuery = compiledQuery;
    }

    /// <summary>
    /// Creates a new <see cref="MultiMapBuilder{TReturn}"/> for the specified SQL query AST.
    /// </summary>
    /// <param name="query">The SQL query whose results will be multi-mapped.</param>
    /// <returns>A new <see cref="MultiMapBuilder{TReturn}"/> instance bound to the query.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="query"/> is <see langword="null"/>.</exception>
    [SuppressMessage("Design", "CA1000:Do not declare static members on generic types",
        Justification = "Intentional fluent factory pattern MultiMapBuilder<TReturn>.Query(...) retained for public API compatibility.")]
    public static MultiMapBuilder<TReturn> Query(ISqlQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        return new MultiMapBuilder<TReturn>(query, compiledQuery: null);
    }

    /// <summary>
    /// Creates a new <see cref="MultiMapBuilder{TReturn}"/> for a pre-compiled <see cref="SqlResult"/> without requiring runtime AST compilation.
    /// </summary>
    /// <param name="compiledQuery">The pre-compiled SQL text and parameter dictionary.</param>
    /// <returns>A new <see cref="MultiMapBuilder{TReturn}"/> instance bound to the compiled query.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="compiledQuery"/> is <see langword="null"/>.</exception>
    [SuppressMessage("Design", "CA1000:Do not declare static members on generic types",
        Justification = "Intentional fluent factory pattern MultiMapBuilder<TReturn>.FromCompiled(...) retained for public API compatibility.")]
    public static MultiMapBuilder<TReturn> FromCompiled(SqlResult compiledQuery)
    {
        ArgumentNullException.ThrowIfNull(compiledQuery);
        return new MultiMapBuilder<TReturn>(query: null, compiledQuery);
    }

    /// <summary>
    /// Registers a mapping from the result set to a related entity of type <typeparamref name="T"/>,
    /// using a combiner function to merge the related entity into the root.
    /// </summary>
    /// <typeparam name="T">The related entity type to hydrate from the split result set.</typeparam>
    /// <param name="splitOn">The column name in the result set where fields for <typeparamref name="T"/> begin.</param>
    /// <param name="combiner">The function that combines the root entity and the hydrated <typeparamref name="T"/> entity.</param>
    /// <param name="parser">An optional custom <see cref="IDataReader"/> parser delegate for <typeparamref name="T"/>.</param>
    /// <returns>The current <see cref="MultiMapBuilder{TReturn}"/> instance for method chaining.</returns>
    /// <exception cref="ArgumentException"><paramref name="splitOn"/> is empty.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="splitOn"/> or <paramref name="combiner"/> is <see langword="null"/>.</exception>
    public MultiMapBuilder<TReturn> Map<[DynamicallyAccessedMembers(_mappedEntityMemberTypes)] T>(
        string splitOn,
        Func<TReturn, T, TReturn> combiner,
        Func<IDataReader, object>? parser = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(splitOn);
        ArgumentNullException.ThrowIfNull(combiner);

        parser ??= MultiMapParserCache<T>.Parser;

        _mappings.Add((typeof(T), splitOn, parser));
        _directCombiners.Add((part, root) => part is T related ? combiner(root, related) : root);
        _combiners.Add((parts, root) =>
        {
            if (parts.Length > 0 && parts[0] is T related)
            {
                return combiner(root, related);
            }

            return root;
        });

        return this;
    }

    /// <summary>
    /// Registers a mapping from the result set to a related entity of type <typeparamref name="T"/>,
    /// using an action to apply the related entity to the root.
    /// </summary>
    /// <typeparam name="T">The related entity type to hydrate from the split result set.</typeparam>
    /// <param name="splitOn">The column name in the result set where fields for <typeparamref name="T"/> begin.</param>
    /// <param name="setter">The action that attaches the hydrated <typeparamref name="T"/> entity to the root entity.</param>
    /// <param name="parser">An optional custom <see cref="IDataReader"/> parser delegate for <typeparamref name="T"/>.</param>
    /// <returns>The current <see cref="MultiMapBuilder{TReturn}"/> instance for method chaining.</returns>
    /// <exception cref="ArgumentException"><paramref name="splitOn"/> is empty.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="splitOn"/> or <paramref name="setter"/> is <see langword="null"/>.</exception>
    public MultiMapBuilder<TReturn> Map<[DynamicallyAccessedMembers(_mappedEntityMemberTypes)] T>(
        string splitOn,
        Action<TReturn, T> setter,
        Func<IDataReader, object>? parser = null)
    {
        ArgumentNullException.ThrowIfNull(setter);
        return Map<T>(splitOn, (root, related) => { setter(root, related); return root; }, parser);
    }

    /// <summary>
    /// Gets the comma-separated string of split-on column names for all registered mappings.
    /// </summary>
    public string SplitOn => string.Join(",", _mappings.Select(m => m.SplitOn));

    /// <summary>
    /// Gets an array of CLR types representing the root type followed by all registered related entity types.
    /// </summary>
    public Type[] Types
    {
        get
        {
            var types = new Type[_mappings.Count + 1];
            types[0] = typeof(TReturn);
            for (int i = 0; i < _mappings.Count; i++)
            {
                types[i + 1] = _mappings[i].Type;
            }

            return types;
        }
    }

    /// <summary>
    /// Gets the registered entity combiner delegates utilized during internal pipeline validation.
    /// </summary>
    internal IReadOnlyList<Func<object[], TReturn, TReturn>> Combiners => _combiners;

    /// <summary>
    /// Executes the multi-map query using the specified <see cref="ISqlCompiler"/> and returns an enumerable of hydrated root entities.
    /// </summary>
    /// <param name="connection">The database connection on which to execute the query.</param>
    /// <param name="compiler">The SQL compiler used to translate the underlying query AST.</param>
    /// <param name="transaction">An optional active transaction within which to execute the command.</param>
    /// <param name="commandTimeout">An optional command timeout in seconds.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests during the asynchronous operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation. The task result contains
    /// the sequence of hydrated <typeparamref name="TReturn"/> root entities.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="connection"/> or <paramref name="compiler"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">No entity mappings have been registered via <see cref="Map{T}(string, Func{TReturn, T, TReturn}, Func{IDataReader, object}?)"/>, or the root entity lacks a compiled reader factory.</exception>
    [UnconditionalSuppressMessage("Trimming", "IL2026",
        Justification = "ISqlCompiler.Compile() is annotated RequiresUnreferencedCode by SqlBuilder.Abstractions. Strict Native AOT callers can use MultiMapBuilder<TReturn>.FromCompiled(SqlResult).")]
    [UnconditionalSuppressMessage("AOT", "IL3050",
        Justification = "ISqlCompiler.Compile() is annotated RequiresDynamicCode by SqlBuilder.Abstractions. Strict Native AOT callers can use MultiMapBuilder<TReturn>.FromCompiled(SqlResult).")]
    public Task<IEnumerable<TReturn>> QueryAsync(
        IDbConnection connection,
        ISqlCompiler compiler,
        IDbTransaction? transaction = null,
        int? commandTimeout = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(compiler);
        var result = _compiledQuery ?? compiler.Compile(_query!);
        return ExecuteQueryCoreAsync(connection, result, transaction, commandTimeout, singleRow: false, cancellationToken);
    }

    /// <summary>
    /// Executes a pre-compiled <see cref="SqlResult"/> multi-map query without runtime AST compilation.
    /// </summary>
    /// <param name="connection">The database connection on which to execute the query.</param>
    /// <param name="transaction">An optional active transaction within which to execute the command.</param>
    /// <param name="commandTimeout">An optional command timeout in seconds.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests during the asynchronous operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation. The task result contains
    /// the sequence of hydrated <typeparamref name="TReturn"/> root entities.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="connection"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">The builder was not created via <see cref="FromCompiled(SqlResult)"/>, no entity mappings have been registered, or the root entity lacks a compiled reader factory.</exception>
    public Task<IEnumerable<TReturn>> QueryCompiledAsync(
        IDbConnection connection,
        IDbTransaction? transaction = null,
        int? commandTimeout = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var result = RequireCompiledQuery();
        return ExecuteQueryCoreAsync(connection, result, transaction, commandTimeout, singleRow: false, cancellationToken);
    }

    /// <summary>
    /// Executes the multi-map query and deduplicates root entities by key, grouping related child entities into 1:N collections.
    /// </summary>
    /// <typeparam name="TKey">The non-nullable key type used to deduplicate root entities.</typeparam>
    /// <param name="connection">The database connection on which to execute the query.</param>
    /// <param name="compiler">The SQL compiler used to translate the underlying query AST.</param>
    /// <param name="keySelector">The function that extracts the deduplication key from each hydrated root entity.</param>
    /// <param name="transaction">An optional active transaction within which to execute the command.</param>
    /// <param name="commandTimeout">An optional command timeout in seconds.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests during the asynchronous operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation. The task result contains
    /// the deduplicated <typeparamref name="TReturn"/> root entities.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="connection"/>, <paramref name="compiler"/>, or <paramref name="keySelector"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">No entity mappings have been registered, or the root entity lacks a compiled reader factory.</exception>
    [UnconditionalSuppressMessage("Trimming", "IL2026",
        Justification = "ISqlCompiler.Compile() is annotated RequiresUnreferencedCode by SqlBuilder.Abstractions. Strict Native AOT callers can use MultiMapBuilder<TReturn>.FromCompiled(SqlResult).")]
    [UnconditionalSuppressMessage("AOT", "IL3050",
        Justification = "ISqlCompiler.Compile() is annotated RequiresDynamicCode by SqlBuilder.Abstractions. Strict Native AOT callers can use MultiMapBuilder<TReturn>.FromCompiled(SqlResult).")]
    public Task<IEnumerable<TReturn>> QueryGroupedAsync<TKey>(
        IDbConnection connection,
        ISqlCompiler compiler,
        Func<TReturn, TKey> keySelector,
        IDbTransaction? transaction = null,
        int? commandTimeout = null,
        CancellationToken cancellationToken = default) where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(compiler);
        ArgumentNullException.ThrowIfNull(keySelector);
        var result = _compiledQuery ?? compiler.Compile(_query!);
        return ExecuteQueryGroupedCoreAsync(connection, result, keySelector, transaction, commandTimeout, cancellationToken);
    }

    /// <summary>
    /// Executes a pre-compiled <see cref="SqlResult"/> multi-map query and deduplicates root entities by key.
    /// </summary>
    /// <typeparam name="TKey">The non-nullable key type used to deduplicate root entities.</typeparam>
    /// <param name="connection">The database connection on which to execute the query.</param>
    /// <param name="keySelector">The function that extracts the deduplication key from each hydrated root entity.</param>
    /// <param name="transaction">An optional active transaction within which to execute the command.</param>
    /// <param name="commandTimeout">An optional command timeout in seconds.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests during the asynchronous operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation. The task result contains
    /// the deduplicated <typeparamref name="TReturn"/> root entities.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="connection"/> or <paramref name="keySelector"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">The builder was not created via <see cref="FromCompiled(SqlResult)"/>, no entity mappings have been registered, or the root entity lacks a compiled reader factory.</exception>
    public Task<IEnumerable<TReturn>> QueryCompiledGroupedAsync<TKey>(
        IDbConnection connection,
        Func<TReturn, TKey> keySelector,
        IDbTransaction? transaction = null,
        int? commandTimeout = null,
        CancellationToken cancellationToken = default) where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(keySelector);
        var result = RequireCompiledQuery();
        return ExecuteQueryGroupedCoreAsync(connection, result, keySelector, transaction, commandTimeout, cancellationToken);
    }

    /// <summary>
    /// Executes the multi-map query and returns the first result, or <see langword="null"/> if no rows are returned.
    /// </summary>
    /// <param name="connection">The database connection on which to execute the query.</param>
    /// <param name="compiler">The SQL compiler used to translate the underlying query AST.</param>
    /// <param name="transaction">An optional active transaction within which to execute the command.</param>
    /// <param name="commandTimeout">An optional command timeout in seconds.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests during the asynchronous operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation. The task result contains
    /// the first hydrated <typeparamref name="TReturn"/> entity, or <see langword="null"/> if no rows were returned.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="connection"/> or <paramref name="compiler"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">No entity mappings have been registered, or the root entity lacks a compiled reader factory.</exception>
    [UnconditionalSuppressMessage("Trimming", "IL2026",
        Justification = "ISqlCompiler.Compile() is annotated RequiresUnreferencedCode by SqlBuilder.Abstractions.")]
    [UnconditionalSuppressMessage("AOT", "IL3050",
        Justification = "ISqlCompiler.Compile() is annotated RequiresDynamicCode by SqlBuilder.Abstractions.")]
    public async Task<TReturn?> QueryFirstOrDefaultAsync(
        IDbConnection connection,
        ISqlCompiler compiler,
        IDbTransaction? transaction = null,
        int? commandTimeout = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(compiler);
        var result = _compiledQuery ?? compiler.Compile(_query!);
        var results = await ExecuteQueryCoreAsync(connection, result, transaction, commandTimeout, singleRow: true, cancellationToken)
            .ConfigureAwait(false);
        return results.FirstOrDefault();
    }

    /// <summary>
    /// Executes a pre-compiled <see cref="SqlResult"/> multi-map query and returns the first result, or <see langword="null"/> if empty.
    /// </summary>
    /// <param name="connection">The database connection on which to execute the query.</param>
    /// <param name="transaction">An optional active transaction within which to execute the command.</param>
    /// <param name="commandTimeout">An optional command timeout in seconds.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests during the asynchronous operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation. The task result contains
    /// the first hydrated <typeparamref name="TReturn"/> entity, or <see langword="null"/> if no rows were returned.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="connection"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">The builder was not created via <see cref="FromCompiled(SqlResult)"/>, no entity mappings have been registered, or the root entity lacks a compiled reader factory.</exception>
    public async Task<TReturn?> QueryCompiledFirstOrDefaultAsync(
        IDbConnection connection,
        IDbTransaction? transaction = null,
        int? commandTimeout = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var result = RequireCompiledQuery();
        var results = await ExecuteQueryCoreAsync(connection, result, transaction, commandTimeout, singleRow: true, cancellationToken)
            .ConfigureAwait(false);
        return results.FirstOrDefault();
    }

    /// <summary>
    /// Executes the multi-map query with root deduplication and returns the first result, or <see langword="null"/> if no rows are returned.
    /// </summary>
    /// <typeparam name="TKey">The non-nullable key type used to deduplicate root entities.</typeparam>
    /// <param name="connection">The database connection on which to execute the query.</param>
    /// <param name="compiler">The SQL compiler used to translate the underlying query AST.</param>
    /// <param name="keySelector">The function that extracts the deduplication key from each hydrated root entity.</param>
    /// <param name="transaction">An optional active transaction within which to execute the command.</param>
    /// <param name="commandTimeout">An optional command timeout in seconds.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests during the asynchronous operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation. The task result contains
    /// the first deduplicated <typeparamref name="TReturn"/> entity, or <see langword="null"/> if no rows were returned.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="connection"/>, <paramref name="compiler"/>, or <paramref name="keySelector"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">No entity mappings have been registered, or the root entity lacks a compiled reader factory.</exception>
    public async Task<TReturn?> QueryGroupedFirstOrDefaultAsync<TKey>(
        IDbConnection connection,
        ISqlCompiler compiler,
        Func<TReturn, TKey> keySelector,
        IDbTransaction? transaction = null,
        int? commandTimeout = null,
        CancellationToken cancellationToken = default) where TKey : notnull
    {
        var results = await QueryGroupedAsync(connection, compiler, keySelector, transaction, commandTimeout, cancellationToken)
            .ConfigureAwait(false);
        return results.FirstOrDefault();
    }

    /// <summary>
    /// Executes a pre-compiled <see cref="SqlResult"/> multi-map query with root deduplication and returns the first result, or <see langword="null"/>.
    /// </summary>
    /// <typeparam name="TKey">The non-nullable key type used to deduplicate root entities.</typeparam>
    /// <param name="connection">The database connection on which to execute the query.</param>
    /// <param name="keySelector">The function that extracts the deduplication key from each hydrated root entity.</param>
    /// <param name="transaction">An optional active transaction within which to execute the command.</param>
    /// <param name="commandTimeout">An optional command timeout in seconds.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests during the asynchronous operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> representing the asynchronous operation. The task result contains
    /// the first deduplicated <typeparamref name="TReturn"/> entity, or <see langword="null"/> if no rows were returned.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="connection"/> or <paramref name="keySelector"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">The builder was not created via <see cref="FromCompiled(SqlResult)"/>, no entity mappings have been registered, or the root entity lacks a compiled reader factory.</exception>
    public async Task<TReturn?> QueryCompiledGroupedFirstOrDefaultAsync<TKey>(
        IDbConnection connection,
        Func<TReturn, TKey> keySelector,
        IDbTransaction? transaction = null,
        int? commandTimeout = null,
        CancellationToken cancellationToken = default) where TKey : notnull
    {
        var results = await QueryCompiledGroupedAsync(connection, keySelector, transaction, commandTimeout, cancellationToken)
            .ConfigureAwait(false);
        return results.FirstOrDefault();
    }

    private SqlResult RequireCompiledQuery()
        => _compiledQuery ?? throw new InvalidOperationException(
            "An ISqlCompiler instance must be supplied when MultiMapBuilder was initialized with an ISqlQuery AST. Use MultiMapBuilder.Query(SqlResult) for compiler-free execution.");

    private async Task<IEnumerable<TReturn>> ExecuteQueryCoreAsync(
        IDbConnection connection,
        SqlResult result,
        IDbTransaction? transaction,
        int? commandTimeout,
        bool singleRow,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (_mappings.Count == 0)
        {
            throw new InvalidOperationException("At least one entity mapping must be registered using Map<T>() before executing the query.");
        }

        var hasMissingParser = _mappings.Any(m => m.Parser == null);
        var rootParser = MultiMapParserCache<TReturn>.Parser;
        if (!hasMissingParser && rootParser == null)
        {
            throw new InvalidOperationException("Root type " + typeof(TReturn).Name + " is missing GetMultiMapReaderFactory(). Ensure it is decorated with [SqlEntity].");
        }

        var command = new CommandDefinition(
            result.Sql,
            result.Parameters,
            transaction,
            commandTimeout,
            CommandType.Text,
            CommandFlags.None,
            cancellationToken);

        var reader = await connection.ExecuteReaderAsync(command).ConfigureAwait(false);
        try
        {
            var slices = SlicedDataReader.CreateSlices(reader, _mappings);

            rootParser ??= slices[0].GetRowParser(typeof(TReturn));
            var relatedParsers = new Func<IDataReader, object>[_mappings.Count];
            for (int i = 0; i < _mappings.Count; i++)
            {
                relatedParsers[i] = _mappings[i].Parser
                    ?? slices[i + 1].GetRowParser(_mappings[i].Type, returnNullIfFirstMissing: true);
            }

            var list = new List<TReturn>(singleRow ? 1 : 4);
            var localCombiners = _directCombiners.ToArray();
            while (reader is DbDataReader dbReader
                ? await dbReader.ReadAsync(cancellationToken).ConfigureAwait(false)
                : reader.Read())
            {
                cancellationToken.ThrowIfCancellationRequested();
                var root = (TReturn)rootParser(slices[0]);
                for (int i = 0; i < localCombiners.Length; i++)
                {
                    var related = slices[i + 1].IsAllDBNull() ? null : relatedParsers[i](slices[i + 1]);
                    root = localCombiners[i](related, root);
                }

                list.Add(root);
                if (singleRow)
                {
                    break;
                }
            }

            return list;
        }
        finally
        {
            if (reader is DbDataReader asyncReader)
            {
                await asyncReader.DisposeAsync().ConfigureAwait(false);
            }
            else
            {
                reader.Dispose();
            }
        }
    }

    private async Task<IEnumerable<TReturn>> ExecuteQueryGroupedCoreAsync<TKey>(
        IDbConnection connection,
        SqlResult result,
        Func<TReturn, TKey> keySelector,
        IDbTransaction? transaction,
        int? commandTimeout,
        CancellationToken cancellationToken) where TKey : notnull
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (_mappings.Count == 0)
        {
            throw new InvalidOperationException("At least one entity mapping must be registered using Map<T>() before executing the query.");
        }

        var lookup = new Dictionary<TKey, TReturn>();

        var hasMissingParser = _mappings.Any(m => m.Parser == null);
        var rootParser = MultiMapParserCache<TReturn>.Parser;
        if (!hasMissingParser && rootParser == null)
        {
            throw new InvalidOperationException("Root type " + typeof(TReturn).Name + " is missing GetMultiMapReaderFactory(). Ensure it is decorated with [SqlEntity].");
        }

        var command = new CommandDefinition(
            result.Sql,
            result.Parameters,
            transaction,
            commandTimeout,
            CommandType.Text,
            CommandFlags.None,
            cancellationToken);

        var reader = await connection.ExecuteReaderAsync(command).ConfigureAwait(false);
        try
        {
            var slices = SlicedDataReader.CreateSlices(reader, _mappings);

            rootParser ??= slices[0].GetRowParser(typeof(TReturn));
            var relatedParsers = new Func<IDataReader, object>[_mappings.Count];
            for (int i = 0; i < _mappings.Count; i++)
            {
                relatedParsers[i] = _mappings[i].Parser
                    ?? slices[i + 1].GetRowParser(_mappings[i].Type, returnNullIfFirstMissing: true);
            }

            var localCombiners = _directCombiners.ToArray();
            while (reader is DbDataReader dbReader
                ? await dbReader.ReadAsync(cancellationToken).ConfigureAwait(false)
                : reader.Read())
            {
                cancellationToken.ThrowIfCancellationRequested();
                var rootCandidate = (TReturn)rootParser(slices[0]);
                var key = keySelector(rootCandidate);
                if (!lookup.TryGetValue(key, out var existingRoot))
                {
                    existingRoot = rootCandidate;
                }

                for (int i = 0; i < localCombiners.Length; i++)
                {
                    var related = slices[i + 1].IsAllDBNull() ? null : relatedParsers[i](slices[i + 1]);
                    existingRoot = localCombiners[i](related, existingRoot);
                }

                lookup[key] = existingRoot;
            }

            return lookup.Values;
        }
        finally
        {
            if (reader is DbDataReader asyncReader)
            {
                await asyncReader.DisposeAsync().ConfigureAwait(false);
            }
            else
            {
                reader.Dispose();
            }
        }
    }
}
