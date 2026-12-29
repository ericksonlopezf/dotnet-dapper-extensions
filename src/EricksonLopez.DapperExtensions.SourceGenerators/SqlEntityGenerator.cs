// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace EricksonLopez.DapperExtensions.SourceGenerators;

/// <summary>
/// Generates zero-reflection Native AOT reader mappers for types decorated with the <c>SqlEntityAttribute</c>.
/// </summary>
[Generator]
public class SqlEntityGenerator : IIncrementalGenerator
{
    private const string _sqlEntityAttributeMetadataName = "EricksonLopez.DapperExtensions.SqlEntityAttribute";

    /// <summary>
    /// Diagnostic identifier emitted when a type decorated with <c>[SqlEntity]</c> is not declared <c>partial</c> or cannot be instantiated.
    /// </summary>
    public const string NonPartialDiagnosticId = "EL_DAP002";

    private static readonly DiagnosticDescriptor _nonPartialRule = new(
        id: NonPartialDiagnosticId,
        title: "Types decorated with [SqlEntity] must be partial and non-abstract",
        messageFormat: "Type '{0}' decorated with [SqlEntity] must be declared 'partial' (including all enclosing types) and must not be abstract or static",
        category: "SourceGeneration",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        helpLinkUri: "https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/analyzers.md#el_dap002");

    /// <summary>
    /// Determines whether a syntax node is a candidate for source generation.
    /// </summary>
    /// <param name="node">The syntax node to inspect.</param>
    /// <returns><see langword="true"/> if the node is a type declaration with attributes; otherwise, <see langword="false"/>.</returns>
    public static bool IsSyntaxTargetForGeneration(SyntaxNode node)
        => node is TypeDeclarationSyntax tds && tds.AttributeLists.Count > 0;

    /// <inheritdoc/>
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        IncrementalValuesProvider<SqlEntityTargetModel?> entityModels = context.SyntaxProvider
            .ForAttributeWithMetadataName(
                fullyQualifiedMetadataName: _sqlEntityAttributeMetadataName,
                predicate: static (node, _) => IsSyntaxTargetForGeneration(node),
                transform: static (ctx, ct) => ExtractEntityModel(ctx, ct))
            .Where(static model => model is not null);

