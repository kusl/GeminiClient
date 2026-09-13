# ADR-0013: xUnit v3 on the Microsoft Testing Platform

- Status: Accepted
- Date: 2026-09-12

## Context

The previous test project targeted xUnit v2 with VSTest: `Microsoft.NET.Test.Sdk`,
`xunit.runner.visualstudio` and a coverage collector, producing a test *library* that a separate
runner discovers and hosts. That stack is slow to start, couples the test process to VSTest's
reflection-based discovery, and needs three packages kept in step.

xUnit v3 (package `xunit.v3`, major version 4) builds each test project as an executable running on
the Microsoft Testing Platform. The SDK only routes `dotnet test` to that platform when the
repository opts in, via `global.json`; without it, `dotnet test` still assumes VSTest and fails to
find tests.

## Decision

We will test with `xunit.v3` on the Microsoft Testing Platform:

- `GeminiClient.Tests` sets `<OutputType>Exe</OutputType>` and
  `<TestingPlatformDotnetTestSupport>true</TestingPlatformDotnetTestSupport>`, and references
  `xunit.v3` alone — no `Microsoft.NET.Test.Sdk`, no VSTest runner, no collector package.
- A `global.json` at the repository root sets `test.runner` to `Microsoft.Testing.Platform`. It pins
  no SDK version, so CI keeps floating on the latest 10.0.x.
- Cancellation-aware tests take their token from `TestContext.Current.CancellationToken` rather than
  `CancellationToken.None`, so a cancelled run actually unwinds.
- CI runs plain `dotnet test`; the TRX logger arguments and the test-results artifact upload are
  removed, since those are VSTest concepts.

## Consequences

- Test start-up is faster and the test project is directly runnable
  (`dotnet run --project GeminiClient.Tests -- --filter-method "*Retry*"`), which shortens the inner
  loop.
- One package to version instead of three or four.
- CI no longer publishes TRX files. Failures are read from the job log; if machine-readable output is
  wanted later, the platform's own reporting options can be enabled.
- Editors and CI systems that only speak VSTest will not discover these tests.
