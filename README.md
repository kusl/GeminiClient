# Gemini Client Console

An interactive command-line client for Google's Gemini API, built on .NET 11. It streams responses
in real time, keeps multi-turn conversation context, tells the model what it needs to know about
your environment (and shows you exactly what that is), and reports honest per-session statistics —
including failures and how long they took.

> This project contains code generated with the help of large language models and is experimental.
> It is licensed under **AGPL-3.0-or-later**.

## Features

- **Real-time streaming** over Server-Sent Events, with a running timer while the model thinks and
  metrics afterwards (time to first token, tokens/s from that point on).
- **No silent cut-offs**: an answer the model did not finish is marked as incomplete, with the reason,
  and kept so you can ask it to continue.
- **Multi-turn conversations** with in-session context; `reset` starts fresh.
- **Environment grounding you can inspect**: the model is told the local date/time, OS, shell, locale
  and what this client can do. Project and hardware facts stay private until you enable them. Type
  `context` to see the exact text that is sent. No machine name, user name, addresses or serial
  numbers, no elevated privileges and no external processes.
- **Robust error handling**: Gemini's error envelope is parsed into typed, categorized errors;
  transient failures (429/503/5xx) are retried automatically, but not when the server asks for a
  longer wait than you allow; free-tier "not available on your plan" responses are explained.
- **Honest telemetry**: every attempt is recorded — successes, empties, failures, and cancellations
  — so the session summary shows success rate, average time-to-failure, average time-to-first-token,
  and failures grouped by type.
- **Sensible model selection**: stable, general-purpose text models are preferred, newest first;
  preview and specialised (image/video/speech/robotics/…) models are labelled and never chosen as the
  default.
- **Clean console, complete logs**: the console is reserved for the UI; all diagnostics go to a
  per-session log file, so nothing interleaves with your prompts and responses.
- **Paste-safe prompt**: several pasted lines become one prompt, sent only when you press Enter.
- **Safe Ctrl+C**: cancels the current request without killing the app (press again to exit); partial
  output is kept and a summary is printed.

## Getting started

Prerequisites: the [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0).

```bash
git clone https://github.com/kusl/GeminiClient.git
cd GeminiClient
dotnet build
dotnet run --project GeminiClientConsole
```

The solution file is `GeminiClient.slnx` (the XML solution format). `dotnet build`, `dotnet test`
and `dotnet restore` find it automatically when run from the repository root.

## Configuration

The app needs a Gemini API key in the `GeminiSettings` section. Configuration is resolved relative
to the executable (so the tool works no matter which directory you launch it from), with the
following precedence (lowest to highest):

1. `appsettings.json` next to the executable (ships with a placeholder key).
2. `appsettings.{Environment}.json` next to the executable.
3. A per-user config file (recommended home for your real key — survives reinstalls):
   - Linux: `$XDG_CONFIG_HOME/gemini-client/appsettings.json` (default `~/.config/gemini-client/…`)
   - macOS: `~/Library/Application Support/GeminiClient/appsettings.json`
   - Windows: `%APPDATA%\GeminiClient\appsettings.json`
4. Environment variables, e.g. `GeminiSettings__ApiKey=your-key`.
5. `dotnet user-secrets` (Development only).
6. Command-line arguments.

Example `appsettings.json`:

```json
{
  "GeminiSettings": {
    "ApiKey": "YOUR_GEMINI_API_KEY_HERE",
    "BaseUrl": "https://generativelanguage.googleapis.com/",
    "DefaultModel": "gemini-3.8-flash",
    "TimeoutSeconds": 100,
    "MaxRetries": 3,
    "RetryBaseDelayMilliseconds": 1000,
    "MaxRetryDelayMilliseconds": 60000,
    "EnableDetailedLogging": false,
    "ContextSections": "time, system, locale, client"
  }
}
```

