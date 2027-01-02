# Database schema

Generated from a freshly migrated database by `DatabaseSchemaDocumentTests`. Do not edit it by hand: after a schema change, set `SAILFOLD_UPDATE_SCHEMA_DOC=1`, run that test against a scratch database and commit the result. The test fails while this file is out of date.

Diagrams show key columns and foreign keys. Click a table name under a diagram to see its columns and unique keys. A reference held without a foreign key (for example `record_kind` with `record_id`) has no line. `append-only` means triggers refuse updates and deletes.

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
| `created_at` | timestamptz |  |  |  |
| `updated_at` | timestamptz |  |  |  |

Unique: `(source, amount, due_date)`

</details>

## calls

```mermaid
erDiagram
    calls_audit["calls.audit"] {
        uuid id PK
    }
    calls_recording["calls.recording"] {
        uuid id PK
        uuid subject_id FK
        varchar sha256 UK
    }
    calls_transcript["calls.transcript"] {
        uuid recording_id PK, FK
    }
    core_data_subject["core.data_subject"]
    core_data_subject ||--o{ calls_recording : "subject_id"
    calls_recording ||--o| calls_transcript : "recording_id"
```

<details>
<summary><code>calls.audit</code> · append-only</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `created_at` | timestamptz |  |  |  |
| `recording_id` | uuid |  |  |  |
| `subject_id` | uuid |  |  |  |
| `action` | varchar(20) |  |  |  |
| `sha256` | varchar(64) |  |  |  |
| `size_bytes` | bigint |  |  |  |
| `caller_person_id` | uuid | yes |  |  |
| `actor` | varchar(400) |  |  |  |
| `origin` | varchar(20) |  |  |  |
| `request_id` | varchar(100) |  |  |  |

</details>

<details>
<summary><code>calls.recording</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `subject_id` | uuid |  | FK | `core.data_subject` |
| `file_name` | varchar(255) |  |  |  |
| `content_type` | varchar(100) |  |  |  |
| `sha256` | varchar(64) |  | UK |  |
| `size_bytes` | bigint |  |  |  |
| `duration_seconds` | integer | yes |  |  |
| `storage_path` | varchar(1000) |  |  |  |
| `counterparty` | varchar(200) | yes |  |  |
| `called_at` | timestamptz | yes |  |  |
| `direction` | varchar(20) |  |  |  |
| `captured_how` | varchar(30) |  |  |  |
| `source` | varchar(200) | yes |  |  |
| `consent_note` | varchar(500) |  |  |  |
| `notes` | varchar(2000) | yes |  |  |
| `expires_on` | date | yes |  |  |
| `created_at` | timestamptz |  |  |  |
| `imported_by` | varchar(400) |  |  |  |
| `updated_at` | timestamptz |  |  |  |

Unique: `(sha256)`

</details>

<details>
<summary><code>calls.transcript</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `recording_id` | uuid |  | PK, FK | `calls.recording` |
| `text` | varchar(24000) |  |  |  |
| `engine_version` | varchar(80) |  |  |  |
| `model` | varchar(120) |  |  |  |
| `language` | varchar(16) | yes |  |  |
| `generated_at` | timestamptz |  |  |  |
| `created_at` | timestamptz |  |  |  |
| `updated_at` | timestamptz |  |  |  |

</details>

## commitments

```mermaid
erDiagram
    commitments_commitment["commitments.commitment"] {
        uuid id PK
        uuid owner_person_id FK
    }
    commitments_event["commitments.event"] {
        uuid id PK
        uuid commitment_id FK
        uuid actor_person_id FK
    }
    core_data_subject["core.data_subject"]
    core_data_subject ||--o{ commitments_commitment : "owner_person_id"
    commitments_commitment ||--o{ commitments_event : "commitment_id"
    core_data_subject ||--o{ commitments_event : "actor_person_id"
```

<details>
<summary><code>commitments.commitment</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `owner_person_id` | uuid |  | FK | `core.data_subject` |
| `title` | varchar(200) |  |  |  |
| `title_key` | varchar(200) |  |  |  |
| `due_on` | date | yes |  |  |
| `status` | varchar(20) |  |  |  |
| `visibility` | varchar(20) |  |  |  |
| `shared_with` | uuid[] |  |  |  |
| `created_at` | timestamptz |  |  |  |
| `updated_at` | timestamptz |  |  |  |

Unique: `(owner_person_id, title_key, due_on)` where `((status)::text = 'open'::text)`

</details>

<details>
<summary><code>commitments.event</code> · append-only</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `commitment_id` | uuid |  | FK | `commitments.commitment` |
| `actor_person_id` | uuid |  | FK | `core.data_subject` |
| `action` | varchar(30) |  |  |  |
| `due_on` | date | yes |  |  |
| `visibility` | varchar(20) |  |  |  |
| `created_at` | timestamptz |  |  |  |

</details>

## core

```mermaid
erDiagram
    core_access_grant["core.access_grant"] {
        uuid id PK
        uuid subject_id FK
        uuid grantee_id FK
    }
    core_access_log["core.access_log"] {
        uuid id PK
    }
    core_attachment["core.attachment"] {
        uuid id PK
        uuid subject_id FK
    }
    core_attachment_audit["core.attachment_audit"] {
        uuid id PK
    }
    core_care_reminder["core.care_reminder"] {
        uuid id PK
        uuid subject_id FK
    }
    core_data_subject["core.data_subject"] {
        uuid id PK
    }
    core_fact_claim["core.fact_claim"] {
        uuid id PK
        uuid subject_id FK
        uuid actor_subject_id FK
        uuid source_document_id FK
        uuid supersedes_id FK
    }
    core_fact_conflict["core.fact_conflict"] {
        uuid id PK
        uuid subject_id FK
        uuid existing_claim_id FK
        uuid incoming_claim_id FK
        uuid resolved_claim_id FK
        uuid resolved_by FK
    }
    core_grant_event["core.grant_event"] {
        uuid id PK
    }
    core_guardianship["core.guardianship"] {
        uuid id PK
        uuid guardian_id FK
        uuid child_id FK
    }
    core_household["core.household"] {
        uuid id PK
    }
    core_location_grant_place["core.location_grant_place"] {
        uuid grant_id PK, FK
        uuid place_id FK
    }
    core_location_observation["core.location_observation"] {
        uuid owner_person_id PK, FK
        uuid session_id FK
    }
    core_location_sharing["core.location_sharing"] {
        uuid owner_person_id PK, FK
    }
    core_person_account["core.person_account"] {
        uuid id PK
        varchar login UK
        uuid person_id FK
    }
    core_source_document["core.source_document"] {
        uuid id PK
        uuid subject_id FK
        varchar sha256 UK
    }
    mobile_session["mobile.session"]
    weather_location["weather.location"]
    core_data_subject ||--o{ core_access_grant : "grantee_id"
    core_data_subject ||--o{ core_access_grant : "subject_id"
    core_data_subject ||--o{ core_attachment : "subject_id"
    core_data_subject ||--o{ core_care_reminder : "subject_id"
    core_data_subject |o--o{ core_fact_claim : "actor_subject_id"
    core_data_subject ||--o{ core_fact_claim : "subject_id"
    core_fact_claim |o--o{ core_fact_claim : "supersedes_id"
    core_fact_claim |o--o{ core_fact_claim : "supersedes_id, subject_id"
    core_source_document |o--o{ core_fact_claim : "source_document_id"
    core_data_subject |o--o{ core_fact_conflict : "resolved_by"
    core_data_subject ||--o{ core_fact_conflict : "subject_id"
    core_fact_claim ||--o{ core_fact_conflict : "existing_claim_id"
    core_fact_claim ||--o{ core_fact_conflict : "existing_claim_id, subject_id"
    core_fact_claim ||--o{ core_fact_conflict : "incoming_claim_id"
    core_fact_claim ||--o{ core_fact_conflict : "incoming_claim_id, subject_id"
    core_fact_claim |o--o{ core_fact_conflict : "resolved_claim_id"
    core_fact_claim |o--o{ core_fact_conflict : "resolved_claim_id, subject_id"
    core_data_subject ||--o{ core_guardianship : "child_id"
    core_data_subject ||--o{ core_guardianship : "guardian_id"
    core_access_grant ||--o| core_location_grant_place : "grant_id"
    weather_location ||--o{ core_location_grant_place : "place_id"
    core_location_sharing ||--o| core_location_observation : "owner_person_id"
    mobile_session ||--o{ core_location_observation : "session_id"
    core_data_subject ||--o| core_location_sharing : "owner_person_id"
    core_data_subject ||--o{ core_person_account : "person_id"
    core_data_subject |o--o{ core_source_document : "subject_id"
```

<details>
<summary><code>core.access_grant</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `subject_id` | uuid |  | FK | `core.data_subject` |
| `grantee_id` | uuid |  | FK | `core.data_subject` |
| `domain` | varchar(50) |  |  |  |
| `includes_sensitive` | boolean |  |  |  |
| `level` | varchar(20) |  |  |  |
| `created_at` | timestamptz |  |  |  |
| `created_by` | uuid | yes |  |  |
| `expires_at` | timestamptz | yes |  |  |
| `revoked_at` | timestamptz | yes |  |  |
| `revoked_by` | uuid | yes |  |  |
| `note` | varchar(1000) | yes |  |  |
| `updated_at` | timestamptz |  |  |  |

