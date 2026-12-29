// Copyright © Erickson Lopez. MIT License.
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using EricksonLopez.SqlBuilder.Abstractions;

namespace EricksonLopez.DapperExtensions.Showcase.Infrastructure;

internal sealed class ShowcaseParameterManager : IParameterManager
{
    private readonly Dictionary<string, object?> _params = new();

    public string Add(object? value)
    {
        var name = $"@p{_params.Count}";
        _params[name] = value;
        return name;
    }

    public string AddNamed(string name, object? value)
    {
        _params[name] = value;
        return name;
    }

    public IReadOnlyDictionary<string, object?> GetParameters() => _params;
}

internal sealed class ShowcaseSqlCompiler : ISqlCompiler
{
    [RequiresDynamicCode("Showcase compiler")]
    [RequiresUnreferencedCode("Showcase compiler")]
    public SqlResult Compile(ISqlQuery query) => query.Build(this);

    [RequiresDynamicCode("Showcase compiler")]
    [RequiresUnreferencedCode("Showcase compiler")]
    public SqlResult Compile(ISqlQuery query, IParameterManager? existingParameters) => query.Build(this);

    public string Escape(string identifier) => $"\"{identifier}\"";
    public string EscapeIdentifier(string identifier) => $"\"{identifier}\"";
    public IParameterManager CreateParameterManager() => new ShowcaseParameterManager();
    public bool SupportsCapability(ProviderCapability capability) => true;
}
