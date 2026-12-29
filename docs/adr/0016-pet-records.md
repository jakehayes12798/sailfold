# Pet records are species-agnostic, reviewed before extraction is saved, and shared only for limited care

- Status: Accepted

## Context

A household's animals need records from clinic PDFs and portals. FHIR R4 has no veterinary profile set beyond the draft `patient-animal` extension. A misread document must not become a fact.

## Decision

- A pet is a data subject with a profile row in the `pets` schema. Species, breed and reproductive status are text with an optional code (SNOMED CT Veterinary where known), so a new species needs no schema change. Typed tables map to FHIR resources on export; no veterinary conformance is claimed.
- PDF extraction is rule-based and only stages candidates, each with its page, source line and flags. Ambiguous or missing values are left empty, never guessed. A person approves each candidate, supplies flagged values and acknowledges conflicts or a patient mismatch. Approval rechecks for duplicates; rejection saves nothing. Scans without selectable text are refused.
- Extraction and approval tools are host-only. So is anything that reads files from the host or changes a saved clinic portal address, because the owner later types a password there.
- The host operator names one login, `Gateway:PetCareShareOwner`, that can create a care share for chosen pets lasting 1 to 168 hours. The link's random credential is stored only as a digest, is carried in the URL fragment, and can be revoked. The recipient sees pet names, vaccine names and dates, and current medications. Documents, notes, visits and contacts are excluded.
- Share reads, creation and revocation are audited in the Pets change log. A refused read of an existing share is recorded there at most once an hour; a refusal that matches no share goes to the operator log, so anonymous requests cannot fill the append-only history. Invalid, expired and revoked links get the same response.

## Consequences

- A wrong extraction costs a rejected candidate, not a wrong record.
- Unsupported PDF layouts have to be entered by hand.
- Anyone holding a live care link can read what it shows.
