# ADR-0003: Centralized versioning and package management

- Status: Accepted
- Date: 2026-07-11

## Context

Earlier revisions duplicated the version number and package metadata across several `.csproj`
files, and the project owner was rightly uncomfortable that a release could ship with the version
updated in some files but not others. The repository also targets a single framework version
across all projects and wants consistent dependency versions.

## Decision

We will keep a single source of truth for shared build settings and dependency versions:

- `Directory.Build.props` holds the one `<Version>` (with `FileVersion`/`AssemblyVersion` derived
  from it via `$(Version)`), shared metadata, target framework, and build options. Copyright is
  computed from the current year rather than hard-coded.
- `Directory.Packages.props` holds every dependency version via Central Package Management
  (`ManagePackageVersionsCentrally`), with transitive pinning enabled so indirect dependencies are
  versioned from the same file. Packages that move together share one MSBuild property
  (`MicrosoftExtensionsVersion`, `MicrosoftOpenApiVersion`, `XunitVersion`) rather than repeating a
  literal version on every entry.
- Continuous integration derives the published version from `Directory.Build.props` and appends
  the CI run number (e.g. `0.0.8` → `0.0.8.<run>`); the base version is only ever bumped in that
  one file.

## Consequences

- A release version is changed in exactly one place; the "did I miss a file?" failure mode is gone.
- Dependency versions are consistent across projects and easy to audit.
- The CI version-extraction step depends on the literal `<Version>…</Version>` element remaining
  in `Directory.Build.props`; that format must be preserved.
- Transitive pinning overrides the version range a package declares for its own dependencies, so
  pinning a transitive package to a newer major version can break the package that pulled it in.
  `Microsoft.AspNetCore.OpenApi` 10.0.x is the live example: it declares `Microsoft.OpenApi`
  `[2.12.0, 3.0.0)`, and pinning 3.x restores cleanly but fails to compile. "Latest" is not the
  right answer for a pinned transitive dependency; the range its parent declares is.