</details>

<details>
<summary><code>core.access_log</code> · append-only</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `created_at` | timestamptz |  |  |  |
| `caller_person_id` | uuid | yes |  |  |
| `actor` | varchar(400) |  |  |  |
| `subject_id` | uuid | yes |  |  |
| `domain` | varchar(50) |  |  |  |
| `tool` | varchar(100) |  |  |  |
| `outcome` | varchar(20) |  |  |  |
| `count` | integer |  |  |  |
| `origin` | varchar(20) |  |  |  |
| `request_id` | varchar(100) |  |  |  |

</details>

<details>
<summary><code>core.attachment</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `subject_id` | uuid |  | FK | `core.data_subject` |
| `domain` | varchar(50) |  |  |  |
| `record_kind` | varchar(30) |  |  |  |
| `record_id` | uuid |  |  |  |
| `file_name` | varchar(255) |  |  |  |
| `content_type` | varchar(100) |  |  |  |
| `sha256` | varchar(64) |  |  |  |
| `size_bytes` | bigint |  |  |  |
| `storage_path` | varchar(200) |  |  |  |
| `caption` | varchar(500) | yes |  |  |
| `created_at` | timestamptz |  |  |  |
| `added_by` | varchar(400) |  |  |  |
| `updated_at` | timestamptz |  |  |  |

Unique: `(record_kind, record_id, sha256)`

</details>

<details>
<summary><code>core.attachment_audit</code> · append-only</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `created_at` | timestamptz |  |  |  |
| `attachment_id` | uuid |  |  |  |
| `subject_id` | uuid |  |  |  |
| `action` | varchar(20) |  |  |  |
| `sha256` | varchar(64) |  |  |  |
| `caller_person_id` | uuid | yes |  |  |
| `actor` | varchar(400) |  |  |  |
| `origin` | varchar(20) |  |  |  |
| `request_id` | varchar(100) |  |  |  |

</details>

<details>
<summary><code>core.care_reminder</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `subject_id` | uuid |  | FK | `core.data_subject` |
| `domain` | varchar(30) |  |  |  |
| `event_key` | varchar(500) |  |  |  |
| `item_kind` | varchar(40) |  |  |  |
| `item_display` | varchar(500) |  |  |  |
| `due_on` | date | yes |  |  |
| `due_date_is_manual` | boolean |  |  |  |
| `opted_in` | boolean |  |  |  |
| `status` | varchar(20) |  |  |  |
| `updated_at` | timestamptz |  |  |  |
| `created_at` | timestamptz |  |  |  |

Unique: `(domain, event_key)`

</details>

<details>
<summary><code>core.data_subject</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `kind` | varchar(20) |  |  |  |
| `display_name` | varchar(200) |  |  |  |
| `created_at` | timestamptz |  |  |  |
| `updated_at` | timestamptz |  |  |  |

Unique: `(kind, display_name)`; `(kind, lower(btrim(display_name::text)))`

</details>

<details>
<summary><code>core.fact_claim</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `subject_id` | uuid |  | FK | `core.data_subject`, `core.fact_claim` |
| `lens` | varchar(50) |  |  |  |
| `fact_key` | varchar(500) |  |  |  |
| `value` | jsonb |  |  |  |
| `source_kind` | varchar(30) |  |  |  |
| `claim_type` | varchar(30) |  |  |  |
| `claim_status` | varchar(20) |  |  |  |
| `source` | varchar(500) |  |  |  |
| `asserted_at` | timestamptz |  |  |  |
| `actor_subject_id` | uuid | yes | FK | `core.data_subject` |
| `source_document_id` | uuid | yes | FK | `core.source_document` |
| `is_effective` | boolean |  |  |  |
| `supersedes_id` | uuid | yes | FK | `core.fact_claim` |
| `created_at` | timestamptz |  |  |  |
| `updated_at` | timestamptz |  |  |  |

Unique: `(id, subject_id)`; `(subject_id, lens, fact_key)` where `is_effective`

</details>

<details>
<summary><code>core.fact_conflict</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `subject_id` | uuid |  | FK | `core.data_subject`, `core.fact_claim` |
| `lens` | varchar(50) |  |  |  |
| `fact_key` | varchar(500) |  |  |  |
| `existing_claim_id` | uuid |  | FK | `core.fact_claim` |
| `incoming_claim_id` | uuid |  | FK | `core.fact_claim` |
| `created_at` | timestamptz |  |  |  |
| `resolved_at` | timestamptz | yes |  |  |
| `resolution` | varchar(30) | yes |  |  |
| `resolved_claim_id` | uuid | yes | FK | `core.fact_claim` |
| `resolved_by` | uuid | yes | FK | `core.data_subject` |
| `updated_at` | timestamptz |  |  |  |

</details>

<details>
<summary><code>core.grant_event</code> · append-only</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `created_at` | timestamptz |  |  |  |
| `grant_id` | uuid |  |  |  |
| `action` | varchar(20) |  |  |  |
| `subject_id` | uuid |  |  |  |
| `grantee_id` | uuid |  |  |  |
| `domain` | varchar(50) |  |  |  |
| `includes_sensitive` | boolean |  |  |  |
| `actor_person_id` | uuid | yes |  |  |
| `actor` | varchar(400) |  |  |  |
| `origin` | varchar(20) |  |  |  |
| `request_id` | varchar(100) |  |  |  |
| `note` | varchar(1000) | yes |  |  |

</details>

<details>
<summary><code>core.guardianship</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `guardian_id` | uuid |  | FK | `core.data_subject` |
| `child_id` | uuid |  | FK | `core.data_subject` |
| `starts_on` | date |  |  |  |
| `ends_on` | date | yes |  |  |
| `created_at` | timestamptz |  |  |  |
| `updated_at` | timestamptz |  |  |  |

</details>

<details>
<summary><code>core.household</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `name` | varchar(200) |  |  |  |
| `created_at` | timestamptz |  |  |  |
| `updated_at` | timestamptz |  |  |  |

Unique: `((true))`

</details>

<details>
<summary><code>core.location_grant_place</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `grant_id` | uuid |  | PK, FK | `core.access_grant` |
| `place_id` | uuid |  | FK | `weather.location` |
| `created_at` | timestamptz |  |  |  |
| `updated_at` | timestamptz |  |  |  |

</details>

<details>
<summary><code>core.location_observation</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `owner_person_id` | uuid |  | PK, FK | `core.location_sharing` |
| `session_id` | uuid |  | FK | `mobile.session` |
| `state` | text |  |  |  |
| `observed_at` | timestamptz |  |  |  |
| `received_at` | timestamptz |  |  |  |
| `latitude` | float8 | yes |  |  |
| `longitude` | float8 | yes |  |  |
| `accuracy_meters` | float8 | yes |  |  |
| `created_at` | timestamptz |  |  |  |
| `updated_at` | timestamptz |  |  |  |

</details>

<details>
<summary><code>core.location_sharing</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `owner_person_id` | uuid |  | PK, FK | `core.data_subject` |
| `mode` | text |  |  |  |
| `revision` | uuid |  |  |  |
| `created_at` | timestamptz |  |  |  |
| `updated_at` | timestamptz |  |  |  |

</details>

<details>
<summary><code>core.person_account</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `login` | varchar(400) |  | UK |  |
| `person_id` | uuid |  | FK | `core.data_subject` |
| `created_at` | timestamptz |  |  |  |
| `updated_at` | timestamptz |  |  |  |

Unique: `(login)`

</details>

<details>
<summary><code>core.source_document</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `subject_id` | uuid | yes | FK | `core.data_subject` |
| `domain` | varchar(50) |  |  |  |
| `file_name` | varchar(500) |  |  |  |
| `content_type` | varchar(100) |  |  |  |
| `sha256` | varchar(64) |  | UK |  |
| `size_bytes` | bigint |  |  |  |
| `storage_path` | varchar(1000) |  |  |  |
| `created_at` | timestamptz |  |  |  |
| `notes` | text | yes |  |  |
| `updated_at` | timestamptz |  |  |  |

Unique: `(sha256)`

</details>

## finance

