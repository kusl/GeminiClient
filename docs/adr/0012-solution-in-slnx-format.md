# ADR-0012: Solution in the XML (`.slnx`) format

- Status: Accepted
- Date: 2026-09-12

## Context

The repository carried `LearningByDoing.sln` in the classic `.sln` text format: a line-oriented,
GUID-heavy file that is hostile to review and merges, and whose name no longer described the
product. The test project had also never been added to it, so `dotnet test` from the repository root
silently ran nothing — a gap that made the test suite decorative rather than load-bearing.

The .NET 10 SDK reads the XML solution format (`.slnx`) natively: `dotnet restore`, `dotnet build`,
`dotnet test` and `dotnet publish` accept it, and `dotnet sln` can add and remove projects from it.
Project GUIDs are optional, configuration mappings are inferred, and the file is a few readable
lines. A directory containing both a `.sln` and a `.slnx` is ambiguous: the bare commands fail
rather than guess.

## Decision

We will replace `LearningByDoing.sln` with `GeminiClient.slnx`, list all four projects (library,
console, mock API, tests) in it, and delete the old file in the same change so the repository never
contains two solution files at once.

## Consequences

- `dotnet build` and `dotnet test` at the repository root cover the whole solution, including the
  tests, with no extra wiring step.
- Solution diffs become reviewable; adding a project is a one-line change instead of a GUID ritual.
- Tooling that predates `.slnx` support (older SDKs, some IDE versions) cannot open the solution.
  This is acceptable: the projects already require the .NET 10 SDK.
- Anyone with the old solution file still on disk must delete it; leaving both breaks the bare
  `dotnet` commands.
