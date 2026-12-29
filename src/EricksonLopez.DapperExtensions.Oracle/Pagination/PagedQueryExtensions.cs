// Copyright © Erickson Lopez. MIT License.
using System;
using System.Data;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;
using Oracle.ManagedDataAccess.Client;
namespace EricksonLopez.DapperExtensions.Oracle.Pagination;

/// <summary>
/// Provides extension methods for executing paginated queries with Dapper on Oracle Database databases.
/// </summary>
public static class PagedQueryExtensions
{
    private static readonly Regex _segmentRegex = new(
        @"\A(?:[a-zA-Z_][a-zA-Z0-9_]*|""[a-zA-Z_][a-zA-Z0-9_]*"")\z",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromMilliseconds(250));

    /// <summary>
    /// Executes an offset-based paginated query using separate data and total count SQL statements.
    /// </summary>
    /// <typeparam name="T">The item type projected by the query.</typeparam>
    /// <param name="connection">The Oracle Database connection on which to execute the query.</param>
    /// <param name="sql">The base SELECT statement without an <c>OFFSET</c> or <c>FETCH NEXT</c> clause.</param>
    /// <param name="countSql">The SQL query returning the total unpaged row count.</param>
    /// <param name="pagination">The 1-based page index and page size parameters.</param>
    /// <param name="param">Optional query parameters bound to both statements.</param>
    /// <param name="transaction">An optional active transaction within which to execute the commands.</param>
    /// <param name="commandTimeout">An optional command timeout in seconds.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests during the asynchronous operation.</param>
    /// <returns>A <see cref="Task{TResult}"/> representing the asynchronous operation. The task result contains the counted paged list.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="connection"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="sql"/> or <paramref name="countSql"/> is null, empty, or whitespace.</exception>
    public static async Task<ICountedPagedList<T>> QueryPagedAsync<T>(
        this IDbConnection connection,
        string sql,
        string countSql,
        PaginationParameters pagination,
        object? param = null,
        IDbTransaction? transaction = null,
        int? commandTimeout = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentException.ThrowIfNullOrWhiteSpace(sql);
        ArgumentException.ThrowIfNullOrWhiteSpace(countSql);

        if (connection is OracleConnection oracleConn && !oracleConn.BindByName)
        {
            oracleConn.BindByName = true;
        }
        string cleanSql = NormalizeSqlForAppending(sql, out bool endsInLineComment);
        string cleanCountSql = NormalizeSqlForAppending(countSql, out _);
        string separator = endsInLineComment ? "\n" : " ";

        long offset = (long)(pagination.Page - 1) * pagination.PageSize;
        var pagedSql = string.Create(CultureInfo.InvariantCulture, $"{cleanSql}{separator}OFFSET {offset} ROWS FETCH NEXT {pagination.PageSize} ROWS ONLY");

        var dataCommand = new CommandDefinition(
            pagedSql,
            param,
            transaction,
            commandTimeout,
            cancellationToken: cancellationToken);
        var items = await connection.QueryAsync<T>(dataCommand).ConfigureAwait(false);

        var countCommand = new CommandDefinition(
            cleanCountSql,
            param,
            transaction,
            commandTimeout,
            cancellationToken: cancellationToken);
        var totalCount = await connection.ExecuteScalarAsync<long>(countCommand).ConfigureAwait(false);

        return PagedList<T>.WithCount(
            items: items.AsList(),
            parameters: pagination,
            totalCount: totalCount);
    }