```mermaid
erDiagram
    finance_account["finance.account"] {
        uuid id PK
        uuid subject_id FK
        uuid plaid_item_id FK
        varchar plaid_account_id UK
    }
    finance_change_log["finance.change_log"] {
        uuid id PK
    }
    finance_credit_report["finance.credit_report"] {
        uuid id PK
        uuid subject_id FK
    }
    finance_ingest_run["finance.ingest_run"] {
        uuid id PK
        uuid subject_id FK
        uuid plaid_item_id FK
    }
    finance_investment_holding["finance.investment_holding"] {
        uuid id PK
        uuid subject_id FK
        uuid finance_account_id FK
    }
    finance_liability["finance.liability"] {
        uuid id PK
        uuid subject_id FK
    }
    finance_liability_observation["finance.liability_observation"] {
        uuid id PK
        uuid subject_id FK
        uuid credit_report_id FK
        uuid liability_id FK
    }
    finance_plaid_item["finance.plaid_item"] {
        uuid id PK
        uuid subject_id FK
        varchar item_id UK
    }
    finance_recurring_decision["finance.recurring_decision"] {
        uuid id PK
        uuid subject_id FK
    }
    finance_transaction["finance.transaction"] {
        uuid id PK
        uuid subject_id FK
        uuid finance_account_id FK
        uuid ingest_run_id FK
    }
    core_data_subject["core.data_subject"]
    core_data_subject ||--o{ finance_account : "subject_id"
    finance_plaid_item ||--o{ finance_account : "plaid_item_id"
    finance_plaid_item ||--o{ finance_account : "plaid_item_id, subject_id"
    core_data_subject ||--o{ finance_credit_report : "subject_id"
    core_data_subject ||--o{ finance_ingest_run : "subject_id"
    finance_plaid_item ||--o{ finance_ingest_run : "plaid_item_id"
    finance_plaid_item ||--o{ finance_ingest_run : "plaid_item_id, subject_id"
    core_data_subject ||--o{ finance_investment_holding : "subject_id"
    finance_account ||--o{ finance_investment_holding : "finance_account_id"
    finance_account ||--o{ finance_investment_holding : "finance_account_id, subject_id"
    finance_credit_report ||--o{ finance_liability_observation : "credit_report_id, subject_id"
    finance_liability |o--o{ finance_liability_observation : "liability_id, subject_id"
    core_data_subject ||--o{ finance_liability : "subject_id"
    core_data_subject ||--o{ finance_plaid_item : "subject_id"
    core_data_subject ||--o{ finance_recurring_decision : "subject_id"
    core_data_subject ||--o{ finance_transaction : "subject_id"
    finance_account ||--o{ finance_transaction : "finance_account_id"
    finance_account ||--o{ finance_transaction : "finance_account_id, subject_id"
    finance_ingest_run ||--o{ finance_transaction : "ingest_run_id"
```

<details>
<summary><code>finance.account</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `subject_id` | uuid |  | FK | `core.data_subject`, `finance.plaid_item` |
| `plaid_item_id` | uuid |  | FK | `finance.plaid_item` |
| `plaid_account_id` | varchar(100) |  | UK |  |
| `name` | varchar(200) |  |  |  |
| `official_name` | varchar(200) | yes |  |  |
| `mask` | varchar(20) | yes |  |  |
| `type` | varchar(50) |  |  |  |
| `subtype` | varchar(50) | yes |  |  |
| `current_balance` | numeric(18,2) | yes |  |  |
| `available_balance` | numeric(18,2) | yes |  |  |
| `iso_currency_code` | varchar(10) | yes |  |  |
| `updated_at` | timestamptz |  |  |  |
| `created_at` | timestamptz |  |  |  |

Unique: `(id, subject_id)`; `(plaid_account_id)`

</details>

<details>
<summary><code>finance.change_log</code> · append-only</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `created_at` | timestamptz |  |  |  |
| `action` | varchar(20) |  |  |  |
| `kind` | varchar(50) |  |  |  |
| `record_id` | uuid |  |  |  |
| `subject_id` | uuid | yes |  |  |
| `before` | jsonb | yes |  |  |
| `after` | jsonb | yes |  |  |
| `actor` | varchar(400) |  |  |  |
| `origin` | varchar(20) |  |  |  |
| `request_id` | varchar(100) |  |  |  |

</details>

<details>
<summary><code>finance.credit_report</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `subject_id` | uuid |  | FK | `core.data_subject` |
| `bureau` | varchar(20) |  |  |  |
| `report_date` | date |  |  |  |
| `page_count` | integer |  |  |  |
| `created_at` | timestamptz |  |  |  |
| `content_hash` | varchar(64) |  |  |  |
| `extracted_pages` | jsonb |  |  |  |
| `structured_sections` | jsonb |  |  |  |
| `liabilities_indexed` | boolean |  |  |  |
| `source_pdf_sha256` | varchar(64) | yes |  |  |
| `updated_at` | timestamptz |  |  |  |

Unique: `(id, subject_id)`; `(subject_id, content_hash)`

</details>

<details>
<summary><code>finance.ingest_run</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `subject_id` | uuid |  | FK | `core.data_subject`, `finance.plaid_item` |
| `plaid_item_id` | uuid |  | FK | `finance.plaid_item` |
| `started_at` | timestamptz |  |  |  |
| `finished_at` | timestamptz | yes |  |  |
| `outcome` | varchar(20) |  |  |  |
| `added` | integer |  |  |  |
| `modified` | integer |  |  |  |
| `removed` | integer |  |  |  |
| `warnings` | jsonb |  |  |  |
| `actor` | varchar(400) |  |  |  |
| `created_at` | timestamptz |  |  |  |
| `updated_at` | timestamptz |  |  |  |

</details>

<details>
<summary><code>finance.investment_holding</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `subject_id` | uuid |  | FK | `core.data_subject`, `finance.account` |
| `finance_account_id` | uuid |  | FK | `finance.account` |
| `plaid_security_id` | varchar(100) |  |  |  |
| `name` | varchar(200) | yes |  |  |
| `ticker` | varchar(50) | yes |  |  |
| `security_type` | varchar(50) | yes |  |  |
| `quantity` | numeric(28,10) | yes |  |  |
| `price` | numeric(28,10) | yes |  |  |
| `price_as_of` | date | yes |  |  |
| `market_value` | numeric(18,2) | yes |  |  |
| `iso_currency_code` | varchar(10) | yes |  |  |
| `updated_at` | timestamptz |  |  |  |
| `removed_at` | timestamptz | yes |  |  |
| `created_at` | timestamptz |  |  |  |

Unique: `(finance_account_id, plaid_security_id)`

</details>

<details>
<summary><code>finance.liability</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `subject_id` | uuid |  | FK | `core.data_subject` |
| `created_at` | timestamptz |  |  |  |
| `updated_at` | timestamptz |  |  |  |

Unique: `(id, subject_id)`

</details>

<details>
<summary><code>finance.liability_observation</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `subject_id` | uuid |  | FK | `finance.credit_report`, `finance.liability` |
| `credit_report_id` | uuid |  | FK | `finance.credit_report` |
| `source_position` | integer |  |  |  |
| `liability_id` | uuid | yes | FK | `finance.liability` |
| `creditor_key` | varchar(200) |  |  |  |
| `values` | jsonb |  |  |  |
| `created_at` | timestamptz |  |  |  |
| `updated_at` | timestamptz |  |  |  |

Unique: `(credit_report_id, liability_id)`; `(credit_report_id, source_position)`

</details>

<details>
<summary><code>finance.plaid_item</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `subject_id` | uuid |  | FK | `core.data_subject` |
| `item_id` | varchar(100) |  | UK |  |
| `access_token_secret_id` | varchar(100) |  |  |  |
| `institution_name` | varchar(200) |  |  |  |
| `status` | varchar(20) |  |  |  |
| `cursor` | varchar(2000) | yes |  |  |
| `connected_at` | timestamptz |  |  |  |
| `last_synced_at` | timestamptz | yes |  |  |
| `last_error` | varchar(1000) | yes |  |  |
| `investments` | boolean |  |  |  |
| `created_at` | timestamptz |  |  |  |
| `updated_at` | timestamptz |  |  |  |

Unique: `(id, subject_id)`; `(item_id)`

</details>

<details>
<summary><code>finance.recurring_decision</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `subject_id` | uuid |  | FK | `core.data_subject` |
| `series_id` | varchar(32) |  |  |  |
| `status` | varchar(20) | yes |  |  |
| `display_name` | varchar(100) | yes |  |  |
| `cadence` | varchar(20) | yes |  |  |
| `cancelled_on` | date | yes |  |  |
| `merged_into_series_id` | varchar(32) | yes |  |  |
| `updated_at` | timestamptz |  |  |  |
| `created_at` | timestamptz |  |  |  |

Unique: `(subject_id, series_id)`

</details>

<details>
<summary><code>finance.transaction</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `subject_id` | uuid |  | FK | `core.data_subject`, `finance.account` |
| `finance_account_id` | uuid |  | FK | `finance.account` |
| `plaid_transaction_id` | varchar(100) |  |  |  |
| `version` | integer |  |  |  |
| `is_current` | boolean |  |  |  |
| `amount` | numeric(18,2) |  |  |  |
| `iso_currency_code` | varchar(10) | yes |  |  |
| `date` | date |  |  |  |
| `authorized_date` | date | yes |  |  |
| `merchant_name` | varchar(200) | yes |  |  |
| `name` | varchar(200) |  |  |  |
| `category_primary` | varchar(100) | yes |  |  |
| `category_detailed` | varchar(100) | yes |  |  |
| `pending` | boolean |  |  |  |
| `ingest_run_id` | uuid |  | FK | `finance.ingest_run` |
| `created_at` | timestamptz |  |  |  |
| `superseded_at` | timestamptz | yes |  |  |
| `updated_at` | timestamptz |  |  |  |

