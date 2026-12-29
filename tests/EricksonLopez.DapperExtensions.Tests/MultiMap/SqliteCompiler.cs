// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Text;
using EricksonLopez.SqlBuilder;
using EricksonLopez.SqlBuilder.Abstractions;

namespace EricksonLopez.DapperExtensions.Tests.MultiMap;

internal sealed class SqliteTestParameterManager : IParameterManager
{
    private readonly Dictionary<string, object?> _parameters = new();

    public string Add(object? value)
    {
        var name = $"@p{_parameters.Count}";
        _parameters[name] = value;
        return name;
    }

    public string AddNamed(string name, object? value)
    {
        _parameters[name] = value;
        return name;
    }

    public IReadOnlyDictionary<string, object?> GetParameters() => _parameters;
}

internal sealed class SqliteCompiler : SqlCompilerBase
{
    protected override AotSqlRendererBase AotRenderer => throw new NotSupportedException();

    public override IParameterManager CreateParameterManager() => new SqliteTestParameterManager();

    public override void EscapeIdentifier(StringBuilder sb, ReadOnlySpan<char> identifier)
    {
        sb.Append('"');
        foreach (var ch in identifier)
        {
            if (ch == '"')
            {
                sb.Append("\"\"");
            }
            else
            {
                sb.Append(ch);
            }
        }

        sb.Append('"');
    }
}