| Setting | Default | Meaning |
| --- | --- | --- |
| `ApiKey` | *(none)* | Required. Your Gemini API key. |
| `BaseUrl` | `https://generativelanguage.googleapis.com/` | Absolute http/https endpoint; point it at the mock API for offline work. |
| `DefaultModel` | *(none)* | Skips the interactive model picker when set. The shipped `appsettings.json` sets `gemini-3.8-flash`. |
| `ModelPreference` | `Fastest` | `Fastest`, `MostCapable`, or `Balanced`. |
| `TimeoutSeconds` | `100` | Per-call timeout for non-streaming requests (1–3600). Streaming has no timeout, because some models think for many minutes; Ctrl+C cancels. |
| `MaxRetries` | `3` | Bound on automatic retries of transient failures (0–10). |
| `RetryBaseDelayMilliseconds` | `1000` | First backoff step; doubles per attempt with jitter. |
| `MaxRetryDelayMilliseconds` | `60000` | Longest wait before a retry. If the server asks for more, the request fails at once. |
| `EnableDetailedLogging` | `false` | Logs everything the app reports, even if the `Logging` section asks for less. |
| `ContextSections` | `default` | Environment sections sent with each prompt; see [Environment context](#environment-context). |

The `model` and `context` commands last for one session. To start every session the same way, set
`DefaultModel` and `ContextSections` in your per-user config file.

Settings are validated on first use; an invalid combination fails fast with every problem listed at
once rather than one at a time.

## Environment context

Each request carries a short system instruction describing your environment, built fresh every time.
It is divided into sections:

| Section | Sent by default | Contents |
| --- | --- | --- |
| `time` | yes | Local and UTC date/time, time zone, daylight saving |
| `system` | yes | Operating system, architecture, shell |
| `locale` | yes | Culture, measurement system |
| `client` | yes | App version, selected model, what the client cannot do (images, tools, files) |
| `project` | no | Working directory (your home folder shown as `~`), git branch, target framework, names of project files |
| `hardware` | no | Logical CPUs, memory, free disk space |

The model is told which sections were withheld, so when an answer depends on one it can ask you to
share it instead of guessing.

```text
context                      show the sections and the exact text sent with the next prompt
context enable hardware      share a section for the rest of this session
context disable time locale  stop sharing sections
context disable all          send nothing about your environment
```

To change the starting set, list sections in `ContextSections` (`"none"` and `"all"` also work), for
example `GeminiSettings__ContextSections="default, project"`. An unknown name is reported as a
configuration error rather than ignored.

A shell is only named when there is evidence for it: the parent processes on Linux, or the variables
each shell sets on Windows. On macOS the login shell is reported and labelled as such.

## Commands

| Command | Description |
| --- | --- |
| `exit` / `quit` | End the session and print a summary |
| `reset` | Clear the conversation context and start fresh |
| `model` | Choose a different model |
| `context` | Show what is sent about your environment; `context enable\|disable <section>` changes it |
| `stats` | Show session statistics so far |
| `log` | Open the folder containing the conversation and diagnostics logs |
| `stream` | Toggle streaming vs. standard responses |
| `help` / `?` | Show the command help |

Anything else you type is sent to the model. The line above the prompt names the model in use.

### Pasting several lines

Lines pasted together are held as one prompt and not sent until you answer:

| Answer | Effect |
| --- | --- |
| Enter | Send the block as one prompt |
| more text, typed or pasted | Add it to the block, for example your question about the output above |
| `cancel` | Drop the block; nothing is sent |
| `exit` / `quit` | End the session; nothing is sent |

Commands inside a pasted block are treated as text. When input is piped in, each line is still its own
prompt or command.

### Stopping

Press **Ctrl+C** to cancel a running request; anything typed or pasted meanwhile is discarded. Press it
again, or press it at the prompt, to exit.

### Unfinished answers

An answer counts as finished only when the model says so. Otherwise the app says what happened:

| Message | Meaning |
| --- | --- |
| cut off at the model's output limit | The model ran out of output tokens. Thinking uses the same allowance, so this can follow a long wait. |
| cut off (finish reason: …) | The model stopped for another reason, such as `SAFETY` |
| ended before the model finished it | The stream closed without a finish reason |
| connection was lost, or an API error | The answer broke off part-way |

The text that arrived stays on screen, in the log and in the conversation, so you can ask the model to
continue. The attempt counts as a failure in the statistics.

## Logs and diagnostics

Each session writes a human-readable conversation log and a separate diagnostics log to the per-user
data directory. The diagnostics log records the app at `Debug` level: startup facts, the system
instruction of every request, each attempt and retry with its duration, when the first text arrived, the
finish reason, token usage (thinking included), unreadable data and the server's own error text. The API
key is not logged.

- Linux: `$XDG_DATA_HOME/gemini-client/logs/` (default `~/.local/share/gemini-client/logs/`)
- macOS: `~/Library/Application Support/GeminiClient/logs/`
- Windows: `%LOCALAPPDATA%\GeminiClient\logs\`

If you hit a problem, the diagnostics log is the thing to attach to a bug report. Read it first: it
contains any environment sections you enabled. To quieten it, set `Logging:LogLevel:GeminiClient`.

## Project structure

- **`GeminiClient/`** — reusable library: HTTP client, streaming, typed error model and parser,
  retry policy, model ranking, environment-context builder, path resolution, formatting helpers, and
  session-statistics aggregation.
- **`GeminiClientConsole/`** — the interactive CLI: REPL, rendering, commands, and logging.
- **`GeminiMockApi/`** — a local mock of the Gemini endpoints, including on-demand error scenarios
  (`simulate:429|daily|quota|503|500|400|404|block|cut|limit|error`) for offline testing.
- **`GeminiClient.Tests/`** — xUnit tests covering the library and the console's input handling, session
  loop and file-facing pieces.
- **`Directory.Build.props` / `Directory.Packages.props`** — single source of truth for the version
  and for dependency versions.
- **`global.json`** — selects the Microsoft Testing Platform runner for `dotnet test`.
- **`docs/adr/`** — Architecture Decision Records explaining the design.

## Running the tests

```bash
dotnet test
```

The test project uses **xunit.v3 4.x** on the **Microsoft Testing Platform**. The test assembly is
itself an executable, so you can also run it directly for faster, filtered runs:

```bash
dotnet run --project GeminiClient.Tests -- --filter-method "*Retry*"
```

## Running against the mock API

```bash
dotnet run --project GeminiMockApi
```

Then set `GeminiSettings:BaseUrl` to the address the mock prints (for example
`http://localhost:5000/`) and use any non-empty API key. The mock also serves its OpenAPI document at
`/openapi/v1.json`. These prompts exercise the error paths:

| Prompt | Effect |
| --- | --- |
| `simulate:429`, `503`, `500`, `400`, `404` | That HTTP error |
| `simulate:daily` | A rate limit that asks for a 17-hour wait |
| `simulate:quota` | A free-tier limit of zero |
| `simulate:block` | A blocked prompt |
| `simulate:cut` | An answer that ends without a finish reason |
| `simulate:limit` | An answer that reaches the output limit |
| `simulate:error` | A streamed answer that ends in a 503 error |
| `20,50,10` | 20 chunks, 50 ms apart, 10 words each |

## Publishing

```bash
dotnet publish GeminiClientConsole/GeminiClientConsole.csproj \
  --configuration Release \
  --runtime linux-x64 \
  --self-contained true \
  --output ./publish/linux-x64 \
  -p:PublishSingleFile=true \
  -p:PublishTrimmed=true
```

Swap `linux-x64` for `win-x64`, `osx-arm64`, or any other supported runtime identifier.

## Continuous integration and releases

| Workflow | What it covers |
| --- | --- |
| `ci.yml` | Linux and Windows builds and tests, formatting, code analysis, vulnerable packages |
| `ci-macos.yml` | macOS build and tests, reported separately because macOS runners are scarce |
| `continuous-release.yml` | Tests on Linux, then builds every platform on Linux and releases those that succeeded |

Each push to `main` releases `linux-x64`, `linux-arm64`, `win-x64`, `win-arm64`, `osx-arm64` and
`osx-x64`. One platform failing does not hold back the others. The macOS binaries are not notarized;
if macOS blocks a download, run `xattr -d com.apple.quarantine gemini-client-osx-arm64`.

CI fails on formatting differences and on any warning from the SDK's recommended analysis rules, the
same warnings `dotnet build` shows locally.

## Versioning

The version is defined once, in `Directory.Build.props`. Continuous integration appends the build
run number to produce the published version (e.g. `0.1.0` → `0.1.0.<run>`).

## License

Licensed under the **GNU Affero General Public License v3.0 or later** (AGPL-3.0-or-later).
