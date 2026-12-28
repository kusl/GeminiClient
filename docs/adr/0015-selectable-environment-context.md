# ADR-0015: Selectable, inspectable environment context

- Status: Accepted
- Date: 2026-12-28

Supersedes ADR-0009.

## Context

ADR-0009 sent every fact the client could gather with every request. That included the machine name,
user name, uptime and working directory, which identify a person and rarely improve an answer. Facts
that do matter were missing: the shell, and what the client itself can and cannot do. The text also
told the model it was running on the user's machine, which is untrue, and users had no way to see or
limit what was sent.

Two ways to choose relevant facts per request were considered. Matching keywords in the prompt is
brittle and hides the decision from the user. A long list of probes (SDK lists, git status, terminal
capabilities, date formats) costs latency and tokens for facts the model can infer or rarely needs.

## Decision

We will divide the context into sections the user can see and switch:

- `time`, `system`, `locale` and `client` are sent by default. `project` and `hardware` are sent only
  when enabled, by the `ContextSections` setting or the `context` command.
- The text names the sections that were withheld. The model can then ask for one when an answer
  depends on it, so relevance is judged by the model and consent stays with the user.
- `context` prints the instruction by calling the same method the request uses. The text sent is the
  text shown. It stays labelled plain text: JSON would escape characters such as `+` in UTC offsets
  and add a second serialized form to keep in step.
- With every section off, the request carries no system instruction at all.
- An unknown section name in configuration is a validation error. Falling back to the default would
  send facts the user meant to withhold.

From ADR-0009 we keep managed APIs only, no external processes, no role on the instruction, and a
failing section never breaking a request. A failure is now logged instead of swallowed.

- The git branch is read from `.git/HEAD`. The target framework is read from the nearest project file
  or `Directory.Build.props`, and only accepted if it looks like a framework moniker, because project
  files in a cloned repository are not trusted input.
- The shell is reported from evidence: parent processes on Linux, and on Windows the variables that
  `cmd.exe`, PowerShell and MSYS2 set for themselves. `SHELL` is only the login shell and is labelled
  so. `COMSPEC` and the machine-wide `PSModulePath` exist in every Windows process and prove nothing.
  If the evidence conflicts, no shell is named.

Never collected: machine or user names, hardware or product identifiers, addresses, ports, security
software state, environment variable dumps, git remotes and file contents.

## Consequences

- Default requests carry no identifying facts, and users can check that claim themselves.
- Hardware and project questions may need one extra step: the user enables the section.
- The model name comes from the request, so it cannot disagree with the model being called.
- `IEnvironmentContextService` changed shape, which breaks other implementations of it.
- The full instruction is written to the local diagnostics log for every request.
- Shells nested on Windows, and the running shell on macOS, are not identified.
