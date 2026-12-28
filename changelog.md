# Changelog

All notable changes to this project are documented here. The format is based on
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and the project aims to follow
semantic versioning. The base version lives solely in `Directory.Build.props`; CI appends the
run number (e.g. `0.1.0` → `0.1.0.<run>`).

## [Unreleased]

### Added
- `context` command: shows which environment sections are shared and the exact text sent with the next
  prompt. `context enable|disable <section>` changes it for the session.
- `ContextSections` setting for the sections shared at startup. Unknown names fail validation.
- The model is told the shell, its own model identifier, what the client cannot do, and which
  sections were withheld.
- Opt-in `project` section: working directory, git branch, target framework and project file names,
  read from files without starting `git` or `dotnet`.
- Releases for `linux-arm64`, `win-arm64`, `osx-arm64` and `osx-x64`.
- Pasted lines are held as one prompt: Enter sends, more text extends it, `cancel` drops it, `exit`
  leaves without sending.
- Answers the model did not finish are reported with the reason, kept in the conversation and written to
  the log. `GeminiErrorKind.Incomplete` and `GeminiApiException.PartialText` expose this to library users.
- A running timer while waiting for a streamed answer, and the model in use shown above the prompt.
- The diagnostics log records the duration of each attempt, the time to the first text, the finish
  reason, thinking tokens, unreadable data and the server's error text with the API key removed.
- Mock API scenarios `daily`, `cut`, `limit` and `error`.
- ADR-0015 (selectable environment context), ADR-0016 (CI signals), ADR-0017 (pasted input), ADR-0018
  (finished answers) and ADR-0019 (waiting and retrying).

### Changed
- The machine name, user name, uptime and .NET runtime are no longer sent. The working directory and
  hardware facts are sent only when enabled.
- `IEnvironmentContextService.GetSystemInstruction` takes the model name and returns `null` when every
  section is off; the service also exposes `Sections`.
- The app's own log categories are recorded at `Debug` by default, including the full system
  instruction. Startup facts and startup failures are logged too.
- macOS runs in its own workflow, so a failed or queued macOS runner no longer fails or delays CI.
- Releases run the tests first, build each platform independently and publish those that succeed.
- The code-quality job uses the SDK's recommended rules and now fails when it finds something.
- The default model is `gemini-3.8-flash`. Google has closed `gemini-2.5-flash` to new projects, and
  `gemini-2.0-flash` in the offline list has been shut down. Existing config files are not touched.
- `GenerateContentAsync` throws for an answer cut off at the output limit instead of returning the part
  that arrived; the part is in `PartialText`.
- A rate limit shows its wait as `17h 44m` rather than in seconds, and once rather than twice. "Not found"
  errors include the server's explanation.
- The mock API ends streams with a finish reason and token usage, like the real API, not `[DONE]`.

### Fixed
- A streamed answer that was cut off, blocked or ended in an error was shown, logged and counted as a
  success.
- Only the first part of each streamed chunk was shown.
- When the server asked for a longer wait than `MaxRetryDelayMilliseconds`, the app still sent every retry
  early. A daily limit cost three minutes and four requests before it was reported.
- Tokens per second included the wait for the first token. It is left out when an answer arrives in one
  piece, where it means nothing.
- Session duration started at the end of the first request.
- Models newer than 3.5 were ranked below it, Gemini 4 came last among stable models, and video and
  transcription models were offered as chat models.
- CA2027: waiting for a request left a timer running after the request had finished.
- The install script wrote a `StreamingEnabled` setting that does not exist.
- Pasting several lines sent each one as a separate request.
- Ctrl+C started the next queued line instead of returning to the prompt, and did nothing at all while
  a large paste was queued. It now always arrives, and cancelling discards queued input.
- Pressing Ctrl+C twice during a request ends the session, as the message says.
- A line typed after the model picker timed out was lost.
- `EnableDetailedLogging` was documented but had no effect.
- Log file names and timestamps followed the user's calendar, so a Thai locale produced
  `conversation_2569-…`. They are now culture-invariant.
