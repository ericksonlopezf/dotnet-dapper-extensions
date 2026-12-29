// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace EricksonLopez.DapperExtensions.Analyzers;

/// <summary>
/// Roslyn diagnostic analyzer (<c>EL_DAP001</c>) banning <c>dynamic</c> Dapper materialization
/// across <c>Dapper.SqlMapper</c>, <c>SqlMapper.GridReader</c>, and <c>EricksonLopez.DapperExtensions</c>
/// query, streaming, pagination, resilience, and telemetry execution methods.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class NoDynamicDapperAnalyzer : DiagnosticAnalyzer
{
    /// <summary>
    /// Diagnostic identifier emitted when a Dapper query materializes <c>dynamic</c> rows.
    /// </summary>
    public const string DiagnosticId = "EL_DAP001";

    private static readonly HashSet<string> _dapperSqlMapperMethodNames = new(StringComparer.Ordinal)
    {
        "Query",
        "QueryAsync",
        "QueryFirst",
        "QueryFirstAsync",
        "QueryFirstOrDefault",
        "QueryFirstOrDefaultAsync",
        "QuerySingle",
        "QuerySingleAsync",
        "QuerySingleOrDefault",
        "QuerySingleOrDefaultAsync",
        "QueryUnbufferedAsync",
        "ExecuteScalar",
        "ExecuteScalarAsync"
    };

    private static readonly HashSet<string> _dapperGridReaderMethodNames = new(StringComparer.Ordinal)
    {
        "Read",
        "ReadAsync",
        "ReadFirst",
        "ReadFirstAsync",
        "ReadFirstOrDefault",
        "ReadFirstOrDefaultAsync",
        "ReadSingle",
        "ReadSingleAsync",
        "ReadSingleOrDefault",
        "ReadSingleOrDefaultAsync",
        "ReadUnbufferedAsync"
    };

    private static readonly DiagnosticDescriptor _rule = new(
        id: DiagnosticId,
        title: "Dynamic Dapper queries are prohibited",
        messageFormat: "Dapper call '{0}' materializes 'dynamic', breaking compile-time type safety and Native AOT trimming; use an explicit strongly-typed projection record or class instead",
        category: "TypeSafety",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "Materializing Dapper result sets as 'dynamic' relies on DLR runtime binding, incurs heap allocations, and is incompatible with Native AOT.",
        helpLinkUri: "https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/analyzers.md#el_dap001");

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [_rule];

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        if (context is null)
        {
            throw new ArgumentNullException(nameof(context));
        }

        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxNodeAction(AnalyzeInvocation, SyntaxKind.InvocationExpression);
    }

    private static void AnalyzeInvocation(SyntaxNodeAnalysisContext context)
    {
        var invocation = (InvocationExpressionSyntax)context.Node;
        var methodName = ExtractInvokedMethodName(invocation.Expression);
        if (methodName is null)
        {
            return;
        }

        if (context.SemanticModel.GetSymbolInfo(invocation, context.CancellationToken).Symbol is not IMethodSymbol methodSymbol)
        {
            return;
        }

        var containingType = (methodSymbol.ReducedFrom ?? methodSymbol).ContainingType;
        var namespaceName = containingType.ContainingNamespace.ToDisplayString();

        bool isDapperSqlMapper = string.Equals(containingType.Name, "SqlMapper", StringComparison.Ordinal) &&
                                 string.Equals(namespaceName, "Dapper", StringComparison.Ordinal) &&
                                 _dapperSqlMapperMethodNames.Contains(methodName);

        bool isDapperGridReader = string.Equals(containingType.Name, "GridReader", StringComparison.Ordinal) &&
                                  string.Equals(containingType.ContainingType?.Name, "SqlMapper", StringComparison.Ordinal) &&
                                  string.Equals(namespaceName, "Dapper", StringComparison.Ordinal) &&
                                  _dapperGridReaderMethodNames.Contains(methodName);

        bool isDapperExtensionsWrapper = (string.Equals(namespaceName, "EricksonLopez.DapperExtensions", StringComparison.Ordinal) ||
                                          namespaceName.StartsWith("EricksonLopez.DapperExtensions.", StringComparison.Ordinal));

        if (!isDapperSqlMapper && !isDapperGridReader && !isDapperExtensionsWrapper)
        {
            return;
        }

        // Case 1: Explicit generic call where any type argument contains 'dynamic' (e.g. QueryAsync<dynamic>(...), StreamAsync<dynamic>(...))
        var typeArgs = methodSymbol.TypeArguments;
        for (var i = 0; i < typeArgs.Length; i++)
        {
            if (ContainsDynamicType(typeArgs[i]))
            {
                context.ReportDiagnostic(Diagnostic.Create(_rule, invocation.GetLocation(), $"{methodName}<dynamic>"));
                return;
            }
        }

        // Case 2: Non-generic untyped Dapper / GridReader overload returning dynamic / IEnumerable<dynamic> / Task<IEnumerable<dynamic>>
        if ((isDapperSqlMapper || isDapperGridReader) && typeArgs.Length == 0 && ContainsDynamicType(methodSymbol.ReturnType))
        {
            context.ReportDiagnostic(Diagnostic.Create(_rule, invocation.GetLocation(), methodName));
        }
    }

    private static bool ContainsDynamicType(ITypeSymbol typeSymbol)
    {
        if (typeSymbol.TypeKind == TypeKind.Dynamic)
        {
            return true;
        }

        if (typeSymbol is IArrayTypeSymbol arrayType)
        {
            return ContainsDynamicType(arrayType.ElementType);
        }

        if (typeSymbol is INamedTypeSymbol namedType)
        {
            for (var i = 0; i < namedType.TypeArguments.Length; i++)
            {
                if (ContainsDynamicType(namedType.TypeArguments[i]))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static string? ExtractInvokedMethodName(ExpressionSyntax expression) =>
        expression switch
        {
            MemberAccessExpressionSyntax memberAccess => memberAccess.Name.Identifier.ValueText,
            IdentifierNameSyntax id => id.Identifier.ValueText,
            GenericNameSyntax generic => generic.Identifier.ValueText,
            MemberBindingExpressionSyntax binding => binding.Name.Identifier.ValueText,
            _ => null
        };
}