Unique: `(plaid_transaction_id)` where `is_current`; `(plaid_transaction_id, version)`

</details>

## goals

```mermaid
erDiagram
    goals_check_in["goals.check_in"] {
        uuid id PK
        uuid goal_id FK
        uuid supersedes_id FK, UK
    }
    goals_goal["goals.goal"] {
        uuid id PK
        uuid owner_person_id FK
    }
    goals_pause["goals.pause"] {
        uuid id PK
        uuid goal_id FK
    }
    goals_share["goals.share"] {
        uuid id PK
        uuid goal_id FK
        uuid grantee_person_id FK
    }
    core_data_subject["core.data_subject"]
    goals_check_in |o--o| goals_check_in : "supersedes_id"
    goals_goal ||--o{ goals_check_in : "goal_id"
    core_data_subject ||--o{ goals_goal : "owner_person_id"
    goals_goal ||--o{ goals_pause : "goal_id"
    core_data_subject ||--o{ goals_share : "grantee_person_id"
    goals_goal ||--o{ goals_share : "goal_id"
```

<details>
<summary><code>goals.check_in</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `goal_id` | uuid |  | FK | `goals.goal` |
| `date` | date |  |  |  |
| `amount` | numeric(18,4) |  |  |  |
| `note` | varchar(1000) | yes |  |  |
| `created_at` | timestamptz |  |  |  |
| `recorded_by` | varchar(400) |  |  |  |
| `supersedes_id` | uuid | yes | FK, UK | `goals.check_in` |
| `is_superseded` | boolean |  |  |  |
| `is_removal` | boolean |  |  |  |
| `evidence` | varchar(300) | yes |  |  |
| `updated_at` | timestamptz |  |  |  |

Unique: `(goal_id, date, evidence)` where `((evidence IS NOT NULL) AND (NOT is_superseded) AND (NOT is_removal))`; `(supersedes_id)`

</details>

<details>
<summary><code>goals.goal</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `owner_person_id` | uuid |  | FK | `core.data_subject` |
| `title` | varchar(200) |  |  |  |
| `title_key` | varchar(200) |  |  |  |
| `target` | numeric(18,4) |  |  |  |
| `unit` | varchar(40) |  |  |  |
| `period` | varchar(10) |  |  |  |
| `weekdays` | integer |  |  |  |
| `time_zone` | varchar(100) |  |  |  |
| `starts_on` | date |  |  |  |
| `ends_on` | date | yes |  |  |
| `archived_on` | date | yes |  |  |
| `created_at` | timestamptz |  |  |  |
| `created_by` | varchar(400) |  |  |  |
| `updated_at` | timestamptz |  |  |  |

Unique: `(owner_person_id, title_key)` where `(archived_on IS NULL)`

</details>

<details>
<summary><code>goals.pause</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `goal_id` | uuid |  | FK | `goals.goal` |
| `starts_on` | date |  |  |  |
| `ends_on` | date | yes |  |  |
| `created_at` | timestamptz |  |  |  |
| `updated_at` | timestamptz |  |  |  |

</details>

<details>
<summary><code>goals.share</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `goal_id` | uuid |  | FK | `goals.goal` |
| `grantee_person_id` | uuid |  | FK | `core.data_subject` |
| `created_at` | timestamptz |  |  |  |
| `created_by` | uuid |  |  |  |
| `revoked_at` | timestamptz | yes |  |  |
| `revoked_by` | uuid | yes |  |  |
| `updated_at` | timestamptz |  |  |  |

Unique: `(goal_id, grantee_person_id)` where `(revoked_at IS NULL)`

</details>

## health

```mermaid
erDiagram
    health_change_log["health.change_log"] {
        uuid id PK
    }
    health_connection["health.connection"] {
        uuid id PK
        uuid subject_id FK
        uuid provider_id FK
    }
    health_data_deletion["health.data_deletion"] {
        uuid id PK
    }
    health_ingest_run["health.ingest_run"] {
        uuid id PK
        uuid subject_id FK
    }
    health_provider["health.provider"] {
        uuid id PK
        varchar name UK
    }
    health_resource["health.resource"] {
        uuid id PK
        uuid subject_id FK
        uuid provider_id FK
        uuid source_document_id FK
        uuid ingest_run_id FK
        uuid reporter_id FK
        uuid fact_claim_id FK
    }
    core_data_subject["core.data_subject"]
    core_fact_claim["core.fact_claim"]
    core_source_document["core.source_document"]
    core_data_subject ||--o{ health_connection : "subject_id"
    health_provider ||--o{ health_connection : "provider_id"
    core_data_subject ||--o{ health_ingest_run : "subject_id"
    core_data_subject |o--o{ health_resource : "reporter_id"
    core_data_subject ||--o{ health_resource : "subject_id"
    core_fact_claim |o--o{ health_resource : "fact_claim_id"
    core_fact_claim |o--o{ health_resource : "fact_claim_id, subject_id"
    core_source_document |o--o{ health_resource : "source_document_id"
    health_ingest_run |o--o{ health_resource : "ingest_run_id"
    health_ingest_run |o--o{ health_resource : "ingest_run_id, subject_id"
    health_provider |o--o{ health_resource : "provider_id"
```

<details>
<summary><code>health.change_log</code> · append-only</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `created_at` | timestamptz |  |  |  |
| `action` | varchar(20) |  |  |  |
| `kind` | varchar(50) |  |  |  |
| `record_id` | uuid |  |  |  |
| `subject_id` | uuid | yes |  |  |
| `before` | jsonb | yes |  |  |
| `after` | jsonb | yes |  |  |
| `actor` | varchar(400) |  |  |  |
| `origin` | varchar(20) |  |  |  |
| `request_id` | varchar(100) |  |  |  |

</details>

<details>
<summary><code>health.connection</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `subject_id` | uuid |  | FK | `core.data_subject` |
| `provider_id` | uuid |  | FK | `health.provider` |
| `fhir_base` | varchar(500) |  |  |  |
| `patient_fhir_id` | varchar(200) |  |  |  |
| `refresh_token_secret_id` | varchar(100) |  |  |  |
| `status` | varchar(20) |  |  |  |
| `connected_at` | timestamptz |  |  |  |
| `last_synced_at` | timestamptz | yes |  |  |
| `last_error` | varchar(1000) | yes |  |  |
| `client_secret_id` | varchar(100) | yes |  |  |
| `client_id` | varchar(200) | yes |  |  |
| `public_client` | boolean |  |  |  |
| `trusted_authorization_host` | varchar(253) | yes |  |  |
| `created_at` | timestamptz |  |  |  |
| `updated_at` | timestamptz |  |  |  |

Unique: `(subject_id, provider_id)`

</details>

<details>
<summary><code>health.data_deletion</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `subject_id` | uuid |  |  |  |
| `requested_by` | uuid |  |  |  |
| `created_at` | timestamptz |  |  |  |
| `completed_at` | timestamptz | yes |  |  |
| `counts` | jsonb |  |  |  |
| `pending` | jsonb |  |  |  |
| `updated_at` | timestamptz |  |  |  |

</details>

<details>
<summary><code>health.ingest_run</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `subject_id` | uuid |  | FK | `core.data_subject` |
| `provider_id` | uuid | yes |  |  |
| `source_document_id` | uuid | yes |  |  |
| `started_at` | timestamptz |  |  |  |
| `finished_at` | timestamptz | yes |  |  |
| `outcome` | varchar(20) |  |  |  |
| `added` | integer |  |  |  |
| `updated` | integer |  |  |  |
| `skipped` | integer |  |  |  |
| `unsupported` | integer |  |  |  |
| `warnings` | jsonb |  |  |  |
| `mapper_version` | varchar(50) |  |  |  |
| `actor` | varchar(400) |  |  |  |
| `created_at` | timestamptz |  |  |  |
| `updated_at` | timestamptz |  |  |  |

Unique: `(id, subject_id)`

</details>

<details>
<summary><code>health.provider</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `name` | varchar(200) |  | UK |  |
| `kind` | varchar(50) | yes |  |  |
| `default_sensitivity` | varchar(20) |  |  |  |
| `notes` | varchar(2000) | yes |  |  |
| `created_at` | timestamptz |  |  |  |
| `updated_at` | timestamptz |  |  |  |

Unique: `(lower(btrim(name::text)))`; `(name)`

</details>

