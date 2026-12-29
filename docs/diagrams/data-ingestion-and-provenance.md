# Data ingestion and provenance

- **Status:** Implemented
- **Purpose / scope:** a health record file imported on the host, from the Pending folder to stored facts, their source and any disagreement. Connected health system sync and lab result entry reach the same importer, and the second diagram shows the states of a health system connection, which decide whether it is synced. There is no review or approval step on this path; reviewed extraction from pet clinic PDFs is a [separate path](../adr/0016-pet-records.md) and is not drawn.
- **Source of truth:** [import tool](../../Sailfold.Lens.Health/Tools/HealthTools.cs), [importer](../../Sailfold.Lens.Health/Services/HealthImporter.cs), [Pending folder](../../Sailfold.Core/Import/PendingFolder.cs), [claims and conflicts](../../Sailfold.Data/FactClaims.cs), [provenance decision](../adr/0010-facts-keep-their-provenance.md), [connector](../../Sailfold.Lens.Health/Services/HealthSystemConnector.cs), [disconnection](../../Sailfold.Lens.Health/Services/HealthConnectionDisconnectService.cs), [health import guide](../health-import.md)

```mermaid
flowchart TD
  File["File in the Pending folder"] --> Tool["import_health_file, host only: caller is the person or their guardian, provider is registered"]
  Other["Health system sync and lab result entry"] --> Read
  Tool --> Read["Check name, type and size, then hash"]
  Read -->|"same file already held for another person"| Stop["Refused"]
  Read --> Keep[("Source document and ingest run, the file encrypted when a key is configured")]
  Keep --> Kind{"File content"}
  Kind -->|"FHIR R4 Bundle or C-CDA"| Map["Read each record: validate, classify sensitivity"]
  Kind -->|"anything else: no facts extracted"| DocRef["DocumentReference for the original, made for every file"]
  Map -->|"same content already stored"| Skip["Skipped, sensitivity may be raised"]
  Map --> Claim["Fact claim: value, source kind, source, time, document"]
  Claim --> Resource[("Versioned FHIR resource and its Provenance")]
  Map --> DocRef
  Claim -->|"a different source disagrees"| Conflict["Open conflict: earlier value stays effective, newcomer is kept"]
  Conflict --> Show["get_conflicts shows both values and sources"]
  Show --> Resolve["resolve_conflict: the person or their guardian chooses or corrects"]
```

Validation problems are reported as warnings and the record is kept. If an import stops part way, what was already saved stays and the ingest run is marked failed.

## Health system connection states

Only an active connection is synced.

```mermaid
stateDiagram-v2
  state "active" as Active
  state "needs-reconnect" as Reconnect
  state "disconnecting" as Disconnecting
  [*] --> Active: portal sign-in completes
  Active --> Reconnect: saved sign-in no longer works
  Reconnect --> Active: same patient signs in again
  Active --> Disconnecting: confirmed disconnect
  Reconnect --> Disconnecting: confirmed disconnect
  Disconnecting --> Disconnecting: saved sign-in not destroyed yet, repeat the call
  Disconnecting --> Active: same patient signs in again
  Disconnecting --> [*]: saved sign-in destroyed, connection removed
```

Disconnecting also cancels pending sign-in links for that person and provider, and is refused while a sync runs. Imported records, documents, reminders, the provider and history are kept.
