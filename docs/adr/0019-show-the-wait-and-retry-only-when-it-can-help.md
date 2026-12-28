# ADR-0019: Show the wait, and retry only when it can help

- Status: Accepted
- Date: 2026-12-28

Amends ADR-0008.

## Context

Models that think before answering can take minutes to send their first token. The console printed one
line and then looked frozen.

ADR-0008 retries transient failures and caps the server's suggested delay at `MaxRetryDelayMilliseconds`.
When a daily limit asked for a wait of 17 hours, the client waited 60 seconds, was refused again, and
repeated that twice more. The user learned about the limit three minutes late, on every prompt.

## Decision

- The console shows a running timer until the first text arrives, streaming or not.
- Streaming still has no timeout, neither for the first token nor between chunks. The request that prompted
  this record took ten minutes to start and then answered. A limit short enough to be useful would have
  thrown that answer away, and only the user knows how long it is worth waiting. Ctrl+C always works
  (ADR-0017).
- If the server asks for a longer wait than `MaxRetryDelayMilliseconds`, the client does not retry. Trying
  earlier than the server allows cannot succeed.
- Speed is measured from the first token, and only when the answer took at least half a second to arrive.
- Every attempt is logged with its duration, so a long wait can be told apart from hidden retries.

## Consequences

- Daily limits are reported immediately; short rate limits are still waited out.
- `MaxRetryDelayMilliseconds` set to 0 now also turns off retries that come with a suggested delay.
- A connection that stays open but goes silent waits until the user cancels it.