<details>
<summary><code>health.resource</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `subject_id` | uuid |  | FK | `core.data_subject`, `core.fact_claim`, `health.ingest_run` |
| `resource_type` | varchar(50) |  |  |  |
| `fhir_id` | varchar(200) |  |  |  |
| `version` | integer |  |  |  |
| `is_current` | boolean |  |  |  |
| `resource` | jsonb |  |  |  |
| `effective_at` | timestamptz | yes |  |  |
| `code_system` | varchar(300) | yes |  |  |
| `code` | varchar(100) | yes |  |  |
| `display` | varchar(500) | yes |  |  |
| `sensitivity` | varchar(20) |  |  |  |
| `provider_id` | uuid | yes | FK | `health.provider` |
| `source_document_id` | uuid | yes | FK | `core.source_document` |
| `ingest_run_id` | uuid | yes | FK | `health.ingest_run` |
| `source_record_id` | varchar(200) | yes |  |  |
| `content_hash` | varchar(64) |  |  |  |
| `mapping_version` | varchar(50) |  |  |  |
| `created_at` | timestamptz |  |  |  |
| `superseded_at` | timestamptz | yes |  |  |
| `source_kind` | varchar(30) |  |  |  |
| `source_type` | varchar(30) |  |  |  |
| `reporter_id` | uuid | yes | FK | `core.data_subject` |
| `asserted_at` | timestamptz |  |  |  |
| `claim_status` | varchar(20) |  |  |  |
| `fact_claim_id` | uuid | yes | FK | `core.fact_claim` |
| `updated_at` | timestamptz |  |  |  |

Unique: `(fact_claim_id)` where `(fact_claim_id IS NOT NULL)`; `(subject_id, content_hash)`

</details>

## integrations

```mermaid
erDiagram
    integrations_connected_service["integrations.connected_service"] {
        uuid id PK
        varchar name_key UK
    }
    integrations_inbound_event["integrations.inbound_event"] {
        uuid id PK
        varchar delivery_id UK
    }
    integrations_inbound_webhook["integrations.inbound_webhook"] {
        uuid id PK
        bytea token_hash UK
    }
```

<details>
<summary><code>integrations.connected_service</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `name` | varchar(60) |  |  |  |
| `name_key` | varchar(60) |  | UK |  |
| `subtitle` | varchar(120) | yes |  |  |
| `url` | varchar(500) | yes |  |  |
| `icon_key` | varchar(30) |  |  |  |
| `sort_order` | integer |  |  |  |
| `is_enabled` | boolean |  |  |  |
| `created_at` | timestamptz |  |  |  |
| `updated_at` | timestamptz |  |  |  |

Unique: `(name_key)`

</details>

<details>
<summary><code>integrations.inbound_event</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `delivery_id` | varchar(200) |  | UK |  |
| `type` | varchar(40) |  |  |  |
| `title` | varchar(200) |  |  |  |
| `detail` | varchar(1000) | yes |  |  |
| `url` | varchar(500) | yes |  |  |
| `occurred_at` | timestamptz |  |  |  |
| `created_at` | timestamptz |  |  |  |
| `updated_at` | timestamptz |  |  |  |

Unique: `(delivery_id)`

</details>

<details>
<summary><code>integrations.inbound_webhook</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `token_hash` | bytea |  | UK |  |
| `secret_hash` | bytea |  |  |  |
| `sealed_signing_key` | bytea | yes |  |  |
| `issued_at` | timestamptz |  |  |  |
| `created_at` | timestamptz |  |  |  |
| `updated_at` | timestamptz |  |  |  |

Unique: `((true))`; `(token_hash)`

</details>

## mail

```mermaid
erDiagram
    mail_mailbox["mail.mailbox"] {
        uuid id PK
        uuid owner_person_id FK
    }
    core_data_subject["core.data_subject"]
    core_data_subject ||--o{ mail_mailbox : "owner_person_id"
```

<details>
<summary><code>mail.mailbox</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `owner_person_id` | uuid |  | FK | `core.data_subject` |
| `alias` | varchar(40) |  |  |  |
| `is_shared` | boolean |  |  |  |
| `token_secret_id` | varchar(100) |  |  |  |
| `connected_at` | timestamptz |  |  |  |
| `created_at` | timestamptz |  |  |  |
| `updated_at` | timestamptz |  |  |  |

Unique: `(alias)` where `is_shared`; `(lower(btrim(alias::text)))` where `is_shared`; `(owner_person_id, alias)`; `(owner_person_id, lower(btrim(alias::text)))`

</details>

## media

```mermaid
erDiagram
    media_watch_list_entry["media.watch_list_entry"] {
        uuid id PK
        uuid added_by_person_id FK
    }
    core_data_subject["core.data_subject"]
    core_data_subject ||--o{ media_watch_list_entry : "added_by_person_id"
```

<details>
<summary><code>media.watch_list_entry</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `title` | varchar(200) |  |  |  |
| `title_key` | varchar(200) |  |  |  |
| `kind` | varchar(10) |  |  |  |
| `year` | integer | yes |  |  |
| `added_by_person_id` | uuid |  | FK | `core.data_subject` |
| `created_at` | timestamptz |  |  |  |
| `updated_at` | timestamptz |  |  |  |

Unique: `(title_key, kind, year)`

</details>

## mobile

```mermaid
erDiagram
    mobile_confirmed_action_proposal["mobile.confirmed_action_proposal"] {
        uuid id PK
    }
    mobile_monitor_event["mobile.monitor_event"] {
        bigint sequence PK
        uuid version UK
        uuid person_id FK
    }
    mobile_session["mobile.session"] {
        uuid id PK
        uuid person_id FK
        uuid account_id FK
    }
    core_data_subject["core.data_subject"]
    core_person_account["core.person_account"]
    core_data_subject ||--o{ mobile_monitor_event : "person_id"
    core_data_subject ||--o{ mobile_session : "person_id"
    core_person_account |o--o{ mobile_session : "account_id"
```

<details>
<summary><code>mobile.confirmed_action_proposal</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `account_id` | uuid |  |  |  |
| `person_id` | uuid |  |  |  |
| `session_id` | uuid |  |  |  |
| `action` | varchar(80) |  |  |  |
| `resource_version` | uuid |  |  |  |
| `hash` | varchar(64) |  |  |  |
| `idempotency_key` | uuid |  |  |  |
| `created_at` | timestamptz |  |  |  |
| `expires_at` | timestamptz |  |  |  |
| `receipt_id` | uuid | yes |  |  |
| `completed_at` | timestamptz | yes |  |  |
| `outcome` | varchar(32) | yes |  |  |
| `updated_at` | timestamptz |  |  |  |
| `review_payload` | jsonb | yes |  |  |

</details>

<details>
<summary><code>mobile.monitor_event</code> · append-only</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `sequence` | bigint |  | PK |  |
| `version` | uuid |  | UK |  |
| `person_id` | uuid |  | FK | `core.data_subject` |
| `account_id` | uuid |  |  |  |
| `session_id` | uuid |  |  |  |
| `state` | text |  |  |  |
| `operation` | text |  |  |  |
| `interval_days` | integer |  |  |  |
| `created_at` | timestamptz |  |  |  |
| `last_check` | timestamptz | yes |  |  |

Unique: `(version)`

</details>

<details>
<summary><code>mobile.session</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `person_id` | uuid |  | FK | `core.data_subject` |
| `account_id` | uuid | yes | FK | `core.person_account` |
| `session_hash` | text |  |  |  |
| `platform` | text |  |  |  |
| `label` | varchar(48) |  |  |  |
| `last_seen` | timestamptz |  |  |  |
| `revoked_at` | timestamptz | yes |  |  |
| `login_hash` | bytea |  |  |  |
| `created_at` | timestamptz |  |  |  |
| `updated_at` | timestamptz |  |  |  |

Unique: `(account_id, session_hash)`; `(login_hash, session_hash)`

</details>

## notifications

```mermaid
erDiagram
    notifications_activity_preference["notifications.activity_preference"] {
        uuid account_id PK, FK
        uuid person_id FK
    }
    notifications_activity_read_receipt["notifications.activity_read_receipt"] {
        uuid account_id PK, FK
        uuid person_id FK
        uuid event_id PK, FK
    }
    notifications_activity_snooze["notifications.activity_snooze"] {
        uuid account_id PK, FK
        uuid person_id FK
        uuid event_id PK, FK
    }
    notifications_host_alert["notifications.host_alert"] {
        uuid id PK
        varchar key UK
    }
    notifications_host_alert_delivery["notifications.host_alert_delivery"] {
        uuid registration_id PK, FK
        uuid alert_id PK, FK
        timestamptz revision PK
        uuid person_id FK
    }
    notifications_push_delivery["notifications.push_delivery"] {
        uuid registration_id PK, FK
        uuid event_id PK, FK
        timestamptz revision PK
        uuid person_id FK
    }
    notifications_push_registration["notifications.push_registration"] {
        uuid id PK
        uuid person_id FK
        uuid account_id FK
        uuid session_id FK, UK
    }
    core_care_reminder["core.care_reminder"]
    core_data_subject["core.data_subject"]
    core_person_account["core.person_account"]
    mobile_session["mobile.session"]
    core_data_subject ||--o{ notifications_activity_preference : "person_id"
    core_person_account ||--o| notifications_activity_preference : "account_id"
    core_care_reminder ||--o{ notifications_activity_read_receipt : "event_id"
    core_data_subject ||--o{ notifications_activity_read_receipt : "person_id"
    core_person_account ||--o{ notifications_activity_read_receipt : "account_id"
    core_care_reminder ||--o{ notifications_activity_snooze : "event_id"
    core_data_subject ||--o{ notifications_activity_snooze : "person_id"
    core_person_account ||--o{ notifications_activity_snooze : "account_id"
    core_data_subject ||--o{ notifications_host_alert_delivery : "person_id"
    notifications_host_alert ||--o{ notifications_host_alert_delivery : "alert_id"
    notifications_push_registration ||--o{ notifications_host_alert_delivery : "registration_id"
    core_care_reminder ||--o{ notifications_push_delivery : "event_id"
    core_data_subject ||--o{ notifications_push_delivery : "person_id"
    notifications_push_registration ||--o{ notifications_push_delivery : "registration_id"
    core_data_subject ||--o{ notifications_push_registration : "person_id"
    core_person_account ||--o{ notifications_push_registration : "account_id"
    mobile_session |o--o| notifications_push_registration : "session_id"
```

