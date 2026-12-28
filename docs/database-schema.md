# Database schema

Generated from a freshly migrated database by `DatabaseSchemaDocumentTests`. Do not edit it by hand: after a schema change, set `SAILFOLD_UPDATE_SCHEMA_DOC=1`, run that test against a scratch database and commit the result. The test fails while this file is out of date.

Diagrams show key columns and foreign keys. Lines to `core.household` are left out, because almost every table has one. Click a table name under a diagram to see its columns and unique keys. A reference held without a foreign key (for example `RecordKind` with `RecordId`) has no line. `RLS` means row-level security is enabled and forced; `append-only` means triggers refuse updates and deletes.

## bills

```mermaid
erDiagram
    bills_observations["bills.observations"] {
        bigint id PK
    }
```

<details>
<summary><code>bills.observations</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | bigint |  | PK |  |
| `source` | text |  |  |  |
| `name` | text |  |  |  |
| `amount` | numeric |  |  |  |
| `due_date` | date | yes |  |  |
| `payment_url` | text |  |  |  |
| `first_fetched_at` | timestamptz |  |  |  |
| `fetched_at` | timestamptz |  |  |  |

Unique: `(source, amount, due_date)`

</details>

## core

```mermaid
erDiagram
    core_access_grant["core.access_grant"] {
        uuid Id PK
        uuid SubjectId FK
        uuid GranteeId FK
    }
    core_access_log["core.access_log"] {
        uuid Id PK
    }
    core_activity_notification_preference["core.activity_notification_preference"] {
        uuid HouseholdId FK
        uuid AccountId PK, FK
        uuid PersonId FK
    }
    core_activity_read_receipt["core.activity_read_receipt"] {
        uuid HouseholdId FK
        uuid AccountId PK, FK
        uuid PersonId FK
        uuid EventId PK, FK
    }
    core_activity_snooze["core.activity_snooze"] {
        uuid HouseholdId FK
        uuid AccountId PK, FK
        uuid PersonId FK
        uuid EventId PK, FK
    }
    core_attachment["core.attachment"] {
        uuid Id PK
        uuid HouseholdId FK
        uuid SubjectId FK
    }
    core_attachment_audit["core.attachment_audit"] {
        uuid Id PK
        uuid HouseholdId FK
    }
    core_call_recording["core.call_recording"] {
        uuid Id PK
        uuid HouseholdId FK
        uuid SubjectId FK
    }
    core_call_recording_audit["core.call_recording_audit"] {
        uuid Id PK
        uuid HouseholdId FK
    }
    core_call_recording_transcript["core.call_recording_transcript"] {
        uuid RecordingId PK, FK
    }
    core_care_reminder["core.care_reminder"] {
        uuid Id PK
        uuid HouseholdId FK
        uuid SubjectId FK
    }
    core_commitment["core.commitment"] {
        uuid Id PK
        uuid HouseholdId FK
        uuid OwnerPersonId FK
    }
    core_commitment_event["core.commitment_event"] {
        uuid Id PK
        uuid HouseholdId FK
        uuid CommitmentId FK
        uuid ActorPersonId FK
    }
    core_confirmed_action_proposal["core.confirmed_action_proposal"] {
        uuid Id PK
    }
    core_connected_mailbox["core.connected_mailbox"] {
        uuid Id PK
        uuid HouseholdId FK
        uuid OwnerPersonId FK
    }
    core_connected_service["core.connected_service"] {
        uuid Id PK
        uuid HouseholdId FK
    }
    core_data_subject["core.data_subject"] {
        uuid Id PK
        uuid HouseholdId FK
    }
    core_fact_claim["core.fact_claim"] {
        uuid Id PK
        uuid HouseholdId FK
        uuid SubjectId FK
        uuid ActorSubjectId FK
        uuid SourceDocumentId FK
        uuid SupersedesId FK
    }
    core_fact_conflict["core.fact_conflict"] {
        uuid Id PK
        uuid HouseholdId FK
        uuid SubjectId FK
        uuid ExistingClaimId FK
        uuid IncomingClaimId FK
        uuid ResolvedClaimId FK
        uuid ResolvedBy FK
    }
    core_goal["core.goal"] {
        uuid Id PK
        uuid HouseholdId FK
        uuid OwnerPersonId FK
    }
    core_goal_check_in["core.goal_check_in"] {
        uuid Id PK
        uuid GoalId FK
        uuid SupersedesId FK, UK
    }
    core_goal_pause["core.goal_pause"] {
        uuid Id PK
        uuid GoalId FK
    }
    core_goal_share["core.goal_share"] {
        uuid Id PK
        uuid GoalId FK
        uuid GranteePersonId FK
    }
    core_grant_event["core.grant_event"] {
        uuid Id PK
    }
    core_guardianship["core.guardianship"] {
        uuid Id PK
        uuid GuardianId FK
        uuid ChildId FK
    }
    core_host_alert["core.host_alert"] {
        uuid Id PK
        uuid HouseholdId FK
    }
    core_host_alert_delivery["core.host_alert_delivery"] {
        uuid RegistrationId PK, FK
        uuid AlertId PK, FK
        timestamptz Revision PK
        uuid HouseholdId FK
        uuid PersonId FK
    }
    core_household["core.household"] {
        uuid Id PK
    }
    core_inbound_event["core.inbound_event"] {
        uuid Id PK
        uuid HouseholdId FK
    }
    core_inbound_webhook["core.inbound_webhook"] {
        uuid Id PK
        uuid HouseholdId FK, UK
        bytea TokenHash UK
    }
    core_mobile_session["core.mobile_session"] {
        uuid Id PK
        uuid HouseholdId FK
        uuid PersonId FK
        uuid AccountId FK
    }
    core_monitor_event["core.monitor_event"] {
        bigint Sequence PK
        uuid Version UK
        uuid HouseholdId FK
        uuid PersonId FK
    }
    core_named_location["core.named_location"] {
        uuid Id PK
        uuid HouseholdId FK
        uuid OwnerPersonId FK
    }
    core_person_account["core.person_account"] {
        uuid Id PK
        uuid PersonId FK
    }
    core_push_delivery["core.push_delivery"] {
        uuid RegistrationId PK, FK
        uuid EventId PK, FK
        timestamptz Revision PK
        uuid HouseholdId FK
        uuid PersonId FK
    }
    core_push_registration["core.push_registration"] {
        uuid Id PK
        uuid HouseholdId FK
        uuid PersonId FK
        uuid AccountId FK
        uuid SessionId FK, UK
    }
    core_source_document["core.source_document"] {
        uuid Id PK
        uuid HouseholdId FK
        uuid SubjectId FK
    }
    core_watch_list_entry["core.watch_list_entry"] {
        uuid Id PK
        uuid HouseholdId FK
        uuid AddedByPersonId FK
    }
    core_data_subject ||--o{ core_access_grant : "GranteeId"
    core_data_subject ||--o{ core_access_grant : "SubjectId"
    core_data_subject ||--o{ core_activity_notification_preference : "PersonId"
    core_person_account ||--o| core_activity_notification_preference : "AccountId"
    core_care_reminder ||--o{ core_activity_read_receipt : "EventId"
    core_data_subject ||--o{ core_activity_read_receipt : "PersonId"
    core_person_account ||--o{ core_activity_read_receipt : "AccountId"
    core_care_reminder ||--o{ core_activity_snooze : "EventId"
    core_data_subject ||--o{ core_activity_snooze : "PersonId"
    core_person_account ||--o{ core_activity_snooze : "AccountId"
    core_data_subject ||--o{ core_attachment : "SubjectId"
    core_call_recording ||--o| core_call_recording_transcript : "RecordingId"
    core_data_subject ||--o{ core_call_recording : "SubjectId"
    core_data_subject ||--o{ core_care_reminder : "SubjectId"
    core_commitment ||--o{ core_commitment_event : "CommitmentId"
    core_data_subject ||--o{ core_commitment_event : "ActorPersonId"
    core_data_subject ||--o{ core_commitment : "OwnerPersonId"
    core_data_subject ||--o{ core_connected_mailbox : "OwnerPersonId"
    core_data_subject |o--o{ core_fact_claim : "ActorSubjectId"
    core_data_subject ||--o{ core_fact_claim : "SubjectId"
    core_fact_claim |o--o{ core_fact_claim : "SupersedesId"
    core_source_document |o--o{ core_fact_claim : "SourceDocumentId"
    core_data_subject |o--o{ core_fact_conflict : "ResolvedBy"
    core_data_subject ||--o{ core_fact_conflict : "SubjectId"
    core_fact_claim ||--o{ core_fact_conflict : "ExistingClaimId"
    core_fact_claim ||--o{ core_fact_conflict : "IncomingClaimId"
    core_fact_claim |o--o{ core_fact_conflict : "ResolvedClaimId"
    core_goal_check_in |o--o| core_goal_check_in : "SupersedesId"
    core_goal ||--o{ core_goal_check_in : "GoalId"
    core_goal ||--o{ core_goal_pause : "GoalId"
    core_data_subject ||--o{ core_goal_share : "GranteePersonId"
    core_goal ||--o{ core_goal_share : "GoalId"
    core_data_subject ||--o{ core_goal : "OwnerPersonId"
    core_data_subject ||--o{ core_guardianship : "ChildId"
    core_data_subject ||--o{ core_guardianship : "GuardianId"
    core_data_subject ||--o{ core_host_alert_delivery : "PersonId"
    core_host_alert ||--o{ core_host_alert_delivery : "AlertId"
    core_push_registration ||--o{ core_host_alert_delivery : "RegistrationId"
    core_data_subject ||--o{ core_mobile_session : "PersonId"
    core_person_account |o--o{ core_mobile_session : "AccountId"
    core_data_subject ||--o{ core_monitor_event : "PersonId"
    core_data_subject ||--o{ core_named_location : "OwnerPersonId"
    core_data_subject ||--o{ core_person_account : "PersonId"
    core_care_reminder ||--o{ core_push_delivery : "EventId"
    core_data_subject ||--o{ core_push_delivery : "PersonId"
    core_push_registration ||--o{ core_push_delivery : "RegistrationId"
    core_data_subject ||--o{ core_push_registration : "PersonId"
    core_mobile_session |o--o| core_push_registration : "SessionId"
    core_person_account ||--o{ core_push_registration : "AccountId"
    core_data_subject |o--o{ core_source_document : "SubjectId"
    core_data_subject ||--o{ core_watch_list_entry : "AddedByPersonId"
```

