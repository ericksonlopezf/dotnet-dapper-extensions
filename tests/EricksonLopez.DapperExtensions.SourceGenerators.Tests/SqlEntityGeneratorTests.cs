// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Data;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using AwesomeAssertions;
using EricksonLopez.DapperExtensions.SourceGenerators;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace EricksonLopez.DapperExtensions.SourceGenerators.UnitTests;

public sealed class SqlEntityGeneratorTests
{
    private static readonly string[] _expectedDocLines =
    [
        "    /// <summary>",
        "    /// Returns a zero-reflection source-generated factory delegate for Native AOT multi-mapping.",
        "    /// </summary>",
        "    /// <returns>A delegate that reads and populates a <see cref=\"DocEntity\"/> instance from an <see cref=\"IDataReader\"/> row.</returns>",
        "    public static Func<IDataReader, object> GetMultiMapReaderFactory()",
        "    {",
        "        return static reader => ReadFromDataReader(reader);",
        "    }",
        "",
        "    /// <summary>",
        "    /// Reads and populates a new instance of <see cref=\"DocEntity\"/> from an open <see cref=\"IDataReader\"/>.",
        "    /// </summary>"
    ];

    private static readonly MetadataReference[] _baseReferences = GetMetadataReferences().ToArray();

    private static IEnumerable<MetadataReference> GetMetadataReferences()
    {
        var assemblies = new HashSet<Assembly>
        {
            typeof(object).Assembly,
            typeof(Attribute).Assembly,
            typeof(IDataReader).Assembly,
            typeof(DataTable).Assembly,
            typeof(EricksonLopez.DapperExtensions.SqlEntityAttribute).Assembly,
            typeof(Enumerable).Assembly,
            typeof(Console).Assembly,
            Assembly.Load("System.Runtime"),
            Assembly.Load("System.Data.Common")
        };

        foreach (var assembly in assemblies)
        {
            if (!assembly.IsDynamic && !string.IsNullOrEmpty(assembly.Location))
            {
                yield return MetadataReference.CreateFromFile(assembly.Location);
            }
        }
    }

    private static (ImmutableArray<Diagnostic> Diagnostics, ImmutableArray<GeneratedSourceResult> GeneratedSources, Compilation OutputCompilation) RunGenerator(
        string sourceCode,
        CancellationToken cancellationToken = default)
    {
        var syntaxTree = CSharpSyntaxTree.ParseText(sourceCode, cancellationToken: cancellationToken);
        var compilation = CSharpCompilation.Create(
            assemblyName: "TestAssembly_" + Guid.NewGuid().ToString("N"),
            syntaxTrees: new[] { syntaxTree },
            references: _baseReferences,
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        var generator = new SqlEntityGenerator();
        var driver = CSharpGeneratorDriver.Create(generator)
            .RunGeneratorsAndUpdateCompilation(compilation, out var outputCompilation, out var diagnostics, cancellationToken);

        var runResult = driver.GetRunResult();
        var generatedSources = runResult.Results.SelectMany(r => r.GeneratedSources).ToImmutableArray();

        return (diagnostics, generatedSources, outputCompilation);
    }

    [Fact]
    public void Generator_WithNoTypes_GeneratesNoSources()
    {
        var source = @"
// empty file
";
        var (_, generatedSources, _) = RunGenerator(source);
        generatedSources.Should().BeEmpty();
    }

    [Fact]
    public void Generator_WithTypeWithoutAttributes_GeneratesNoSources()
    {
        var source = @"
namespace TestNamespace;

public class RegularUser
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
}
";
        var (_, generatedSources, _) = RunGenerator(source);
        generatedSources.Should().BeEmpty();
    }

    [Fact]
    public void Generator_WithNonTypeDeclarationsWithAttributes_GeneratesNoSources()
    {
        var source = @"
using System;

namespace TestNamespace;

[Flags]
public enum UserStatus
{
    None = 0,
    Active = 1
}

public class MyService
{
    [Obsolete]
    public void OldMethod() {}
}
";
        var (_, generatedSources, _) = RunGenerator(source);
        generatedSources.Should().BeEmpty();
    }

    [Fact]
    public void Generator_WithTypeWithUnrelatedAttribute_GeneratesNoSources()
    {
        var source = @"
using System;

namespace TestNamespace;

[Serializable]
[Obsolete(""Use other class"")]
public class NonSqlEntity
{
    public int Id { get; set; }
}
";
        var (_, generatedSources, _) = RunGenerator(source);
        generatedSources.Should().BeEmpty();
    }

    [Fact]
    public void Generator_WithSqlEntityClass_GeneratesPartialClassWithMappers()
    {
        var source = @"
using EricksonLopez.DapperExtensions;

namespace TestApp.Domain;

[SqlEntity]
public partial class User
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Email { get; set; }
}
";
        var (diagnostics, generatedSources, outputCompilation) = RunGenerator(source);

        diagnostics.Should().BeEmpty();
        generatedSources.Should().HaveCount(1);

        var generated = generatedSources[0];
        generated.HintName.Should().Be("TestApp_Domain_User_SqlEntityMapper.g.cs");

        var code = generated.SourceText.ToString();
        code.Should().Contain("// <auto-generated/>");
        code.Should().Contain("#nullable enable");
        code.Should().Contain("using System;");
        code.Should().Contain("using System.Data;");
        code.Should().Contain("using EricksonLopez.DapperExtensions.MultiMap;");
        code.Should().Contain("namespace TestApp.Domain;");
        code.Should().Contain("partial class User");
        code.Should().Contain("Returns a zero-reflection source-generated factory delegate for Native AOT multi-mapping.");
        code.Should().Contain("public static Func<IDataReader, object> GetMultiMapReaderFactory()");
        code.Should().Contain("return static reader => ReadFromDataReader(reader);");
        code.Should().Contain("Reads and populates a new instance of <see cref=\"User\"/> from an open <see cref=\"IDataReader\"/>.");
        code.Should().Contain("public static User ReadFromDataReader(IDataReader reader)");
        code.Should().Contain("ArgumentNullException.ThrowIfNull(reader);");
        code.Should().Contain("var instance = new User();");
        code.Should().Contain("TryGetOrdinal(reader, \"Id\")");
        code.Should().Contain("TryGetOrdinal(reader, \"Name\")");
        code.Should().Contain("TryGetOrdinal(reader, \"Email\")");
        code.Should().Contain("!reader.IsDBNull(ordinal)");
        code.Should().Contain("instance.Id = rawValue is int directVal ? directVal : (int)global::System.Convert.ChangeType(rawValue, typeof(int), global::System.Globalization.CultureInfo.InvariantCulture);");
        code.Should().Contain("instance.Name = rawValue is string directVal ? directVal : (string)global::System.Convert.ChangeType(rawValue, typeof(string), global::System.Globalization.CultureInfo.InvariantCulture);");
        code.Should().Contain("instance.Email = rawValue is string directVal ? directVal : (string?)global::System.Convert.ChangeType(rawValue, typeof(string), global::System.Globalization.CultureInfo.InvariantCulture);");
        code.Should().Contain("return instance;");

