# Accellware API Load Test Engine

A high-performance, memory-bounded .NET 8 API load testing tool designed for benchmarking and CI/CD SLA gating. 

## 📦 Quick Start via NPM / NPX (Zero Setup)

If you have **Node.js** and **.NET 8 Runtime** installed, you can execute the load test engine instantly without cloning or building from source:

```bash
# Direct execution with npx
npx @accellware/api-load-test -u https://api.example.com/v1 -c 50 -d 60

# Or install globally to use api-load-test / apiloadtest anywhere
npm install -g @accellware/api-load-test
api-load-test -u https://api.example.com/v1 -c 100 -d 120
```

---

## 🏗️ Terrain Preparation & Setup (From Source)

### Prerequisites
- **.NET 8 SDK**: Ensure the [.NET 8.0 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) is installed on the machine running the load test.
- **Git** (optional, for version control)

### Building the Project
1. Clone the repository and navigate to the root directory.
2. Run a clean build to restore packages and compile the CLI:
   ```bash
   dotnet build src/Accellware.ApiLoadTest.csproj -c Release
   ```

### Execution Preparation
- **Test Target**: Ensure you have a valid target API URL.
- **Swagger/OpenAPI (Optional)**: If you want to automatically discover and fuzz endpoints, locate your API's `swagger.json` path or URL.
- **Credentials (Optional)**: If testing authenticated endpoints, prepare a `credentials.csv` file with the format `username,password` (one per line).

---

## 🛠️ CLI Commands & Overrides

The tool is built on `Spectre.Console.Cli` and runs via the `run` command or directly if compiled as a standalone executable.

### Basic Usage
```bash
dotnet run --project src/Accellware.ApiLoadTest.csproj -c Release -- [OPTIONS]
```

### Full List of CLI Arguments

| Option | Shorthand | Type | Description | Default |
| :--- | :--- | :--- | :--- | :--- |
| `--url` | `-u` | `<URL>` | **[Required]** The target base URL for the API. | None |
| `--swagger` | `-s` | `<PATH_OR_URL>`| Path or URL to the Swagger/OpenAPI definition for endpoint discovery. | None |
| `--credentials` | | `<CSV_PATH>` | Path to a CSV containing credentials (`username,password[,role]`) for authentication or raw token assignment. | None |
| `--concurrency` | `-c` | `<VUS>` | Number of concurrent Virtual Users executing the test. | `50` |
| `--duration` | `-d` | `<SECONDS>` | Duration of the load test in seconds. | `60` |
| `--rps` | | `<TARGET_RPS>` | Target Requests Per Second. Overrides constant VUs mode to dispatch requests evenly. | None |
| `--include-paths` | | `<PATHS>` | Comma-separated list of route paths/globs to include from the Swagger spec. | `/**` |
| `--exclude-paths` | | `<PATHS>` | Comma-separated list of route paths/globs to exclude from the Swagger spec. | None |
| `--output-dir` | `-o` | `<PATH>` | Output directory for the generated artifacts. | `./TestResults` |
| `--error-sample-rate` | | `<PCT>` | Percentage of 4xx/5xx errors to sample and save to `error-samples.json` (0.01 to 100). | `0.5` |

### Expected CSV Format for `--credentials`
When specifying `--credentials <CSV_PATH>`, the CSV file should contain one credential per line without a header row. Lines starting with `#` are ignored as comments.

**Line Format:**
```csv
username,password[,role]
```

**Example (`credentials.csv`):**

```csv
# Standard login credentials (will automatically POST to discovered /login or /token endpoints)
admin@example.com,AdminSecretPass123,Admin
user1@example.com,UserPassword456,User

# Raw pre-generated Bearer or JWT tokens (bypasses login if no login endpoint exists)
Bearer eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9...,dummyPassword,User
```
- **Column 1 (`username`)**: Username, email, or a raw token (e.g., `Bearer eyJ...`).
- **Column 2 (`password`)**: Password to send during authentication payload generation (`{"username":"...", "password":"..."}`).
- **Column 3 (`role`, optional)**: Role assignment for the Virtual User (defaults to `User` if omitted).
- Credentials are assigned across Virtual Users (`--concurrency`) using round-robin distribution.

### WAF / Header Shifting Options (Shared Host Flood Bypass)
These flags configure dynamic header shifting (`User-Agent`, `X-Forwarded-For`, `X-Real-IP`) to bypass basic WAF and shared-hosting rate limiting (`4xx` flood protections).

| Option | Type | Description | Default |
| :--- | :--- | :--- | :--- |
| `--shift-headers` | `<BOOL>` | Master toggle to enable/disable shifting load testing headers. | `true` |
| `--randomize-user-agent` | `<BOOL>` | Randomize the `User-Agent` header across a pool of desktop/mobile browser profiles for each request. | `true` |
| `--randomize-x-forwarded-for` | `<BOOL>` | Include randomized `X-Forwarded-For` and `X-Real-IP` headers with unique valid public IPv4 addresses for each request. | `true` |

### SLA (Service Level Agreement) Validation Overrides
These flags configure the test to evaluate performance thresholds. If thresholds are breached, a warning is printed.

| Option | Type | Description | Default |
| :--- | :--- | :--- | :--- |
| `--sla-max-p95` | `<MS>` | SLA Max P95 Latency Threshold (in milliseconds). | None |
| `--sla-max-error-rate` | `<PCT>` | SLA Max Error Rate Percentage (e.g., `1.5` for 1.5%). | None |
| `--fail-on-sla` | `<FLAG>` | When specified, strict CI/CD gate mode is enabled. If SLA validations fail, the process exits with `ExitCode = 1`. | `false` |

---

## 💡 Examples

**1. Basic Health Check (Constant Virtual Users)**
Runs 10 VUs for 30 seconds against the root endpoint:
```bash
dotnet run -- -u https://api.example.com -c 10 -d 30
```

**2. Swagger Discovery with Auth and Path Filtering**
Discovers endpoints from `swagger.json`, authenticates 50 VUs using a CSV, targets `/api/Announces/*`, and ignores `/admin/*`:
```bash
dotnet run -- -u https://api.example.com -s ./swagger.json --credentials auth.csv -c 50 -d 120 --include-paths "/api/**/Announces*" --exclude-paths "**/admin/**"
```

**3. CI/CD Target RPS with Strict SLA Gates**
Hits exactly 500 Requests Per Second for 60 seconds, and fails the build if the P95 latency exceeds 50ms or there is a non-zero error rate:
```bash
dotnet run -- -u https://api.example.com --rps 500 -d 60 --sla-max-p95 50 --sla-max-error-rate 0 --fail-on-sla
```

## 📊 Output Artifacts
After a test drains cleanly, it will dump artifacts into `[OutputDir]/[Timestamp]/`:
1. `summary.json`: Detailed JSON representation of the final aggregated telemetry and SLA results.
2. `raw-metrics.jsonl`: Streamed, time-series data chunks of live metrics during execution.
3. `load-test-report.html`: Beautiful standalone `Chart.js` dashboard for easy visualization.
