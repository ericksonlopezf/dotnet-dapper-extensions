// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Data;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using AwesomeAssertions;
using Dapper;
using EricksonLopez.DapperExtensions.Analyzers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Xunit;

namespace EricksonLopez.DapperExtensions.SourceGenerators.UnitTests;

public sealed class NoDynamicDapperAnalyzerTests
{
    private static readonly MetadataReference[] _references = BuildReferences();

    [Fact]
    public async Task QueryAsyncDynamic_AndUntypedQuery_ReportDiagnosticEL_DAP001()
    {
        const string code = """
            using System.Data;
            using System.Threading.Tasks;
            using Dapper;

            public sealed class BadRepository
            {
                public async Task RunAsync(IDbConnection conn)
                {
                    var rows1 = await conn.QueryAsync<dynamic>("SELECT 1");
                    var rows2 = conn.Query("SELECT 1");
                    var row3 = await conn.QuerySingleOrDefaultAsync<dynamic>("SELECT 1");
                }
            }
            """;

        var diagnostics = await GetAnalyzerDiagnosticsAsync(code);

        diagnostics.Should().HaveCount(3);
        diagnostics.Should().OnlyContain(d => d.Id == NoDynamicDapperAnalyzer.DiagnosticId && d.Severity == DiagnosticSeverity.Error);
    }

    [Fact]
    public async Task Analyze_StronglyTypedQueryAsync_ProducesZeroDiagnostics()
    {
        const string code = """
            using System;
            using System.Data;
            using System.Threading.Tasks;
            using Dapper;

            public sealed record OrderRow(Guid Id, decimal Total);

            public sealed class CleanRepository
            {
                public async Task RunAsync(IDbConnection conn)
                {
                    var rows = await conn.QueryAsync<OrderRow>("SELECT id AS Id, total AS Total FROM orders");
                    var single = await conn.QueryFirstOrDefaultAsync<OrderRow>("SELECT id AS Id, total AS Total FROM orders LIMIT 1");
                }
            }
            """;

        var diagnostics = await GetAnalyzerDiagnosticsAsync(code);

        diagnostics.Should().BeEmpty();
    }

    [Fact]
    public async Task GridReader_ExecuteScalar_DynamicArray_AndDapperExtensionsWrappers_ReportDiagnosticEL_DAP001()
    {
        const string code = """
            using System.Data;
            using System.Threading.Tasks;
            using Dapper;
            using EricksonLopez.DapperExtensions.Streaming;

            public sealed class BypassRepository
            {
                public async Task RunAsync(IDbConnection conn)
                {
                    using var grid = await conn.QueryMultipleAsync("SELECT 1; SELECT 2;");
                    var g1 = await grid.ReadAsync();
                    var g2 = await grid.ReadSingleAsync<dynamic>();
                    var s1 = await conn.ExecuteScalarAsync<dynamic>("SELECT 1");
                    var a1 = await conn.QueryAsync<dynamic[]>("SELECT 1");
                    await foreach (var item in conn.StreamAsync<dynamic>("SELECT 1"))
                    {
                    }
                }
            }
            """;

        var diagnostics = await GetAnalyzerDiagnosticsAsync(code);

        diagnostics.Should().HaveCount(5);
        diagnostics.Should().OnlyContain(d => d.Id == NoDynamicDapperAnalyzer.DiagnosticId && d.Severity == DiagnosticSeverity.Error);
        diagnostics[0].GetMessage().Should().Contain("ReadAsync");
        diagnostics[1].GetMessage().Should().Contain("ReadSingleAsync<dynamic>");
    }