<details>
<summary><code>core.access_grant</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `HouseholdId` | uuid |  |  |  |
| `SubjectId` | uuid |  | FK | `core.data_subject` |
| `GranteeId` | uuid |  | FK | `core.data_subject` |
| `Domain` | varchar(50) |  |  |  |
| `IncludesSensitive` | boolean |  |  |  |
| `Level` | varchar(20) |  |  |  |
| `CreatedAt` | timestamptz |  |  |  |
| `CreatedBy` | uuid | yes |  |  |
| `ExpiresAt` | timestamptz | yes |  |  |
| `RevokedAt` | timestamptz | yes |  |  |
| `RevokedBy` | uuid | yes |  |  |
| `Note` | varchar(1000) | yes |  |  |

</details>

<details>
<summary><code>core.access_log</code> · RLS · append-only</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `At` | timestamptz |  |  |  |
| `CallerPersonId` | uuid | yes |  |  |
| `Actor` | varchar(400) |  |  |  |
| `SubjectId` | uuid | yes |  |  |
| `Domain` | varchar(50) |  |  |  |
| `Tool` | varchar(100) |  |  |  |
| `Outcome` | varchar(20) |  |  |  |
| `Count` | integer |  |  |  |
| `Origin` | varchar(20) |  |  |  |
| `RequestId` | varchar(100) |  |  |  |
| `HouseholdId` | uuid |  |  |  |

</details>

<details>
<summary><code>core.activity_notification_preference</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `HouseholdId` | uuid |  | FK | `core.household` |
| `AccountId` | uuid |  | PK, FK | `core.person_account` |
| `PersonId` | uuid |  | FK | `core.data_subject` |
| `CareReminders` | boolean |  |  |  |
| `QuietStart` | integer | yes |  |  |
| `QuietEnd` | integer | yes |  |  |
| `TimeZone` | varchar(100) |  |  |  |
| `DailyLimit` | integer | yes |  |  |

</details>

<details>
<summary><code>core.activity_read_receipt</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `HouseholdId` | uuid |  | FK | `core.household` |
| `AccountId` | uuid |  | PK, FK | `core.person_account` |
| `PersonId` | uuid |  | FK | `core.data_subject` |
| `EventId` | uuid |  | PK, FK | `core.care_reminder` |
| `Revision` | timestamptz |  |  |  |

</details>

<details>
<summary><code>core.activity_snooze</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `HouseholdId` | uuid |  | FK | `core.household` |
| `AccountId` | uuid |  | PK, FK | `core.person_account` |
| `PersonId` | uuid |  | FK | `core.data_subject` |
| `EventId` | uuid |  | PK, FK | `core.care_reminder` |
| `Until` | timestamptz |  |  |  |

</details>

<details>
<summary><code>core.attachment</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `HouseholdId` | uuid |  | FK | `core.household` |
| `SubjectId` | uuid |  | FK | `core.data_subject` |
| `Domain` | varchar(50) |  |  |  |
| `RecordKind` | varchar(30) |  |  |  |
| `RecordId` | uuid |  |  |  |
| `FileName` | varchar(255) |  |  |  |
| `ContentType` | varchar(100) |  |  |  |
| `Sha256` | varchar(64) |  |  |  |
| `SizeBytes` | bigint |  |  |  |
| `StoragePath` | varchar(200) |  |  |  |
| `Caption` | varchar(500) | yes |  |  |
| `AddedAt` | timestamptz |  |  |  |
| `AddedBy` | varchar(400) |  |  |  |

Unique: `("HouseholdId", "RecordKind", "RecordId", "Sha256")`

</details>

<details>
<summary><code>core.attachment_audit</code> · RLS · append-only</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `At` | timestamptz |  |  |  |
| `HouseholdId` | uuid |  | FK | `core.household` |
| `AttachmentId` | uuid |  |  |  |
| `SubjectId` | uuid |  |  |  |
| `Action` | varchar(20) |  |  |  |
| `Sha256` | varchar(64) |  |  |  |
| `CallerPersonId` | uuid | yes |  |  |
| `Actor` | varchar(400) |  |  |  |
| `Origin` | varchar(20) |  |  |  |
| `RequestId` | varchar(100) |  |  |  |

</details>

<details>
<summary><code>core.call_recording</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `HouseholdId` | uuid |  | FK | `core.household` |
| `SubjectId` | uuid |  | FK | `core.data_subject` |
| `FileName` | varchar(255) |  |  |  |
| `ContentType` | varchar(100) |  |  |  |
| `Sha256` | varchar(64) |  |  |  |
| `SizeBytes` | bigint |  |  |  |
| `DurationSeconds` | integer | yes |  |  |
| `StoragePath` | varchar(1000) |  |  |  |
| `Counterparty` | varchar(200) | yes |  |  |
| `CalledAt` | timestamptz | yes |  |  |
| `Direction` | varchar(20) |  |  |  |
| `CapturedHow` | varchar(30) |  |  |  |
| `Source` | varchar(200) | yes |  |  |
| `ConsentNote` | varchar(500) |  |  |  |
| `Notes` | varchar(2000) | yes |  |  |
| `ExpiresOn` | date | yes |  |  |
| `ImportedAt` | timestamptz |  |  |  |
| `ImportedBy` | varchar(400) |  |  |  |

Unique: `("HouseholdId", "Sha256")`

</details>

<details>
<summary><code>core.call_recording_audit</code> · RLS · append-only</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `At` | timestamptz |  |  |  |
| `HouseholdId` | uuid |  | FK | `core.household` |
| `RecordingId` | uuid |  |  |  |
| `SubjectId` | uuid |  |  |  |
| `Action` | varchar(20) |  |  |  |
| `Sha256` | varchar(64) |  |  |  |
| `SizeBytes` | bigint |  |  |  |
| `CallerPersonId` | uuid | yes |  |  |
| `Actor` | varchar(400) |  |  |  |
| `Origin` | varchar(20) |  |  |  |
| `RequestId` | varchar(100) |  |  |  |

</details>

<details>
<summary><code>core.call_recording_transcript</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `RecordingId` | uuid |  | PK, FK | `core.call_recording` |
| `Text` | varchar(24000) |  |  |  |
| `EngineVersion` | varchar(80) |  |  |  |
| `Model` | varchar(120) |  |  |  |
| `Language` | varchar(16) | yes |  |  |
| `GeneratedAt` | timestamptz |  |  |  |

</details>

<details>
<summary><code>core.care_reminder</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `HouseholdId` | uuid |  | FK | `core.household` |
| `SubjectId` | uuid |  | FK | `core.data_subject` |
| `Domain` | varchar(30) |  |  |  |
| `EventKey` | varchar(500) |  |  |  |
| `ItemKind` | varchar(40) |  |  |  |
| `ItemDisplay` | varchar(500) |  |  |  |
| `DueOn` | date | yes |  |  |
| `DueDateIsManual` | boolean |  |  |  |
| `OptedIn` | boolean |  |  |  |
| `Status` | varchar(20) |  |  |  |
| `UpdatedAt` | timestamptz |  |  |  |

Unique: `("HouseholdId", "Domain", "EventKey")`

</details>

<details>
<summary><code>core.commitment</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `HouseholdId` | uuid |  | FK | `core.household` |
| `OwnerPersonId` | uuid |  | FK | `core.data_subject` |
| `Title` | varchar(200) |  |  |  |
| `TitleKey` | varchar(200) |  |  |  |
| `DueOn` | date | yes |  |  |
| `Status` | varchar(20) |  |  |  |
| `Visibility` | varchar(20) |  |  |  |
| `SharedWith` | uuid[] |  |  |  |
| `CreatedAt` | timestamptz |  |  |  |

