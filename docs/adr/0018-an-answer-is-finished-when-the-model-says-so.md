# ADR-0018: An answer is finished when the model says so

- Status: Accepted
- Date: 2026-12-28

## Context

A model answered after ten minutes and stopped in the middle of a sentence. The app reported success.

The streaming code read text until the stream ended and looked at nothing else, so four different endings
looked like a finished answer: the output limit, a safety stop, an error sent after the text, and a stream
that simply closed. Google documents an empty finish reason as meaning that the model is still
generating, and its own SDK keeps an answer in the chat history only once a finish reason has arrived. The
mock API hid the problem by ending every stream with `[DONE]`, a marker from other APIs.

Errors after the start of a stream arrive either as a `data:` event or as plain JSON without one. A lost
connection was already noticed, because .NET throws when a response body ends early, but the text received
so far was dropped.

## Decision

- `GeminiAnswer` collects an answer and decides whether it is finished, for streamed and single responses
  alike. `STOP` means finished. `[DONE]` is still accepted, for servers that only imitate the API.
- Anything else ends in a `GeminiApiException` after the text has been delivered. `PartialText` carries what
  arrived. `GeminiErrorKind.Incomplete` covers answers that stopped early.
- Lines that are not Server-Sent Events are collected and read as one JSON document at the end.
- Data that cannot be read is logged, and the answer is reported as incomplete.
- All text parts of a chunk are used. Parts marked as thoughts are not part of the answer.
- The console keeps partial text on screen, in the log and in the conversation, and counts the attempt as
  failed. This matches what it already did for cancelled requests.

## Consequences

- The reason for a cut-off is visible at once, and the log holds the token counts needed to explain it.
- An answer with no text and no finish reason is still reported as empty.
- `GenerateContentAsync` no longer returns a cut-off answer as if it were complete, which callers must handle.
- An API that never sends a finish reason would have every answer marked as incomplete.