    [Fact]
    public void DescriptorMetadata_AndInitializeGuards_AreConfiguredCorrectly()
    {
        var analyzer = new NoDynamicDapperAnalyzer();
        var descriptor = analyzer.SupportedDiagnostics.Should().ContainSingle().Subject;

        descriptor.Id.Should().Be("EL_DAP001");
        descriptor.Title.ToString().Should().Be("Dynamic Dapper queries are prohibited");
        descriptor.Category.Should().Be("TypeSafety");
        descriptor.DefaultSeverity.Should().Be(DiagnosticSeverity.Error);
        descriptor.IsEnabledByDefault.Should().BeTrue();
        descriptor.Description.ToString().Should().Contain("Native AOT");
        descriptor.HelpLinkUri.Should().Be("https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/analyzers.md#el_dap001");

        var nullInit = () => analyzer.Initialize(null!);
        nullInit.Should().Throw<ArgumentNullException>();

        var spyContext = new SpyAnalysisContext();
        analyzer.Initialize(spyContext);
        spyContext.ConcurrentExecutionEnabled.Should().BeTrue();
        spyContext.GeneratedCodeFlags.Should().Be(GeneratedCodeAnalysisFlags.None);
    }

    [Theory]
    [InlineData("conn.Query(\"SELECT 1\")", "Query")]
    [InlineData("await conn.QueryAsync(\"SELECT 1\")", "QueryAsync")]
    [InlineData("conn.QueryFirst(\"SELECT 1\")", "QueryFirst")]
    [InlineData("await conn.QueryFirstAsync(\"SELECT 1\")", "QueryFirstAsync")]
    [InlineData("conn.QueryFirstOrDefault(\"SELECT 1\")", "QueryFirstOrDefault")]
    [InlineData("await conn.QueryFirstOrDefaultAsync(\"SELECT 1\")", "QueryFirstOrDefaultAsync")]
    [InlineData("conn.QuerySingle(\"SELECT 1\")", "QuerySingle")]
    [InlineData("await conn.QuerySingleAsync(\"SELECT 1\")", "QuerySingleAsync")]
    [InlineData("conn.QuerySingleOrDefault(\"SELECT 1\")", "QuerySingleOrDefault")]
    [InlineData("await conn.QuerySingleOrDefaultAsync(\"SELECT 1\")", "QuerySingleOrDefaultAsync")]
    [InlineData("conn.QueryUnbufferedAsync(\"SELECT 1\")", "QueryUnbufferedAsync")]
    [InlineData("conn.ExecuteScalar<dynamic>(\"SELECT 1\")", "ExecuteScalar<dynamic>")]
    [InlineData("await conn.ExecuteScalarAsync<dynamic>(\"SELECT 1\")", "ExecuteScalarAsync<dynamic>")]
    public async Task AllSqlMapperDynamicMethods_ReportExactDiagnosticMessage(string callExpr, string expectedToken)
    {
        var code = $$"""
            using System.Data;
            using System.Data.Common;
            using System.Threading.Tasks;
            using Dapper;

            public sealed class MapperMatrix
            {
                public async Task RunAsync(DbConnection conn)
                {
                    await Task.Yield();
                    _ = {{callExpr}};
                }
            }
            """;

        var diagnostics = await GetAnalyzerDiagnosticsAsync(code);
        var diag = diagnostics.Should().ContainSingle().Subject;
        diag.GetMessage().Should().Contain($"'{expectedToken}'");
    }

    [Theory]
    [InlineData("grid.Read()", "Read")]
    [InlineData("await grid.ReadAsync()", "ReadAsync")]
    [InlineData("grid.ReadFirst()", "ReadFirst")]
    [InlineData("await grid.ReadFirstAsync()", "ReadFirstAsync")]
    [InlineData("grid.ReadFirstOrDefault()", "ReadFirstOrDefault")]
    [InlineData("await grid.ReadFirstOrDefaultAsync()", "ReadFirstOrDefaultAsync")]
    [InlineData("grid.ReadSingle()", "ReadSingle")]
    [InlineData("await grid.ReadSingleAsync()", "ReadSingleAsync")]
    [InlineData("grid.ReadSingleOrDefault()", "ReadSingleOrDefault")]
    [InlineData("await grid.ReadSingleOrDefaultAsync()", "ReadSingleOrDefaultAsync")]
    [InlineData("grid.ReadUnbufferedAsync()", "ReadUnbufferedAsync")]
    public async Task AllGridReaderUntypedMethods_ReportExactDiagnosticMessage(string callExpr, string expectedToken)
    {
        var code = $$"""
            using System.Data;
            using System.Threading.Tasks;
            using Dapper;

            public sealed class GridMatrix
            {
                public async Task RunAsync(SqlMapper.GridReader grid)
                {
                    await Task.Yield();
                    _ = {{callExpr}};
                }
            }
            """;

        var diagnostics = await GetAnalyzerDiagnosticsAsync(code);
        var diag = diagnostics.Should().ContainSingle().Subject;
        diag.GetMessage().Should().Contain($"'{expectedToken}'");
    }

