# ADR-0017: Pasted input is one prompt, and Ctrl+C always arrives

- Status: Accepted
- Date: 2026-12-28

## Context

Prompts were read with one `Console.ReadLine` call each, so pasting 200 lines of build output queued
200 prompts. Each became its own request, with its own wait and cost.

There was no way out short of closing the terminal, for two reasons:

- Ctrl+C cancelled only the running request. The next queued line started another at once.
- With more than about 4 KB queued, Ctrl+C did nothing. A terminal delivers it in order, behind the
  unread paste, and the app read no input while a request was running.

## Decision

We will treat input that arrives together as one prompt, and keep reading while a request runs:

- `PromptReader` joins every line that follows within 50 ms. A block of several lines is held, never
  sent on its own: Enter sends it, more text extends it, `cancel` drops it, `exit` leaves. Lines inside
  a block are never commands.
- While a request runs, input is read and kept for the next prompt, so Ctrl+C is always delivered.
  Cancelling a request discards that input.
- Ctrl+C cancels the request, a second press ends the session, a third ends the process.
- Redirected input keeps its meaning: one prompt per line, nothing held.
- `IConsoleInput` is the seam over `System.Console`, as in ADR-0014.

Alternatives considered:

- *Bracketed paste* marks pastes exactly, but `Console.ReadLine` does not understand the markers.
- *Our own line editor* would allow it, at the cost of the editing and history Windows provides.

## Consequences

- A paste costs one request at most, and only after a deliberate Enter.
- A single line is sent 50 ms later than before.
- A connection that stalls for more than 50 ms can split a paste. Once a block is held, the rest joins
  it; if the split falls after the first line, that line is sent alone and the rest is held.
- Checking for input while waiting uses under 1% of one CPU core.
