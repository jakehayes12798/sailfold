# Every fact keeps its source, and disagreements are surfaced

- Status: Accepted

## Context

Records come from portals, documents, imports, assistants and the household itself. Sources can be wrong or disagree. A re-import must not undo a correction, and a correction must not hide what the source said.

## Decision

- A value is a claim with a source (portal, document or user), an assertion time and, where one exists, a link to the source document. Claims are kept, not overwritten. They live in the shared `core` schema.
- The first effective value stays in place when a different source disagrees; the newcomer is recorded and an open conflict is raised. An update from the same source replaces its own earlier value, and a household correction becomes effective.
- A person with write access resolves a conflict. The decision and who made it are recorded.
- A person or an active guardian can report medications, conditions, allergies and vaccinations that no provider holds. They are stored as their own FHIR resources marked self-reported, keep the reporter and subject separately, appear beside provider records with that label, and are never presented as verified, prescribed or administered. They follow the same access and sensitivity rules as other health records.
- Imports are recorded (who, source, counts, warnings, mapper version) and are idempotent: provider identifiers where reliable, content hashes or domain keys otherwise. Source time is kept separate from import time.
- A failed sync never erases the last successful data.
- An assistant records only what a source states and says when it inferred something. Unknown or approximate values are marked as such, not filled in.

## Consequences

- Answers can say where a figure came from and how old it is.
- Conflicts add a review step for the household.
- A new Lens that accepts data from more than one source uses the shared claim operations instead of its own.
