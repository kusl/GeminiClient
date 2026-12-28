# ADR-0016: CI signals that mean something

- Status: Accepted
- Date: 2026-12-28

## Context

Two checks had stopped carrying information.

macOS jobs shared a workflow with Linux and Windows. GitHub's macOS runners are scarce, so a queued or
lost runner kept the whole run pending or marked it failed, with nothing wrong in the code.

The code-quality job enabled every analyzer rule as an error and then ignored the result. It reported
well over a hundred errors on each run, of which GitHub shows ten, and could never fail. Many of those
rules contradict each other or this design. Following CA2227 and removing the setter from
`GeminiResponse.Candidates` compiles, but `System.Text.Json` does not fill read-only collections by
default, so every reply would arrive with no candidates.

## Decision

- macOS builds and tests run in `ci-macos.yml` with their own status. A newer push cancels an older
  macOS run instead of queueing behind it.
- Releases never use a macOS runner. After the tests pass on Linux, every platform is cross-built on
  Linux in its own job, and the release publishes whichever packages succeeded. A release without a
  `linux-x64` package is not marked as latest, because the install script depends on it.
- `AnalysisLevel` is `11.0-recommended` in `Directory.Build.props`, so local builds and CI apply the
  same rules. CI turns warnings into errors and no longer ignores the result. The level is pinned so
  that a new SDK does not add rules by surprise.
- Rules switched off in `.editorconfig`: CA1848 and CA1873 (logging performance, irrelevant at one
  request per prompt), CA1826 for `FirstOrDefault`, and in tests CA1707 and CA1861 (naming with
  underscores, inline arrays).
- We do not use `continue-on-error` to hide failures.

## Consequences

- A red check means something needs attention, and its name says which part.
- CA1305 is enforced. It found culture-dependent log timestamps, now fixed.
- GitHub combines all workflows into one icon per commit, so a macOS failure still shows there even
  though CI and the release are green.
- macOS binaries can be released from a commit whose macOS tests failed or have not run.
- Raising `AnalysisLevel` is a deliberate change, made together with the fixes it asks for.
