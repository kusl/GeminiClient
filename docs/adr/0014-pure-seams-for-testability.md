# ADR-0014: Pure seams for the logic worth testing

- Status: Accepted
- Date: 2026-09-12

## Context

Several pieces of behaviour that users actually notice were buried inside classes that could only be
exercised through real I/O: the backoff schedule lived inside the retry loop of `GeminiApiClient`;
Server-Sent Event parsing was inlined in the streaming method; elapsed-time and byte formatting was
duplicated between the console and the library, with two implementations that had already drifted;
and the per-platform data/config paths were private static helpers on a console type that creates
files in its constructor.

The practical consequence was that the interesting edge cases — a server-suggested retry delay that
exceeds the ceiling, a `data:` line with no payload, a negative timespan, `XDG_CONFIG_HOME` set to an
empty string — were either untested or only reachable by standing up an HTTP server and a real
filesystem. A latent bug survived that way: `lastError` was never cleared between retry attempts, so
a request that failed transiently and then succeeded still threw.

## Decision

We will extract the decision logic into small, dependency-free, public seams and keep the I/O
classes as thin shells around them:

- `GeminiRetryPolicy` computes the delay for an attempt from the options, the server-suggested
  delay, and an injected jitter value, so the schedule is deterministic under test and the retry
  loop contains no arithmetic.
- `SseEventReader` turns a stream line into a payload or nothing, independent of HTTP.
- `Formatting` is the single implementation of elapsed-time, duration, byte, offset, word-count and
  truncation rendering, using the invariant culture so output is stable across machines.
- `AppPaths` computes data, config and log locations from an explicit `PathEnvironment` value, with
  a `Current()` factory that reads the real environment; tests pass a fabricated environment instead
  of mutating process-wide variables.
- `GeminiErrorParser`, `GeminiModelRanking` and `GeminiApiOptionsValidator` remain pure and gain
  the responsibilities that had leaked into `ModelService` and the console.

Retry timing is made testable rather than slow: `RetryBaseDelayMilliseconds` and
`MaxRetryDelayMilliseconds` are configuration, and tests set them to zero instead of waiting or
introducing a fake clock abstraction.

## Consequences

- The edge cases above are covered by fast, deterministic unit tests with no sockets, no sleeping
  and no environment mutation, so the suite is safe to run in parallel.
- The retry bug was found and fixed while writing the tests for the extracted policy.
- The library's public surface is wider: these types are now part of the API and changing them is a
  breaking change. That is a deliberate trade — they are small, documented by their tests, and
  useful to callers embedding the library.
- The console keeps no private copies of shared logic, so the two implementations cannot drift
  again.
