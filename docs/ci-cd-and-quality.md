# CI/CD, Build & Quality Engineering — EricksonLopez.DapperExtensions

Comprehensive documentation of the build automation, continuous integration, continuous delivery (CI/CD), quality gates, and supply chain security infrastructure for **EricksonLopez.DapperExtensions**.

---

## 1. DevSecOps CI/CD Pipeline Architecture

```mermaid
flowchart TD
    subgraph DeveloperWorkflow ["Developer Workflow"]
        Dev["Developer Commit"] --> Branch{"Branch Target"}
        Branch -->|"Push / PR"| DevBranch["develop / feature/*"]
        Branch -->|Merge| MainBranch["main"]
    end

    subgraph ContinuousIntegration ["CI Pipeline (ci.yml -> dotnet-build-test.yml)"]
        DevBranch --> Restore["1. dotnet restore"]
        Restore --> SNK["2. Restore SNK Key (SNK_KEY)"]
        SNK --> Build["3. dotnet build -c Release (TreatWarningsAsErrors)"]
        Build --> SonarBeg["4. SonarScanner Begin (SONAR_TOKEN)"]
        SonarBeg --> Test["5. dotnet test (XPlat OpenCover & Cobertura)"]
        Test --> SonarEnd["6. SonarScanner End"]
        SonarEnd --> Codecov["7. Upload Coverage to Codecov (CODECOV_TOKEN)"]
        Test --> Artifacts["8. Upload test-results.trx"]
    end

    subgraph MutationTestingGate ["Mutation Testing Gate (mutation-testing.yml)"]
        Cron["Weekly Cron / Dispatch"] --> Matrix["Matrix: 12 Packages"]
        Matrix --> Stryker["Stryker.NET (Threshold: Break >= 95%)"]
        Stryker --> Record["record-stryker-result.js"]
        Record --> SummaryGate["Consolidated Quality Gate"]
        SummaryGate --> CommitStatus["Commit Status: mutation-testing/stryker"]
    end

    subgraph ContinuousDelivery ["Release & Delivery (release-please.yml -> publish.yml)"]
        MainBranch --> ReleasePlease["Release Please Action v4"]
        ReleasePlease -->|Creates Release PR| ReleasePR["Release PR (SemVer Bump)"]
        ReleasePR -->|Merged| ReleaseTag["Tag: vX.Y.Z + GitHub Release"]
        ReleaseTag --> TriggerPublish["Trigger publish.yml via Dispatch"]
        
        TriggerPublish --> VerifyGate["verify-mutation-gate.js (Freshness <= 7d, Zero src/ drift, Score >= 95%)"]
        VerifyGate --> Pack["dotnet pack (12 Packages)"]
        Pack --> Attest["actions/attest-build-provenance (Sigstore OIDC)"]
        Attest --> NuGetLogin["NuGet/login@8d196754... v1.2.0 (OIDC)"]
        NuGetLogin --> Push["dotnet nuget push --skip-duplicate"]
        Push --> NuGetOrg[("NuGet.org Official Gallery")]
    end
```

---

## 2. GitHub Actions Workflows Breakdown

| Pipeline Name | Workflow File | Trigger | Primary Purpose |
|---|---|---|---|
| **Main CI** | `ci.yml` | `push`, `pull_request` (`main`, `develop`) | Fast PR feedback: builds, tests, coverage, NativeAOT smoke test |
| **Reusable Build & Test** | `dotnet-build-test.yml` | `workflow_call` | Build, test, coverage, SonarCloud analysis |
| **NativeAOT Smoke Test** | `aot-smoke-test.yml` | `push`/`PR`, `workflow_call`, `workflow_dispatch` | Publish & execute NativeAOT binary (`PublishAot=true`) |
| **Publish NuGet** | `publish.yml` | `push v*.*.*` tag, `workflow_dispatch` | Pack + Sigstore Attest + OIDC login + publish to NuGet.org |
| **Release Please** | `release-please.yml` | `push` (`main`) | Conventional Commits versioning, release PRs, dispatches publish |
| **Mutation Testing** | `mutation-testing.yml` | Schedule Mon 04:00 UTC, `workflow_dispatch` | 12-package Stryker mutation matrix & consolidated quality gate |
| **Benchmark Regression Gate** | `benchmark-regression-gate.yml` | `pull_request`, `workflow_dispatch` | Evaluates PR BenchmarkDotNet performance vs baseline (5% threshold) |
| **On-Demand Benchmarks** | `benchmarks.yml` | `workflow_call`, `workflow_dispatch` | Runs BenchmarkDotNet suite against containerized PostgreSQL |
| **Weekly Deep Benchmarks** | `weekly-benchmarks.yml` | Schedule Sun 02:00 UTC, `workflow_dispatch` | Deep .NET 10 LTS benchmark run committing baseline to `main` |
| **Repository Compliance** | `repo-compliance.yml` | `push`/`PR` (`main`, `develop`), `workflow_dispatch` | Architecture, licensing, and compliance invariants verification |