    [Fact]
    public async Task GeneratedCode_NonDapperNamespaces_DelegateInvocations_AndMultiTypeArgBoundaries_BehaveDeterministically()
    {
        // 1. Auto-generated files must be ignored (GeneratedCodeAnalysisFlags.None)
        const string generatedCode = """
            // <auto-generated />
            using System.Data;
            using Dapper;
            public static class AutoGen
            {
                public static object Run(IDbConnection c) => c.Query("SELECT 1");
            }
            """;
        (await GetAnalyzerDiagnosticsAsync(generatedCode)).Should().BeEmpty();

        // 2. Non-Dapper lookalikes, global namespace methods, delegate invocations, and non-dynamic Dapper calls must produce 0 diagnostics
        const string lookalikeCode = """
            using System;
            using System.Collections.Generic;
            using System.Data;
            using System.Threading.Tasks;

            public static class GlobalHelper
            {
                public static dynamic Query() => 1;
            }

            namespace Dapper
            {
                public static class NotSqlMapper
                {
                    public static dynamic Query(this IDbConnection c, string s) => 1;
                    public sealed class GridReader
                    {
                        public dynamic Read() => 1;
                    }
                }
            }

            namespace FakeNamespace
            {
                public static class SqlMapper
                {
                    public static dynamic Query(System.Data.IDbConnection c, string s) => 1;
                    public sealed class GridReader
                    {
                        public dynamic Read() => 1;
                    }
                }
            }

            namespace EricksonLopez.DapperExtensionsFake
            {
                public static class FakeExt
                {
                    public static T Run<T>() => default!;
                }
            }

            public sealed class BoundaryCaller
            {
                public async Task Execute(IDbConnection conn, Dapper.SqlMapper.GridReader realGrid)
                {
                    _ = ((Func<int>)(() => 42))();
                    _ = GlobalHelper.Query();
                    _ = Dapper.NotSqlMapper.Query(conn, "SELECT 1");
                    _ = new Dapper.NotSqlMapper.GridReader().Read();
                    _ = FakeNamespace.SqlMapper.Query(conn, "SELECT 1");
                    _ = new FakeNamespace.SqlMapper.GridReader().Read();
                    _ = EricksonLopez.DapperExtensionsFake.FakeExt.Run<dynamic>();
                    _ = await Dapper.SqlMapper.ExecuteAsync(conn, "DELETE FROM t");
                    _ = conn.ExecuteScalar<int>("SELECT 1");
                    _ = realGrid.Read<int>();
                    _ = await Dapper.SqlMapper.QueryAsync<KeyValuePair<string, int>>(conn, "SELECT 1");
                    _ = realGrid.IsConsumed;
                }
            }
            """;
        (await GetAnalyzerDiagnosticsAsync(lookalikeCode)).Should().BeEmpty();

        // 3. Multi-type-argument calls (dynamic in 2nd slot, nested Dictionary<string, dynamic>, and multiple dynamic slots reporting exactly 1 diagnostic per invocation)
        const string multiGenericCode = """
            using System.Collections.Generic;
            using System.Data;
            using System.Threading.Tasks;
            using Dapper;
            using EricksonLopez.DapperExtensions;

            namespace EricksonLopez.DapperExtensions
            {
                public static class RootWrapper
                {
                    public static T MapPair<TFirst, T>(TFirst a) => default!;
                    public static dynamic NonGenericDynamic() => 1;
                }
            }

            public sealed class MultiGenericCaller
            {
                public async Task Execute(IDbConnection conn)
                {
                    _ = await conn.QueryAsync<int, dynamic, int>("SELECT 1", (a, b) => a);
                    _ = await conn.QueryAsync<dynamic, dynamic, int>("SELECT 1", (a, b) => 1);
                    _ = await conn.QueryAsync<KeyValuePair<string, dynamic>>("SELECT 1");
                    _ = RootWrapper.MapPair<int, dynamic>(1);
                    _ = RootWrapper.NonGenericDynamic();
                }
            }
            """;
        var multiDiags = await GetAnalyzerDiagnosticsAsync(multiGenericCode);
        multiDiags.Should().HaveCount(4);
    }

