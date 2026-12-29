// Copyright © Erickson Lopez. MIT License.
using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;
using BenchmarkDotNet.Attributes;
using EricksonLopez.DapperExtensions.PostgreSql.TypeHandlers;
using Npgsql;

namespace EricksonLopez.DapperExtensions.PostgreSql.Benchmarks;

public sealed class TestPayload
{
    public string Name { get; set; } = "Test";

    public int Value { get; set; } = 42;

    public bool IsActive { get; set; } = true;
}

[JsonSerializable(typeof(TestPayload))]
internal sealed partial class BenchJsonContext : JsonSerializerContext
{
}

[MemoryDiagnoser]
public class JsonbBenchmarks
{
    private JsonbTypeHandler<TestPayload> _reflectionHandler = null!;
    private JsonbTypeHandler<TestPayload> _aotHandler = null!;
    private NpgsqlParameter _parameter = null!;
    private TestPayload _payload = null!;
    private string _json = string.Empty;

    [GlobalSetup]
    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Benchmark intentionally compares reflection vs JsonTypeInfo<T> modes.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Benchmark intentionally compares reflection vs JsonTypeInfo<T> modes.")]
    public void Setup()
    {
        _reflectionHandler = new JsonbTypeHandler<TestPayload>();
        _aotHandler = new JsonbTypeHandler<TestPayload>(BenchJsonContext.Default.TestPayload);
        _parameter = new NpgsqlParameter();
        _payload = new TestPayload();

        _aotHandler.SetValue(_parameter, _payload);
        _json = _parameter.Value?.ToString() ?? "{}";
    }

    [Benchmark(Baseline = true)]
    public object? JsonbTypeHandler_Serialize_Performance()
    {
        _reflectionHandler.SetValue(_parameter, _payload);
        return _parameter.Value;
    }

    [Benchmark]
    public object? JsonbTypeHandler_AotSerialize_Performance()
    {
        _aotHandler.SetValue(_parameter, _payload);
        return _parameter.Value;
    }

    [Benchmark]
    public TestPayload? JsonbTypeHandler_Deserialize_Performance()
        => _reflectionHandler.Parse(_json);

    [Benchmark]
    public TestPayload? JsonbTypeHandler_AotDeserialize_Performance()
        => _aotHandler.Parse(_json);
}
