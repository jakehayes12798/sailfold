# Call recordings are transcribed only on the household host

- Status: Accepted

## Context

Call recordings can hold highly private conversations. A hosted speech service would send the audio to another processor.

## Decision

- Transcription runs locally with whisper.cpp, using pinned executables and a model checked by SHA-256. There is no hosted fallback. It is disabled until the operator configures it.
- It runs only when a member who can read the recording asks. Uploading never starts it.
- The transcript is stored apart from the audio, marked machine-generated with engine and model, and never creates visits, medications or other facts.
- Transcripts follow the recording's access rules. Search returns recording details without snippets. The transcript tools are host-only.
- Deleting a recording deletes its transcript.
- A failure leaves the recording intact. Temporary audio is removed, and audio and transcript text are not logged.

## Consequences

- Transcription uses the host's compute and is not available from a remote client.
- Accuracy on real calls, names and medical terms is uncertain; check it on synthetic phone-quality audio and on the chosen host.
