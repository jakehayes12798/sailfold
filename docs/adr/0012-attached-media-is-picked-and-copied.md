# Photos and videos are attached by picking them, and GuardianEye keeps a copy

- Status: Accepted

## Context

Households want phone photos and videos on their records. Google's Photos Library API returns only content the calling app created, so an app cannot search a member's library, and picker download links expire.

## Decision

- A member picks items and GuardianEye keeps its own encrypted copy, on a record or directly on a person, pet or vehicle. It does not sync, index or search any photo library.
- The mobile app uses the phone's photo picker. The web app uploads files from the computer. No Google permission is requested.
- Access follows the record or subject: seeing a health record or call recording through a share shows its photos, while changing them takes the person or their guardian.
- Location stored in a file is kept.
- An assistant gets details and a link, and receives a photo itself only when a member asks about that one.

## Consequences

- Searching a whole library stays in the photo service.
- The host stores and backs up copies, and videos need much more space.
- A kept location travels with the item to anyone who can see the record.
- Videos are encrypted in segments as they arrive and decrypted only where read, so seeking works. They are not converted, so a device that cannot play a format has to download it. An upload that fails starts again.
- Attachments require the document encryption key ([document encryption](../document-encryption.md)).