---

### 1. `ci.yml` — Continuous Integration Orchestrator
- **File:** `.github/workflows/ci.yml`
- **Triggers:** `push` and `pull_request` on `main` and `develop` branches.
- **Jobs:**
  - `build-and-test`: Invokes `dotnet-build-test.yml`.
  - `aot-smoke-test`: Invokes `aot-smoke-test.yml`.
- **Secrets Forwarded:**
  - `SNK_KEY`: Base64-encoded Strong Name Key for assembly signing.
  - `CODECOV_TOKEN`: Codecov repository upload token.
  - `SONAR_TOKEN`: SonarCloud project analysis token.

---

### 2. `dotnet-build-test.yml` — Reusable Build & Test Workflow
- **File:** `.github/workflows/dotnet-build-test.yml`
- **Trigger:** `workflow_call`
- **Inputs:**
  - `dotnet-version`: .NET SDK version (default: `10.0.x`).
  - `test-filter`: Test filter expression (e.g. `Category!=Integration`).
  - `test-project`: Specific test project path (leave empty for all).
  - `upload-coverage`: Boolean flag to upload Codecov coverage (default: `true`).
  - `artifact-name`: Artifact name for test results (default: `test-results`).
- **Secrets:** `SNK_KEY`, `CODECOV_TOKEN`, `SONAR_TOKEN`.
- **Steps:**
  1. **Checkout**: Full Git history (`fetch-depth: 0`).
  2. **Setup .NET**: Installs .NET SDK `10.0.x`.
  3. **Verify / Restore Strong Name Key**: Uses committed `EricksonLopez.snk` (Standard 2A; optionally overwritten when `SNK_KEY` secret is provided) and `PublicSign=true` locally (`Directory.Build.props`).
  4. **Setup Java & SonarScanner**: Installs OpenJDK 17 and `dotnet-sonarscanner`.
  5. **SonarCloud Begin**: Configures exclusions for tests/benchmarks/generators.
  6. **Build (Release)**: `dotnet build EricksonLopez.DapperExtensions.slnx --configuration Release`.
  7. **Run Tests**: `dotnet test` collecting OpenCover and Cobertura coverage.
  8. **SonarCloud End**: Finalizes static analysis scan.
  9. **Upload Artifacts**: Saves `test-results.trx` and uploads coverage to Codecov.

---

### 3. `aot-smoke-test.yml` — NativeAOT Compilation & Execution Gate
- **File:** `.github/workflows/aot-smoke-test.yml`
- **Triggers:** `workflow_call`, `push`/`pull_request` on `main`/`develop`, `workflow_dispatch`.
- **Prerequisites Installed:** `clang`, `lld`, `zlib1g-dev`.
- **Execution:**
  1. Compiles solution in Release mode.
  2. Publishes `tests/EricksonLopez.DapperExtensions.AotSmokeTest` with `--runtime linux-x64 --self-contained -p:PublishAot=true -p:TreatWarningsAsErrors=true`.
  3. Treats any trimmer warnings (`IL2026`, `IL3050`) as fatal compilation errors.
  4. Executes the native binary `./aot-output/EricksonLopez.DapperExtensions.AotSmokeTest` and verifies exit code 0.

---

