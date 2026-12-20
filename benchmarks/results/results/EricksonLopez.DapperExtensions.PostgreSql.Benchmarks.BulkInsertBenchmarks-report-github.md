```

BenchmarkDotNet v0.15.8, Linux Ubuntu 26.04.1 LTS (Resolute Raccoon)
Intel Xeon 6975P-C 2.82GHz, 1 CPU, 4 logical and 2 physical cores
.NET SDK 10.0.405
  [Host] : .NET 10.0.16 (10.0.16, 10.0.1626.57010), X64 RyuJIT x86-64-v4

InvocationCount=1  IterationCount=3  UnrollFactor=1  
WarmupCount=1  

```
| Method              | RowCount | Mean | Error | Ratio | RatioSD | Alloc Ratio |
|-------------------- |--------- |-----:|------:|------:|--------:|------------:|
| &#39;Row-by-row INSERT&#39; | 100      |   NA |    NA |     ? |       ? |           ? |

Benchmarks with issues:
  BulkInsertBenchmarks.'Row-by-row INSERT': Job-FEWCWF(InvocationCount=1, IterationCount=3, UnrollFactor=1, WarmupCount=1) [RowCount=100]