- The prompt claimed the model was running on the user's machine.
- An unknown region was reported as metric, and US units as imperial.

## [0.1.0] - 2026-09-12

A full rewrite of every source file. The behaviour users see is largely the same; what changed is
the shape underneath it — decision logic pulled out of I/O classes into pure, tested seams, one
implementation of everything that used to exist twice, and a test suite that actually runs.

### Added
- `GeminiRetryPolicy`: the backoff schedule (server-suggested delay, exponential growth, jitter,
  ceiling) as a pure function, with `RetryBaseDelayMilliseconds` and `MaxRetryDelayMilliseconds` as
  configuration so the timing is tunable and testable.
- `SseEventReader`: Server-Sent Event line parsing separated from HTTP.
- `AppPaths`: per-platform data, config and log locations computed from an explicit
  `PathEnvironment` value, with a `Current()` factory that reads the real environment.
- `Formatting`: one invariant-culture implementation of elapsed time, duration, bytes, UTC offset,
  word count, token estimation and truncation.
- `GeminiErrorKind.NotFound`, and HTTP 408 mapped to `Timeout`.
- `DefaultModel` and `ModelPreference` are now honoured: a configured default model skips the
  interactive picker, and the preference drives which model is suggested.
- The mock API serves its OpenAPI document and gained a `simulate:404` scenario.
- A comprehensive test suite (17 files) covering the API client, retry policy, error parser, SSE
  reader, model ranking, model service, session statistics, environment context, options validation,
  dependency registration, path resolution, formatting, and the console's conversation and
  diagnostics loggers.
- ADR-0012 (`.slnx` solution), ADR-0013 (xUnit v3 on the Microsoft Testing Platform), ADR-0014
  (pure seams for testability).

### Changed
- The solution is now `GeminiClient.slnx` in the XML solution format, and it includes the test
  project — `dotnet test` at the repository root now runs the suite instead of finding nothing.
- Tests use `xunit.v3` 4.x on the Microsoft Testing Platform: the test project is an executable,
  `Microsoft.NET.Test.Sdk`, `xunit.runner.visualstudio` and the coverage collector are gone, and
  `global.json` selects the platform runner.
- Request URIs are built from the configured `BaseUrl` rather than `HttpClient.BaseAddress`, and
  model identifiers are normalised (`models/x` and `x` are the same model) in one place.
- `ModelService` reports API failures through `GeminiErrorParser` like the rest of the client, and
  matches model names exactly instead of by substring.
- Options validation is a single explicit validator that reports every problem at once; the
  DataAnnotations attributes and package are gone.
- Query-string values are escaped with `Uri.EscapeDataString`; the `System.Web` dependency is gone.
- The console's path helpers and elapsed-time formatting moved into the library; the two spinner
  implementations became one.
- Dropped unused packages: `Microsoft.Extensions.Http.Polly`, `Microsoft.Extensions.Logging.Console`,
  `Microsoft.Extensions.Options.DataAnnotations`.
- CI no longer passes VSTest-specific arguments or uploads TRX artifacts, and no longer fails fast
  across the matrix.
- No file in the repository carries code comments; the reasoning lives in the ADRs and the tests.

### Fixed
- A transient failure followed by a successful retry still threw: the previous error was never
  cleared between attempts, so the loop reported the stale failure and leaked the successful
  response. Retries now succeed.
- Streaming responses beginning with a byte-order mark corrupted the first `data:` line from the
  mock API.
- `GeminiMockApi` failed to compile: transitive pinning pushed `Microsoft.OpenApi` to the 3.x line,
  which `Microsoft.AspNetCore.OpenApi` 10.0.x cannot bind to (it declares `[2.12.0, 3.0.0)`), so the
  OpenAPI XML-comment source generator emitted code referencing types that were no longer there.
  `Microsoft.OpenApi` is now pinned via a `MicrosoftOpenApiVersion` property inside that range and
  referenced explicitly by the mock API.