### 4. `mutation-testing.yml` — Stryker.NET Mutation Testing Matrix
- **File:** `.github/workflows/mutation-testing.yml`
- **Triggers:** Weekly cron schedule (`0 4 * * 1` — Mondays at 04:00 UTC) and `workflow_dispatch` (choice: `Basic`, `Standard`, `Advanced`).
- **Matrix Strategy:** Executes parallel Stryker runs across all 12 packages:
  - `Core` (`stryker-config.json`)
  - `Analyzers` (`stryker-analyzers-config.json`)
  - `DependencyInjection` (`stryker-dependencyinjection-config.json`)
  - `HealthChecks` (`stryker-healthchecks-config.json`)
  - `MariaDb` (`stryker-mariadb-config.json`)
  - `MySql` (`stryker-mysql-config.json`)
  - `OpenTelemetry` (`stryker-opentelemetry-config.json`)
  - `Oracle` (`stryker-oracle-config.json`)
  - `PostgreSql` (`stryker-postgresql-config.json`)
  - `SourceGenerators` (`stryker-sourcegenerators-config.json`)
  - `Sqlite` (`stryker-sqlite-config.json`)
  - `SqlServer` (`stryker-sqlserver-config.json`)
- **Threshold Policy (Single Source of Truth in `stryker-*.json`):**
  - **High:** $\ge 100\%$ (✅ High)
  - **Low:** $\ge 98\%$ (🟡 Low)
  - **Warn:** $\ge 95\%$ (🟠 Warning)
  - **Break:** $< 95\%$ (❌ Failed / Pipeline Exit Error)
- **Consolidated Gate (`mutation-gate-summary`):**
  - Downloads all summary JSON files and calculates weighted overall mutation score.
  - Appends Markdown table to `$GITHUB_STEP_SUMMARY`.
  - Posts GitHub Commit Status `mutation-testing/stryker` on target commit SHA.

---

### 5. `publish.yml` — Automated NuGet Packaging & Distribution
- **File:** `.github/workflows/publish.yml`
- **Triggers:** Manual tag push (`v*.*.*`) or `workflow_dispatch` triggered by `release-please.yml`.
- **Permissions:**
  - `id-token: write` (Sigstore OIDC & NuGet login)
  - `contents: write` (GitHub Release creation)
  - `attestations: write` (`actions/attest-build-provenance`)
  - `statuses: read`, `actions: read` (Stryker gate verification)
- **Quality Gate (`scripts/verify-mutation-gate.js`):**
  - Validates recent Stryker run ($\le 7$ days).
  - Enforces zero production code drift in `src/` since last mutation run.
  - Enforces mutation score $\ge 95\%$ break threshold.
- **Publish Flow:**
  1. Executes full test suite with coverage upload.
  2. Packs all 12 packages with resolved SemVer (`-p:VersionPrefix=$VERSION`).
  3. Generates **Sigstore Build Provenance Attestation** via `actions/attest-build-provenance@4d101475d8b20a2381f78447822ac1eab6504dd8` (`v4.2.2`).
  4. Authenticates to NuGet.org via short-lived OIDC (`NuGet/login@8d196754b4036150537f80ac539e15c2f1028841`, `v1.2.0`).
  5. Uses full keypair signing (`PublicSign=false`) during release packing (`EricksonLopez.snk` with optional `SNK_KEY` override).
  5. Pushes `.nupkg` packages to NuGet.org with `--skip-duplicate`.
  6. Creates official GitHub Release with release package inventory table.

---

### 6. `release-please.yml` — Automated Versioning & Release PRs
- **File:** `.github/workflows/release-please.yml`
- **Triggers:** Push to `main` branch.
- **Engine:** Google Release Please Action v4 with Conventional Commits parser.
- **Automation:**
  - Parses commits (`feat:`, `fix:`, `perf:`, `chore:`).
  - Maintains `Directory.Build.props` `<VersionPrefix>` and `.release-please-manifest.json`.
  - Generates/updates Release PRs and creates GitHub release tags (`vX.Y.Z`).
  - Dispatches `publish.yml` via GitHub Actions REST API.

---