        context.RegisterSourceOutput(entityModels, static (spc, model) =>
        {
            spc.CancellationToken.ThrowIfCancellationRequested();
            if (model is null)
            {
                return;
            }

            if (model.DiagnosticLocation is not null)
            {
                spc.ReportDiagnostic(Diagnostic.Create(_nonPartialRule, model.DiagnosticLocation, model.TypeDisplayName));
                return;
            }

            spc.AddSource(model.HintName, SourceText.From(model.GeneratedSource, Encoding.UTF8));
        });
    }

    private static SqlEntityTargetModel? ExtractEntityModel(GeneratorAttributeSyntaxContext ctx, System.Threading.CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        if (ctx.TargetSymbol is not INamedTypeSymbol typeSymbol ||
            typeSymbol.TypeKind == TypeKind.Error ||
            string.IsNullOrWhiteSpace(typeSymbol.Name))
        {
            return null;
        }

        // Verify syntax has no broken empty identifier and all declarations/enclosing types are partial
        if (ctx.TargetNode is not TypeDeclarationSyntax targetSyntax ||
            string.IsNullOrWhiteSpace(targetSyntax.Identifier.ValueText) ||
            targetSyntax.Identifier.IsMissing)
        {
            return null;
        }

        bool isPartialAndInstantiable = !typeSymbol.IsAbstract && !typeSymbol.IsStatic && IsAllPartial(typeSymbol, ct);
        if (!isPartialAndInstantiable)
        {
            return new SqlEntityTargetModel(
                hintName: string.Empty,
                generatedSource: string.Empty,
                typeDisplayName: typeSymbol.Name,
                diagnosticLocation: targetSyntax.Identifier.GetLocation());
        }

        var nsPrefix = typeSymbol.ContainingNamespace.IsGlobalNamespace
            ? "Global"
            : typeSymbol.ContainingNamespace.ToDisplayString().Replace('.', '_');
        var containingPrefix = GetContainingTypePrefix(typeSymbol);
        var aritySuffix = typeSymbol.Arity > 1 ? $"_Arity{typeSymbol.Arity}" : string.Empty;
        var hintName = $"{nsPrefix}_{containingPrefix}{typeSymbol.Name}{aritySuffix}_SqlEntityMapper.g.cs";
        var generatedCode = GenerateMapperForType(typeSymbol);

        return new SqlEntityTargetModel(
            hintName: hintName,
            generatedSource: generatedCode,
            typeDisplayName: typeSymbol.Name,
            diagnosticLocation: null);
    }

    private static bool IsAllPartial(INamedTypeSymbol symbol, System.Threading.CancellationToken ct)
    {
        INamedTypeSymbol? current = symbol;
        while (current is not null)
        {
            foreach (var syntaxRef in current.DeclaringSyntaxReferences)
            {
                if (syntaxRef.GetSyntax(ct) is TypeDeclarationSyntax tds &&
                    !tds.Modifiers.Any(static m => m.IsKind(SyntaxKind.PartialKeyword)))
                {
                    return false;
                }
            }

            current = current.ContainingType;
        }

        return true;
    }

    private static string GetContainingTypePrefix(INamedTypeSymbol typeSymbol)
    {
        if (typeSymbol.ContainingType is null)
            return string.Empty;

        var stack = new Stack<string>();
        var current = typeSymbol.ContainingType;
        while (current is not null)
        {
            stack.Push(current.Name);
            current = current.ContainingType;
        }

        return string.Join("_", stack) + "_";
    }

    private static string GetTypeDeclarationHeader(INamedTypeSymbol symbol)
    {
        var kind = symbol.TypeKind == TypeKind.Struct ? "struct" : "class";
        var recordPrefix = symbol.IsRecord ? "record " : string.Empty;
        var typeParams = symbol.TypeParameters.Length > 0
            ? "<" + string.Join(", ", symbol.TypeParameters.Select(tp => tp.Name)) + ">"
            : string.Empty;
        return $"partial {recordPrefix}{kind} {symbol.Name}{typeParams}";
    }

    private static string GetTypeDisplayNameWithTypeParameters(INamedTypeSymbol symbol)
    {
        var typeParams = symbol.TypeParameters.Length > 0
            ? "<" + string.Join(", ", symbol.TypeParameters.Select(tp => tp.Name)) + ">"
            : string.Empty;
        return $"{symbol.Name}{typeParams}";
    }

    private static List<IPropertySymbol> GetHydratableProperties(INamedTypeSymbol typeSymbol)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var collected = new List<IPropertySymbol>();
        var hierarchy = new Stack<INamedTypeSymbol>();

        INamedTypeSymbol? cursor = typeSymbol;
        while (cursor is not null && cursor.SpecialType != SpecialType.System_Object && cursor.SpecialType != SpecialType.System_ValueType)
        {
            hierarchy.Push(cursor);
            cursor = cursor.BaseType;
        }

        // Collect derived-most overrides without duplicates while preserving base-then-derived declaration order
        var overridesByName = new Dictionary<string, IPropertySymbol>(StringComparer.Ordinal);
        foreach (var level in hierarchy)
        {
            foreach (var prop in level.GetMembers().OfType<IPropertySymbol>())
            {
                if (prop.DeclaredAccessibility == Accessibility.Public &&
                    !prop.IsStatic &&
                    !prop.IsReadOnly &&
                    !prop.IsIndexer &&
                    prop.GetMethod is not null &&
                    prop.SetMethod is not null &&
                    prop.SetMethod.DeclaredAccessibility == Accessibility.Public)
                {
                    overridesByName[prop.Name] = prop;
                    if (seen.Add(prop.Name))
                    {
                        collected.Add(prop);
                    }
                }
            }
        }

        for (int i = 0; i < collected.Count; i++)
        {
            collected[i] = overridesByName[collected[i].Name];
        }

        return collected;
    }

    private static string GenerateMapperForType(INamedTypeSymbol typeSymbol)
    {
        var namespaceName = typeSymbol.ContainingNamespace.IsGlobalNamespace
            ? null
            : typeSymbol.ContainingNamespace.ToDisplayString();

        var typeName = GetTypeDisplayNameWithTypeParameters(typeSymbol);
        var typeHeader = GetTypeDeclarationHeader(typeSymbol);

        var containingTypes = new Stack<INamedTypeSymbol>();
        var parent = typeSymbol.ContainingType;
        while (parent is not null)
        {
            containingTypes.Push(parent);
            parent = parent.ContainingType;
        }

        var properties = GetHydratableProperties(typeSymbol);

        bool hasParameterlessCtor = typeSymbol.TypeKind == TypeKind.Struct ||
            typeSymbol.InstanceConstructors.Any(static c =>
                !c.IsStatic &&
                c.Parameters.Length == 0 &&
                c.DeclaredAccessibility is Accessibility.Public or Accessibility.Internal or Accessibility.Private);

        IMethodSymbol? primaryCtor = !hasParameterlessCtor
            ? typeSymbol.InstanceConstructors
                .Where(static c => !c.IsStatic && c.DeclaredAccessibility is Accessibility.Public or Accessibility.Internal)
                .OrderByDescending(static c => c.Parameters.Length)
                .FirstOrDefault()
            : null;

        var ctorParamNames = new HashSet<string>(
            primaryCtor?.Parameters.Select(static p => p.Name) ?? Enumerable.Empty<string>(),
            StringComparer.OrdinalIgnoreCase);

        var initProperties = properties
            .Where(p => !ctorParamNames.Contains(p.Name) && (p.SetMethod!.IsInitOnly || p.IsRequired))
            .ToList();
        var setProperties = properties
            .Where(p => !ctorParamNames.Contains(p.Name) && !p.SetMethod!.IsInitOnly && !p.IsRequired)
            .ToList();

        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated/>");
        sb.AppendLine("#nullable enable");
        sb.AppendLine("using System;");
        sb.AppendLine("using System.Data;");
        sb.AppendLine("using EricksonLopez.DapperExtensions.MultiMap;");
        sb.AppendLine();

        if (!string.IsNullOrEmpty(namespaceName))
        {
            sb.AppendLine($"namespace {namespaceName};");
            sb.AppendLine();
        }

        int outerCount = containingTypes.Count;
        foreach (var outerType in containingTypes)
        {
            sb.AppendLine(GetTypeDeclarationHeader(outerType));
            sb.AppendLine("{");
        }

        if (hasParameterlessCtor)
        {
            sb.AppendLine($"{typeHeader} : IDataReaderMapper<{typeName}>");
        }
        else
        {
            sb.AppendLine(typeHeader);
        }

        sb.AppendLine("{");

        var crefTypeName = typeSymbol.TypeParameters.Length > 0
            ? $"{typeSymbol.Name}{{{string.Join(", ", typeSymbol.TypeParameters.Select(static tp => tp.Name))}}}"
            : typeSymbol.Name;

        // Factory method required by MultiMapBuilder AOT path
        sb.AppendLine("    /// <summary>");
        sb.AppendLine("    /// Returns a zero-reflection source-generated factory delegate for Native AOT multi-mapping.");
        sb.AppendLine("    /// </summary>");
        sb.AppendLine($"    /// <returns>A delegate that reads and populates a <see cref=\"{crefTypeName}\"/> instance from an <see cref=\"IDataReader\"/> row.</returns>");
        sb.AppendLine("    public static Func<IDataReader, object> GetMultiMapReaderFactory()");
        sb.AppendLine("    {");
        sb.AppendLine("        return static reader => ReadFromDataReader(reader);");
        sb.AppendLine("    }");
        sb.AppendLine();

        sb.AppendLine("    /// <summary>");
        sb.AppendLine($"    /// Reads and populates a new instance of <see cref=\"{crefTypeName}\"/> from an open <see cref=\"IDataReader\"/>.");
        sb.AppendLine("    /// </summary>");
        sb.AppendLine("    /// <param name=\"reader\">The open <see cref=\"IDataReader\"/> positioned at the row to hydrate.</param>");
        sb.AppendLine($"    /// <returns>A populated <see cref=\"{crefTypeName}\"/> instance.</returns>");
        sb.AppendLine("    /// <exception cref=\"ArgumentNullException\"><paramref name=\"reader\"/> is <see langword=\"null\"/>.</exception>");
        sb.AppendLine($"    public static {typeName} ReadFromDataReader(IDataReader reader)");
        sb.AppendLine("    {");
        sb.AppendLine("        ArgumentNullException.ThrowIfNull(reader);");

        if (primaryCtor is not null)
        {
            foreach (var param in primaryCtor.Parameters)
            {
                var paramName = param.Name;
                var paramType = param.Type.ToDisplayString();
                var conversionExpr = BuildConversionExpression(param.Type);

                sb.AppendLine($"        {paramType} __ctor_{paramName} = default!;");
                sb.AppendLine("        {");
                sb.AppendLine($"            var ordinal = TryGetOrdinal(reader, \"{paramName}\");");
                sb.AppendLine("            if (ordinal >= 0 && !reader.IsDBNull(ordinal))");
                sb.AppendLine("            {");
                sb.AppendLine("                var rawValue = reader.GetValue(ordinal);");
                sb.AppendLine($"                __ctor_{paramName} = {conversionExpr};");
                sb.AppendLine("            }");
                sb.AppendLine("        }");
            }
        }

        foreach (var prop in initProperties)
        {
            var propName = prop.Name;
            var propType = prop.Type.ToDisplayString();
            var conversionExpr = BuildConversionExpression(prop.Type);

            sb.AppendLine($"        {propType} __init_{propName} = default!;");
            sb.AppendLine("        {");
            sb.AppendLine($"            var ordinal = TryGetOrdinal(reader, \"{propName}\");");
            sb.AppendLine("            if (ordinal >= 0 && !reader.IsDBNull(ordinal))");
            sb.AppendLine("            {");
            sb.AppendLine("                var rawValue = reader.GetValue(ordinal);");
            sb.AppendLine($"                __init_{propName} = {conversionExpr};");
            sb.AppendLine("            }");
            sb.AppendLine("        }");
        }

        var ctorArgs = primaryCtor is not null
            ? string.Join(", ", primaryCtor.Parameters.Select(static p => $"__ctor_{p.Name}"))
            : string.Empty;

        if (initProperties.Count == 0)
        {
            sb.AppendLine($"        var instance = new {typeName}({ctorArgs});");
        }
        else
        {
            sb.AppendLine(primaryCtor is not null
                ? $"        var instance = new {typeName}({ctorArgs})"
                : $"        var instance = new {typeName}");
            sb.AppendLine("        {");
            foreach (var prop in initProperties)
            {
                sb.AppendLine($"            {prop.Name} = __init_{prop.Name},");
            }

            sb.AppendLine("        };");
        }

        foreach (var prop in setProperties)
        {
            var propName = prop.Name;
            var conversionExpr = BuildConversionExpression(prop.Type);

            sb.AppendLine("        {");
            sb.AppendLine($"            var ordinal = TryGetOrdinal(reader, \"{propName}\");");
            sb.AppendLine("            if (ordinal >= 0 && !reader.IsDBNull(ordinal))");
            sb.AppendLine("            {");
            sb.AppendLine("                var rawValue = reader.GetValue(ordinal);");
            sb.AppendLine($"                instance.{propName} = {conversionExpr};");
            sb.AppendLine("            }");
            sb.AppendLine("        }");
        }

        sb.AppendLine("        return instance;");
        sb.AppendLine("    }");

        if (hasParameterlessCtor)
        {
            sb.AppendLine();
            sb.AppendLine("    /// <inheritdoc/>");
            sb.AppendLine($"    public {typeName} Map(IDataReader reader) => ReadFromDataReader(reader);");
        }

        sb.AppendLine();
        sb.AppendLine("    private static int TryGetOrdinal(global::System.Data.IDataReader reader, string columnName)");
        sb.AppendLine("    {");
        sb.AppendLine("        int fieldCount = reader.FieldCount;");
        sb.AppendLine("        if (fieldCount <= 0)");
        sb.AppendLine("        {");
        sb.AppendLine("            return -1;");
        sb.AppendLine("        }");
        sb.AppendLine();
        sb.AppendLine("        int normalizedMatch = -1;");
        sb.AppendLine("        for (int i = 0; i < fieldCount; i++)");
        sb.AppendLine("        {");
        sb.AppendLine("            string candidate = reader.GetName(i);");
        sb.AppendLine("            if (string.Equals(candidate, columnName, global::System.StringComparison.OrdinalIgnoreCase))");
        sb.AppendLine("            {");
        sb.AppendLine("                return i;");
        sb.AppendLine("            }");
        sb.AppendLine();
        sb.AppendLine("            if (normalizedMatch < 0 && EqualsNormalized(candidate, columnName))");
        sb.AppendLine("            {");
        sb.AppendLine("                normalizedMatch = i;");
        sb.AppendLine("            }");
        sb.AppendLine("        }");
        sb.AppendLine();
        sb.AppendLine("        return normalizedMatch;");
        sb.AppendLine("    }");
        sb.AppendLine();
        sb.AppendLine("    private static bool EqualsNormalized(string candidate, string propertyName)");
        sb.AppendLine("    {");
        sb.AppendLine("        int ci = 0;");
        sb.AppendLine("        int pi = 0;");
        sb.AppendLine("        while (ci < candidate.Length && pi < propertyName.Length)");
        sb.AppendLine("        {");
        sb.AppendLine("            if (candidate[ci] == '_') { ci++; continue; }");
        sb.AppendLine("            if (propertyName[pi] == '_') { pi++; continue; }");
        sb.AppendLine("            if (char.ToUpperInvariant(candidate[ci]) != char.ToUpperInvariant(propertyName[pi]))");
        sb.AppendLine("            {");
        sb.AppendLine("                return false;");
        sb.AppendLine("            }");
        sb.AppendLine("            ci++;");
        sb.AppendLine("            pi++;");
        sb.AppendLine("        }");
        sb.AppendLine("        while (ci < candidate.Length && candidate[ci] == '_') ci++;");
        sb.AppendLine("        while (pi < propertyName.Length && propertyName[pi] == '_') pi++;");
        sb.AppendLine("        return ci == candidate.Length && pi == propertyName.Length;");
        sb.AppendLine("    }");
        sb.AppendLine();
        sb.AppendLine("    private static TEnum ParseEnumValue<TEnum>(object rawValue) where TEnum : struct, global::System.Enum");
        sb.AppendLine("    {");
        sb.AppendLine("        if (rawValue is TEnum directVal) return directVal;");
        sb.AppendLine("        bool isFlags = typeof(TEnum).IsDefined(typeof(global::System.FlagsAttribute), inherit: false);");
        sb.AppendLine("        if (rawValue is string strVal)");
        sb.AppendLine("        {");
        sb.AppendLine("            var parsed = global::System.Enum.Parse<TEnum>(strVal, ignoreCase: true);");
        sb.AppendLine("            if (global::System.Enum.IsDefined(parsed) || (isFlags && parsed.ToString().Length > 0 && !char.IsDigit(parsed.ToString()[0]) && parsed.ToString()[0] != '-'))");
        sb.AppendLine("            {");
        sb.AppendLine("                return parsed;");
        sb.AppendLine("            }");
        sb.AppendLine("            throw new global::System.ArgumentException($\"Value '{rawValue}' is not a defined member of enum '{typeof(TEnum).Name}'.\");");
        sb.AppendLine("        }");
        sb.AppendLine("        var underlying = global::System.Enum.GetUnderlyingType(typeof(TEnum));");
        sb.AppendLine("        var numeric = rawValue.GetType() == underlying ? rawValue : global::System.Convert.ChangeType(rawValue, underlying, global::System.Globalization.CultureInfo.InvariantCulture);");
        sb.AppendLine("        var converted = (TEnum)global::System.Enum.ToObject(typeof(TEnum), numeric);");
        sb.AppendLine("        if (global::System.Enum.IsDefined(converted) || (isFlags && converted.ToString().Length > 0 && !char.IsDigit(converted.ToString()[0]) && converted.ToString()[0] != '-'))");
        sb.AppendLine("        {");
        sb.AppendLine("            return converted;");
        sb.AppendLine("        }");
        sb.AppendLine("        throw new global::System.ArgumentException($\"Value '{rawValue}' is not a defined member of enum '{typeof(TEnum).Name}'.\");");
        sb.AppendLine("    }");
        sb.AppendLine("}");

        for (int i = 0; i < outerCount; i++)
        {
            sb.AppendLine("}");
        }

        return sb.ToString();
    }

    private static string BuildConversionExpression(ITypeSymbol type)
    {
        var propType = type.ToDisplayString();
        ITypeSymbol underlyingSymbol = (type is INamedTypeSymbol named &&
            named.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T &&
            named.TypeArguments.Length == 1)
            ? named.TypeArguments[0]
            : type.WithNullableAnnotation(NullableAnnotation.NotAnnotated);

        var conversionType = underlyingSymbol.ToDisplayString();

        if (underlyingSymbol.TypeKind == TypeKind.Enum)
        {
            return $"({propType})ParseEnumValue<{conversionType}>(rawValue)";
        }

        return conversionType switch
        {
            "System.Guid" or "Guid" =>
                $"rawValue is {conversionType} directVal ? directVal : rawValue is string strVal ? global::System.Guid.Parse(strVal) : rawValue is byte[] bytesVal ? new global::System.Guid(bytesVal) : ({propType})global::System.Convert.ChangeType(rawValue, typeof({conversionType}), global::System.Globalization.CultureInfo.InvariantCulture)",
            "System.DateOnly" or "DateOnly" =>
                $"rawValue is {conversionType} directVal ? directVal : rawValue is global::System.DateTime dtVal ? global::System.DateOnly.FromDateTime(dtVal) : rawValue is global::System.DateTimeOffset dtoVal ? global::System.DateOnly.FromDateTime(dtoVal.DateTime) : rawValue is string strVal ? global::System.DateOnly.Parse(strVal, global::System.Globalization.CultureInfo.InvariantCulture) : ({propType})global::System.Convert.ChangeType(rawValue, typeof({conversionType}), global::System.Globalization.CultureInfo.InvariantCulture)",
            "System.TimeOnly" or "TimeOnly" =>
                $"rawValue is {conversionType} directVal ? directVal : rawValue is global::System.TimeSpan tsVal ? global::System.TimeOnly.FromTimeSpan(tsVal) : rawValue is global::System.DateTime dtVal ? global::System.TimeOnly.FromDateTime(dtVal) : rawValue is global::System.DateTimeOffset dtoVal ? global::System.TimeOnly.FromDateTime(dtoVal.DateTime) : rawValue is string strVal ? global::System.TimeOnly.Parse(strVal, global::System.Globalization.CultureInfo.InvariantCulture) : ({propType})global::System.Convert.ChangeType(rawValue, typeof({conversionType}), global::System.Globalization.CultureInfo.InvariantCulture)",
            "System.DateTimeOffset" or "DateTimeOffset" =>
                $"rawValue is {conversionType} directVal ? directVal : rawValue is global::System.DateTime dtVal ? (dtVal.Kind == global::System.DateTimeKind.Local ? new global::System.DateTimeOffset(dtVal) : new global::System.DateTimeOffset(dtVal, global::System.TimeSpan.Zero)) : rawValue is string strVal ? global::System.DateTimeOffset.Parse(strVal, global::System.Globalization.CultureInfo.InvariantCulture, global::System.Globalization.DateTimeStyles.RoundtripKind) : ({propType})global::System.Convert.ChangeType(rawValue, typeof({conversionType}), global::System.Globalization.CultureInfo.InvariantCulture)",
            "decimal" or "System.Decimal" =>
                $"rawValue is {conversionType} directVal ? directVal : rawValue is string strVal ? decimal.Parse(strVal, global::System.Globalization.NumberStyles.Any, global::System.Globalization.CultureInfo.InvariantCulture) : ({propType})global::System.Convert.ChangeType(rawValue, typeof({conversionType}), global::System.Globalization.CultureInfo.InvariantCulture)",
            _ =>
                $"rawValue is {conversionType} directVal ? directVal : ({propType})global::System.Convert.ChangeType(rawValue, typeof({conversionType}), global::System.Globalization.CultureInfo.InvariantCulture)"
        };
    }

    private sealed class SqlEntityTargetModel : IEquatable<SqlEntityTargetModel>
    {
        public SqlEntityTargetModel(string hintName, string generatedSource, string typeDisplayName, Location? diagnosticLocation)
        {
            HintName = hintName;
            GeneratedSource = generatedSource;
            TypeDisplayName = typeDisplayName;
            DiagnosticLocation = diagnosticLocation;
        }

        public string HintName { get; }
        public string GeneratedSource { get; }
        public string TypeDisplayName { get; }
        public Location? DiagnosticLocation { get; }

        public bool Equals(SqlEntityTargetModel? other)
        {
            if (other is null) return false;
            if (ReferenceEquals(this, other)) return true;

            return string.Equals(HintName, other.HintName, StringComparison.Ordinal) &&
                   string.Equals(GeneratedSource, other.GeneratedSource, StringComparison.Ordinal) &&
                   string.Equals(TypeDisplayName, other.TypeDisplayName, StringComparison.Ordinal) &&
                   Equals(DiagnosticLocation, other.DiagnosticLocation);
        }

        public override bool Equals(object? obj) => obj is SqlEntityTargetModel other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = 17;
                hash = (hash * 31) + StringComparer.Ordinal.GetHashCode(HintName);
                hash = (hash * 31) + StringComparer.Ordinal.GetHashCode(GeneratedSource);
                hash = (hash * 31) + StringComparer.Ordinal.GetHashCode(TypeDisplayName);
                return hash;
            }
        }
    }
}