- `GeminiClient.Tests` failed to compile: the `Responses.Text` JSON template used a `$$` raw string
  literal and ends in two closing braces, which the compiler reads as an interpolation terminator.
  Both templates now use `$$$`.

### Removed
- `LearningByDoing.sln` — replaced by `GeminiClient.slnx`. Delete it; a directory containing both
  breaks bare `dotnet` commands.
- `GeminiClient/JsonSerializerContext.cs` — renamed to `GeminiJsonContext.cs`. Delete the old file
  or the type will be declared twice.
- `create-mock-api.sh` and `upgrade-grounding.sh` — scaffolding scripts that regenerate the old
  structure and would overwrite the rewrite.

## [0.0.8] - 2026-07-11

A reliability-focused release: better error handling, honest session statistics (failures and
time-to-failure are now counted), richer and more correct environment grounding, and safer
cross-platform behaviour. See `docs/adr/` for the reasoning behind these changes.

### Added
- Typed error model: `GeminiApiException` with a categorized `Kind`, HTTP status, Google `status`
  string, server-suggested `RetryAfter`, and transience / zero-tier-quota flags, plus a pure,
  unit-tested `GeminiErrorParser` that reads Gemini's JSON error envelope (including
  `RetryInfo.retryDelay` and `limit: 0`).
- Bounded, automatic retry of transient failures (429/503/5xx) honouring the server's `Retry-After`
  (capped) with exponential backoff and jitter; `MaxRetries` is now actually used.
- Graceful cancellation: Ctrl+C cancels an in-flight request without killing the process (press
  again at the prompt to exit); partial streamed text is preserved and the session summary is always
  printed.
- Session telemetry that records every attempt (success / empty / failed / cancelled) with elapsed
  time, time-to-first-token, and an error category; the summary now reports success rate, average
  time-to-failure, average time-to-first-token, and failures grouped by type.
- Model ranking (`GeminiModelRanking`) that prefers stable, general-purpose text models and demotes
  preview/specialised variants; the picker labels preview and specialised models.
- A per-session diagnostics log file and a redirect-aware console helper.
- A per-user `appsettings.json` location for durable configuration, plus environment-variable,
  user-secrets (Development), and command-line configuration sources.
- Prompt-feedback / block detection so a blocked prompt reports a clear reason instead of an empty
  response; token-usage metadata is parsed and logged.
- Mock API error simulations (`simulate:429|quota|503|500|400|block`) for offline testing of the
  new error handling.
- A `help` command and a `GeminiClient.Tests` xUnit project covering the error parser, model
  ranking, session statistics, and environment-context builder.

### Changed
- The console no longer registers a console logging provider; all framework/library logs go to the
  diagnostics file so they never interleave with the UI. User-facing errors are shown as short,
  friendly, actionable messages.
- Configuration is resolved relative to the executable (not the current directory), making the
  installed global tool robust to the working directory it is launched from.
- Streaming requests no longer carry an overall HTTP timeout (long generations are legitimate);
  non-streaming requests apply a per-call timeout derived from `TimeoutSeconds`.
- Copyright year in build metadata is computed dynamically.

### Fixed
- Garbled console output during streaming caused by asynchronous log lines writing to the console
  concurrently with the UI.
- Environment grounding rendered the day of week via an invalid format string; it now shows the
  correct day name.
- Environment grounding reported the time zone's base UTC offset, ignoring daylight saving time; it
  now reports the current (DST-aware) offset.
- The same error was logged multiple times as it propagated; failures are now logged once.
- `Console.WindowWidth` could throw when output was redirected; console access is now redirect-safe.

## [0.0.7]
- Environment-context grounding, multi-turn conversation support, `reset` command, and
  XDG-compliant logging.

## [0.0.6]
- Real-time streaming support with Server-Sent Events.

## [0.0.5]
- Improved terminal compatibility by removing destructive console clears.

## [0.0.4]
- Initial interactive console client with dynamic model discovery.