### 7. `benchmark-regression-gate.yml` — PR Performance Regression Check
- **File:** `.github/workflows/benchmark-regression-gate.yml`
- **Triggers:** Pull Request to `main` or `develop` touching `src/**` or `benchmarks/**`, and `workflow_dispatch`.
- **Inputs:** `threshold` (default: `5` for +5% regression limit).
- **Execution:**
  1. Runs BenchmarkDotNet suite on PR head.
  2. Compares mean execution times against baseline JSON files in `benchmarks/results/` using `scripts/verify-benchmark-gate.ps1`.
  3. Fails CI if any benchmark regresses by more than `REGRESSION_THRESHOLD`% or violates the zero-heap allocation invariant (0 B allocated).
  4. Publishes Benchmark Regression Report to GitHub Step Summary.

---

### 8. `benchmarks.yml` — On-Demand Benchmark Suite
- **File:** `.github/workflows/benchmarks.yml`
- **Triggers:** `workflow_call`, `workflow_dispatch` (with `benchmark-filter` input).
- **Services:** `postgres:16-alpine` service container on port 5432.
- **Execution:** Runs `EricksonLopez.DapperExtensions.PostgreSql.Benchmarks` on .NET 10.0, exports JSON and Markdown results, and uploads artifacts.

---

### 9. `weekly-benchmarks.yml` — Weekly Deep Performance Review
- **File:** `.github/workflows/weekly-benchmarks.yml`
- **Triggers:** Scheduled cron (`0 2 * * 0` — Sundays at 02:00 UTC) and `workflow_dispatch`.
- **Services:** Containerized PostgreSQL 16 on port 5432.
- **Execution:**
  1. Runs deep BenchmarkDotNet review on the `.NET 10.0` (`net10.0`) runtime.
  2. Syncs generated Markdown and JSON results into `benchmarks/results/`.
  3. Commits updated benchmark baseline directly to `main` (`[skip ci]`).

---

### 10. `repo-compliance.yml` — Repository Architecture & Rule Compliance
- **File:** `.github/workflows/repo-compliance.yml`
- **Triggers:** `push` and `pull_request` on `main` and `develop`, `workflow_dispatch`.
- **Execution:**
  1. Runs `scripts/verify-compliance.ps1` to verify architecture boundaries, licensing headers, and code standards.
  2. Compiles with `TreatWarningsAsErrors=true` on .NET 10.0.
  3. Runs unit test suite (`FullyQualifiedName!~IntegrationTests`).
  4. Verifies packability of all packages into `./artifacts`.

---

## 3. Quality & Security Standards Summary

| Quality Gate | Tooling / Configuration | Threshold / Requirement |
|---|---|---|
| **Build Diagnostics** | MSBuild (`TreatWarningsAsErrors=true`, `WarningLevel=5`) | 0 Warnings allowed (Treated as build errors) |
| **Code Style** | `.editorconfig`, `EnforceCodeStyleInBuild=true` | Build failure on style or rule violation |
| **Code Coverage** | Coverlet XPlat, Cobertura, OpenCover, Codecov | Verified on every push and pull request |
| **Mutation Testing** | Stryker.NET (`dotnet-stryker`), Node.js evaluation | High: $100\%$, Low: $\ge 98\%$, Break: $\ge 95\%$ |
| **Static Analysis** | SonarCloud (`dotnet-sonarscanner`) | Strict Quality Gate passed on SonarCloud |
| **Dependency Auditing** | `NuGetAudit=true`, `NuGetAuditMode=all`, `NuGetAuditLevel=low` | Build fails on known vulnerable dependencies |
| **Assembly Signing** | Strong Name Key (`EricksonLopez.snk`) | Deterministic assembly signing on all assemblies |
| **Provenance Attestation** | Sigstore OIDC (`actions/attest-build-provenance`) | Cryptographic build provenance for all packages |
| **NuGet Authentication** | NuGet Trusted Publishing (OIDC via `NuGet/login@8d196754b4036150537f80ac539e15c2f1028841`, `v1.2.0`) | Zero static API keys or long-lived secrets |
| **Benchmark Regression** | BenchmarkDotNet + PowerShell assertion script (`scripts/verify-benchmark-gate.ps1`) | Max allowed performance regression: $\le 5\%$ (Heap allocation: 0 B) |
| **Native AOT Safety** | `EnableTrimAnalyzer=true` + `aot-smoke-test.yml` | Zero trimmer warnings (`IL2026`, `IL3050`) allowed |