    private sealed class SpyAnalysisContext : AnalysisContext
    {
        public bool ConcurrentExecutionEnabled { get; private set; }
        public GeneratedCodeAnalysisFlags? GeneratedCodeFlags { get; private set; }

        public override void EnableConcurrentExecution() => ConcurrentExecutionEnabled = true;
        public override void ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags analysisMode) => GeneratedCodeFlags = analysisMode;
        public override void RegisterCompilationStartAction(Action<CompilationStartAnalysisContext> action) { }
        public override void RegisterCompilationAction(Action<CompilationAnalysisContext> action) { }
        public override void RegisterSemanticModelAction(Action<SemanticModelAnalysisContext> action) { }
        public override void RegisterSymbolAction(Action<SymbolAnalysisContext> action, ImmutableArray<SymbolKind> symbolKinds) { }
        public override void RegisterSymbolStartAction(Action<SymbolStartAnalysisContext> action, SymbolKind symbolKind) { }
        public override void RegisterCodeBlockStartAction<TLanguageKindEnum>(Action<CodeBlockStartAnalysisContext<TLanguageKindEnum>> action) { }
        public override void RegisterCodeBlockAction(Action<CodeBlockAnalysisContext> action) { }
        public override void RegisterSyntaxTreeAction(Action<SyntaxTreeAnalysisContext> action) { }
        public override void RegisterSyntaxNodeAction<TLanguageKindEnum>(Action<SyntaxNodeAnalysisContext> action, ImmutableArray<TLanguageKindEnum> syntaxKinds) { }
        public override void RegisterOperationAction(Action<OperationAnalysisContext> action, ImmutableArray<OperationKind> operationKinds) { }
        public override void RegisterOperationBlockStartAction(Action<OperationBlockStartAnalysisContext> action) { }
        public override void RegisterOperationBlockAction(Action<OperationBlockAnalysisContext> action) { }
    }

    private static async Task<ImmutableArray<Diagnostic>> GetAnalyzerDiagnosticsAsync(string source)
    {
        var syntaxTree = CSharpSyntaxTree.ParseText(source);
        var compilation = CSharpCompilation.Create(
            "AnalyzerTestAssembly",
            [syntaxTree],
            _references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        var withAnalyzers = compilation.WithAnalyzers([new NoDynamicDapperAnalyzer()]);
        var all = await withAnalyzers.GetAnalyzerDiagnosticsAsync();
        return all.Where(d => d.Id == NoDynamicDapperAnalyzer.DiagnosticId).ToImmutableArray();
    }

    private static MetadataReference[] BuildReferences()
    {
        var assemblies = new HashSet<Assembly>
        {
            typeof(object).Assembly,
            typeof(IDbConnection).Assembly,
            typeof(SqlMapper).Assembly,
            typeof(EricksonLopez.DapperExtensions.SqlEntityAttribute).Assembly,
            typeof(Enumerable).Assembly,
            typeof(Task).Assembly,
            Assembly.Load("System.Runtime"),
            Assembly.Load("System.Data.Common"),
            Assembly.Load("Microsoft.CSharp")
        };

        return assemblies
            .Where(a => !a.IsDynamic && !string.IsNullOrEmpty(a.Location))
            .Select(a => (MetadataReference)MetadataReference.CreateFromFile(a.Location))
            .ToArray();
    }
}