    /// <summary>
    /// Executes an offset-based paginated query using a single multi-result SQL statement.
    /// </summary>
    /// <typeparam name="T">The item type projected by the first result set.</typeparam>
    /// <param name="connection">The Oracle Database connection on which to execute the query.</param>
    /// <param name="sql">The multi-statement SQL query returning the page items followed by the total row count.</param>
    /// <param name="pagination">The pagination metadata associated with the returned page.</param>
    /// <param name="param">Optional query parameters bound to the command.</param>
    /// <param name="transaction">An optional active transaction within which to execute the command.</param>
    /// <param name="commandTimeout">An optional command timeout in seconds.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests during the asynchronous operation.</param>
    /// <returns>A <see cref="Task{TResult}"/> representing the asynchronous operation. The task result contains the counted paged list.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="connection"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="sql"/> is null, empty, or whitespace.</exception>
    public static async Task<ICountedPagedList<T>> QueryPagedMultipleAsync<T>(
        this IDbConnection connection,
        string sql,
        PaginationParameters pagination,
        object? param = null,
        IDbTransaction? transaction = null,
        int? commandTimeout = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentException.ThrowIfNullOrWhiteSpace(sql);

        if (connection is OracleConnection oracleConn && !oracleConn.BindByName)
        {
            oracleConn.BindByName = true;
        }
        string effectiveSql = connection is OracleConnection
            ? WrapMultiSelectForOraclePlSql(sql)
            : sql;

        var command = new CommandDefinition(
            effectiveSql,
            param,
            transaction,
            commandTimeout,
            cancellationToken: cancellationToken);
        using var multi = await connection.QueryMultipleAsync(command).ConfigureAwait(false);

        var items = await multi.ReadAsync<T>().ConfigureAwait(false);
        var rawCount = await multi.ReadSingleAsync<decimal>().ConfigureAwait(false);
        long totalCount = Convert.ToInt64(rawCount, CultureInfo.InvariantCulture);

        return PagedList<T>.WithCount(items.AsList(), pagination, totalCount);
    }

    /// <summary>
    /// Executes a cursor-based (keyset) paginated query returning a cursor paged list.
    /// </summary>
    /// <typeparam name="T">The item type projected by the query.</typeparam>
    /// <param name="connection">The Oracle Database connection on which to execute the query.</param>
    /// <param name="sql">The base SQL query without a top-level <c>ORDER BY</c> clause.</param>
    /// <param name="cursorColumn">The validated column identifier used for keyset comparison and ordering.</param>
    /// <param name="parameters">The forward or backward cursor pagination parameters.</param>
    /// <param name="cursorSelector">The delegate that extracts the serialized cursor token from each item.</param>
    /// <param name="param">Optional query parameters bound to the command.</param>
    /// <param name="transaction">An optional active transaction within which to execute the command.</param>
    /// <param name="commandTimeout">An optional command timeout in seconds.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests during the asynchronous operation.</param>
    /// <returns>A <see cref="Task{TResult}"/> representing the asynchronous operation. The task result contains the cursor paged list.</returns>
    /// <remarks>
    /// When paginating set queries (<c>UNION</c>, <c>INTERSECT</c>, <c>EXCEPT</c>, <c>MINUS</c>), wrap the union in a CTE or derived subquery
    /// (<c>SELECT * FROM (... UNION ALL ...) AS u</c>) so keyset predicates filter the combined projection uniformly.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="connection"/> or <paramref name="cursorSelector"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="sql"/> is empty, whitespace, or contains a top-level <c>ORDER BY</c> clause; or <paramref name="cursorColumn"/> is empty, whitespace, or not a valid column identifier.</exception>
    public static async Task<ICursorPagedList<T>> QueryCursorPagedAsync<T>(
        this IDbConnection connection,
        string sql,
        string cursorColumn,
        CursorPaginationParameters parameters,
        Func<T, string> cursorSelector,
        object? param = null,
        IDbTransaction? transaction = null,
        int? commandTimeout = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentException.ThrowIfNullOrWhiteSpace(sql);
        ArgumentException.ThrowIfNullOrWhiteSpace(cursorColumn);
        if (!IsValidColumnName(cursorColumn))
        {
            throw new ArgumentException("Invalid cursor column name.", nameof(cursorColumn));
        }

        ArgumentNullException.ThrowIfNull(cursorSelector);

        if (connection is OracleConnection oracleConn && !oracleConn.BindByName)
        {
            oracleConn.BindByName = true;
        }
        string cleanSql = NormalizeSqlForAppending(sql, out bool endsInLineComment);
        AnalyzeTopLevelQueryCore(cleanSql, out _, out _, out bool hasTopLevelOrderBy, out _);
        if (hasTopLevelOrderBy)
        {
            throw new ArgumentException(
                "Base SQL passed to QueryCursorPagedAsync must not contain a top-level ORDER BY clause because keyset pagination manages ORDER BY automatically.",
                nameof(sql));
        }

        var dynamicParams = new DynamicParameters();
        if (param is not null)
        {
            dynamicParams.AddDynamicParams(param);
        }

        int pageSize = parameters.GetPageSize(10);
        bool isBackward = !parameters.First.HasValue && (parameters.Last.HasValue || !string.IsNullOrEmpty(parameters.Before));
        string comparisonOp = isBackward ? "<" : ">";
        string sortDirection = isBackward ? "DESC" : "ASC";
        string? cursorValue = isBackward ? parameters.Before : parameters.After;

        string filterSql = cleanSql;
        if (!string.IsNullOrEmpty(cursorValue))
        {
            dynamicParams.Add("el_cursorValue", cursorValue);
            filterSql = AppendCursorFilter(filterSql, $"{cursorColumn} {comparisonOp} :el_cursorValue");
            endsInLineComment = false;
        }

        string orderSep = endsInLineComment ? "\n" : " ";
        long fetchLimit = (long)pageSize + 1;
        string finalSql = string.Create(CultureInfo.InvariantCulture, $"{filterSql}{orderSep}ORDER BY {cursorColumn} {sortDirection} OFFSET 0 ROWS FETCH NEXT {fetchLimit} ROWS ONLY");

        var command = new CommandDefinition(
            finalSql,
            dynamicParams,
            transaction,
            commandTimeout,
            cancellationToken: cancellationToken);
        var queryResults = (await connection.QueryAsync<T>(command).ConfigureAwait(false)).AsList();

        return BuildCursorPagedList(queryResults, pageSize, isBackward, parameters, cursorSelector);
    }