        // Verify that the output compilation produces valid IL without errors
        using var ms = new MemoryStream();
        var emitResult = outputCompilation.Emit(ms);
        emitResult.Success.Should().BeTrue();
    }

    [Fact]
    public void Generator_WithSqlEntityAttributeLongName_GeneratesMapper()
    {
        var source = @"
using EricksonLopez.DapperExtensions;

namespace TestApp.Domain;

[SqlEntityAttribute(TableName = ""customers"")]
public partial class Customer
{
    public int Id { get; set; }
    public decimal Balance { get; set; }
}
";
        var (_, generatedSources, outputCompilation) = RunGenerator(source);

        generatedSources.Should().HaveCount(1);
        generatedSources[0].HintName.Should().Be("TestApp_Domain_Customer_SqlEntityMapper.g.cs");

        var code = generatedSources[0].SourceText.ToString();
        code.Should().Contain("partial class Customer");
        code.Should().Contain("decimal.Parse(strVal, global::System.Globalization.NumberStyles.Any, global::System.Globalization.CultureInfo.InvariantCulture)");

        using var ms = new MemoryStream();
        var emitResult = outputCompilation.Emit(ms);
        emitResult.Success.Should().BeTrue();
    }

    [Fact]
    public void Generator_WithTypeInGlobalNamespace_GeneratesMapperWithoutNamespaceDeclaration()
    {
        var source = @"
using EricksonLopez.DapperExtensions;

[SqlEntity]
public partial class GlobalConfig
{
    public int Id { get; set; }
    public string SettingKey { get; set; } = string.Empty;
}
";
        var (_, generatedSources, outputCompilation) = RunGenerator(source);

        generatedSources.Should().HaveCount(1);
        generatedSources[0].HintName.Should().Be("Global_GlobalConfig_SqlEntityMapper.g.cs");

        var code = generatedSources[0].SourceText.ToString();
        code.Should().NotContain("namespace ");
        code.Should().Contain("partial class GlobalConfig");

        using var ms = new MemoryStream();
        var emitResult = outputCompilation.Emit(ms);
        emitResult.Success.Should().BeTrue();
    }

    [Fact]
    public void Generator_WithStruct_GeneratesPartialStruct()
    {
        var source = @"
using EricksonLopez.DapperExtensions;

namespace TestApp.Geometry;

[SqlEntity]
public partial struct Point2D
{
    public int X { get; set; }
    public int Y { get; set; }
}
";
        var (_, generatedSources, outputCompilation) = RunGenerator(source);

        generatedSources.Should().HaveCount(1);
        var code = generatedSources[0].SourceText.ToString();
        code.Should().Contain("partial struct Point2D");
        code.Should().Contain("public static Point2D ReadFromDataReader(IDataReader reader)");
        code.Should().Contain("var instance = new Point2D();");

        using var ms = new MemoryStream();
        var emitResult = outputCompilation.Emit(ms);
        emitResult.Success.Should().BeTrue();
    }

    [Fact]
    public void Generator_WithRecordClass_GeneratesPartialRecordClass()
    {
        var source = @"
using EricksonLopez.DapperExtensions;

namespace TestApp.Orders;

[SqlEntity]
public partial record class OrderHeader
{
    public int Id { get; set; }
    public string OrderNumber { get; set; } = string.Empty;
}
";
        var (_, generatedSources, outputCompilation) = RunGenerator(source);

        generatedSources.Should().HaveCount(1);
        var code = generatedSources[0].SourceText.ToString();
        code.Should().Contain("partial record class OrderHeader");

        using var ms = new MemoryStream();
        var emitResult = outputCompilation.Emit(ms);
        emitResult.Success.Should().BeTrue();
    }

    [Fact]
    public void Generator_WithRecordStruct_GeneratesPartialRecordStruct()
    {
        var source = @"
using EricksonLopez.DapperExtensions;

namespace TestApp.Physics;

[SqlEntity]
public partial record struct Vector3D
{
    public double X { get; set; }
    public double Y { get; set; }
    public double Z { get; set; }
}
";
        var (_, generatedSources, outputCompilation) = RunGenerator(source);

        generatedSources.Should().HaveCount(1);
        var code = generatedSources[0].SourceText.ToString();
        code.Should().Contain("partial record struct Vector3D");

        using var ms = new MemoryStream();
        var emitResult = outputCompilation.Emit(ms);
        emitResult.Success.Should().BeTrue();
    }

    [Fact]
    public void Generator_WithIgnoredAndNonSettableProperties_OnlyGeneratesPublicSettableProperties()
    {
        var source = @"
using EricksonLopez.DapperExtensions;

namespace TestApp.Domain;

[SqlEntity]
public partial class SpecialEntity
{
    public int ValidId { get; set; }

    private int SecretCode { get; set; }
    internal string InternalTag { get; set; } = string.Empty;
    protected int ProtectedValue { get; set; }

    public static int StaticProperty { get; set; }
    public int ComputedProperty => ValidId * 2;
    public int ReadOnlyProperty { get; } = 100;
}
";
        var (_, generatedSources, outputCompilation) = RunGenerator(source);

        generatedSources.Should().HaveCount(1);
        var code = generatedSources[0].SourceText.ToString();

        code.Should().Contain("instance.ValidId =");
        code.Should().NotContain("SecretCode");
        code.Should().NotContain("InternalTag");
        code.Should().NotContain("ProtectedValue");
        code.Should().NotContain("StaticProperty");
        code.Should().NotContain("ComputedProperty");
        code.Should().NotContain("ReadOnlyProperty");

        using var ms = new MemoryStream();
        var emitResult = outputCompilation.Emit(ms);
        emitResult.Success.Should().BeTrue();
    }

    [Fact]
    public void Generator_WithEmptyClass_GeneratesValidMapperWithNoPropertyAssignments()
    {
        var source = @"
using EricksonLopez.DapperExtensions;

namespace TestApp.Domain;

[SqlEntity]
public partial class EmptyEntity
{
}
";
        var (_, generatedSources, outputCompilation) = RunGenerator(source);

        generatedSources.Should().HaveCount(1);
        var code = generatedSources[0].SourceText.ToString();

        code.Should().Contain("partial class EmptyEntity");
        code.Should().Contain("var instance = new EmptyEntity();");
        code.Should().Contain("return instance;");

        using var ms = new MemoryStream();
        var emitResult = outputCompilation.Emit(ms);
        emitResult.Success.Should().BeTrue();
    }

    [Fact]
    public void GeneratedMapper_Execution_PopulatesObjectFromDataReader()
    {
        var source = @"
using System;
using EricksonLopez.DapperExtensions;

namespace TestApp.Runtime;

[SqlEntity]
public partial class Product
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal Price { get; set; }
    public int? Stock { get; set; }
    public Guid Sku { get; set; }
}
";
        var (_, _, outputCompilation) = RunGenerator(source);

        using var ms = new MemoryStream();
        var emitResult = outputCompilation.Emit(ms);
        emitResult.Success.Should().BeTrue();

        ms.Seek(0, SeekOrigin.Begin);
        var assembly = Assembly.Load(ms.ToArray());
        var productType = assembly.GetType("TestApp.Runtime.Product");
        productType.Should().NotBeNull();

        var expectedSku = Guid.NewGuid();

        // Create a DataTable with product data
        var dt = new DataTable();
        dt.Columns.Add("Id", typeof(long)); // tests type conversion from long in DB to int in model
        dt.Columns.Add("Name", typeof(string));
        dt.Columns.Add("Price", typeof(decimal));
        dt.Columns.Add("Stock", typeof(int));
        dt.Columns.Add("Sku", typeof(Guid));

        dt.Rows.Add(101L, "Mechanical Keyboard", 149.99m, 42, expectedSku);
        using var reader = dt.CreateDataReader();
        reader.Read().Should().BeTrue();

        // Invoke ReadFromDataReader
        var readMethod = productType!.GetMethod("ReadFromDataReader", BindingFlags.Public | BindingFlags.Static);
        readMethod.Should().NotBeNull();

        var product = readMethod!.Invoke(null, new object[] { reader });
        product.Should().NotBeNull();

        productType.GetProperty("Id")!.GetValue(product).Should().Be(101);
        productType.GetProperty("Name")!.GetValue(product).Should().Be("Mechanical Keyboard");
        productType.GetProperty("Price")!.GetValue(product).Should().Be(149.99m);
        productType.GetProperty("Stock")!.GetValue(product).Should().Be(42);
        productType.GetProperty("Sku")!.GetValue(product).Should().Be(expectedSku);

        // Invoke GetMultiMapReaderFactory
        var factoryMethod = productType.GetMethod("GetMultiMapReaderFactory", BindingFlags.Public | BindingFlags.Static);
        factoryMethod.Should().NotBeNull();

        var factory = factoryMethod!.Invoke(null, null) as Func<IDataReader, object>;
        factory.Should().NotBeNull();

        var productFromFactory = factory!(reader);
        productFromFactory.Should().NotBeNull();
        productType.GetProperty("Id")!.GetValue(productFromFactory).Should().Be(101);
    }

    [Fact]
    public void GeneratedMapper_Execution_WithNullDbValuesAndMissingColumns_LeavesDefaults()
    {
        var source = @"
using System;
using EricksonLopez.DapperExtensions;

namespace TestApp.Runtime;

[SqlEntity]
public partial class Article
{
    public int Id { get; set; }
    public string Title { get; set; } = ""Default Title"";
    public string? Subtitle { get; set; }
    public int? Views { get; set; }
}
";
        var (_, _, outputCompilation) = RunGenerator(source);

        using var ms = new MemoryStream();
        var emitResult = outputCompilation.Emit(ms);
        emitResult.Success.Should().BeTrue();

        ms.Seek(0, SeekOrigin.Begin);
        var assembly = Assembly.Load(ms.ToArray());
        var articleType = assembly.GetType("TestApp.Runtime.Article");
        articleType.Should().NotBeNull();

        // DataTable only has Id and Subtitle (DBNull), missing Title and Views columns completely
        var dt = new DataTable();
        dt.Columns.Add("Id", typeof(int));
        dt.Columns.Add("Subtitle", typeof(string));

        dt.Rows.Add(200, DBNull.Value);
        using var reader = dt.CreateDataReader();
        reader.Read().Should().BeTrue();

        var readMethod = articleType!.GetMethod("ReadFromDataReader", BindingFlags.Public | BindingFlags.Static);
        var article = readMethod!.Invoke(null, new object[] { reader });

        article.Should().NotBeNull();
        articleType.GetProperty("Id")!.GetValue(article).Should().Be(200);
        articleType.GetProperty("Title")!.GetValue(article).Should().Be("Default Title");
        articleType.GetProperty("Subtitle")!.GetValue(article).Should().BeNull();
        articleType.GetProperty("Views")!.GetValue(article).Should().BeNull();
    }

    [Fact]
    public void GeneratedMapper_Execution_WithNullReader_ThrowsArgumentNullException()
    {
        var source = @"
using EricksonLopez.DapperExtensions;

namespace TestApp.Runtime;

[SqlEntity]
public partial class SafeEntity
{
    public int Id { get; set; }
}
";
        var (_, _, outputCompilation) = RunGenerator(source);

        using var ms = new MemoryStream();
        var emitResult = outputCompilation.Emit(ms);
        emitResult.Success.Should().BeTrue();

        ms.Seek(0, SeekOrigin.Begin);
        var assembly = Assembly.Load(ms.ToArray());
        var entityType = assembly.GetType("TestApp.Runtime.SafeEntity");

        var readMethod = entityType!.GetMethod("ReadFromDataReader", BindingFlags.Public | BindingFlags.Static);
        var action = () =>
        {
            try
            {
                readMethod!.Invoke(null, new object?[] { null });
            }
            catch (TargetInvocationException ex)
            {
                throw ex.InnerException!;
            }
        };

        action.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void Generator_WithMultipleSqlEntities_GeneratesAllMappers()
    {
        var source = @"
using EricksonLopez.DapperExtensions;

namespace TestApp.Models;

[SqlEntity]
public partial class FirstEntity
{
    public int Id { get; set; }
}

[SqlEntity]
public partial class SecondEntity
{
    public string Code { get; set; } = string.Empty;
}
";
        var (_, generatedSources, outputCompilation) = RunGenerator(source);

        generatedSources.Should().HaveCount(2);
        generatedSources.Select(s => s.HintName).Should().Contain("TestApp_Models_FirstEntity_SqlEntityMapper.g.cs");
        generatedSources.Select(s => s.HintName).Should().Contain("TestApp_Models_SecondEntity_SqlEntityMapper.g.cs");

        using var ms = new MemoryStream();
        var emitResult = outputCompilation.Emit(ms);
        emitResult.Success.Should().BeTrue();
    }

    [Fact]
    public void Generator_WithSyntaxErrorClassDeclaration_DoesNotThrowAndSkips()
    {
        var source = @"
using EricksonLopez.DapperExtensions;

[SqlEntity]
class
";
        var (_, generatedSources, _) = RunGenerator(source);
        generatedSources.Should().BeEmpty();
    }

    [Fact]
    public void Generator_WhenCancelled_ThrowsOperationCanceledException()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var source = @"
using EricksonLopez.DapperExtensions;

namespace TestApp.Domain;

[SqlEntity]
public partial class CancelledEntity
{
    public int Id { get; set; }
}
";
        var action = () => RunGenerator(source, cts.Token);
        action.Should().Throw<OperationCanceledException>();
    }

    [Fact]
    public void Generator_WithMultipleAttributes_IncludingSqlEntity_GeneratesSource()
    {
        var source = @"
using System;
using EricksonLopez.DapperExtensions;

namespace TestApp.Domain;

[Serializable]
[SqlEntity]
public partial class MultiAttrEntity
{
    public int Id { get; set; }
}
";
        var (_, generatedSources, _) = RunGenerator(source);
        generatedSources.Should().ContainSingle();
        generatedSources[0].HintName.Should().Be("TestApp_Domain_MultiAttrEntity_SqlEntityMapper.g.cs");
    }

    [Fact]
    public void Generator_WithSqlEntityShortAttributeName_GeneratesSource()
    {
        var source = @"
using EricksonLopez.DapperExtensions;

namespace TestApp.Domain;

[SqlEntity]
public partial class ShortAttrNameEntity
{
    public int Id { get; set; }
}
";
        var (_, generatedSources, _) = RunGenerator(source);
        generatedSources.Should().ContainSingle();
        generatedSources[0].HintName.Should().Be("TestApp_Domain_ShortAttrNameEntity_SqlEntityMapper.g.cs");
    }

    [Fact]
    public void IsSyntaxTargetForGeneration_CandidateNodes_ValidatesExpectedTargets()
    {
        var classWithoutAttrs = CSharpSyntaxTree.ParseText("class NoAttrs {}")
            .GetRoot().DescendantNodes().OfType<TypeDeclarationSyntax>().First();
        var classWithAttrs = CSharpSyntaxTree.ParseText("[Serializable] class WithAttrs {}")
            .GetRoot().DescendantNodes().OfType<TypeDeclarationSyntax>().First();
        var methodNode = CSharpSyntaxTree.ParseText("class C { void M() {} }")
            .GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().First();

        SqlEntityGenerator.IsSyntaxTargetForGeneration(classWithoutAttrs).Should().BeFalse();
        SqlEntityGenerator.IsSyntaxTargetForGeneration(classWithAttrs).Should().BeTrue();
        SqlEntityGenerator.IsSyntaxTargetForGeneration(methodNode).Should().BeFalse();
    }

    [Fact]
    public void Generator_GeneratedSource_ContainsExactXmlDocAndFormat()
    {
        var source = @"
using EricksonLopez.DapperExtensions;

namespace TestApp.Domain;

[SqlEntity]
public partial class DocEntity
{
    public int Id { get; set; }
}
";
        var (_, generatedSources, _) = RunGenerator(source);
        generatedSources.Should().ContainSingle();
        var code = generatedSources[0].SourceText.ToString();

        var nl = Environment.NewLine;
        var expectedFactoryBlock = string.Join(nl, _expectedDocLines);

        code.Should().Contain(expectedFactoryBlock);
        code.Should().Contain($"using EricksonLopez.DapperExtensions.MultiMap;{nl}{nl}namespace TestApp.Domain;{nl}{nl}partial class DocEntity");
    }

    [Fact]
    public void GeneratedMapper_SupportsInitProperties_ModernTypes_Enums_IDataReaderMapper_AndSkipsWriteOnlyOrIndexer()
    {
        var source = @"
using System;
using EricksonLopez.DapperExtensions;

namespace TestApp.Modern;

public enum InvoiceState
{
    Draft = 0,
    Paid = 1
}

[SqlEntity]
public partial class ModernInvoice
{
    public int Id { get; init; }
    public Guid InvoiceGuid { get; init; }
    public DateOnly IssuedDate { get; init; }
    public TimeOnly IssuedTime { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public InvoiceState State { get; init; }
    public InvoiceState? OptionalState { get; set; }

    public int WriteOnlyProp { set { } }
    public int this[int index] { get => index; set { } }
}
";
        var (diagnostics, generatedSources, outputCompilation) = RunGenerator(source);
        diagnostics.Should().BeEmpty();
        generatedSources.Should().ContainSingle();

        var code = generatedSources[0].SourceText.ToString();
        code.Should().Contain("IDataReaderMapper<ModernInvoice>");
        code.Should().NotContain("WriteOnlyProp");
        code.Should().NotContain("this[");

        using var ms = new MemoryStream();
        var emitResult = outputCompilation.Emit(ms);
        emitResult.Success.Should().BeTrue();

        ms.Seek(0, SeekOrigin.Begin);
        var assembly = Assembly.Load(ms.ToArray());
        var invoiceType = assembly.GetType("TestApp.Modern.ModernInvoice")!;
        var enumType = assembly.GetType("TestApp.Modern.InvoiceState")!;

        var expectedGuid = Guid.NewGuid();
        var expectedDate = new DateOnly(2026, 8, 19);
        var expectedTime = new TimeOnly(14, 30, 0);
        var expectedCreatedAt = new DateTimeOffset(2026, 8, 19, 14, 30, 0, TimeSpan.Zero);

        // Populate DataTable using string/primitive representations to verify type conversion branches
        var dt = new DataTable();
        dt.Columns.Add("Id", typeof(int));
        dt.Columns.Add("InvoiceGuid", typeof(string));
        dt.Columns.Add("IssuedDate", typeof(string));
        dt.Columns.Add("IssuedTime", typeof(string));
        dt.Columns.Add("CreatedAt", typeof(string));
        dt.Columns.Add("State", typeof(string));
        dt.Columns.Add("OptionalState", typeof(int));

        dt.Rows.Add(
            7,
            expectedGuid.ToString(),
            "2026-08-19",
            "14:30:00",
            expectedCreatedAt.ToString("O"),
            "Paid",
            1);

        using var reader = dt.CreateDataReader();
        reader.Read().Should().BeTrue();

        var readMethod = invoiceType.GetMethod("ReadFromDataReader", BindingFlags.Public | BindingFlags.Static)!;
        var invoice = readMethod.Invoke(null, new object[] { reader })!;

        invoiceType.GetProperty("Id")!.GetValue(invoice).Should().Be(7);
        invoiceType.GetProperty("InvoiceGuid")!.GetValue(invoice).Should().Be(expectedGuid);
        invoiceType.GetProperty("IssuedDate")!.GetValue(invoice).Should().Be(expectedDate);
        invoiceType.GetProperty("IssuedTime")!.GetValue(invoice).Should().Be(expectedTime);
        invoiceType.GetProperty("CreatedAt")!.GetValue(invoice).Should().Be(expectedCreatedAt);
        invoiceType.GetProperty("State")!.GetValue(invoice).Should().Be(Enum.Parse(enumType, "Paid"));
        invoiceType.GetProperty("OptionalState")!.GetValue(invoice).Should().Be(Enum.Parse(enumType, "Paid"));
    }

    [Fact]
    public void GeneratedMapper_SupportsNestedAndGenericSqlEntityTypes_AndDateTimeOffsetToDateOnlyTimeOnly()
    {
        var source = @"
using System;
using EricksonLopez.DapperExtensions;

namespace TestApp.Nested;

public partial class OuterContainer
{
    [SqlEntity]
    public partial class NestedEvent<TPayload>
    {
        public int Id { get; init; }
        public DateOnly EventDate { get; set; }
        public TimeOnly EventTime { get; set; }
        public TPayload? Payload { get; set; }
    }
}
";
        var (diagnostics, generatedSources, outputCompilation) = RunGenerator(source);
        diagnostics.Should().BeEmpty();
        generatedSources.Should().ContainSingle();
        generatedSources[0].HintName.Should().Be("TestApp_Nested_OuterContainer_NestedEvent_SqlEntityMapper.g.cs");

        using var ms = new MemoryStream();
        var emitResult = outputCompilation.Emit(ms);
        emitResult.Success.Should().BeTrue();

        ms.Seek(0, SeekOrigin.Begin);
        var assembly = Assembly.Load(ms.ToArray());
        var openGenericType = assembly.GetType("TestApp.Nested.OuterContainer+NestedEvent`1")!;
        var closedType = openGenericType.MakeGenericType(typeof(string));

        var dto = new DateTimeOffset(2026, 11, 6, 9, 45, 0, TimeSpan.Zero);
        var dt = new DataTable();
        dt.Columns.Add("Id", typeof(int));
        dt.Columns.Add("EventDate", typeof(DateTimeOffset));
        dt.Columns.Add("EventTime", typeof(DateTimeOffset));
        dt.Columns.Add("Payload", typeof(string));
        dt.Rows.Add(42, dto, dto, "hello");

        using var reader = dt.CreateDataReader();
        reader.Read().Should().BeTrue();

        var readMethod = closedType.GetMethod("ReadFromDataReader", BindingFlags.Public | BindingFlags.Static)!;
        var instance = readMethod.Invoke(null, new object[] { reader })!;

        closedType.GetProperty("Id")!.GetValue(instance).Should().Be(42);
        closedType.GetProperty("EventDate")!.GetValue(instance).Should().Be(new DateOnly(2026, 11, 6));
        closedType.GetProperty("EventTime")!.GetValue(instance).Should().Be(new TimeOnly(9, 45, 0));
        closedType.GetProperty("Payload")!.GetValue(instance).Should().Be("hello");
    }

    [Fact]
    public void GeneratedMapper_DecimalCultureInvariance_DateTimeOffsetUtcNormalization_FieldCountZero_SnakeCase_Required_AndIncrementality()
    {
        var source = @"
using System;
using EricksonLopez.DapperExtensions;

namespace TestApp.Financial;

public abstract class AuditableBase
{
    public DateTimeOffset CreatedAt { get; set; }
}

[SqlEntity]
public partial class FiscalInvoice : AuditableBase
{
    public required int InvoiceId { get; set; }
    public decimal TotalAmount { get; set; }
    public DateOnly JoinDate { get; init; }
}

[SqlEntity]
public partial record PositionalLine(int LineId, decimal UnitPrice);
";
        var syntaxTree = CSharpSyntaxTree.ParseText(source);
        var unrelatedTree = CSharpSyntaxTree.ParseText("namespace TestApp.Other { public class Helper { public static int X => 1; } }");
        var compilation1 = CSharpCompilation.Create(
            "IncrTestAssembly",
            [syntaxTree, unrelatedTree],
            _baseReferences,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        var generator = new SqlEntityGenerator().AsSourceGenerator();
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [generator],
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation1, out var outputCompilation, out var diagnostics);
        diagnostics.Should().BeEmpty();

        // Modify unrelated file and verify cached output step
        var modifiedUnrelated = CSharpSyntaxTree.ParseText("namespace TestApp.Other { public class Helper { public static int X => 2; } }");
        var compilation2 = compilation1.ReplaceSyntaxTree(unrelatedTree, modifiedUnrelated);
        driver = driver.RunGenerators(compilation2);
        var stepReasons = driver.GetRunResult().Results[0].TrackedOutputSteps
            .SelectMany(kvp => kvp.Value)
            .SelectMany(s => s.Outputs)
            .Select(o => o.Reason)
            .ToList();
        stepReasons.Should().OnlyContain(r => r == IncrementalStepRunReason.Cached || r == IncrementalStepRunReason.Unchanged);

        using var ms = new MemoryStream();
        outputCompilation.Emit(ms).Success.Should().BeTrue();
        ms.Seek(0, SeekOrigin.Begin);
        var assembly = Assembly.Load(ms.ToArray());
        var invoiceType = assembly.GetType("TestApp.Financial.FiscalInvoice")!;
        var lineType = assembly.GetType("TestApp.Financial.PositionalLine")!;
        var readInvoice = invoiceType.GetMethod("ReadFromDataReader")!;
        var readLine = lineType.GetMethod("ReadFromDataReader")!;

        // 1. FieldCount == 0 reader returns default entity cleanly without throwing
        var emptyTable = new DataTable();
        using (var emptyReader = emptyTable.CreateDataReader())
        {
            var defaultInvoice = readInvoice.Invoke(null, [emptyReader])!;
            invoiceType.GetProperty("InvoiceId")!.GetValue(defaultInvoice).Should().Be(0);
        }

        // 2. Spanish/German decimal comma culture ("123.45" MUST become 123.45m, NEVER 12345m) + snake_case + Unspecified DateTime -> UTC DateTimeOffset
        var prevCulture = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("es-ES");

            var dt = new DataTable();
            dt.Columns.Add("invoice_id", typeof(string));
            dt.Columns.Add("total_amount", typeof(string));
            dt.Columns.Add("join_date", typeof(string));
            dt.Columns.Add("created_at", typeof(DateTime));
            dt.Rows.Add("42", "123.45", "2026-12-13", new DateTime(2026, 12, 13, 8, 30, 0, DateTimeKind.Unspecified));

            using var reader = dt.CreateDataReader();
            reader.Read().Should().BeTrue();

            var hydrated = readInvoice.Invoke(null, [reader])!;
            invoiceType.GetProperty("InvoiceId")!.GetValue(hydrated).Should().Be(42);
            invoiceType.GetProperty("TotalAmount")!.GetValue(hydrated).Should().Be(123.45m);
            invoiceType.GetProperty("JoinDate")!.GetValue(hydrated).Should().Be(new DateOnly(2026, 12, 13));
            invoiceType.GetProperty("CreatedAt")!.GetValue(hydrated).Should().Be(new DateTimeOffset(2026, 12, 13, 8, 30, 0, TimeSpan.Zero));

            var lineDt = new DataTable();
            lineDt.Columns.Add("line_id", typeof(int));
            lineDt.Columns.Add("unit_price", typeof(string));
            lineDt.Rows.Add(9, "99.95");
            using var lineReader = lineDt.CreateDataReader();
            lineReader.Read().Should().BeTrue();
            var hydratedLine = readLine.Invoke(null, [lineReader])!;
            lineType.GetProperty("LineId")!.GetValue(hydratedLine).Should().Be(9);
            lineType.GetProperty("UnitPrice")!.GetValue(hydratedLine).Should().Be(99.95m);
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = prevCulture;
        }
    }

    [Fact]
    public void Generator_NonPartialSqlEntity_ReportsDiagnosticEL_DAP002()
    {
        var source = @"
using EricksonLopez.DapperExtensions;

namespace TestApp.Broken;

[SqlEntity]
public class MissingPartialEntity
{
    public int Id { get; set; }
}
";
        var (diagnostics, generatedSources, _) = RunGenerator(source);
        generatedSources.Should().BeEmpty();
        diagnostics.Should().ContainSingle(d => d.Id == SqlEntityGenerator.NonPartialDiagnosticId && d.Severity == DiagnosticSeverity.Error);
    }

    [Fact]
    public void Generator_GenericNormalizedColumnsFlagsEnumLongestCtorAndInvalidEnum_CoverAllBranches()
    {
        var source = @"
using System;
using EricksonLopez.DapperExtensions;

namespace TestApp.Advanced;

[Flags]
public enum AccessFlags
{
    None = 0,
    Read = 1,
    Write = 2
}

public enum OrderState
{
    Draft = 1,
    Confirmed = 2
}

[SqlEntity]
public partial class GenericHolder<TKey, TValue>
{
    public int Item_Id { get; set; }
    public AccessFlags Permissions { get; set; }
    public OrderState State { get; set; }
}

[SqlEntity]
public partial class MixedCtorEntity
{
    internal MixedCtorEntity(int id) { Id = id; }
    public MixedCtorEntity(int id, string? code) { Id = id; Code = code; }

    public int Id { get; set; }
    public string? Code { get; }
    public required string RequiredTag { get; init; }
    public string? ExtraNote { get; set; }
}

[SqlEntity]
public partial class BothCtorsEntity
{
    public BothCtorsEntity() { }
    public BothCtorsEntity(int val) { Val = val; }
    public int Val { get; set; }
}

public class BaseInherited
{
    public int BaseVal { get; set; }
}

[SqlEntity]
public partial class DerivedInherited : BaseInherited
{
    public new string? BaseVal { get; set; }
}

[SqlEntity]
public partial class InitParameterlessEntity
{
    public int Id { get; init; }
}

public partial class OuterContainer
{
    public partial class MiddleContainer
    {
        [SqlEntity]
        public partial class NestedEntity
        {
            public Guid RowGuid { get; set; }
            public DateOnly DayValue { get; set; }
            public TimeOnly TimeValue { get; set; }
            public DateTimeOffset OffsetValue { get; set; }
            public decimal Price { get; set; }
        }
    }
}
";
        var (diagnostics, generatedSources, outputCompilation) = RunGenerator(source);
        diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Should().BeEmpty();
        generatedSources.Should().HaveCount(6);

        var genericSrc = generatedSources.Single(s => s.HintName.Contains("GenericHolder_Arity2")).SourceText.ToString();
        genericSrc.Should().Contain("partial class GenericHolder<TKey, TValue> : IDataReaderMapper<GenericHolder<TKey, TValue>>");
        genericSrc.Should().Contain($"{Environment.NewLine}{Environment.NewLine}    /// <inheritdoc/>{Environment.NewLine}    public GenericHolder<TKey, TValue> Map(IDataReader reader) => ReadFromDataReader(reader);");
        genericSrc.Should().Contain($"{Environment.NewLine}{Environment.NewLine}    private static int TryGetOrdinal(");
        genericSrc.Should().Contain("        if (fieldCount <= 0)" + Environment.NewLine + "        {" + Environment.NewLine + "            return -1;" + Environment.NewLine + "        }" + Environment.NewLine + Environment.NewLine);
        genericSrc.Should().Contain("            if (string.Equals(candidate, columnName, global::System.StringComparison.OrdinalIgnoreCase))" + Environment.NewLine + "            {" + Environment.NewLine + "                return i;" + Environment.NewLine + "            }" + Environment.NewLine + Environment.NewLine);
        genericSrc.Should().Contain("        }" + Environment.NewLine + Environment.NewLine + "        return normalizedMatch;");
        genericSrc.Should().Contain("        while (ci < candidate.Length && candidate[ci] == '_') ci++;" + Environment.NewLine + "        while (pi < propertyName.Length && propertyName[pi] == '_') pi++;" + Environment.NewLine + "        return ci == candidate.Length && pi == propertyName.Length;");
        genericSrc.Should().Contain("        if (rawValue is TEnum directVal) return directVal;");
        genericSrc.Should().Contain("            throw new global::System.ArgumentException($\"Value '{rawValue}' is not a defined member of enum '{typeof(TEnum).Name}'.\");");
        genericSrc.Should().Contain($"{Environment.NewLine}{Environment.NewLine}    private static bool EqualsNormalized(");
        genericSrc.Should().Contain($"{Environment.NewLine}{Environment.NewLine}    private static TEnum ParseEnumValue<TEnum>(");

        var mixedSrc = generatedSources.Single(s => s.HintName.Contains("MixedCtorEntity")).SourceText.ToString();
        mixedSrc.Should().Contain("var instance = new MixedCtorEntity(__ctor_id, __ctor_code)");
        mixedSrc.Should().Contain("RequiredTag = __init_RequiredTag");
        mixedSrc.Should().NotContain("instance.Id =");
        mixedSrc.Should().NotContain("IDataReaderMapper<MixedCtorEntity>");

        var bothSrc = generatedSources.Single(s => s.HintName.Contains("BothCtorsEntity")).SourceText.ToString();
        bothSrc.Should().Contain("var instance = new BothCtorsEntity();");

        var initParamlessSrc = generatedSources.Single(s => s.HintName.Contains("InitParameterlessEntity")).SourceText.ToString();
        initParamlessSrc.Should().Contain("var instance = new InitParameterlessEntity");

        var nestedSource = generatedSources.Single(s => s.HintName == "TestApp_Advanced_OuterContainer_MiddleContainer_NestedEntity_SqlEntityMapper.g.cs");
        nestedSource.HintName.Should().Contain("OuterContainer_MiddleContainer_NestedEntity");

        using var ms = new MemoryStream();
        outputCompilation.Emit(ms).Success.Should().BeTrue();
        ms.Seek(0, SeekOrigin.Begin);
        var asm = Assembly.Load(ms.ToArray());

        var closedType = asm.GetType("TestApp.Advanced.GenericHolder`2")!.MakeGenericType(typeof(string), typeof(int));
        var mapperInstance = Activator.CreateInstance(closedType)!;
        var mapMethod = closedType.GetMethod("Map")!;

        // 1. Exact column precedence over normalized column + [Flags] string + numeric enum
        var dtExactVsNorm = new DataTable();
        dtExactVsNorm.Columns.Add("item__id", typeof(int));
        dtExactVsNorm.Columns.Add("Item_Id", typeof(int));
        dtExactVsNorm.Columns.Add("permissions_", typeof(string));
        dtExactVsNorm.Columns.Add("state", typeof(int));
        dtExactVsNorm.Rows.Add(11, 77, "Read, Write", 2);
        using (var reader = dtExactVsNorm.CreateDataReader())
        {
            reader.Read().Should().BeTrue();
            var entity = mapMethod.Invoke(mapperInstance, [reader])!;
            closedType.GetProperty("Item_Id")!.GetValue(entity).Should().Be(77);
            ((int)closedType.GetProperty("Permissions")!.GetValue(entity)!).Should().Be(3);
            ((int)closedType.GetProperty("State")!.GetValue(entity)!).Should().Be(2);
        }

        // 1b. Normalized-only match with trailing underscores + mismatch length
        var dtNormOnly = new DataTable();
        dtNormOnly.Columns.Add("item_id__", typeof(int));
        dtNormOnly.Columns.Add("item_id_extra", typeof(int));
        dtNormOnly.Rows.Add(88, 999);
        using (var reader = dtNormOnly.CreateDataReader())
        {
            reader.Read().Should().BeTrue();
            var entity = mapMethod.Invoke(mapperInstance, [reader])!;
            closedType.GetProperty("Item_Id")!.GetValue(entity).Should().Be(88);
        }

        // 2. Numeric flags bitmask + invalid non-defined flags/enum numeric/string throwing ArgumentException
        var dtFlagNum = new DataTable();
        dtFlagNum.Columns.Add("permissions", typeof(int));
        dtFlagNum.Rows.Add(3);
        using (var reader = dtFlagNum.CreateDataReader())
        {
            reader.Read().Should().BeTrue();
            var entity = mapMethod.Invoke(mapperInstance, [reader])!;
            ((int)closedType.GetProperty("Permissions")!.GetValue(entity)!).Should().Be(3);
        }

        var dtBadFlagStr = new DataTable();
        dtBadFlagStr.Columns.Add("permissions", typeof(string));
        dtBadFlagStr.Rows.Add("-1");
        using (var reader = dtBadFlagStr.CreateDataReader())
        {
            reader.Read().Should().BeTrue();
            var act = () => mapMethod.Invoke(mapperInstance, [reader]);
            act.Should().Throw<TargetInvocationException>().WithInnerException<ArgumentException>();
        }

        var dtBadEnumStr = new DataTable();
        dtBadEnumStr.Columns.Add("state", typeof(string));
        dtBadEnumStr.Rows.Add("999");
        using (var reader = dtBadEnumStr.CreateDataReader())
        {
            reader.Read().Should().BeTrue();
            var act = () => mapMethod.Invoke(mapperInstance, [reader]);
            act.Should().Throw<TargetInvocationException>().WithInnerException<ArgumentException>();
        }

        var dtBadEnumNum = new DataTable();
        dtBadEnumNum.Columns.Add("state", typeof(int));
        dtBadEnumNum.Rows.Add(999);
        using (var reader = dtBadEnumNum.CreateDataReader())
        {
            reader.Read().Should().BeTrue();
            var act = () => mapMethod.Invoke(mapperInstance, [reader]);
            act.Should().Throw<TargetInvocationException>().WithInnerException<ArgumentException>();
        }

        var dtBadFlagNegNum = new DataTable();
        dtBadFlagNegNum.Columns.Add("permissions", typeof(int));
        dtBadFlagNegNum.Rows.Add(-5);
        using (var reader = dtBadFlagNegNum.CreateDataReader())
        {
            reader.Read().Should().BeTrue();
            var act = () => mapMethod.Invoke(mapperInstance, [reader]);
            act.Should().Throw<TargetInvocationException>().WithInnerException<ArgumentException>();
        }

        // 3. MixedCtorEntity without parameterless ctor picks longest public ctor + required init + set prop
        var mixedType = asm.GetType("TestApp.Advanced.MixedCtorEntity")!;
        var readMixed = mixedType.GetMethod("ReadFromDataReader")!;
        var dtMixed = new DataTable();
        dtMixed.Columns.Add("id", typeof(int));
        dtMixed.Columns.Add("code", typeof(string));
        dtMixed.Columns.Add("required_tag", typeof(string));
        dtMixed.Columns.Add("extra_note", typeof(string));
        dtMixed.Rows.Add(5, DBNull.Value, "REQ", "NOTE");
        using (var reader = dtMixed.CreateDataReader())
        {
            reader.Read().Should().BeTrue();
            var mixed = readMixed.Invoke(null, [reader])!;
            mixedType.GetProperty("Id")!.GetValue(mixed).Should().Be(5);
            mixedType.GetProperty("Code")!.GetValue(mixed).Should().BeNull();
            mixedType.GetProperty("RequiredTag")!.GetValue(mixed).Should().Be("REQ");
            mixedType.GetProperty("ExtraNote")!.GetValue(mixed).Should().Be("NOTE");
        }

        // Derived hidden property (`new string?` hiding base `int`) uses derived type cleanly
        var derivedType = asm.GetType("TestApp.Advanced.DerivedInherited")!;
        var readDerived = derivedType.GetMethod("ReadFromDataReader")!;
        var dtDerived = new DataTable();
        dtDerived.Columns.Add("BaseVal", typeof(string));
        dtDerived.Rows.Add("derived_text");
        using (var reader = dtDerived.CreateDataReader())
        {
            reader.Read().Should().BeTrue();
            var derived = readDerived.Invoke(null, [reader])!;
            derivedType.GetProperty("BaseVal", BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)!.GetValue(derived).Should().Be("derived_text");
        }

        // 4. NestedEntity scalar conversions (Guid from string/bytes, DateOnly/TimeOnly from DateTimeOffset/string, DateTimeOffset from Local/Utc DateTime & string, decimal from string)
        var nestedType = asm.GetType("TestApp.Advanced.OuterContainer+MiddleContainer+NestedEntity")!;
        var readNested = nestedType.GetMethod("ReadFromDataReader")!;
        var expectedGuid = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");
        var dtNested = new DataTable();
        dtNested.Columns.Add("RowGuid", typeof(byte[]));
        dtNested.Columns.Add("DayValue", typeof(DateTimeOffset));
        dtNested.Columns.Add("TimeValue", typeof(DateTimeOffset));
        dtNested.Columns.Add("OffsetValue", typeof(DateTime));
        dtNested.Columns.Add("Price", typeof(string));
        var sampleDto = new DateTimeOffset(2025, 6, 15, 14, 30, 5, TimeSpan.FromHours(2));
        dtNested.Rows.Add(expectedGuid.ToByteArray(), sampleDto, sampleDto, new DateTime(2025, 6, 15, 8, 0, 0, DateTimeKind.Utc), "123.45");
        using (var reader = dtNested.CreateDataReader())
        {
            reader.Read().Should().BeTrue();
            var n = readNested.Invoke(null, [reader])!;
            nestedType.GetProperty("RowGuid")!.GetValue(n).Should().Be(expectedGuid);
            nestedType.GetProperty("DayValue")!.GetValue(n).Should().Be(new DateOnly(2025, 6, 15));
            nestedType.GetProperty("TimeValue")!.GetValue(n).Should().Be(new TimeOnly(14, 30, 5));
            nestedType.GetProperty("OffsetValue")!.GetValue(n).Should().Be(new DateTimeOffset(2025, 6, 15, 8, 0, 0, TimeSpan.Zero));
            nestedType.GetProperty("Price")!.GetValue(n).Should().Be(123.45m);
        }

        // 5. Non-partial entity diagnostic verifies Descriptor Category & MessageFormat + static/private-only ctor edge cases
        var staticPrivateResult = RunGenerator(@"
using EricksonLopez.DapperExtensions;
namespace DiagCheck;
[SqlEntity]
public partial class StaticOnlyCtorEntity
{
    static StaticOnlyCtorEntity() { }
    private StaticOnlyCtorEntity(int x) { X = x; }
    public int X { get; set; }
}");
        staticPrivateResult.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Should().BeEmpty();
        staticPrivateResult.GeneratedSources.Single().SourceText.ToString().Should().Contain("new StaticOnlyCtorEntity()");

        var nonPartialDiags = RunGenerator(@"
using EricksonLopez.DapperExtensions;
namespace DiagCheck;
[SqlEntity]
public class NonPartialBad { public int Id { get; set; } }
").Diagnostics;
        var npDiag = nonPartialDiags.Single(d => d.Id == SqlEntityGenerator.NonPartialDiagnosticId);
        npDiag.Descriptor.Title.ToString(System.Globalization.CultureInfo.InvariantCulture).Should().Contain("must be partial");
        npDiag.Descriptor.Category.Should().Be("SourceGeneration");
        npDiag.GetMessage(System.Globalization.CultureInfo.InvariantCulture).Should().Contain("NonPartialBad").And.Contain("decorated with [SqlEntity]");
    }

    [Fact]
    public void Generator_IncrementalMutation_UpdatesOutputWhenEntityChanges()
    {
        var parseOptions = CSharpParseOptions.Default;
        var compilation1 = CSharpCompilation.Create("IncTest", [CSharpSyntaxTree.ParseText("""
            using EricksonLopez.DapperExtensions;
            namespace IncApp;
            [SqlEntity]
            public partial class ItemEntity { public int Id { get; set; } }
            """, parseOptions)], _baseReferences, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        var generator = new SqlEntityGenerator();
        GeneratorDriver driver = CSharpGeneratorDriver.Create([generator.AsSourceGenerator()],
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation1, out _, out _);

        // Adding an unrelated class creates a fresh SqlEntityTargetModel instance that must equal the previous model -> Cached!
        var treeSameEntity = CSharpSyntaxTree.ParseText("""
            using EricksonLopez.DapperExtensions;
            namespace IncApp;
            [SqlEntity]
            public partial class ItemEntity { public int Id { get; set; } }
            public class UnrelatedHelper { public int X { get; set; } }
            """, parseOptions);
        var compilationSame = compilation1.ReplaceSyntaxTree(compilation1.SyntaxTrees.First(), treeSameEntity);
        driver = driver.RunGeneratorsAndUpdateCompilation(compilationSame, out _, out _);
        driver.GetRunResult().Results.Single().TrackedOutputSteps.SelectMany(kv => kv.Value).SelectMany(s => s.Outputs)
            .Should().Contain(o => o.Reason == IncrementalStepRunReason.Cached);

        var tree2 = CSharpSyntaxTree.ParseText("""
            using EricksonLopez.DapperExtensions;
            namespace IncApp;
            [SqlEntity]
            public partial class ItemEntity { public int Id { get; set; } public string Name { get; set; } = string.Empty; }
            """, parseOptions);
        var compilation2 = compilationSame.ReplaceSyntaxTree(compilationSame.SyntaxTrees.First(), tree2);
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation2, out _, out _);
        driver.GetRunResult().Results.Single().TrackedOutputSteps.SelectMany(kv => kv.Value).SelectMany(s => s.Outputs)
            .Should().Contain(o => o.Reason == IncrementalStepRunReason.Modified);
        driver.GetRunResult().GeneratedTrees.Single().GetText().ToString().Should().Contain("Name");

        // Changing non-partial diagnostic state forces Modified on DiagnosticLocation change, then Cached on identical non-partial
        var treeNonPartial = CSharpSyntaxTree.ParseText("""
            using EricksonLopez.DapperExtensions;
            namespace IncApp;
            [SqlEntity]
            public class ItemEntity { public int Id { get; set; } }
            """, parseOptions);
        var compNp1 = compilation2.ReplaceSyntaxTree(compilation2.SyntaxTrees.First(), treeNonPartial);
        driver = driver.RunGeneratorsAndUpdateCompilation(compNp1, out _, out _);
        driver.GetRunResult().Diagnostics.Should().Contain(d => d.Id == SqlEntityGenerator.NonPartialDiagnosticId);

        var treeNonPartialSame = CSharpSyntaxTree.ParseText("""
            using EricksonLopez.DapperExtensions;
            namespace IncApp;
            [SqlEntity]
            public class ItemEntity { public int Id { get; set; } }
            public class UnrelatedTwo { }
            """, parseOptions);
        var compNp2 = compNp1.ReplaceSyntaxTree(compNp1.SyntaxTrees.First(), treeNonPartialSame);
        driver = driver.RunGeneratorsAndUpdateCompilation(compNp2, out _, out _);
        driver.GetRunResult().Results.Single().TrackedOutputSteps.SelectMany(kv => kv.Value).SelectMany(s => s.Outputs)
            .Should().Contain(o => o.Reason == IncrementalStepRunReason.Modified);
    }

    [Fact]
    public void SqlEntityTargetModel_XmlDocComments_GlobalNamespace_AndPrimaryCtorInit_KillRemainingMutants()
    {
        _baseReferences.Should().NotBeEmpty();

        // 1. Direct equality and hash code invariants on private SqlEntityTargetModel
        var modelType = typeof(SqlEntityGenerator).GetNestedType("SqlEntityTargetModel", BindingFlags.NonPublic)!;
        var modelCtor = modelType.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).Single();
        var typedEquals = modelType.GetMethod("Equals", [modelType])!;

        var mBase = modelCtor.Invoke(["H1", "S1", "T1", null])!;
        var mSame = modelCtor.Invoke(["H1", "S1", "T1", null])!;
        var mDiffHint = modelCtor.Invoke(["H2", "S1", "T1", null])!;
        var mDiffSrc = modelCtor.Invoke(["H1", "S2", "T1", null])!;
        var mDiffType = modelCtor.Invoke(["H1", "S1", "T2", null])!;
        var mDiffLoc = modelCtor.Invoke(["H1", "S1", "T1", Location.None])!;

        ((bool)typedEquals.Invoke(mBase, [null])!).Should().BeFalse();
        ((bool)typedEquals.Invoke(mBase, [mBase])!).Should().BeTrue();
        ((bool)typedEquals.Invoke(mBase, [mSame])!).Should().BeTrue();
        ((bool)typedEquals.Invoke(mBase, [mDiffHint])!).Should().BeFalse();
        ((bool)typedEquals.Invoke(mBase, [mDiffSrc])!).Should().BeFalse();
        ((bool)typedEquals.Invoke(mBase, [mDiffType])!).Should().BeFalse();
        ((bool)typedEquals.Invoke(mBase, [mDiffLoc])!).Should().BeFalse();

        object.Equals(mBase, null).Should().BeFalse();
        mBase!.Equals("other").Should().BeFalse();
        mBase!.Equals(mSame).Should().BeTrue();
        mBase!.Equals(mDiffType).Should().BeFalse();

        mBase!.GetHashCode().Should().Be(mSame.GetHashCode());
        mBase.GetHashCode().Should().NotBe(mDiffHint.GetHashCode());
        mBase.GetHashCode().Should().NotBe(mDiffSrc.GetHashCode());
        mBase.GetHashCode().Should().NotBe(mDiffType.GetHashCode());

        // 2. Global namespace entity + exact XML doc comments
        var globalRes = RunGenerator("""
            using EricksonLopez.DapperExtensions;

            [SqlEntity]
            public partial class GlobalOrder
            {
                public int Id { get; set; }
            }
            """);
        globalRes.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Should().BeEmpty();
        var globalSrc = globalRes.GeneratedSources.Should().ContainSingle().Subject;
        globalSrc.HintName.Should().Be("Global_GlobalOrder_SqlEntityMapper.g.cs");
        var globalText = globalSrc.SourceText.ToString();
        globalText.Should().NotContain("namespace ");
        globalText.Should().Contain("/// <returns>A delegate that reads and populates a <see cref=\"GlobalOrder\"/> instance from an <see cref=\"IDataReader\"/> row.</returns>");
        globalText.Should().Contain("/// Reads and populates a new instance of <see cref=\"GlobalOrder\"/> from an open <see cref=\"IDataReader\"/>.");
        globalText.Should().Contain("/// <param name=\"reader\">The open <see cref=\"IDataReader\"/> positioned at the row to hydrate.</param>");
        globalText.Should().Contain("/// <returns>A populated <see cref=\"GlobalOrder\"/> instance.</returns>");
        globalText.Should().Contain("/// <exception cref=\"ArgumentNullException\"><paramref name=\"reader\"/> is <see langword=\"null\"/>.</exception>");

        // 3. Generic entity XML cref formatting
        var genericRes = RunGenerator("""
            using EricksonLopez.DapperExtensions;
            namespace GenXml;

            [SqlEntity]
            public partial class PairBox<TKey, TVal>
            {
                public TKey Key { get; set; } = default!;
                public TVal Val { get; set; } = default!;
            }
            """);
        var genericSrc = genericRes.GeneratedSources.Should().ContainSingle().Subject;
        genericSrc.HintName.Should().Be("GenXml_PairBox_Arity2_SqlEntityMapper.g.cs");
        genericSrc.SourceText.ToString().Should().Contain("<see cref=\"PairBox{TKey, TVal}\"/>");

        // 4. Abstract and static partial types decorated with [SqlEntity] emit EL_DAP002 and zero generated sources
        var abstractRes = RunGenerator("""
            using EricksonLopez.DapperExtensions;
            namespace InvalidEntities;
            [SqlEntity]
            public abstract partial class AbstractBad { public int Id { get; set; } }
            """);
        abstractRes.GeneratedSources.Should().BeEmpty();
        var absDiag = abstractRes.Diagnostics.Should().ContainSingle(d => d.Id == SqlEntityGenerator.NonPartialDiagnosticId).Subject;
        absDiag.Descriptor.HelpLinkUri.Should().Be("https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/analyzers.md#el_dap002");

        var staticRes = RunGenerator("""
            using EricksonLopez.DapperExtensions;
            namespace InvalidEntities;
            [SqlEntity]
            public static partial class StaticBad { }
            """);
        staticRes.GeneratedSources.Should().BeEmpty();
        staticRes.Diagnostics.Should().ContainSingle(d => d.Id == SqlEntityGenerator.NonPartialDiagnosticId);

        // 5. Primary constructor combined with init-only property
        var primaryInitRes = RunGenerator("""
            using EricksonLopez.DapperExtensions;
            namespace PrimaryInitNs;

            [SqlEntity]
            public partial class PrimaryWithInit(int id)
            {
                public int Id { get; } = id;
                public string Label { get; init; } = string.Empty;
            }
            """);
        var piCode = primaryInitRes.GeneratedSources.Should().ContainSingle().Subject.SourceText.ToString();
        piCode.Should().Contain("var instance = new PrimaryWithInit(__ctor_id)");
        piCode.Should().Contain("Label = __init_Label,");

        using var ms = new MemoryStream();
        primaryInitRes.OutputCompilation.Emit(ms).Success.Should().BeTrue();
        ms.Seek(0, SeekOrigin.Begin);
        var piAsm = Assembly.Load(ms.ToArray());
        var piType = piAsm.GetType("PrimaryInitNs.PrimaryWithInit")!;
        using var dt = new DataTable();
        dt.Columns.Add("id", typeof(int));
        dt.Columns.Add("Label", typeof(string));
        dt.Rows.Add(77, "hydrated");
        using var reader = dt.CreateDataReader();
        reader.Read().Should().BeTrue();
        var hydrated = piType.GetMethod("ReadFromDataReader")!.Invoke(null, [reader])!;
        piType.GetProperty("Id")!.GetValue(hydrated).Should().Be(77);
        piType.GetProperty("Label")!.GetValue(hydrated).Should().Be("hydrated");
    }
}