<details>
<summary><code>notifications.activity_preference</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `account_id` | uuid |  | PK, FK | `core.person_account` |
| `person_id` | uuid |  | FK | `core.data_subject` |
| `care_reminders` | boolean |  |  |  |
| `quiet_start` | integer | yes |  |  |
| `quiet_end` | integer | yes |  |  |
| `time_zone` | varchar(100) |  |  |  |
| `daily_limit` | integer | yes |  |  |
| `created_at` | timestamptz |  |  |  |
| `updated_at` | timestamptz |  |  |  |

</details>

<details>
<summary><code>notifications.activity_read_receipt</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `account_id` | uuid |  | PK, FK | `core.person_account` |
| `person_id` | uuid |  | FK | `core.data_subject` |
| `event_id` | uuid |  | PK, FK | `core.care_reminder` |
| `revision` | timestamptz |  |  |  |
| `created_at` | timestamptz |  |  |  |
| `updated_at` | timestamptz |  |  |  |

</details>

<details>
<summary><code>notifications.activity_snooze</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `account_id` | uuid |  | PK, FK | `core.person_account` |
| `person_id` | uuid |  | FK | `core.data_subject` |
| `event_id` | uuid |  | PK, FK | `core.care_reminder` |
| `until` | timestamptz |  |  |  |
| `created_at` | timestamptz |  |  |  |
| `updated_at` | timestamptz |  |  |  |

</details>

<details>
<summary><code>notifications.host_alert</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `key` | varchar(100) |  | UK |  |
| `active` | boolean |  |  |  |
| `body` | varchar(200) |  |  |  |
| `changed_at` | timestamptz |  |  |  |
| `raised_at` | timestamptz |  |  |  |
| `created_at` | timestamptz |  |  |  |
| `updated_at` | timestamptz |  |  |  |

Unique: `(key)`

</details>

<details>
<summary><code>notifications.host_alert_delivery</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `registration_id` | uuid |  | PK, FK | `notifications.push_registration` |
| `alert_id` | uuid |  | PK, FK | `notifications.host_alert` |
| `revision` | timestamptz |  | PK |  |
| `person_id` | uuid |  | FK | `core.data_subject` |
| `sent_at` | timestamptz |  |  |  |
| `created_at` | timestamptz |  |  |  |
| `updated_at` | timestamptz |  |  |  |

</details>

<details>
<summary><code>notifications.push_delivery</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `registration_id` | uuid |  | PK, FK | `notifications.push_registration` |
| `event_id` | uuid |  | PK, FK | `core.care_reminder` |
| `revision` | timestamptz |  | PK |  |
| `person_id` | uuid |  | FK | `core.data_subject` |
| `sent_at` | timestamptz |  |  |  |
| `created_at` | timestamptz |  |  |  |
| `updated_at` | timestamptz |  |  |  |

</details>

<details>
<summary><code>notifications.push_registration</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `person_id` | uuid |  | FK | `core.data_subject` |
| `account_id` | uuid |  | FK | `core.person_account` |
| `session_id` | uuid | yes | FK, UK | `mobile.session` |
| `provider` | varchar(10) |  |  |  |
| `token` | varchar(4096) | yes |  |  |
| `permission_granted` | boolean |  |  |  |
| `updated_at` | timestamptz |  |  |  |
| `p256dh` | varchar(100) | yes |  |  |
| `auth` | varchar(50) | yes |  |  |
| `web_session_id` | uuid | yes |  |  |
| `signed_in_at` | timestamptz | yes |  |  |
| `created_at` | timestamptz |  |  |  |

Unique: `(session_id)`; `(token)` where `((provider)::text = 'webpush'::text)`

</details>

## pets

```mermaid
erDiagram
    pets_care_share["pets.care_share"] {
        uuid id PK
        uuid created_by FK
        varchar credential_hash UK
    }
    pets_change_log["pets.change_log"] {
        uuid id PK
    }
    pets_clinic["pets.clinic"] {
        uuid id PK
        varchar name_key UK
    }
    pets_condition["pets.condition"] {
        uuid id PK
        uuid pet_id FK
        uuid source_document_id FK
    }
    pets_extraction_candidate["pets.extraction_candidate"] {
        uuid id PK
        uuid pet_id FK
        uuid source_document_id FK
    }
    pets_measurement["pets.measurement"] {
        uuid id PK
        uuid pet_id FK
        uuid visit_id FK
        uuid source_document_id FK
    }
    pets_medication["pets.medication"] {
        uuid id PK
        uuid pet_id FK
        uuid source_document_id FK
    }
    pets_pet["pets.pet"] {
        uuid subject_id PK, FK
    }
    pets_pet_alias["pets.pet_alias"] {
        uuid id PK
        uuid pet_id FK
        text alias_key UK
    }
    pets_vaccination["pets.vaccination"] {
        uuid id PK
        uuid pet_id FK
        uuid visit_id FK
        uuid source_document_id FK
    }
    pets_visit["pets.visit"] {
        uuid id PK
        uuid pet_id FK
        uuid source_document_id FK
    }
    core_data_subject["core.data_subject"]
    core_source_document["core.source_document"]
    core_data_subject ||--o{ pets_care_share : "created_by"
    core_source_document |o--o{ pets_condition : "source_document_id"
    pets_pet ||--o{ pets_condition : "pet_id"
    core_source_document ||--o{ pets_extraction_candidate : "source_document_id"
    pets_pet ||--o{ pets_extraction_candidate : "pet_id"
    core_source_document |o--o{ pets_measurement : "source_document_id"
    pets_pet ||--o{ pets_measurement : "pet_id"
    pets_visit |o--o{ pets_measurement : "visit_id"
    core_source_document |o--o{ pets_medication : "source_document_id"
    pets_pet ||--o{ pets_medication : "pet_id"
    pets_pet ||--o{ pets_pet_alias : "pet_id"
    core_data_subject ||--o| pets_pet : "subject_id"
    core_source_document |o--o{ pets_vaccination : "source_document_id"
    pets_pet ||--o{ pets_vaccination : "pet_id"
    pets_visit |o--o{ pets_vaccination : "visit_id"
    core_source_document |o--o{ pets_visit : "source_document_id"
    pets_pet ||--o{ pets_visit : "pet_id"
```

<details>
<summary><code>pets.care_share</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `created_by` | uuid |  | FK | `core.data_subject` |
| `pet_ids` | uuid[] |  |  |  |
| `credential_hash` | varchar(64) |  | UK |  |
| `created_at` | timestamptz |  |  |  |
| `expires_at` | timestamptz |  |  |  |
| `revoked_at` | timestamptz | yes |  |  |
| `updated_at` | timestamptz |  |  |  |

Unique: `(credential_hash)`

</details>

<details>
<summary><code>pets.change_log</code> · append-only</summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `created_at` | timestamptz |  |  |  |
| `action` | varchar(20) |  |  |  |
| `kind` | varchar(30) |  |  |  |
| `record_id` | uuid |  |  |  |
| `pet_id` | uuid | yes |  |  |
| `before` | jsonb |  |  |  |
| `after` | jsonb | yes |  |  |
| `actor` | varchar(300) |  |  |  |
| `origin` | varchar(20) |  |  |  |
| `request_id` | varchar(100) |  |  |  |

</details>

<details>
<summary><code>pets.clinic</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `name` | varchar(200) |  |  |  |
| `name_key` | varchar(200) |  | UK |  |
| `portal_address` | varchar(500) |  |  |  |
| `portal_kind` | varchar(50) | yes |  |  |
| `created_at` | timestamptz |  |  |  |
| `updated_at` | timestamptz |  |  |  |

Unique: `(name_key)`

</details>

<details>
<summary><code>pets.condition</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `pet_id` | uuid |  | FK | `pets.pet` |
| `name` | varchar(200) |  |  |  |
| `status` | varchar(20) |  |  |  |
| `onset_on` | date | yes |  |  |
| `resolved_on` | date | yes |  |  |
| `notes` | text | yes |  |  |
| `source_document_id` | uuid | yes | FK | `core.source_document` |
| `created_at` | timestamptz |  |  |  |
| `updated_at` | timestamptz |  |  |  |

</details>