    /// <summary>
    /// Executes a strongly-typed cursor-based (keyset) paginated query binding the decoded cursor value with its native CLR / <see cref="DbType"/>
    /// to preserve B-Tree index seeks without implicit string conversions.
    /// </summary>
    /// <typeparam name="T">The item type projected by the query.</typeparam>
    /// <typeparam name="TCursor">The native CLR type of the keyset cursor column.</typeparam>
    /// <param name="connection">The Oracle Database connection on which to execute the query.</param>
    /// <param name="sql">The base SQL query without a top-level <c>ORDER BY</c> clause.</param>
    /// <param name="cursorColumn">The validated column identifier used for keyset comparison and ordering.</param>
    /// <param name="parameters">The forward or backward cursor pagination parameters.</param>
    /// <param name="cursorSelector">The delegate that extracts the typed cursor value from each item.</param>
    /// <param name="cursorParser">The delegate that parses a serialized cursor string into <typeparamref name="TCursor"/>.</param>
    /// <param name="cursorFormatter">An optional delegate that formats a <typeparamref name="TCursor"/> value into its string token.</param>
    /// <param name="cursorDbType">An optional explicit <see cref="DbType"/> used when binding the cursor parameter.</param>
    /// <param name="param">Optional query parameters bound to the command.</param>
    /// <param name="transaction">An optional active transaction within which to execute the command.</param>
    /// <param name="commandTimeout">An optional command timeout in seconds.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests during the asynchronous operation.</param>
    /// <returns>A <see cref="Task{TResult}"/> representing the asynchronous operation. The task result contains the cursor paged list.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="connection"/>, <paramref name="cursorSelector"/>, or <paramref name="cursorParser"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="sql"/> is empty, whitespace, or contains a top-level <c>ORDER BY</c> clause; or <paramref name="cursorColumn"/> is empty, whitespace, or not a valid column identifier.</exception>
    public static async Task<ICursorPagedList<T>> QueryCursorPagedAsync<T, TCursor>(
        this IDbConnection connection,
        string sql,
        string cursorColumn,
        CursorPaginationParameters parameters,
        Func<T, TCursor> cursorSelector,
        Func<string, TCursor> cursorParser,
        Func<TCursor, string>? cursorFormatter = null,
        DbType? cursorDbType = null,
        object? param = null,
        IDbTransaction? transaction = null,
        int? commandTimeout = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentException.ThrowIfNullOrWhiteSpace(sql);
        ArgumentException.ThrowIfNullOrWhiteSpace(cursorColumn);
        if (!IsValidColumnName(cursorColumn))
        {
            throw new ArgumentException("Invalid cursor column name.", nameof(cursorColumn));
        }

        ArgumentNullException.ThrowIfNull(cursorSelector);
        ArgumentNullException.ThrowIfNull(cursorParser);

        if (connection is OracleConnection oracleConn && !oracleConn.BindByName)
        {
            oracleConn.BindByName = true;
        }
        string cleanSql = NormalizeSqlForAppending(sql, out bool endsInLineComment);
        AnalyzeTopLevelQueryCore(cleanSql, out _, out _, out bool hasTopLevelOrderBy, out _);
        if (hasTopLevelOrderBy)
        {
            throw new ArgumentException(
                "Base SQL passed to QueryCursorPagedAsync must not contain a top-level ORDER BY clause because keyset pagination manages ORDER BY automatically.",
                nameof(sql));
        }

        var dynamicParams = new DynamicParameters();
        if (param is not null)
        {
            dynamicParams.AddDynamicParams(param);
        }

        int pageSize = parameters.GetPageSize(10);
        bool isBackward = !parameters.First.HasValue && (parameters.Last.HasValue || !string.IsNullOrEmpty(parameters.Before));
        string comparisonOp = isBackward ? "<" : ">";
        string sortDirection = isBackward ? "DESC" : "ASC";
        string? rawCursor = isBackward ? parameters.Before : parameters.After;

        string filterSql = cleanSql;
        if (!string.IsNullOrEmpty(rawCursor))
        {
            TCursor typedCursor = cursorParser(rawCursor);
            dynamicParams.Add("el_cursorValue", typedCursor, cursorDbType);
            filterSql = AppendCursorFilter(filterSql, $"{cursorColumn} {comparisonOp} :el_cursorValue");
            endsInLineComment = false;
        }

        string orderSep = endsInLineComment ? "\n" : " ";
        long fetchLimit = (long)pageSize + 1;
        string finalSql = string.Create(CultureInfo.InvariantCulture, $"{filterSql}{orderSep}ORDER BY {cursorColumn} {sortDirection} OFFSET 0 ROWS FETCH NEXT {fetchLimit} ROWS ONLY");

        var command = new CommandDefinition(
            finalSql,
            dynamicParams,
            transaction,
            commandTimeout,
            cancellationToken: cancellationToken);
        var queryResults = (await connection.QueryAsync<T>(command).ConfigureAwait(false)).AsList();

        Func<T, string> effectiveFormatter = cursorFormatter is not null
            ? item => cursorFormatter(cursorSelector(item))
            : item => Convert.ToString(cursorSelector(item), CultureInfo.InvariantCulture) ?? string.Empty;

        return BuildCursorPagedList(queryResults, pageSize, isBackward, parameters, effectiveFormatter);
    }

