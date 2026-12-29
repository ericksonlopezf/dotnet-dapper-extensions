// Copyright © Erickson Lopez. MIT License.
// NOTE: Benchmarks require a running PostgreSQL instance.
// Set the connection string via environment variable: BENCHMARK_PG_CONN
// Example: "Host=localhost;Database=benchdb;Username=postgres;Password=postgres"
using BenchmarkDotNet.Running;

BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args);