<details>
<summary><code>pets.extraction_candidate</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `pet_id` | uuid |  | FK | `pets.pet` |
| `source_document_id` | uuid |  | FK | `core.source_document` |
| `kind` | varchar(20) |  |  |  |
| `candidate_key` | varchar(64) |  |  |  |
| `page` | integer |  |  |  |
| `sequence` | integer |  |  |  |
| `excerpt` | varchar(600) |  |  |  |
| `proposed_json` | jsonb |  |  |  |
| `reviewed_json` | jsonb | yes |  |  |
| `flags_json` | jsonb |  |  |  |
| `status` | varchar(20) |  |  |  |
| `record_id` | uuid | yes |  |  |
| `matched_record_id` | uuid | yes |  |  |
| `created_at` | timestamptz |  |  |  |
| `decided_at` | timestamptz | yes |  |  |
| `decided_by` | varchar(300) | yes |  |  |
| `decision_note` | varchar(500) | yes |  |  |
| `updated_at` | timestamptz |  |  |  |

Unique: `(source_document_id, pet_id, candidate_key)`

</details>

<details>
<summary><code>pets.measurement</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `pet_id` | uuid |  | FK | `pets.pet` |
| `kind` | varchar(100) |  |  |  |
| `value` | numeric(14,4) |  |  |  |
| `unit` | varchar(30) | yes |  |  |
| `observed_on` | date |  |  |  |
| `reference_range` | text | yes |  |  |
| `code` | varchar(50) | yes |  |  |
| `visit_id` | uuid | yes | FK | `pets.visit` |
| `source_document_id` | uuid | yes | FK | `core.source_document` |
| `created_at` | timestamptz |  |  |  |
| `updated_at` | timestamptz |  |  |  |

</details>

<details>
<summary><code>pets.medication</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `pet_id` | uuid |  | FK | `pets.pet` |
| `name` | varchar(200) |  |  |  |
| `dose` | text | yes |  |  |
| `route` | text | yes |  |  |
| `frequency` | text | yes |  |  |
| `started_on` | date | yes |  |  |
| `ended_on` | date | yes |  |  |
| `reason` | text | yes |  |  |
| `source_document_id` | uuid | yes | FK | `core.source_document` |
| `next_due_on` | date | yes |  |  |
| `created_at` | timestamptz |  |  |  |
| `updated_at` | timestamptz |  |  |  |

</details>

<details>
<summary><code>pets.pet</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `subject_id` | uuid |  | PK, FK | `core.data_subject` |
| `species` | varchar(50) |  |  |  |
| `species_code` | varchar(50) | yes |  |  |
| `breed` | varchar(100) | yes |  |  |
| `breed_code` | varchar(50) | yes |  |  |
| `reproductive_status` | varchar(20) | yes |  |  |
| `sex` | varchar(30) | yes |  |  |
| `color` | varchar(100) | yes |  |  |
| `birth_date` | date | yes |  |  |
| `birth_date_approximate` | boolean |  |  |  |
| `acquired_on` | date | yes |  |  |
| `status` | varchar(20) |  |  |  |
| `status_date` | date | yes |  |  |
| `microchip` | varchar(50) | yes |  |  |
| `notes` | text | yes |  |  |
| `created_at` | timestamptz |  |  |  |
| `updated_at` | timestamptz |  |  |  |

</details>

<details>
<summary><code>pets.pet_alias</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `pet_id` | uuid |  | FK | `pets.pet` |
| `alias` | varchar(200) |  |  |  |
| `alias_key` | text |  | UK |  |
| `created_at` | timestamptz |  |  |  |
| `updated_at` | timestamptz |  |  |  |

Unique: `(alias_key)`

</details>

<details>
<summary><code>pets.vaccination</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `pet_id` | uuid |  | FK | `pets.pet` |
| `vaccine` | varchar(200) |  |  |  |
| `administered_on` | date |  |  |  |
| `next_due_on` | date | yes |  |  |
| `lot_number` | text | yes |  |  |
| `manufacturer` | text | yes |  |  |
| `visit_id` | uuid | yes | FK | `pets.visit` |
| `source_document_id` | uuid | yes | FK | `core.source_document` |
| `created_at` | timestamptz |  |  |  |
| `updated_at` | timestamptz |  |  |  |

</details>

<details>
<summary><code>pets.visit</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `pet_id` | uuid |  | FK | `pets.pet` |
| `date` | date |  |  |  |
| `clinic` | varchar(200) | yes |  |  |
| `veterinarian` | varchar(200) | yes |  |  |
| `reason` | text | yes |  |  |
| `summary` | text | yes |  |  |
| `cost` | numeric(10,2) | yes |  |  |
| `source_document_id` | uuid | yes | FK | `core.source_document` |
| `created_at` | timestamptz |  |  |  |
| `updated_at` | timestamptz |  |  |  |

</details>

## smarthome

```mermaid
erDiagram
    smarthome_connection["smarthome.connection"] {
        uuid id PK
    }
    smarthome_control_event["smarthome.control_event"] {
        uuid id PK
    }
    smarthome_entity["smarthome.entity"] {
        uuid id PK
        uuid connection_id FK
        uuid subject_id FK
    }
    smarthome_state_change["smarthome.state_change"] {
        uuid id PK
        uuid entity_id FK
        uuid subject_id FK
        uuid sync_run_id FK
    }
    smarthome_sync_run["smarthome.sync_run"] {
        uuid id PK
        uuid connection_id FK
    }
    core_data_subject["core.data_subject"]
    core_data_subject |o--o{ smarthome_entity : "subject_id"
    smarthome_connection ||--o{ smarthome_entity : "connection_id"
    core_data_subject |o--o{ smarthome_state_change : "subject_id"
    smarthome_entity ||--o{ smarthome_state_change : "entity_id"
    smarthome_sync_run ||--o{ smarthome_state_change : "sync_run_id"
    smarthome_connection ||--o{ smarthome_sync_run : "connection_id"
```

<details>
<summary><code>smarthome.connection</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `origin` | varchar(300) |  |  |  |
| `token_secret_id` | varchar(100) | yes |  |  |
| `status` | varchar(20) |  |  |  |
| `hub_time_zone` | varchar(100) | yes |  |  |
| `hub_version` | varchar(50) | yes |  |  |
| `connected_by` | varchar(400) |  |  |  |
| `connected_at` | timestamptz |  |  |  |
| `disconnected_at` | timestamptz | yes |  |  |
| `last_sync_at` | timestamptz | yes |  |  |
| `last_success_at` | timestamptz | yes |  |  |
| `last_error` | varchar(1000) | yes |  |  |
| `created_at` | timestamptz |  |  |  |
| `updated_at` | timestamptz |  |  |  |

Unique: `((true))` where `((status)::text <> 'disconnected'::text)`

</details>

<details>
<summary><code>smarthome.control_event</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `request_id` | uuid |  |  |  |
| `person_id` | uuid |  |  |  |
| `external_id` | varchar(255) |  |  |  |
| `action` | varchar(20) |  |  |  |
| `outcome` | varchar(20) |  |  |  |
| `detail` | varchar(1000) | yes |  |  |
| `created_at` | timestamptz |  |  |  |
| `updated_at` | timestamptz |  |  |  |

</details>

<details>
<summary><code>smarthome.entity</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `connection_id` | uuid |  | FK | `smarthome.connection` |
| `external_id` | varchar(255) |  |  |  |
| `subject_id` | uuid | yes | FK | `core.data_subject` |
| `active` | boolean |  |  |  |
| `name` | varchar(200) |  |  |  |
| `domain` | varchar(50) |  |  |  |
| `state` | varchar(255) | yes |  |  |
| `attributes` | jsonb | yes |  |  |
| `source_changed_at` | timestamptz | yes |  |  |
| `source_updated_at` | timestamptz | yes |  |  |
| `source_reported_at` | timestamptz | yes |  |  |
| `refreshed_at` | timestamptz | yes |  |  |
| `missing` | boolean |  |  |  |
| `baseline_updated_at` | timestamptz |  |  |  |
| `history_synced_through` | timestamptz | yes |  |  |
| `allowed_at` | timestamptz |  |  |  |
| `control_enabled_at` | timestamptz | yes |  |  |
| `controller_ids` | uuid[] |  |  |  |
| `created_at` | timestamptz |  |  |  |
| `updated_at` | timestamptz |  |  |  |

Unique: `(connection_id, external_id)`

</details>

<details>
<summary><code>smarthome.state_change</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `entity_id` | uuid |  | FK | `smarthome.entity` |
| `subject_id` | uuid | yes | FK | `core.data_subject` |
| `state` | varchar(255) |  |  |  |
| `attributes` | jsonb |  |  |  |
| `source_changed_at` | timestamptz |  |  |  |
| `source_updated_at` | timestamptz |  |  |  |
| `created_at` | timestamptz |  |  |  |
| `sync_run_id` | uuid |  | FK | `smarthome.sync_run` |
| `updated_at` | timestamptz |  |  |  |

Unique: `(entity_id, source_updated_at)`

</details>