    private static CursorPagedList<T> BuildCursorPagedList<T>(
        System.Collections.Generic.List<T> queryResults,
        int pageSize,
        bool isBackward,
        CursorPaginationParameters parameters,
        Func<T, string> cursorSelector)
    {
        bool hasMore = queryResults.Count > pageSize;
        if (hasMore)
        {
            queryResults.RemoveAt(queryResults.Count - 1);
        }

        if (isBackward)
        {
            queryResults.Reverse();
        }

        string? startCursor = queryResults.Count > 0 ? cursorSelector(queryResults[0]) : null;
        string? endCursor = queryResults.Count > 0 ? cursorSelector(queryResults[^1]) : null;

        bool hasNextPage = isBackward ? !string.IsNullOrEmpty(parameters.Before) : hasMore;
        bool hasPreviousPage = isBackward ? hasMore : !string.IsNullOrEmpty(parameters.After);

        return new CursorPagedList<T>(
            queryResults,
            startCursor,
            endCursor,
            hasPreviousPage: hasPreviousPage,
            hasNextPage: hasNextPage);
    }

    internal static bool IsValidColumnName(string columnName)
    {
        if (string.IsNullOrWhiteSpace(columnName) || columnName.Contains('\0', StringComparison.Ordinal))
        {
            return false;
        }

        var parts = columnName.Split('.');
        if (parts.Length is < 1 or > 2)
        {
            return false;
        }

        for (int i = 0; i < parts.Length; i++)
        {
            if (!_segmentRegex.IsMatch(parts[i]))
            {
                return false;
            }
        }

        return true;
    }

