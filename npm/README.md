# @accellware/api-load-test

A high-performance, memory-bounded **.NET 8 API load testing tool** designed for benchmarking and CI/CD SLA gating. Packaged for distribution via NPM and NPX.

---

## ⚡ Prerequisites

This package distributes the compiled `.NET 8` engine and runs via a lightweight Node.js wrapper. You must have the **.NET 8 Runtime (or SDK)** installed on your machine to execute tests.

- Download .NET 8: [https://dotnet.microsoft.com/download/dotnet/8.0](https://dotnet.microsoft.com/download/dotnet/8.0)
- Verify installation: `dotnet --version` or `dotnet --list-runtimes`

---

## 🚀 Installation & Usage

### 1. Direct Execution with NPX (No installation required)

Run directly from your terminal using `npx`:

```bash
# Run a 60-second load test with 50 concurrent virtual users
npx @accellware/api-load-test -u https://api.example.com/v1 -c 50 -d 60
```

### 2. Global Installation via NPM

Install globally once to make the `api-load-test` and `apiloadtest` commands available everywhere in your terminal:

```bash
npm install -g @accellware/api-load-test

# Run using standard alias
api-load-test -u https://api.example.com/v1 -c 100 -d 120

# Or using short alias
apiloadtest -u https://api.example.com/v1 --rps 500 -d 60
```

---

## 🛠️ CLI Arguments & Options

| Option | Shorthand | Type | Description | Default |
| :--- | :--- | :--- | :--- | :--- |
| `--url` | `-u` | `<URL>` | **[Required]** The target base URL for the API. | None |
| `--swagger` | `-s` | `<PATH_OR_URL>` | Path or URL to the Swagger/OpenAPI definition for endpoint discovery. | None |
| `--credentials` | | `<CSV_PATH>` | Path to a CSV containing credentials (`username,password[,role]`) for authentication. | None |
| `--concurrency` | `-c` | `<VUS>` | Number of concurrent Virtual Users executing the test. | `50` |
| `--duration` | `-d` | `<SECONDS>` | Duration of the load test in seconds. | `60` |
| `--rps` | | `<TARGET_RPS>` | Target Requests Per Second. Overrides constant VUs mode to dispatch requests evenly. | None |
| `--include-paths` | | `<PATHS>` | Comma-separated list of route paths/globs to include from the Swagger spec. | `/**` |
| `--exclude-paths` | | `<PATHS>` | Comma-separated list of route paths/globs to exclude from the Swagger spec. | None |
| `--output-dir` | `-o` | `<PATH>` | Output directory for the generated reports and dashboards. | `./TestResults` |
| `--error-sample-rate` | | `<PCT>` | Percentage of 4xx/5xx errors to sample and save to `error-samples.json` (0.01 to 100). | `0.5` |

---

## 📦 Publishing from Source (For Maintainers)

When working inside the `npm/` directory of the repository:

```bash
# Build the .NET binaries into ./dist
npm run build

# Package and inspect the tarball locally
npm pack

# Publish to the NPM registry
npm publish
```

The `prepack` script automatically compiles the `.csproj` in `Release` mode before packaging to ensure `dist/Accellware.ApiLoadTest.dll` is up to date.

---

## 📄 License
MIT © Accellware