Unique: `("HouseholdId", "OwnerPersonId", "TitleKey", "DueOn")` where `(("Status")::text = 'open'::text)`

</details>

<details>
<summary><code>core.commitment_event</code> · RLS · append-only</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `HouseholdId` | uuid |  | FK | `core.household` |
| `CommitmentId` | uuid |  | FK | `core.commitment` |
| `ActorPersonId` | uuid |  | FK | `core.data_subject` |
| `Action` | varchar(30) |  |  |  |
| `DueOn` | date | yes |  |  |
| `Visibility` | varchar(20) |  |  |  |
| `At` | timestamptz |  |  |  |

</details>

<details>
<summary><code>core.confirmed_action_proposal</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `AccountId` | uuid |  |  |  |
| `PersonId` | uuid |  |  |  |
| `SessionId` | uuid |  |  |  |
| `Action` | varchar(80) |  |  |  |
| `ResourceVersion` | uuid |  |  |  |
| `Hash` | varchar(64) |  |  |  |
| `IdempotencyKey` | uuid |  |  |  |
| `PreparedAt` | timestamptz |  |  |  |
| `ExpiresAt` | timestamptz |  |  |  |
| `ReceiptId` | uuid | yes |  |  |
| `CompletedAt` | timestamptz | yes |  |  |
| `Outcome` | varchar(32) | yes |  |  |

</details>

<details>
<summary><code>core.connected_mailbox</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `HouseholdId` | uuid |  | FK | `core.household` |
| `OwnerPersonId` | uuid |  | FK | `core.data_subject` |
| `Alias` | varchar(40) |  |  |  |
| `IsShared` | boolean |  |  |  |
| `TokenSecretId` | varchar(100) |  |  |  |
| `ConnectedAt` | timestamptz |  |  |  |

Unique: `("HouseholdId", "Alias")` where `"IsShared"`; `("HouseholdId", "OwnerPersonId", "Alias")`

</details>

<details>
<summary><code>core.connected_service</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `HouseholdId` | uuid |  | FK | `core.household` |
| `Name` | varchar(60) |  |  |  |
| `NameKey` | varchar(60) |  |  |  |
| `Subtitle` | varchar(120) | yes |  |  |
| `Url` | varchar(500) | yes |  |  |
| `IconKey` | varchar(30) |  |  |  |
| `SortOrder` | integer |  |  |  |
| `IsEnabled` | boolean |  |  |  |

Unique: `("HouseholdId", "NameKey")`

</details>

<details>
<summary><code>core.data_subject</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `HouseholdId` | uuid |  | FK | `core.household` |
| `Kind` | varchar(20) |  |  |  |
| `DisplayName` | varchar(200) |  |  |  |
| `CreatedAt` | timestamptz |  |  |  |

Unique: `("HouseholdId", "Kind", "DisplayName")`

</details>

<details>
<summary><code>core.fact_claim</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `HouseholdId` | uuid |  | FK | `core.household` |
| `SubjectId` | uuid |  | FK | `core.data_subject` |
| `Lens` | varchar(50) |  |  |  |
| `FactKey` | varchar(500) |  |  |  |
| `Value` | jsonb |  |  |  |
| `SourceKind` | varchar(30) |  |  |  |
| `ClaimType` | varchar(30) |  |  |  |
| `ClaimStatus` | varchar(20) |  |  |  |
| `Source` | varchar(500) |  |  |  |
| `AssertedAt` | timestamptz |  |  |  |
| `ActorSubjectId` | uuid | yes | FK | `core.data_subject` |
| `SourceDocumentId` | uuid | yes | FK | `core.source_document` |
| `IsEffective` | boolean |  |  |  |
| `SupersedesId` | uuid | yes | FK | `core.fact_claim` |

Unique: `("SubjectId", "Lens", "FactKey")` where `"IsEffective"`

</details>

<details>
<summary><code>core.fact_conflict</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `HouseholdId` | uuid |  | FK | `core.household` |
| `SubjectId` | uuid |  | FK | `core.data_subject` |
| `Lens` | varchar(50) |  |  |  |
| `FactKey` | varchar(500) |  |  |  |
| `ExistingClaimId` | uuid |  | FK | `core.fact_claim` |
| `IncomingClaimId` | uuid |  | FK | `core.fact_claim` |
| `OpenedAt` | timestamptz |  |  |  |
| `ResolvedAt` | timestamptz | yes |  |  |
| `Resolution` | varchar(30) | yes |  |  |
| `ResolvedClaimId` | uuid | yes | FK | `core.fact_claim` |
| `ResolvedBy` | uuid | yes | FK | `core.data_subject` |

</details>

<details>
<summary><code>core.goal</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `HouseholdId` | uuid |  | FK | `core.household` |
| `OwnerPersonId` | uuid |  | FK | `core.data_subject` |
| `Title` | varchar(200) |  |  |  |
| `TitleKey` | varchar(200) |  |  |  |
| `Target` | numeric(18,4) |  |  |  |
| `Unit` | varchar(40) |  |  |  |
| `Period` | varchar(10) |  |  |  |
| `Weekdays` | integer |  |  |  |
| `TimeZone` | varchar(100) |  |  |  |
| `StartsOn` | date |  |  |  |
| `EndsOn` | date | yes |  |  |
| `ArchivedOn` | date | yes |  |  |
| `CreatedAt` | timestamptz |  |  |  |
| `CreatedBy` | varchar(400) |  |  |  |

Unique: `("HouseholdId", "OwnerPersonId", "TitleKey")` where `("ArchivedOn" IS NULL)`

</details>

<details>
<summary><code>core.goal_check_in</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `HouseholdId` | uuid |  |  |  |
| `GoalId` | uuid |  | FK | `core.goal` |
| `Date` | date |  |  |  |
| `Amount` | numeric(18,4) |  |  |  |
| `Note` | varchar(1000) | yes |  |  |
| `RecordedAt` | timestamptz |  |  |  |
| `RecordedBy` | varchar(400) |  |  |  |
| `SupersedesId` | uuid | yes | FK, UK | `core.goal_check_in` |
| `IsSuperseded` | boolean |  |  |  |
| `IsRemoval` | boolean |  |  |  |
| `Evidence` | varchar(300) | yes |  |  |

Unique: `("GoalId", "Date", "Evidence")` where `(("Evidence" IS NOT NULL) AND (NOT "IsSuperseded") AND (NOT "IsRemoval"))`; `("SupersedesId")`

</details>

<details>
<summary><code>core.goal_pause</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `HouseholdId` | uuid |  |  |  |
| `GoalId` | uuid |  | FK | `core.goal` |
| `StartsOn` | date |  |  |  |
| `EndsOn` | date | yes |  |  |

</details>

<details>
<summary><code>core.goal_share</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `HouseholdId` | uuid |  |  |  |
| `GoalId` | uuid |  | FK | `core.goal` |
| `GranteePersonId` | uuid |  | FK | `core.data_subject` |
| `CreatedAt` | timestamptz |  |  |  |
| `CreatedBy` | uuid |  |  |  |
| `RevokedAt` | timestamptz | yes |  |  |
| `RevokedBy` | uuid | yes |  |  |

Unique: `("GoalId", "GranteePersonId")` where `("RevokedAt" IS NULL)`

</details>

<details>
<summary><code>core.grant_event</code> · RLS · append-only</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `At` | timestamptz |  |  |  |
| `GrantId` | uuid |  |  |  |
| `Action` | varchar(20) |  |  |  |
| `SubjectId` | uuid |  |  |  |
| `GranteeId` | uuid |  |  |  |
| `Domain` | varchar(50) |  |  |  |
| `IncludesSensitive` | boolean |  |  |  |
| `ActorPersonId` | uuid | yes |  |  |
| `Actor` | varchar(400) |  |  |  |
| `Origin` | varchar(20) |  |  |  |
| `RequestId` | varchar(100) |  |  |  |
| `Note` | varchar(1000) | yes |  |  |

</details>

<details>
<summary><code>core.guardianship</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `HouseholdId` | uuid |  |  |  |
| `GuardianId` | uuid |  | FK | `core.data_subject` |
| `ChildId` | uuid |  | FK | `core.data_subject` |
| `StartsOn` | date |  |  |  |
| `EndsOn` | date | yes |  |  |
| `CreatedAt` | timestamptz |  |  |  |

</details>

<details>
<summary><code>core.host_alert</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `HouseholdId` | uuid |  | FK | `core.household` |
| `Key` | varchar(100) |  |  |  |
| `Active` | boolean |  |  |  |
| `Body` | varchar(200) |  |  |  |
| `ChangedAt` | timestamptz |  |  |  |
| `RaisedAt` | timestamptz |  |  |  |

Unique: `("HouseholdId", "Key")`

</details>

