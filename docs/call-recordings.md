# Call recordings

Store phone call recordings for a person or pet, and optionally transcribe them on the host. The consent wording below needs legal review before you rely on it.

## What is stored

| Item | Where |
|---|---|
| Audio | `<DocumentRoot>\recordings`, encrypted with the [document key](document-encryption.md), which is required to import |
| Metadata | `core.call_recording`: subject, file name, hash, size, duration, counterparty, call time, direction, capture method, consent note, notes, optional expiry and importer |
| Audit | `core.call_recording_audit`: append-only import and delete rows with hash, size and actor, no audio or notes |

The same bytes are stored once per household. Importing them again adds nothing, and importing for a second subject is refused without saying who has them.

## Import and play

- Host: put a `.m4a`, `.mp3` or `.wav` file up to 50 MB in `<DocumentRoot>\Pending` and ask the local assistant to run `import_call_recording` (not offered remotely). The header is checked and a renamed or corrupt file is refused.
- Android: share an audio file to the app, review it and confirm. The Gateway holds the preview in memory for up to ten minutes and saves only on confirm. This needs a signed-in mobile session, write access and configured encryption. Not verified on a device.
- Play in the Android app or [web app](web-app.md#what-is-in-it). Every audio request checks access.

## Who can see a recording

- A person's recordings: that person, their guardians, and anyone they have shared recordings with (`share_call_recordings`, host only; read only). A Health grant does not apply.
- A pet's recordings: any household member.
- Only the person or a guardian can import or delete. Reads of another person's recordings and refusals are logged.

## Consent, retention and deletion

Recording laws differ and some require every party to agree; GuardianEye does not decide this. A recording without a consent note is stored as `unknown` and is not blocked. A recording may carry `ExpiresOn`, which flags it `Expired`; nothing deletes it automatically. `delete_call_recording` removes audio, metadata and transcript, leaving an audit row. Backups keep older copies until they rotate out: audio already copied off-site stays until you remove it, and database dumps can hold the deleted details for 12 months.

## Call recording transcription

Runs only on the host, with a local [whisper.cpp](https://github.com/ggml-org/whisper.cpp) build (v1.8.3 was evaluated), FFmpeg and a local model. Record versions, licences and checksums privately, evaluate with synthetic audio and check the worker has no outbound access before enabling it. See [the transcription decision](adr/0018-transcribe-calls-locally.md).

In the local Health Lens settings under `GuardianEye:Recordings:LocalTranscription`:

| Key | Value |
|---|---|
| `Enabled` | `true` to allow new transcription |
| `FfmpegPath`, `WhisperPath`, `ModelPath` | Absolute paths |
| `ModelSha256` | The approved model's SHA-256 |

Apply the core migration and restart the Lens. Tools are host only: `transcribe_call_recording`, `search_call_recording_transcripts` (returns matching recording metadata) and `get_call_recording_transcript` (only when the user asks for the text). One job runs at a time, up to 15 minutes of audio, with no hosted fallback. M4A decoding makes a short-lived copy in the user's temporary folder; after an abrupt shutdown look for leftover `guardianeye-call-*` files. Transcripts are searchable text in PostgreSQL, so protect the database and backups accordingly.

## Not built

Linking a recording to a visit, deleting expired recordings automatically, and transcription on the phone.
