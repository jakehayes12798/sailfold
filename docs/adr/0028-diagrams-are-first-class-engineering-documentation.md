# Diagrams are first-class, maintained engineering documentation

- Status: Proposed

## Context

Sailfold's architecture spans application components, service boundaries, data flows, security and authorization rules, integrations, infrastructure, and its relational database. These systems are difficult to understand from prose and source code alone. A small number of accurate, focused diagrams can make important relationships and behavior easier to review.

The repository already has a useful precedent: `docs/database-schema.md` presents a generated Mermaid entity-relationship view, and `docs/database-schema.dbml` provides a generated DBML representation for dbdiagram. Both are produced from the migrated database by `DatabaseSchemaDocumentTests`; they are not hand-maintained diagrams.

We need a convention that expands this practice beyond database schema without adding a diagramming platform, build service, or unnecessary tooling. It must also keep diagrams trustworthy as implementation changes.

## Decision

Sailfold treats diagrams as first-class, version-controlled engineering documentation. Diagrams are maintained alongside the implementation and documentation they describe.

### Locations and organization

- Store general-purpose diagrams under `docs/diagrams/`.
- Maintain `docs/diagrams/README.md` as an index describing each diagram, its purpose, status, and source format.
- Use descriptive, lowercase kebab-case filenames.
- Keep a diagram focused on one system view or question. Prefer several small, linked diagrams over one unreadable system-wide picture.
- Keep existing generated artifacts at paths required by their generators. In particular, do not move or hand-edit `docs/database-schema.md` or `docs/database-schema.dbml`; list and link them from the diagram index.

### Supported formats and selection

Use the smallest suitable text-based format already supported by the repository and GitHub:

- **Mermaid** is the default for architecture, component and service relationships, network topology, trust boundaries, request/data flows, sequence interactions, state machines, and operational workflows. Embed Mermaid in Markdown files under `docs/diagrams/` so GitHub renders it in place.
- **DBML** is supported for relational database schemas and is intended to be viewed with dbdiagram. Keep the `.dbml` source in version control. Do not use DBML for non-relational flows or general architecture.
- The existing database-schema generation workflow remains authoritative for Sailfold's schema diagrams. Update both generated outputs through `DatabaseSchemaDocumentTests`, never by editing either output manually.

Do not introduce another diagramming language, hosted service, paid plan, or runtime/build dependency without a separate decision showing a material benefit. Rendered image exports are optional presentation artifacts, not the canonical source.

### Diagram accuracy and status

Every general-purpose diagram must identify its purpose and distinguish design intent from actual behavior. Use one of these status values in its accompanying Markdown:

- **Proposed** — intended design that is not yet implemented.
- **Implemented** — represented behavior exists in the code or configuration, but the complete flow has not been verified end to end.
- **Verified** — the described behavior has been exercised by an identified automated or manual verification.

For mixed diagrams, label individual components or paths when their status differs; do not imply that the entire flow has one status when it does not. A Verified diagram must state the verification performed and when it was performed. Link to the relevant source of truth (code, configuration, ADR, or operational documentation).

Show meaningful boundaries and relationships explicitly: direction of flow, protocols, relevant interfaces, trust/security boundaries, data ownership, and conditional or failure paths where they affect understanding. Do not put credentials, tokens, personal information, or real household secrets in diagrams. Use placeholders for environment-specific values.

Each general-purpose diagram page must begin with concise metadata outside the diagram source:

- **Status:** Proposed, Implemented, or Verified.
- **Purpose / scope:** what the diagram explains and any important exclusions.
- **Source of truth:** links to the relevant code, configuration, ADR, or operational documentation.
- **Verification:** required only for Verified diagrams; name the test or manual procedure and the date it passed.

Use clear labels rather than relying on color or shape alone. Label arrows with the protocol, event, or meaning when it is not self-evident; make trust boundaries and optional/failure paths explicit when they affect security or behavior. Choose a readable direction and layout for the particular flow rather than forcing every diagram into one orientation. Add a small legend when notation is not obvious.

### Maintenance and review

Update an existing diagram in the same PR as a change that materially affects what it describes. This includes changes to:

- service or component boundaries, dependencies, or public interfaces;
- request, event, or data flows and synchronization behavior;
- authentication, authorization, privacy, or trust boundaries;
- database entities, relationships, or schema-generation behavior;
- deployment, network topology, infrastructure, or operational lifecycle;
- meaningful state transitions or failure/recovery paths.

A diagram is not required for every implementation detail or local refactor. Create a new diagram only when it explains a distinct view that existing diagrams cannot express clearly. Update the index and links when adding, renaming, or removing diagrams. Remove or mark obsolete diagrams when the behavior they describe is retired.

Contributors and agents must inspect the diagram index and relevant diagrams when working in these areas, and include any required diagram changes in the same PR as the implementation. Reviewers should treat stale or misleading diagrams as documentation defects.

### Validation

- Keep Mermaid diagrams in Markdown so GitHub can render them during review. Check syntax and rendered output when editing them.
- Validate DBML using the existing schema-generation/test workflow for generated schema artifacts. For other DBML, check the source with dbdiagram's DBML renderer/editor when available.
- Do not add a mandatory renderer or CI dependency solely for diagrams at this stage. Add automated validation only when it can be maintained with existing tooling and provides clear value.
- Do not commit generated image exports unless a concrete publishing or embedding requirement needs them.

## Consequences

- Architecture and operational knowledge becomes easier to discover and review without relying on prose alone.
- Diagram changes become part of normal implementation work when a documented system view changes.
- Mermaid provides GitHub-native previews for most flows, while DBML preserves the existing database-schema workflow.
- Contributors must keep status labels and diagrams aligned with the implementation; Verified claims require evidence.
- The convention intentionally avoids a new platform, paid service, or build dependency. More specialized formats can be considered later through a separate ADR if a real need emerges.