<details>
<summary><code>smarthome.sync_run</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `connection_id` | uuid |  | FK | `smarthome.connection` |
| `actor` | varchar(400) |  |  |  |
| `started_at` | timestamptz |  |  |  |
| `finished_at` | timestamptz |  |  |  |
| `outcome` | varchar(20) |  |  |  |
| `added` | integer |  |  |  |
| `error` | varchar(1000) | yes |  |  |
| `created_at` | timestamptz |  |  |  |
| `updated_at` | timestamptz |  |  |  |

</details>

## vehicles

```mermaid
erDiagram
    vehicles_odometer_reading["vehicles.odometer_reading"] {
        uuid id PK
        uuid corrects_id UK
        uuid vehicle_id FK
    }
    vehicles_renewal["vehicles.renewal"] {
        uuid id PK
        uuid vehicle_id FK
    }
    vehicles_service_record["vehicles.service_record"] {
        uuid id PK
        uuid vehicle_id FK
    }
    vehicles_vehicle["vehicles.vehicle"] {
        uuid id PK
        uuid owner_person_id FK
    }
    vehicles_vehicle_driver["vehicles.vehicle_driver"] {
        uuid vehicle_id PK, FK
        uuid person_id PK, FK
    }
    core_data_subject["core.data_subject"]
    vehicles_vehicle ||--o{ vehicles_odometer_reading : "vehicle_id"
    vehicles_vehicle ||--o{ vehicles_renewal : "vehicle_id"
    vehicles_vehicle ||--o{ vehicles_service_record : "vehicle_id"
    core_data_subject ||--o{ vehicles_vehicle_driver : "person_id"
    vehicles_vehicle ||--o{ vehicles_vehicle_driver : "vehicle_id"
    core_data_subject ||--o{ vehicles_vehicle : "owner_person_id"
```

<details>
<summary><code>vehicles.odometer_reading</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `read_on` | date |  |  |  |
| `value` | integer |  |  |  |
| `confidence` | varchar(20) |  |  |  |
| `corrects_id` | uuid | yes | UK |  |
| `correction_reason` | varchar(500) | yes |  |  |
| `superseded_at` | timestamptz | yes |  |  |
| `vehicle_id` | uuid |  | FK | `vehicles.vehicle` |
| `source` | varchar(20) |  |  |  |
| `created_at` | timestamptz |  |  |  |
| `recorded_by_person_id` | uuid |  |  |  |
| `updated_at` | timestamptz |  |  |  |

Unique: `(corrects_id)`; `(vehicle_id, read_on, value)` where `(superseded_at IS NULL)`

</details>

<details>
<summary><code>vehicles.renewal</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `kind` | varchar(30) |  |  |  |
| `due_on` | date |  |  |  |
| `note` | varchar(500) | yes |  |  |
| `closed_at` | timestamptz | yes |  |  |
| `closed_as` | varchar(20) | yes |  |  |
| `vehicle_id` | uuid |  | FK | `vehicles.vehicle` |
| `source` | varchar(20) |  |  |  |
| `created_at` | timestamptz |  |  |  |
| `recorded_by_person_id` | uuid |  |  |  |
| `updated_at` | timestamptz |  |  |  |

Unique: `(vehicle_id, kind, due_on)` where `((closed_as)::text IS DISTINCT FROM 'cancelled'::text)`

</details>

<details>
<summary><code>vehicles.service_record</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `category` | varchar(30) |  |  |  |
| `description` | varchar(500) |  |  |  |
| `description_key` | varchar(500) |  |  |  |
| `performed_on` | date |  |  |  |
| `odometer` | integer | yes |  |  |
| `cost` | numeric(12,2) | yes |  |  |
| `currency` | varchar(3) | yes |  |  |
| `vendor` | varchar(200) | yes |  |  |
| `next_due_on` | date | yes |  |  |
| `next_due_odometer` | integer | yes |  |  |
| `next_due_basis` | varchar(20) | yes |  |  |
| `voided_at` | timestamptz | yes |  |  |
| `void_reason` | varchar(500) | yes |  |  |
| `vehicle_id` | uuid |  | FK | `vehicles.vehicle` |
| `source` | varchar(20) |  |  |  |
| `created_at` | timestamptz |  |  |  |
| `recorded_by_person_id` | uuid |  |  |  |
| `updated_at` | timestamptz |  |  |  |

Unique: `(vehicle_id, performed_on, category, description_key)` where `(voided_at IS NULL)`

</details>

<details>
<summary><code>vehicles.vehicle</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `owner_person_id` | uuid |  | FK | `core.data_subject` |
| `name` | varchar(100) |  |  |  |
| `name_key` | varchar(100) |  |  |  |
| `make` | varchar(100) | yes |  |  |
| `model` | varchar(100) | yes |  |  |
| `model_year` | integer | yes |  |  |
| `distance_unit` | varchar(2) |  |  |  |
| `protected_vin` | bytea | yes |  |  |
| `created_at` | timestamptz |  |  |  |
| `updated_at` | timestamptz |  |  |  |

Unique: `(owner_person_id, name_key)`

</details>

<details>
<summary><code>vehicles.vehicle_driver</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `vehicle_id` | uuid |  | PK, FK | `vehicles.vehicle` |
| `person_id` | uuid |  | PK, FK | `core.data_subject` |
| `created_at` | timestamptz |  |  |  |
| `updated_at` | timestamptz |  |  |  |

</details>

## weather

```mermaid
erDiagram
    weather_location["weather.location"] {
        uuid id PK
        uuid owner_person_id FK
    }
    core_data_subject["core.data_subject"]
    core_data_subject ||--o{ weather_location : "owner_person_id"
```

<details>
<summary><code>weather.location</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `owner_person_id` | uuid |  | FK | `core.data_subject` |
| `name` | varchar(40) |  |  |  |
| `latitude` | float8 |  |  |  |
| `longitude` | float8 |  |  |  |
| `is_shared` | boolean |  |  |  |
| `created_at` | timestamptz |  |  |  |
| `updated_at` | timestamptz |  |  |  |

Unique: `(lower(btrim(name::text)))` where `is_shared`; `(name)` where `is_shared`; `(owner_person_id, lower(btrim(name::text)))`; `(owner_person_id, name)`

</details>

## wellness

```mermaid
erDiagram
    wellness_usage_app["wellness.usage_app"] {
        uuid device_id PK, FK
        date date PK, FK
        varchar package PK
        uuid subject_id FK
    }
    wellness_usage_day["wellness.usage_day"] {
        uuid device_id PK, FK
        date date PK
        uuid subject_id FK
    }
    wellness_usage_device["wellness.usage_device"] {
        uuid id PK
        uuid subject_id FK
    }
    core_data_subject["core.data_subject"]
    core_data_subject ||--o{ wellness_usage_app : "subject_id"
    wellness_usage_day ||--o{ wellness_usage_app : "device_id, date"
    wellness_usage_day ||--o{ wellness_usage_app : "device_id, date, subject_id"
    core_data_subject ||--o{ wellness_usage_day : "subject_id"
    wellness_usage_device ||--o{ wellness_usage_day : "device_id"
    wellness_usage_device ||--o{ wellness_usage_day : "device_id, subject_id"
    core_data_subject ||--o{ wellness_usage_device : "subject_id"
```

<details>
<summary><code>wellness.usage_app</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `device_id` | uuid |  | PK, FK | `wellness.usage_day` |
| `date` | date |  | PK, FK | `wellness.usage_day` |
| `package` | varchar(255) |  | PK |  |
| `subject_id` | uuid |  | FK | `core.data_subject`, `wellness.usage_day` |
| `seconds` | integer |  |  |  |
| `label` | varchar(100) | yes |  |  |
| `category` | varchar(20) | yes |  |  |
| `created_at` | timestamptz |  |  |  |
| `updated_at` | timestamptz |  |  |  |

</details>

<details>
<summary><code>wellness.usage_day</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `device_id` | uuid |  | PK, FK | `wellness.usage_device` |
| `date` | date |  | PK |  |
| `subject_id` | uuid |  | FK | `core.data_subject`, `wellness.usage_device` |
| `starts_at` | timestamptz |  |  |  |
| `ends_at` | timestamptz |  |  |  |
| `time_zone` | varchar(64) |  |  |  |
| `complete` | boolean |  |  |  |
| `total_seconds` | integer |  |  |  |
| `collected_at` | timestamptz |  |  |  |
| `created_at` | timestamptz |  |  |  |
| `updated_at` | timestamptz |  |  |  |

Unique: `(device_id, date, subject_id)`

</details>

<details>
<summary><code>wellness.usage_device</code></summary>

| Column | Type | Nullable | Key | References |
|---|---|---|---|---|
| `id` | uuid |  | PK |  |
| `subject_id` | uuid |  | FK | `core.data_subject` |
| `label` | varchar(48) | yes |  |  |
| `access` | varchar(10) |  |  |  |
| `time_zone` | varchar(64) |  |  |  |
| `last_collected_at` | timestamptz |  |  |  |
| `last_synced_at` | timestamptz |  |  |  |
| `removed_at` | timestamptz | yes |  |  |
| `created_at` | timestamptz |  |  |  |
| `updated_at` | timestamptz |  |  |  |

Unique: `(id, subject_id)`

</details>