    internal static string AppendCursorFilter(string sql, string predicate)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sql);
        ArgumentException.ThrowIfNullOrWhiteSpace(predicate);

        string cleanSql = NormalizeSqlForAppending(sql, out bool endsInLineComment);
        AnalyzeTopLevelQueryCore(cleanSql, out bool hasWhere, out int tailClauseIndex, out _, out _);
        string whereConnector = hasWhere ? "AND" : "WHERE";
        if (tailClauseIndex >= 0)
        {
            string prefix = cleanSql[..tailClauseIndex].TrimEnd();
            string suffix = cleanSql[tailClauseIndex..];
            return $"{prefix} {whereConnector} {predicate} {suffix}";
        }

        string sep = endsInLineComment ? "\n" : " ";
        return $"{cleanSql}{sep}{whereConnector} {predicate}";
    }

    internal static bool HasTopLevelWhereClause(string sql)
    {
        AnalyzeTopLevelQuery(sql, out bool hasWhere, out _);
        return hasWhere;
    }

    private static string NormalizeSqlForAppending(string sql, out bool endsInLineComment)
    {
        AnalyzeTopLevelQueryCore(sql, out _, out _, out _, out var trailer);
        endsInLineComment = trailer.EndsInLineComment;
        if (trailer.TrailingSemicolonIndex >= 0)
        {
            return sql[..trailer.TrailingSemicolonIndex].TrimEnd();
        }

        return sql;
    }

    private static void AnalyzeTopLevelQuery(string sql, out bool hasWhere, out int tailClauseIndex)
        => AnalyzeTopLevelQueryCore(sql, out hasWhere, out tailClauseIndex, out _, out _);

    private readonly record struct SqlTrailerState(int TrailingSemicolonIndex, bool EndsInLineComment);

    private static void AnalyzeTopLevelQueryCore(
        string sql,
        out bool hasWhere,
        out int tailClauseIndex,
        out bool hasOrderBy,
        out SqlTrailerState trailer)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sql);

        hasWhere = false;
        tailClauseIndex = -1;
        hasOrderBy = false;
        int depth = 0;
        int i = 0;
        int length = sql.Length;
        bool inTrailingLineComment = false;
        int lastNonWsSemicolonIndex = -1;

        while (i < length)
        {
            char c = sql[i];

            if (char.IsWhiteSpace(c))
            {
                if (c == '\n')
                {
                    inTrailingLineComment = false;
                }

                i++;
                continue;
            }

            if (c is '\'' or '"')
            {
                inTrailingLineComment = false;
                lastNonWsSemicolonIndex = -1;
                char quote = c;

                i++;
                while (i < length)
                {

                    if (sql[i] == quote)
                    {
                        i++;
                        if (i < length && sql[i] == quote)
                        {
                            i++;
                            continue;
                        }

                        break;
                    }

                    i++;
                }

                continue;
            }

            if (c == '$' && TrySkipDollarQuotedString(sql, ref i, out _))
            {
                inTrailingLineComment = false;
                lastNonWsSemicolonIndex = -1;
                continue;
            }

            if (c == '-' && i + 1 < length && sql[i + 1] == '-')
            {
                i += 2;
                while (i < length && sql[i] != '\n')
                {
                    i++;
                }

                inTrailingLineComment = i == length;
                continue;
            }

            if (c == '/' && i + 1 < length && sql[i + 1] == '*')
            {
                i += 2;
                while (i + 1 < length && !(sql[i] == '*' && sql[i + 1] == '/'))
                {
                    i++;
                }

                i += 2;
                continue;
            }

            if (c == ';')
            {
                inTrailingLineComment = false;
                if (depth == 0)
                {
                    lastNonWsSemicolonIndex = i;
                }

                i++;
                continue;
            }

            inTrailingLineComment = false;
            lastNonWsSemicolonIndex = -1;

            if (c == '(')
            {
                depth++;
                i++;
                continue;
            }

            if (c == ')')
            {
                if (depth > 0)
                {
                    depth--;
                }

                i++;
                continue;
            }

            // Oracle q'[...]' alternative quoting literal support
            if ((c is 'q' or 'Q') && i + 2 < length && sql[i + 1] == '\'' &&
                (i == 0 || !(char.IsLetterOrDigit(sql[i - 1]) || sql[i - 1] is '_' or '$' or '#')))
            {
                char openDelim = sql[i + 2];
                char closeDelim = openDelim switch
                {
                    '[' => ']',
                    '{' => '}',
                    '<' => '>',
                    '(' => ')',
                    _ => openDelim
                };
                i += 3;
                while (i + 1 < length && !(sql[i] == closeDelim && sql[i + 1] == '\''))
                {
                    i++;
                }

                i = Math.Min(length, i + 2);
                continue;
            }

            if (char.IsLetter(c) || c == '_')
            {
                int wordStart = i;
                bool prevIsQualifier = wordStart > 0 && sql[wordStart - 1] is '.' or '@' or ':' or '$' or '#';
                i++;
                while (i < length && (char.IsLetterOrDigit(sql[i]) || sql[i] is '_' or '$' or '#'))
                {
                    i++;
                }

                if (depth == 0 && !prevIsQualifier)
                {
                    ReadOnlySpan<char> word = sql.AsSpan(wordStart, i - wordStart);
                    if (word.Equals("WHERE", StringComparison.OrdinalIgnoreCase))
                    {
                        hasWhere = true;
                    }
                    else if (word.Equals("UNION", StringComparison.OrdinalIgnoreCase) ||
                             word.Equals("INTERSECT", StringComparison.OrdinalIgnoreCase) ||
                             word.Equals("EXCEPT", StringComparison.OrdinalIgnoreCase) ||
                             word.Equals("MINUS", StringComparison.OrdinalIgnoreCase))
                    {
                        hasWhere = false;
                        tailClauseIndex = -1;
                        hasOrderBy = false;
                    }
                    else if (word.Equals("HAVING", StringComparison.OrdinalIgnoreCase) ||
                             word.Equals("WINDOW", StringComparison.OrdinalIgnoreCase))
                    {
                        if (tailClauseIndex < 0)
                        {
                            tailClauseIndex = wordStart;
                        }
                    }
                    else if (word.Equals("GROUP", StringComparison.OrdinalIgnoreCase))
                    {
                        if (NextWordEquals(sql, i, "BY") && tailClauseIndex < 0)
                        {
                            tailClauseIndex = wordStart;
                        }
                    }
                    else if (word.Equals("ORDER", StringComparison.OrdinalIgnoreCase))
                    {
                        if (NextWordEquals(sql, i, "BY"))
                        {
                            hasOrderBy = true;
                            if (tailClauseIndex < 0)
                            {
                                tailClauseIndex = wordStart;
                            }
                        }
                    }
                    else if (word.Equals("FOR", StringComparison.OrdinalIgnoreCase))
                    {
                        if ((NextWordEquals(sql, i, "UPDATE") ||
                             NextWordEquals(sql, i, "SHARE") ||
                             NextWordEquals(sql, i, "NO") ||
                             NextWordEquals(sql, i, "KEY")) &&
                            tailClauseIndex < 0)
                        {
                            tailClauseIndex = wordStart;
                        }
                    }
                }

                continue;
            }

            i++;
        }

        trailer = new SqlTrailerState(lastNonWsSemicolonIndex, inTrailingLineComment);
    }

    private static bool NextWordEquals(string sql, int afterFirstWord, string expected)
    {
        int length = sql.Length;
        int next = afterFirstWord;
        while (next < length && char.IsWhiteSpace(sql[next]))
        {
            next++;
        }

        int expLen = expected.Length;
        return next + expLen <= length &&
               sql.AsSpan(next, expLen).Equals(expected, StringComparison.OrdinalIgnoreCase) &&
               (next + expLen == length || !(char.IsLetterOrDigit(sql[next + expLen]) || sql[next + expLen] is '_' or '$' or '#'));
    }

    internal static bool TrySkipDollarQuotedString(string sql, ref int index, out bool isTerminated)
    {
        isTerminated = false;
        int length = sql.Length;
        int tagStart = index + 1;
        if (tagStart >= length)
        {
            return false;
        }

        int tagEnd = tagStart;
        if (sql[tagStart] != '$')
        {
            if (!(char.IsLetter(sql[tagStart]) || sql[tagStart] == '_'))
            {
                return false;
            }

            tagEnd++;
            while (tagEnd < length && (char.IsLetterOrDigit(sql[tagEnd]) || sql[tagEnd] == '_'))
            {
                tagEnd++;
            }

            if (tagEnd >= length || sql[tagEnd] != '$')
            {
                return false;
            }
        }

        ReadOnlySpan<char> delimiter = sql.AsSpan(index, tagEnd - index + 1);
        int searchStart = tagEnd + 1;
        int closeOffset = sql.AsSpan(searchStart).IndexOf(delimiter, StringComparison.Ordinal);
        if (closeOffset >= 0)
        {
            isTerminated = true;
            index = searchStart + closeOffset + delimiter.Length;
        }
        else
        {
            index = length;
        }

        return true;
    }

    internal static string WrapMultiSelectForOraclePlSql(string sql)
    {
        var trimmed = sql.Trim();
        if (trimmed.StartsWith("BEGIN", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("DECLARE", StringComparison.OrdinalIgnoreCase))
        {
            return sql;
        }

        // Split top-level ';' outside quotes and comments into 2 SELECT statements
        var statements = new System.Collections.Generic.List<string>(2);
        int start = 0;
        int i = 0;
        while (i < trimmed.Length)
        {
            char c = trimmed[i];
            if (c is '\'' or '"')
            {
                char q = c;
                i++;
                while (i < trimmed.Length)
                {
                    if (trimmed[i] == q)
                    {
                        i++;
                        if (i < trimmed.Length && trimmed[i] == q)
                        {
                            i++;
                            continue;
                        }

                        break;
                    }

                    i++;
                }

                continue;
            }

            if (c == '-' && i + 1 < trimmed.Length && trimmed[i + 1] == '-')
            {
                i += 2;
                while (i < trimmed.Length && trimmed[i] != '\n')
                {
                    i++;
                }

                continue;
            }

            if (c == '/' && i + 1 < trimmed.Length && trimmed[i + 1] == '*')
            {
                i += 2;
                while (i + 1 < trimmed.Length && !(trimmed[i] == '*' && trimmed[i + 1] == '/'))
                {
                    i++;
                }

                i += 2;
                continue;
            }

            if (c == ';')
            {
                var stmt = trimmed[start..i].Trim();
                if (stmt.Length > 0)
                {
                    statements.Add(stmt);
                }

                start = i + 1;
            }

            i++;
        }

        if (start < trimmed.Length)
        {
            var tailStmt = trimmed[start..].Trim();
            if (tailStmt.Length > 0)
            {
                statements.Add(tailStmt);
            }
        }

        if (statements.Count == 2)
        {
            return $"DECLARE el_rc1 SYS_REFCURSOR; el_rc2 SYS_REFCURSOR; BEGIN OPEN el_rc1 FOR {statements[0]}; DBMS_SQL.RETURN_RESULT(el_rc1); OPEN el_rc2 FOR {statements[1]}; DBMS_SQL.RETURN_RESULT(el_rc2); END;";
        }

        return trimmed.TrimEnd(';');
    }
}