<details>
<summary><code>core.host_alert_delivery</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `RegistrationId` | uuid |  | PK, FK | `core.push_registration` |
| `AlertId` | uuid |  | PK, FK | `core.host_alert` |
| `Revision` | timestamptz |  | PK |  |
| `HouseholdId` | uuid |  | FK | `core.household` |
| `PersonId` | uuid |  | FK | `core.data_subject` |
| `SentAt` | timestamptz |  |  |  |

</details>

<details>
<summary><code>core.household</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `Name` | varchar(200) |  |  |  |
| `CreatedAt` | timestamptz |  |  |  |

</details>

<details>
<summary><code>core.inbound_event</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `HouseholdId` | uuid |  | FK | `core.household` |
| `DeliveryId` | varchar(200) |  |  |  |
| `Type` | varchar(40) |  |  |  |
| `Title` | varchar(200) |  |  |  |
| `Detail` | varchar(1000) | yes |  |  |
| `Url` | varchar(500) | yes |  |  |
| `OccurredAt` | timestamptz |  |  |  |
| `ReceivedAt` | timestamptz |  |  |  |

Unique: `("HouseholdId", "DeliveryId")`

</details>

<details>
<summary><code>core.inbound_webhook</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `HouseholdId` | uuid |  | FK, UK | `core.household` |
| `TokenHash` | bytea |  | UK |  |
| `SecretHash` | bytea |  |  |  |
| `SealedSigningKey` | bytea | yes |  |  |
| `IssuedAt` | timestamptz |  |  |  |

Unique: `("HouseholdId")`; `("TokenHash")`

</details>

<details>
<summary><code>core.mobile_session</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `HouseholdId` | uuid |  | FK | `core.household` |
| `PersonId` | uuid |  | FK | `core.data_subject` |
| `AccountId` | uuid | yes | FK | `core.person_account` |
| `SessionHash` | text |  |  |  |
| `Platform` | text |  |  |  |
| `Label` | varchar(48) |  |  |  |
| `LastSeen` | timestamptz |  |  |  |
| `RevokedAt` | timestamptz | yes |  |  |
| `LoginHash` | bytea |  |  |  |

Unique: `("AccountId", "SessionHash")`; `("LoginHash", "SessionHash")`

</details>

<details>
<summary><code>core.monitor_event</code> · RLS · append-only</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Sequence` | bigint |  | PK |  |
| `Version` | uuid |  | UK |  |
| `HouseholdId` | uuid |  | FK | `core.household` |
| `PersonId` | uuid |  | FK | `core.data_subject` |
| `AccountId` | uuid |  |  |  |
| `SessionId` | uuid |  |  |  |
| `State` | text |  |  |  |
| `Operation` | text |  |  |  |
| `IntervalDays` | integer |  |  |  |
| `At` | timestamptz |  |  |  |
| `LastCheck` | timestamptz | yes |  |  |

Unique: `("Version")`

</details>

<details>
<summary><code>core.named_location</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `HouseholdId` | uuid |  | FK | `core.household` |
| `OwnerPersonId` | uuid |  | FK | `core.data_subject` |
| `Name` | varchar(40) |  |  |  |
| `Latitude` | float8 |  |  |  |
| `Longitude` | float8 |  |  |  |
| `IsShared` | boolean |  |  |  |
| `CreatedAt` | timestamptz |  |  |  |

Unique: `("HouseholdId", "Name")` where `"IsShared"`; `("HouseholdId", "OwnerPersonId", "Name")`

</details>

<details>
<summary><code>core.person_account</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `HouseholdId` | uuid |  |  |  |
| `Login` | varchar(400) |  |  |  |
| `PersonId` | uuid |  | FK | `core.data_subject` |
| `CreatedAt` | timestamptz |  |  |  |

Unique: `("HouseholdId", "Login")`

</details>

<details>
<summary><code>core.push_delivery</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `RegistrationId` | uuid |  | PK, FK | `core.push_registration` |
| `EventId` | uuid |  | PK, FK | `core.care_reminder` |
| `Revision` | timestamptz |  | PK |  |
| `HouseholdId` | uuid |  | FK | `core.household` |
| `PersonId` | uuid |  | FK | `core.data_subject` |
| `SentAt` | timestamptz |  |  |  |

</details>

<details>
<summary><code>core.push_registration</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `HouseholdId` | uuid |  | FK | `core.household` |
| `PersonId` | uuid |  | FK | `core.data_subject` |
| `AccountId` | uuid |  | FK | `core.person_account` |
| `SessionId` | uuid | yes | FK, UK | `core.mobile_session` |
| `Provider` | varchar(10) |  |  |  |
| `Token` | varchar(4096) | yes |  |  |
| `PermissionGranted` | boolean |  |  |  |
| `UpdatedAt` | timestamptz |  |  |  |
| `P256dh` | varchar(100) | yes |  |  |
| `Auth` | varchar(50) | yes |  |  |
| `WebSessionId` | uuid | yes |  |  |
| `SignedInAt` | timestamptz | yes |  |  |

Unique: `("SessionId")`; `("Token")` where `(("Provider")::text = 'webpush'::text)`

</details>

<details>
<summary><code>core.source_document</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `HouseholdId` | uuid |  | FK | `core.household` |
| `SubjectId` | uuid | yes | FK | `core.data_subject` |
| `Domain` | varchar(50) |  |  |  |
| `FileName` | varchar(500) |  |  |  |
| `ContentType` | varchar(100) |  |  |  |
| `Sha256` | varchar(64) |  |  |  |
| `SizeBytes` | bigint |  |  |  |
| `StoragePath` | varchar(1000) |  |  |  |
| `ImportedAt` | timestamptz |  |  |  |
| `Notes` | text | yes |  |  |

Unique: `("HouseholdId", "Sha256")`

</details>

<details>
<summary><code>core.watch_list_entry</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `HouseholdId` | uuid |  | FK | `core.household` |
| `Title` | varchar(200) |  |  |  |
| `TitleKey` | varchar(200) |  |  |  |
| `Kind` | varchar(10) |  |  |  |
| `Year` | integer | yes |  |  |
| `AddedByPersonId` | uuid |  | FK | `core.data_subject` |
| `AddedAt` | timestamptz |  |  |  |

Unique: `("HouseholdId", "TitleKey", "Kind", "Year")`

</details>

## finance

```mermaid
erDiagram
    finance_account["finance.account"] {
        uuid Id PK
        uuid HouseholdId FK
        uuid SubjectId FK
        uuid PlaidItemId FK
        varchar PlaidAccountId UK
    }
    finance_change_log["finance.change_log"] {
        uuid Id PK
    }
    finance_credit_report["finance.credit_report"] {
        uuid Id PK
        uuid HouseholdId FK
        uuid SubjectId FK
    }
    finance_finance_transaction["finance.finance_transaction"] {
        uuid Id PK
        uuid SubjectId FK
        uuid FinanceAccountId FK
        uuid IngestRunId FK
    }
    finance_ingest_run["finance.ingest_run"] {
        uuid Id PK
        uuid SubjectId FK
        uuid PlaidItemId FK
    }
    finance_investment_holding["finance.investment_holding"] {
        uuid Id PK
        uuid HouseholdId FK
        uuid SubjectId FK
        uuid FinanceAccountId FK
    }
    finance_liability["finance.liability"] {
        uuid Id PK
        uuid HouseholdId FK
        uuid SubjectId FK
    }
    finance_liability_observation["finance.liability_observation"] {
        uuid Id PK
        uuid HouseholdId FK
        uuid SubjectId FK
        uuid CreditReportId FK
        uuid LiabilityId FK
    }
    finance_plaid_item["finance.plaid_item"] {
        uuid Id PK
        uuid HouseholdId FK
        uuid SubjectId FK
        varchar ItemId UK
    }
    finance_recurring_decision["finance.recurring_decision"] {
        uuid Id PK
        uuid HouseholdId FK
        uuid SubjectId FK
    }
    core_data_subject["core.data_subject"]
    core_data_subject ||--o{ finance_account : "SubjectId"
    finance_plaid_item ||--o{ finance_account : "PlaidItemId"
    core_data_subject ||--o{ finance_credit_report : "SubjectId"
    core_data_subject ||--o{ finance_finance_transaction : "SubjectId"
    finance_account ||--o{ finance_finance_transaction : "FinanceAccountId"
    finance_ingest_run ||--o{ finance_finance_transaction : "IngestRunId"
    core_data_subject ||--o{ finance_ingest_run : "SubjectId"
    finance_plaid_item ||--o{ finance_ingest_run : "PlaidItemId"
    core_data_subject ||--o{ finance_investment_holding : "SubjectId"
    finance_account ||--o{ finance_investment_holding : "FinanceAccountId"
    finance_credit_report ||--o{ finance_liability_observation : "CreditReportId, HouseholdId, SubjectId"
    finance_liability |o--o{ finance_liability_observation : "LiabilityId, HouseholdId, SubjectId"
    core_data_subject ||--o{ finance_liability : "SubjectId"
    core_data_subject ||--o{ finance_plaid_item : "SubjectId"
    core_data_subject ||--o{ finance_recurring_decision : "SubjectId"
```

<details>
<summary><code>finance.account</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `HouseholdId` | uuid |  | FK | `core.household` |
| `SubjectId` | uuid |  | FK | `core.data_subject` |
| `PlaidItemId` | uuid |  | FK | `finance.plaid_item` |
| `PlaidAccountId` | varchar(100) |  | UK |  |
| `Name` | varchar(200) |  |  |  |
| `OfficialName` | varchar(200) | yes |  |  |
| `Mask` | varchar(20) | yes |  |  |
| `Type` | varchar(50) |  |  |  |
| `Subtype` | varchar(50) | yes |  |  |
| `CurrentBalance` | numeric(18,2) | yes |  |  |
| `AvailableBalance` | numeric(18,2) | yes |  |  |
| `IsoCurrencyCode` | varchar(10) | yes |  |  |
| `UpdatedAt` | timestamptz |  |  |  |

Unique: `("PlaidAccountId")`

</details>

<details>
<summary><code>finance.change_log</code> · RLS · append-only</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `At` | timestamptz |  |  |  |
| `Action` | varchar(20) |  |  |  |
| `Kind` | varchar(50) |  |  |  |
| `RecordId` | uuid |  |  |  |
| `SubjectId` | uuid | yes |  |  |
| `Before` | jsonb | yes |  |  |
| `After` | jsonb | yes |  |  |
| `Actor` | varchar(400) |  |  |  |
| `Origin` | varchar(20) |  |  |  |
| `RequestId` | varchar(100) |  |  |  |
| `HouseholdId` | uuid |  |  |  |

</details>

<details>
<summary><code>finance.credit_report</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `HouseholdId` | uuid |  | FK | `core.household` |
| `SubjectId` | uuid |  | FK | `core.data_subject` |
| `Bureau` | varchar(20) |  |  |  |
| `ReportDate` | date |  |  |  |
| `PageCount` | integer |  |  |  |
| `ImportedAt` | timestamptz |  |  |  |
| `ContentHash` | varchar(64) |  |  |  |
| `ExtractedPages` | jsonb |  |  |  |
| `StructuredSections` | jsonb |  |  |  |
| `LiabilitiesIndexed` | boolean |  |  |  |
| `SourcePdfSha256` | varchar(64) | yes |  |  |

Unique: `("Id", "HouseholdId", "SubjectId")`; `("SubjectId", "ContentHash")`

</details>

<details>
<summary><code>finance.finance_transaction</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `HouseholdId` | uuid |  |  |  |
| `SubjectId` | uuid |  | FK | `core.data_subject` |
| `FinanceAccountId` | uuid |  | FK | `finance.account` |
| `PlaidTransactionId` | varchar(100) |  |  |  |
| `Version` | integer |  |  |  |
| `IsCurrent` | boolean |  |  |  |
| `Amount` | numeric(18,2) |  |  |  |
| `IsoCurrencyCode` | varchar(10) | yes |  |  |
| `Date` | date |  |  |  |
| `AuthorizedDate` | date | yes |  |  |
| `MerchantName` | varchar(200) | yes |  |  |
| `Name` | varchar(200) |  |  |  |
| `CategoryPrimary` | varchar(100) | yes |  |  |
| `CategoryDetailed` | varchar(100) | yes |  |  |
| `Pending` | boolean |  |  |  |
| `IngestRunId` | uuid |  | FK | `finance.ingest_run` |
| `IngestedAt` | timestamptz |  |  |  |
| `SupersededAt` | timestamptz | yes |  |  |

Unique: `("PlaidTransactionId", "Version")`

</details>

<details>
<summary><code>finance.ingest_run</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `HouseholdId` | uuid |  |  |  |
| `SubjectId` | uuid |  | FK | `core.data_subject` |
| `PlaidItemId` | uuid |  | FK | `finance.plaid_item` |
| `StartedAt` | timestamptz |  |  |  |
| `FinishedAt` | timestamptz | yes |  |  |
| `Outcome` | varchar(20) |  |  |  |
| `Added` | integer |  |  |  |
| `Modified` | integer |  |  |  |
| `Removed` | integer |  |  |  |
| `Warnings` | jsonb |  |  |  |
| `Actor` | varchar(400) |  |  |  |

</details>

<details>
<summary><code>finance.investment_holding</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `HouseholdId` | uuid |  | FK | `core.household` |
| `SubjectId` | uuid |  | FK | `core.data_subject` |
| `FinanceAccountId` | uuid |  | FK | `finance.account` |
| `PlaidSecurityId` | varchar(100) |  |  |  |
| `Name` | varchar(200) | yes |  |  |
| `Ticker` | varchar(50) | yes |  |  |
| `SecurityType` | varchar(50) | yes |  |  |
| `Quantity` | numeric(28,10) | yes |  |  |
| `Price` | numeric(28,10) | yes |  |  |
| `PriceAsOf` | date | yes |  |  |
| `MarketValue` | numeric(18,2) | yes |  |  |
| `IsoCurrencyCode` | varchar(10) | yes |  |  |
| `UpdatedAt` | timestamptz |  |  |  |
| `RemovedAt` | timestamptz | yes |  |  |

Unique: `("FinanceAccountId", "PlaidSecurityId")`

</details>

<details>
<summary><code>finance.liability</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `HouseholdId` | uuid |  | FK | `core.household` |
| `SubjectId` | uuid |  | FK | `core.data_subject` |

Unique: `("Id", "HouseholdId", "SubjectId")`

</details>

<details>
<summary><code>finance.liability_observation</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `HouseholdId` | uuid |  | FK | `finance.credit_report`, `finance.liability` |
| `SubjectId` | uuid |  | FK | `finance.credit_report`, `finance.liability` |
| `CreditReportId` | uuid |  | FK | `finance.credit_report` |
| `SourcePosition` | integer |  |  |  |
| `LiabilityId` | uuid | yes | FK | `finance.liability` |
| `CreditorKey` | varchar(200) |  |  |  |
| `Values` | jsonb |  |  |  |

Unique: `("CreditReportId", "LiabilityId")`; `("CreditReportId", "SourcePosition")`

</details>

<details>
<summary><code>finance.plaid_item</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `HouseholdId` | uuid |  | FK | `core.household` |
| `SubjectId` | uuid |  | FK | `core.data_subject` |
| `ItemId` | varchar(100) |  | UK |  |
| `AccessTokenSecretId` | varchar(100) |  |  |  |
| `InstitutionName` | varchar(200) |  |  |  |
| `Status` | varchar(20) |  |  |  |
| `Cursor` | varchar(2000) | yes |  |  |
| `ConnectedAt` | timestamptz |  |  |  |
| `LastSyncedAt` | timestamptz | yes |  |  |
| `LastError` | varchar(1000) | yes |  |  |
| `Investments` | boolean |  |  |  |

Unique: `("ItemId")`

</details>

<details>
<summary><code>finance.recurring_decision</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `HouseholdId` | uuid |  | FK | `core.household` |
| `SubjectId` | uuid |  | FK | `core.data_subject` |
| `SeriesId` | varchar(32) |  |  |  |
| `Status` | varchar(20) | yes |  |  |
| `DisplayName` | varchar(100) | yes |  |  |
| `Cadence` | varchar(20) | yes |  |  |
| `CancelledOn` | date | yes |  |  |
| `MergedIntoSeriesId` | varchar(32) | yes |  |  |
| `UpdatedAt` | timestamptz |  |  |  |

Unique: `("SubjectId", "SeriesId")`

</details>

## health

```mermaid
erDiagram
    health_change_log["health.change_log"] {
        uuid Id PK
    }
    health_data_deletion["health.data_deletion"] {
        uuid Id PK
    }
    health_health_connection["health.health_connection"] {
        uuid Id PK
        uuid HouseholdId FK
        uuid SubjectId FK
        uuid ProviderId FK
    }
    health_ingest_run["health.ingest_run"] {
        uuid Id PK
        uuid SubjectId FK
    }
    health_provider["health.provider"] {
        uuid Id PK
        uuid HouseholdId FK
    }
    health_resource["health.resource"] {
        uuid Id PK
        uuid SubjectId FK
        uuid ProviderId FK
        uuid SourceDocumentId FK
        uuid IngestRunId FK
        uuid ReporterId FK
        uuid FactClaimId FK
    }
    core_data_subject["core.data_subject"]
    core_fact_claim["core.fact_claim"]
    core_source_document["core.source_document"]
    core_data_subject ||--o{ health_health_connection : "SubjectId"
    health_provider ||--o{ health_health_connection : "ProviderId"
    core_data_subject ||--o{ health_ingest_run : "SubjectId"
    core_data_subject |o--o{ health_resource : "ReporterId"
    core_data_subject ||--o{ health_resource : "SubjectId"
    core_fact_claim |o--o{ health_resource : "FactClaimId"
    core_source_document |o--o{ health_resource : "SourceDocumentId"
    health_ingest_run |o--o{ health_resource : "IngestRunId"
    health_provider |o--o{ health_resource : "ProviderId"
```

<details>
<summary><code>health.change_log</code> · RLS · append-only</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `At` | timestamptz |  |  |  |
| `Action` | varchar(20) |  |  |  |
| `Kind` | varchar(50) |  |  |  |
| `RecordId` | uuid |  |  |  |
| `SubjectId` | uuid | yes |  |  |
| `Before` | jsonb | yes |  |  |
| `After` | jsonb | yes |  |  |
| `Actor` | varchar(400) |  |  |  |
| `Origin` | varchar(20) |  |  |  |
| `RequestId` | varchar(100) |  |  |  |
| `HouseholdId` | uuid |  |  |  |

</details>

<details>
<summary><code>health.data_deletion</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `HouseholdId` | uuid |  |  |  |
| `SubjectId` | uuid |  |  |  |
| `RequestedBy` | uuid |  |  |  |
| `At` | timestamptz |  |  |  |
| `CompletedAt` | timestamptz | yes |  |  |
| `Counts` | jsonb |  |  |  |
| `Pending` | jsonb |  |  |  |

</details>

<details>
<summary><code>health.health_connection</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `HouseholdId` | uuid |  | FK | `core.household` |
| `SubjectId` | uuid |  | FK | `core.data_subject` |
| `ProviderId` | uuid |  | FK | `health.provider` |
| `FhirBase` | varchar(500) |  |  |  |
| `PatientFhirId` | varchar(200) |  |  |  |
| `RefreshTokenSecretId` | varchar(100) |  |  |  |
| `Status` | varchar(20) |  |  |  |
| `ConnectedAt` | timestamptz |  |  |  |
| `LastSyncedAt` | timestamptz | yes |  |  |
| `LastError` | varchar(1000) | yes |  |  |
| `ClientSecretId` | varchar(100) | yes |  |  |
| `ClientId` | varchar(200) | yes |  |  |
| `PublicClient` | boolean |  |  |  |
| `TrustedAuthorizationHost` | varchar(253) | yes |  |  |

Unique: `("SubjectId", "ProviderId")`

</details>

<details>
<summary><code>health.ingest_run</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `HouseholdId` | uuid |  |  |  |
| `SubjectId` | uuid |  | FK | `core.data_subject` |
| `ProviderId` | uuid | yes |  |  |
| `SourceDocumentId` | uuid | yes |  |  |
| `StartedAt` | timestamptz |  |  |  |
| `FinishedAt` | timestamptz | yes |  |  |
| `Outcome` | varchar(20) |  |  |  |
| `Added` | integer |  |  |  |
| `Updated` | integer |  |  |  |
| `Skipped` | integer |  |  |  |
| `Unsupported` | integer |  |  |  |
| `Warnings` | jsonb |  |  |  |
| `MapperVersion` | varchar(50) |  |  |  |
| `Actor` | varchar(400) |  |  |  |

</details>

<details>
<summary><code>health.provider</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `HouseholdId` | uuid |  | FK | `core.household` |
| `Name` | varchar(200) |  |  |  |
| `Kind` | varchar(50) | yes |  |  |
| `DefaultSensitivity` | varchar(20) |  |  |  |
| `Notes` | varchar(2000) | yes |  |  |
| `CreatedAt` | timestamptz |  |  |  |

Unique: `("HouseholdId", "Name")`

</details>

<details>
<summary><code>health.resource</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `HouseholdId` | uuid |  |  |  |
| `SubjectId` | uuid |  | FK | `core.data_subject` |
| `ResourceType` | varchar(50) |  |  |  |
| `FhirId` | varchar(200) |  |  |  |
| `Version` | integer |  |  |  |
| `IsCurrent` | boolean |  |  |  |
| `Resource` | jsonb |  |  |  |
| `EffectiveAt` | timestamptz | yes |  |  |
| `CodeSystem` | varchar(300) | yes |  |  |
| `Code` | varchar(100) | yes |  |  |
| `Display` | varchar(500) | yes |  |  |
| `Sensitivity` | varchar(20) |  |  |  |
| `ProviderId` | uuid | yes | FK | `health.provider` |
| `SourceDocumentId` | uuid | yes | FK | `core.source_document` |
| `IngestRunId` | uuid | yes | FK | `health.ingest_run` |
| `SourceRecordId` | varchar(200) | yes |  |  |
| `ContentHash` | varchar(64) |  |  |  |
| `MappingVersion` | varchar(50) |  |  |  |
| `IngestedAt` | timestamptz |  |  |  |
| `SupersededAt` | timestamptz | yes |  |  |
| `SourceKind` | varchar(30) |  |  |  |
| `SourceType` | varchar(30) |  |  |  |
| `ReporterId` | uuid | yes | FK | `core.data_subject` |
| `AssertedAt` | timestamptz |  |  |  |
| `ClaimStatus` | varchar(20) |  |  |  |
| `FactClaimId` | uuid | yes | FK | `core.fact_claim` |

Unique: `("FactClaimId")` where `("FactClaimId" IS NOT NULL)`; `("SubjectId", "ContentHash")`

</details>

## pets

```mermaid
erDiagram
    pets_care_share["pets.care_share"] {
        uuid Id PK
        uuid HouseholdId FK
        uuid CreatedBy FK
        varchar CredentialHash UK
    }
    pets_change_log["pets.change_log"] {
        uuid Id PK
    }
    pets_clinic["pets.clinic"] {
        uuid Id PK
        uuid HouseholdId FK
    }
    pets_condition["pets.condition"] {
        uuid Id PK
        uuid PetId FK
        uuid SourceDocumentId FK
    }
    pets_extraction_candidate["pets.extraction_candidate"] {
        uuid Id PK
        uuid PetId FK
        uuid SourceDocumentId FK
    }
    pets_measurement["pets.measurement"] {
        uuid Id PK
        uuid PetId FK
        uuid VisitId FK
        uuid SourceDocumentId FK
    }
    pets_medication["pets.medication"] {
        uuid Id PK
        uuid PetId FK
        uuid SourceDocumentId FK
    }
    pets_pet["pets.pet"] {
        uuid SubjectId PK, FK
    }
    pets_pet_alias["pets.pet_alias"] {
        uuid Id PK
        uuid PetId FK
        text AliasKey UK
    }
    pets_vaccination["pets.vaccination"] {
        uuid Id PK
        uuid PetId FK
        uuid VisitId FK
        uuid SourceDocumentId FK
    }
    pets_visit["pets.visit"] {
        uuid Id PK
        uuid PetId FK
        uuid SourceDocumentId FK
    }
    core_data_subject["core.data_subject"]
    core_source_document["core.source_document"]
    core_data_subject ||--o{ pets_care_share : "CreatedBy"
    core_source_document |o--o{ pets_condition : "SourceDocumentId"
    pets_pet ||--o{ pets_condition : "PetId"
    core_source_document ||--o{ pets_extraction_candidate : "SourceDocumentId"
    pets_pet ||--o{ pets_extraction_candidate : "PetId"
    core_source_document |o--o{ pets_measurement : "SourceDocumentId"
    pets_pet ||--o{ pets_measurement : "PetId"
    pets_visit |o--o{ pets_measurement : "VisitId"
    core_source_document |o--o{ pets_medication : "SourceDocumentId"
    pets_pet ||--o{ pets_medication : "PetId"
    pets_pet ||--o{ pets_pet_alias : "PetId"
    core_data_subject ||--o| pets_pet : "SubjectId"
    core_source_document |o--o{ pets_vaccination : "SourceDocumentId"
    pets_pet ||--o{ pets_vaccination : "PetId"
    pets_visit |o--o{ pets_vaccination : "VisitId"
    core_source_document |o--o{ pets_visit : "SourceDocumentId"
    pets_pet ||--o{ pets_visit : "PetId"
```

<details>
<summary><code>pets.care_share</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `HouseholdId` | uuid |  | FK | `core.household` |
| `CreatedBy` | uuid |  | FK | `core.data_subject` |
| `PetIds` | uuid[] |  |  |  |
| `CredentialHash` | varchar(64) |  | UK |  |
| `CreatedAt` | timestamptz |  |  |  |
| `ExpiresAt` | timestamptz |  |  |  |
| `RevokedAt` | timestamptz | yes |  |  |

Unique: `("CredentialHash")`

</details>

<details>
<summary><code>pets.change_log</code> · RLS · append-only</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `At` | timestamptz |  |  |  |
| `Action` | varchar(20) |  |  |  |
| `Kind` | varchar(30) |  |  |  |
| `RecordId` | uuid |  |  |  |
| `PetId` | uuid | yes |  |  |
| `Before` | jsonb |  |  |  |
| `After` | jsonb | yes |  |  |
| `Actor` | varchar(300) |  |  |  |
| `Origin` | varchar(20) |  |  |  |
| `RequestId` | varchar(100) |  |  |  |
| `HouseholdId` | uuid |  |  |  |

</details>

<details>
<summary><code>pets.clinic</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `HouseholdId` | uuid |  | FK | `core.household` |
| `Name` | varchar(200) |  |  |  |
| `NameKey` | varchar(200) |  |  |  |
| `PortalAddress` | varchar(500) |  |  |  |
| `PortalKind` | varchar(50) | yes |  |  |
| `CreatedAt` | timestamptz |  |  |  |
| `UpdatedAt` | timestamptz |  |  |  |

Unique: `("HouseholdId", "NameKey")`

</details>

<details>
<summary><code>pets.condition</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `PetId` | uuid |  | FK | `pets.pet` |
| `Name` | varchar(200) |  |  |  |
| `Status` | varchar(20) |  |  |  |
| `OnsetOn` | date | yes |  |  |
| `ResolvedOn` | date | yes |  |  |
| `Notes` | text | yes |  |  |
| `SourceDocumentId` | uuid | yes | FK | `core.source_document` |

</details>

<details>
<summary><code>pets.extraction_candidate</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `PetId` | uuid |  | FK | `pets.pet` |
| `SourceDocumentId` | uuid |  | FK | `core.source_document` |
| `Kind` | varchar(20) |  |  |  |
| `CandidateKey` | varchar(64) |  |  |  |
| `Page` | integer |  |  |  |
| `Sequence` | integer |  |  |  |
| `Excerpt` | varchar(600) |  |  |  |
| `ProposedJson` | jsonb |  |  |  |
| `ReviewedJson` | jsonb | yes |  |  |
| `FlagsJson` | jsonb |  |  |  |
| `Status` | varchar(20) |  |  |  |
| `RecordId` | uuid | yes |  |  |
| `MatchedRecordId` | uuid | yes |  |  |
| `ExtractedAt` | timestamptz |  |  |  |
| `DecidedAt` | timestamptz | yes |  |  |
| `DecidedBy` | varchar(300) | yes |  |  |
| `DecisionNote` | varchar(500) | yes |  |  |

Unique: `("SourceDocumentId", "PetId", "CandidateKey")`

</details>

<details>
<summary><code>pets.measurement</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `PetId` | uuid |  | FK | `pets.pet` |
| `Kind` | varchar(100) |  |  |  |
| `Value` | numeric(14,4) |  |  |  |
| `Unit` | varchar(30) | yes |  |  |
| `ObservedOn` | date |  |  |  |
| `ReferenceRange` | text | yes |  |  |
| `Code` | varchar(50) | yes |  |  |
| `VisitId` | uuid | yes | FK | `pets.visit` |
| `SourceDocumentId` | uuid | yes | FK | `core.source_document` |

</details>

<details>
<summary><code>pets.medication</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `PetId` | uuid |  | FK | `pets.pet` |
| `Name` | varchar(200) |  |  |  |
| `Dose` | text | yes |  |  |
| `Route` | text | yes |  |  |
| `Frequency` | text | yes |  |  |
| `StartedOn` | date | yes |  |  |
| `EndedOn` | date | yes |  |  |
| `Reason` | text | yes |  |  |
| `SourceDocumentId` | uuid | yes | FK | `core.source_document` |
| `NextDueOn` | date | yes |  |  |

</details>

<details>
<summary><code>pets.pet</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `SubjectId` | uuid |  | PK, FK | `core.data_subject` |
| `Species` | varchar(50) |  |  |  |
| `SpeciesCode` | varchar(50) | yes |  |  |
| `Breed` | varchar(100) | yes |  |  |
| `BreedCode` | varchar(50) | yes |  |  |
| `ReproductiveStatus` | varchar(20) | yes |  |  |
| `Sex` | varchar(30) | yes |  |  |
| `Color` | varchar(100) | yes |  |  |
| `BirthDate` | date | yes |  |  |
| `BirthDateApproximate` | boolean |  |  |  |
| `AcquiredOn` | date | yes |  |  |
| `Status` | varchar(20) |  |  |  |
| `StatusDate` | date | yes |  |  |
| `Microchip` | varchar(50) | yes |  |  |
| `Notes` | text | yes |  |  |

</details>

<details>
<summary><code>pets.pet_alias</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `PetId` | uuid |  | FK | `pets.pet` |
| `Alias` | varchar(200) |  |  |  |
| `AliasKey` | text |  | UK |  |

Unique: `("AliasKey")`

</details>

<details>
<summary><code>pets.vaccination</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `PetId` | uuid |  | FK | `pets.pet` |
| `Vaccine` | varchar(200) |  |  |  |
| `AdministeredOn` | date |  |  |  |
| `NextDueOn` | date | yes |  |  |
| `LotNumber` | text | yes |  |  |
| `Manufacturer` | text | yes |  |  |
| `VisitId` | uuid | yes | FK | `pets.visit` |
| `SourceDocumentId` | uuid | yes | FK | `core.source_document` |

</details>

<details>
<summary><code>pets.visit</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `PetId` | uuid |  | FK | `pets.pet` |
| `Date` | date |  |  |  |
| `Clinic` | varchar(200) | yes |  |  |
| `Veterinarian` | varchar(200) | yes |  |  |
| `Reason` | text | yes |  |  |
| `Summary` | text | yes |  |  |
| `Cost` | numeric(10,2) | yes |  |  |
| `SourceDocumentId` | uuid | yes | FK | `core.source_document` |

</details>

## smarthome

```mermaid
erDiagram
    smarthome_connection["smarthome.connection"] {
        uuid Id PK
        uuid HouseholdId FK
    }
    smarthome_control_event["smarthome.control_event"] {
        uuid Id PK
    }
    smarthome_entity["smarthome.entity"] {
        uuid Id PK
        uuid ConnectionId FK
        uuid SubjectId FK
    }
    smarthome_state_change["smarthome.state_change"] {
        uuid Id PK
        uuid EntityId FK
        uuid SubjectId FK
        uuid SyncRunId FK
    }
    smarthome_sync_run["smarthome.sync_run"] {
        uuid Id PK
        uuid ConnectionId FK
    }
    core_data_subject["core.data_subject"]
    core_data_subject |o--o{ smarthome_entity : "SubjectId"
    smarthome_connection ||--o{ smarthome_entity : "ConnectionId"
    core_data_subject |o--o{ smarthome_state_change : "SubjectId"
    smarthome_entity ||--o{ smarthome_state_change : "EntityId"
    smarthome_sync_run ||--o{ smarthome_state_change : "SyncRunId"
    smarthome_connection ||--o{ smarthome_sync_run : "ConnectionId"
```

<details>
<summary><code>smarthome.connection</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `HouseholdId` | uuid |  | FK | `core.household` |
| `Origin` | varchar(300) |  |  |  |
| `TokenSecretId` | varchar(100) | yes |  |  |
| `Status` | varchar(20) |  |  |  |
| `HubTimeZone` | varchar(100) | yes |  |  |
| `HubVersion` | varchar(50) | yes |  |  |
| `ConnectedBy` | varchar(400) |  |  |  |
| `ConnectedAt` | timestamptz |  |  |  |
| `DisconnectedAt` | timestamptz | yes |  |  |
| `LastSyncAt` | timestamptz | yes |  |  |
| `LastSuccessAt` | timestamptz | yes |  |  |
| `LastError` | varchar(1000) | yes |  |  |

Unique: `("HouseholdId")` where `(("Status")::text <> 'disconnected'::text)`

</details>

<details>
<summary><code>smarthome.control_event</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `HouseholdId` | uuid |  |  |  |
| `RequestId` | uuid |  |  |  |
| `PersonId` | uuid |  |  |  |
| `ExternalId` | varchar(255) |  |  |  |
| `Action` | varchar(20) |  |  |  |
| `Outcome` | varchar(20) |  |  |  |
| `Detail` | varchar(1000) | yes |  |  |
| `At` | timestamptz |  |  |  |

</details>

<details>
<summary><code>smarthome.entity</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `HouseholdId` | uuid |  |  |  |
| `ConnectionId` | uuid |  | FK | `smarthome.connection` |
| `ExternalId` | varchar(255) |  |  |  |
| `SubjectId` | uuid | yes | FK | `core.data_subject` |
| `Active` | boolean |  |  |  |
| `Name` | varchar(200) |  |  |  |
| `Domain` | varchar(50) |  |  |  |
| `State` | varchar(255) | yes |  |  |
| `Attributes` | jsonb | yes |  |  |
| `SourceChangedAt` | timestamptz | yes |  |  |
| `SourceUpdatedAt` | timestamptz | yes |  |  |
| `SourceReportedAt` | timestamptz | yes |  |  |
| `RefreshedAt` | timestamptz | yes |  |  |
| `Missing` | boolean |  |  |  |
| `BaselineUpdatedAt` | timestamptz |  |  |  |
| `HistorySyncedThrough` | timestamptz | yes |  |  |
| `AllowedAt` | timestamptz |  |  |  |
| `ControlEnabledAt` | timestamptz | yes |  |  |
| `ControllerIds` | uuid[] |  |  |  |

Unique: `("ConnectionId", "ExternalId")`

</details>

<details>
<summary><code>smarthome.state_change</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `HouseholdId` | uuid |  |  |  |
| `EntityId` | uuid |  | FK | `smarthome.entity` |
| `SubjectId` | uuid | yes | FK | `core.data_subject` |
| `State` | varchar(255) |  |  |  |
| `Attributes` | jsonb |  |  |  |
| `SourceChangedAt` | timestamptz |  |  |  |
| `SourceUpdatedAt` | timestamptz |  |  |  |
| `RecordedAt` | timestamptz |  |  |  |
| `SyncRunId` | uuid |  | FK | `smarthome.sync_run` |

Unique: `("EntityId", "SourceUpdatedAt")`

</details>

<details>
<summary><code>smarthome.sync_run</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `HouseholdId` | uuid |  |  |  |
| `ConnectionId` | uuid |  | FK | `smarthome.connection` |
| `Actor` | varchar(400) |  |  |  |
| `StartedAt` | timestamptz |  |  |  |
| `FinishedAt` | timestamptz |  |  |  |
| `Outcome` | varchar(20) |  |  |  |
| `Added` | integer |  |  |  |
| `Error` | varchar(1000) | yes |  |  |

</details>

## vehicles

```mermaid
erDiagram
    vehicles_odometer_reading["vehicles.odometer_reading"] {
        uuid Id PK
        uuid CorrectsId UK
        uuid VehicleId FK
    }
    vehicles_renewal["vehicles.renewal"] {
        uuid Id PK
        uuid VehicleId FK
    }
    vehicles_service_record["vehicles.service_record"] {
        uuid Id PK
        uuid VehicleId FK
    }
    vehicles_vehicle["vehicles.vehicle"] {
        uuid Id PK
        uuid OwnerPersonId FK
    }
    vehicles_vehicle_driver["vehicles.vehicle_driver"] {
        uuid VehicleId PK, FK
        uuid PersonId PK, FK
    }
    core_data_subject["core.data_subject"]
    vehicles_vehicle ||--o{ vehicles_odometer_reading : "VehicleId"
    vehicles_vehicle ||--o{ vehicles_renewal : "VehicleId"
    vehicles_vehicle ||--o{ vehicles_service_record : "VehicleId"
    core_data_subject ||--o{ vehicles_vehicle_driver : "PersonId"
    vehicles_vehicle ||--o{ vehicles_vehicle_driver : "VehicleId"
    core_data_subject ||--o{ vehicles_vehicle : "OwnerPersonId"
```

<details>
<summary><code>vehicles.odometer_reading</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `ReadOn` | date |  |  |  |
| `Value` | integer |  |  |  |
| `Confidence` | varchar(20) |  |  |  |
| `CorrectsId` | uuid | yes | UK |  |
| `CorrectionReason` | varchar(500) | yes |  |  |
| `SupersededAt` | timestamptz | yes |  |  |
| `HouseholdId` | uuid |  |  |  |
| `VehicleId` | uuid |  | FK | `vehicles.vehicle` |
| `Source` | varchar(20) |  |  |  |
| `RecordedAt` | timestamptz |  |  |  |
| `RecordedByPersonId` | uuid |  |  |  |

Unique: `("CorrectsId")`; `("VehicleId", "ReadOn", "Value")` where `("SupersededAt" IS NULL)`

</details>

<details>
<summary><code>vehicles.renewal</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `Kind` | varchar(30) |  |  |  |
| `DueOn` | date |  |  |  |
| `Note` | varchar(500) | yes |  |  |
| `ClosedAt` | timestamptz | yes |  |  |
| `ClosedAs` | varchar(20) | yes |  |  |
| `HouseholdId` | uuid |  |  |  |
| `VehicleId` | uuid |  | FK | `vehicles.vehicle` |
| `Source` | varchar(20) |  |  |  |
| `RecordedAt` | timestamptz |  |  |  |
| `RecordedByPersonId` | uuid |  |  |  |

Unique: `("VehicleId", "Kind", "DueOn")` where `(("ClosedAs")::text IS DISTINCT FROM 'cancelled'::text)`

</details>

<details>
<summary><code>vehicles.service_record</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `Category` | varchar(30) |  |  |  |
| `Description` | varchar(500) |  |  |  |
| `DescriptionKey` | varchar(500) |  |  |  |
| `PerformedOn` | date |  |  |  |
| `Odometer` | integer | yes |  |  |
| `Cost` | numeric(12,2) | yes |  |  |
| `Currency` | varchar(3) | yes |  |  |
| `Vendor` | varchar(200) | yes |  |  |
| `NextDueOn` | date | yes |  |  |
| `NextDueOdometer` | integer | yes |  |  |
| `NextDueBasis` | varchar(20) | yes |  |  |
| `VoidedAt` | timestamptz | yes |  |  |
| `VoidReason` | varchar(500) | yes |  |  |
| `HouseholdId` | uuid |  |  |  |
| `VehicleId` | uuid |  | FK | `vehicles.vehicle` |
| `Source` | varchar(20) |  |  |  |
| `RecordedAt` | timestamptz |  |  |  |
| `RecordedByPersonId` | uuid |  |  |  |

Unique: `("VehicleId", "PerformedOn", "Category", "DescriptionKey")` where `("VoidedAt" IS NULL)`

</details>

<details>
<summary><code>vehicles.vehicle</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `HouseholdId` | uuid |  |  |  |
| `OwnerPersonId` | uuid |  | FK | `core.data_subject` |
| `Name` | varchar(100) |  |  |  |
| `NameKey` | varchar(100) |  |  |  |
| `Make` | varchar(100) | yes |  |  |
| `Model` | varchar(100) | yes |  |  |
| `ModelYear` | integer | yes |  |  |
| `DistanceUnit` | varchar(2) |  |  |  |
| `ProtectedVin` | bytea | yes |  |  |
| `CreatedAt` | timestamptz |  |  |  |

Unique: `("OwnerPersonId", "NameKey")`

</details>

<details>
<summary><code>vehicles.vehicle_driver</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `VehicleId` | uuid |  | PK, FK | `vehicles.vehicle` |
| `PersonId` | uuid |  | PK, FK | `core.data_subject` |
| `HouseholdId` | uuid |  |  |  |

</details>

## wellness

```mermaid
erDiagram
    wellness_usage_app["wellness.usage_app"] {
        uuid DeviceId PK, FK
        date Date PK, FK
        varchar Package PK
        uuid HouseholdId FK
        uuid SubjectId FK
    }
    wellness_usage_day["wellness.usage_day"] {
        uuid DeviceId PK, FK
        date Date PK
        uuid HouseholdId FK
        uuid SubjectId FK
    }
    wellness_usage_device["wellness.usage_device"] {
        uuid Id PK
        uuid HouseholdId FK
        uuid SubjectId FK
    }
    core_data_subject["core.data_subject"]
    core_data_subject ||--o{ wellness_usage_app : "SubjectId"
    wellness_usage_day ||--o{ wellness_usage_app : "DeviceId, Date"
    core_data_subject ||--o{ wellness_usage_day : "SubjectId"
    wellness_usage_device ||--o{ wellness_usage_day : "DeviceId"
    core_data_subject ||--o{ wellness_usage_device : "SubjectId"
```

<details>
<summary><code>wellness.usage_app</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `DeviceId` | uuid |  | PK, FK | `wellness.usage_day` |
| `Date` | date |  | PK, FK | `wellness.usage_day` |
| `Package` | varchar(255) |  | PK |  |
| `HouseholdId` | uuid |  | FK | `core.household` |
| `SubjectId` | uuid |  | FK | `core.data_subject` |
| `Seconds` | integer |  |  |  |
| `Label` | varchar(100) | yes |  |  |
| `Category` | varchar(20) | yes |  |  |

</details>

<details>
<summary><code>wellness.usage_day</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `DeviceId` | uuid |  | PK, FK | `wellness.usage_device` |
| `Date` | date |  | PK |  |
| `HouseholdId` | uuid |  | FK | `core.household` |
| `SubjectId` | uuid |  | FK | `core.data_subject` |
| `StartsAt` | timestamptz |  |  |  |
| `EndsAt` | timestamptz |  |  |  |
| `TimeZone` | varchar(64) |  |  |  |
| `Complete` | boolean |  |  |  |
| `TotalSeconds` | integer |  |  |  |
| `CollectedAt` | timestamptz |  |  |  |

</details>

<details>
<summary><code>wellness.usage_device</code> · RLS</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `Id` | uuid |  | PK |  |
| `HouseholdId` | uuid |  | FK | `core.household` |
| `SubjectId` | uuid |  | FK | `core.data_subject` |
| `Label` | varchar(48) | yes |  |  |
| `Access` | varchar(10) |  |  |  |
| `TimeZone` | varchar(64) |  |  |  |
| `LastCollectedAt` | timestamptz |  |  |  |
| `LastSyncedAt` | timestamptz |  |  |  |
| `RemovedAt` | timestamptz | yes |  |  |

</details>
