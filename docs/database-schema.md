# Database schema

Generated from a freshly migrated database by `DatabaseSchemaDocumentTests`. Do not edit it by hand: after a schema change, set `SAILFOLD_UPDATE_SCHEMA_DOC=1`, run that test against a scratch database and commit the result. The test fails while this file is out of date.

Diagrams show key columns and foreign keys. Lines to `core.household` are left out, because almost every table has one. A reference held without a foreign key (for example `RecordKind` with `RecordId`) has no line. `RLS` means row-level security is enabled and forced; `append-only` means triggers refuse updates and deletes.

## bills

```mermaid
erDiagram
    bills_observations["bills.observations"] {
        bigint id PK
    }
```

| Table | Rules | Columns (`?` marks a nullable one) |
|---|---|---|
| `bills.observations` |  | `id` bigint, `source` text, `name` text, `amount` numeric, `due_date` date?, `payment_url` text, `first_fetched_at` timestamptz, `fetched_at` timestamptz |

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

| Table | Rules | Columns (`?` marks a nullable one) |
|---|---|---|
| `core.access_grant` | RLS | `Id` uuid, `HouseholdId` uuid, `SubjectId` uuid, `GranteeId` uuid, `Domain` varchar(50), `IncludesSensitive` boolean, `Level` varchar(20), `CreatedAt` timestamptz, `CreatedBy` uuid?, `ExpiresAt` timestamptz?, `RevokedAt` timestamptz?, `RevokedBy` uuid?, `Note` varchar(1000)? |
| `core.access_log` | RLS, append-only | `Id` uuid, `At` timestamptz, `CallerPersonId` uuid?, `Actor` varchar(400), `SubjectId` uuid?, `Domain` varchar(50), `Tool` varchar(100), `Outcome` varchar(20), `Count` integer, `Origin` varchar(20), `RequestId` varchar(100), `HouseholdId` uuid |
| `core.activity_notification_preference` | RLS | `HouseholdId` uuid, `AccountId` uuid, `PersonId` uuid, `CareReminders` boolean, `QuietStart` integer?, `QuietEnd` integer?, `TimeZone` varchar(100), `DailyLimit` integer? |
| `core.activity_read_receipt` | RLS | `HouseholdId` uuid, `AccountId` uuid, `PersonId` uuid, `EventId` uuid, `Revision` timestamptz |
| `core.activity_snooze` | RLS | `HouseholdId` uuid, `AccountId` uuid, `PersonId` uuid, `EventId` uuid, `Until` timestamptz |
| `core.attachment` | RLS | `Id` uuid, `HouseholdId` uuid, `SubjectId` uuid, `Domain` varchar(50), `RecordKind` varchar(30), `RecordId` uuid, `FileName` varchar(255), `ContentType` varchar(100), `Sha256` varchar(64), `SizeBytes` bigint, `StoragePath` varchar(200), `Caption` varchar(500)?, `AddedAt` timestamptz, `AddedBy` varchar(400) |
| `core.attachment_audit` | RLS, append-only | `Id` uuid, `At` timestamptz, `HouseholdId` uuid, `AttachmentId` uuid, `SubjectId` uuid, `Action` varchar(20), `Sha256` varchar(64), `CallerPersonId` uuid?, `Actor` varchar(400), `Origin` varchar(20), `RequestId` varchar(100) |
| `core.call_recording` | RLS | `Id` uuid, `HouseholdId` uuid, `SubjectId` uuid, `FileName` varchar(255), `ContentType` varchar(100), `Sha256` varchar(64), `SizeBytes` bigint, `DurationSeconds` integer?, `StoragePath` varchar(1000), `Counterparty` varchar(200)?, `CalledAt` timestamptz?, `Direction` varchar(20), `CapturedHow` varchar(30), `Source` varchar(200)?, `ConsentNote` varchar(500), `Notes` varchar(2000)?, `ExpiresOn` date?, `ImportedAt` timestamptz, `ImportedBy` varchar(400) |
| `core.call_recording_audit` | RLS, append-only | `Id` uuid, `At` timestamptz, `HouseholdId` uuid, `RecordingId` uuid, `SubjectId` uuid, `Action` varchar(20), `Sha256` varchar(64), `SizeBytes` bigint, `CallerPersonId` uuid?, `Actor` varchar(400), `Origin` varchar(20), `RequestId` varchar(100) |
| `core.call_recording_transcript` | RLS | `RecordingId` uuid, `Text` varchar(24000), `EngineVersion` varchar(80), `Model` varchar(120), `Language` varchar(16)?, `GeneratedAt` timestamptz |
| `core.care_reminder` | RLS | `Id` uuid, `HouseholdId` uuid, `SubjectId` uuid, `Domain` varchar(30), `EventKey` varchar(500), `ItemKind` varchar(40), `ItemDisplay` varchar(500), `DueOn` date?, `DueDateIsManual` boolean, `OptedIn` boolean, `Status` varchar(20), `UpdatedAt` timestamptz |
| `core.commitment` | RLS | `Id` uuid, `HouseholdId` uuid, `OwnerPersonId` uuid, `Title` varchar(200), `TitleKey` varchar(200), `DueOn` date?, `Status` varchar(20), `Visibility` varchar(20), `SharedWith` uuid[], `CreatedAt` timestamptz |
| `core.commitment_event` | RLS, append-only | `Id` uuid, `HouseholdId` uuid, `CommitmentId` uuid, `ActorPersonId` uuid, `Action` varchar(30), `DueOn` date?, `Visibility` varchar(20), `At` timestamptz |
| `core.confirmed_action_proposal` | RLS | `Id` uuid, `AccountId` uuid, `PersonId` uuid, `SessionId` uuid, `Action` varchar(80), `ResourceVersion` uuid, `Hash` varchar(64), `IdempotencyKey` uuid, `PreparedAt` timestamptz, `ExpiresAt` timestamptz, `ReceiptId` uuid?, `CompletedAt` timestamptz?, `Outcome` varchar(32)? |
| `core.connected_mailbox` | RLS | `Id` uuid, `HouseholdId` uuid, `OwnerPersonId` uuid, `Alias` varchar(40), `IsShared` boolean, `TokenSecretId` varchar(100), `ConnectedAt` timestamptz |
| `core.connected_service` | RLS | `Id` uuid, `HouseholdId` uuid, `Name` varchar(60), `NameKey` varchar(60), `Subtitle` varchar(120)?, `Url` varchar(500)?, `IconKey` varchar(30), `SortOrder` integer, `IsEnabled` boolean |
| `core.data_subject` | RLS | `Id` uuid, `HouseholdId` uuid, `Kind` varchar(20), `DisplayName` varchar(200), `CreatedAt` timestamptz |
| `core.fact_claim` | RLS | `Id` uuid, `HouseholdId` uuid, `SubjectId` uuid, `Lens` varchar(50), `FactKey` varchar(500), `Value` jsonb, `SourceKind` varchar(30), `ClaimType` varchar(30), `ClaimStatus` varchar(20), `Source` varchar(500), `AssertedAt` timestamptz, `ActorSubjectId` uuid?, `SourceDocumentId` uuid?, `IsEffective` boolean, `SupersedesId` uuid? |
| `core.fact_conflict` | RLS | `Id` uuid, `HouseholdId` uuid, `SubjectId` uuid, `Lens` varchar(50), `FactKey` varchar(500), `ExistingClaimId` uuid, `IncomingClaimId` uuid, `OpenedAt` timestamptz, `ResolvedAt` timestamptz?, `Resolution` varchar(30)?, `ResolvedClaimId` uuid?, `ResolvedBy` uuid? |
| `core.goal` | RLS | `Id` uuid, `HouseholdId` uuid, `OwnerPersonId` uuid, `Title` varchar(200), `TitleKey` varchar(200), `Target` numeric(18,4), `Unit` varchar(40), `Period` varchar(10), `Weekdays` integer, `TimeZone` varchar(100), `StartsOn` date, `EndsOn` date?, `ArchivedOn` date?, `CreatedAt` timestamptz, `CreatedBy` varchar(400) |
| `core.goal_check_in` | RLS | `Id` uuid, `HouseholdId` uuid, `GoalId` uuid, `Date` date, `Amount` numeric(18,4), `Note` varchar(1000)?, `RecordedAt` timestamptz, `RecordedBy` varchar(400), `SupersedesId` uuid?, `IsSuperseded` boolean, `IsRemoval` boolean, `Evidence` varchar(300)? |
| `core.goal_pause` | RLS | `Id` uuid, `HouseholdId` uuid, `GoalId` uuid, `StartsOn` date, `EndsOn` date? |
| `core.goal_share` | RLS | `Id` uuid, `HouseholdId` uuid, `GoalId` uuid, `GranteePersonId` uuid, `CreatedAt` timestamptz, `CreatedBy` uuid, `RevokedAt` timestamptz?, `RevokedBy` uuid? |
| `core.grant_event` | RLS, append-only | `Id` uuid, `At` timestamptz, `GrantId` uuid, `Action` varchar(20), `SubjectId` uuid, `GranteeId` uuid, `Domain` varchar(50), `IncludesSensitive` boolean, `ActorPersonId` uuid?, `Actor` varchar(400), `Origin` varchar(20), `RequestId` varchar(100), `Note` varchar(1000)? |
| `core.guardianship` | RLS | `Id` uuid, `HouseholdId` uuid, `GuardianId` uuid, `ChildId` uuid, `StartsOn` date, `EndsOn` date?, `CreatedAt` timestamptz |
| `core.host_alert` | RLS | `Id` uuid, `HouseholdId` uuid, `Key` varchar(100), `Active` boolean, `Body` varchar(200), `ChangedAt` timestamptz, `RaisedAt` timestamptz |
| `core.host_alert_delivery` | RLS | `RegistrationId` uuid, `AlertId` uuid, `Revision` timestamptz, `HouseholdId` uuid, `PersonId` uuid, `SentAt` timestamptz |
| `core.household` | RLS | `Id` uuid, `Name` varchar(200), `CreatedAt` timestamptz |
| `core.inbound_event` | RLS | `Id` uuid, `HouseholdId` uuid, `DeliveryId` varchar(200), `Type` varchar(40), `Title` varchar(200), `Detail` varchar(1000)?, `Url` varchar(500)?, `OccurredAt` timestamptz, `ReceivedAt` timestamptz |
| `core.inbound_webhook` | RLS | `Id` uuid, `HouseholdId` uuid, `TokenHash` bytea, `SecretHash` bytea, `SealedSigningKey` bytea?, `IssuedAt` timestamptz |
| `core.mobile_session` | RLS | `Id` uuid, `HouseholdId` uuid, `PersonId` uuid, `AccountId` uuid?, `SessionHash` text, `Platform` text, `Label` varchar(48), `LastSeen` timestamptz, `RevokedAt` timestamptz?, `LoginHash` bytea |
| `core.monitor_event` | RLS, append-only | `Sequence` bigint, `Version` uuid, `HouseholdId` uuid, `PersonId` uuid, `AccountId` uuid, `SessionId` uuid, `State` text, `Operation` text, `IntervalDays` integer, `At` timestamptz, `LastCheck` timestamptz? |
| `core.named_location` | RLS | `Id` uuid, `HouseholdId` uuid, `OwnerPersonId` uuid, `Name` varchar(40), `Latitude` float8, `Longitude` float8, `IsShared` boolean, `CreatedAt` timestamptz |
| `core.person_account` | RLS | `Id` uuid, `HouseholdId` uuid, `Login` varchar(400), `PersonId` uuid, `CreatedAt` timestamptz |
| `core.push_delivery` | RLS | `RegistrationId` uuid, `EventId` uuid, `Revision` timestamptz, `HouseholdId` uuid, `PersonId` uuid, `SentAt` timestamptz |
| `core.push_registration` | RLS | `Id` uuid, `HouseholdId` uuid, `PersonId` uuid, `AccountId` uuid, `SessionId` uuid?, `Provider` varchar(10), `Token` varchar(4096)?, `PermissionGranted` boolean, `UpdatedAt` timestamptz, `P256dh` varchar(100)?, `Auth` varchar(50)?, `WebSessionId` uuid?, `SignedInAt` timestamptz? |
| `core.source_document` | RLS | `Id` uuid, `HouseholdId` uuid, `SubjectId` uuid?, `Domain` varchar(50), `FileName` varchar(500), `ContentType` varchar(100), `Sha256` varchar(64), `SizeBytes` bigint, `StoragePath` varchar(1000), `ImportedAt` timestamptz, `Notes` text? |
| `core.watch_list_entry` | RLS | `Id` uuid, `HouseholdId` uuid, `Title` varchar(200), `TitleKey` varchar(200), `Kind` varchar(10), `Year` integer?, `AddedByPersonId` uuid, `AddedAt` timestamptz |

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

| Table | Rules | Columns (`?` marks a nullable one) |
|---|---|---|
| `finance.account` | RLS | `Id` uuid, `HouseholdId` uuid, `SubjectId` uuid, `PlaidItemId` uuid, `PlaidAccountId` varchar(100), `Name` varchar(200), `OfficialName` varchar(200)?, `Mask` varchar(20)?, `Type` varchar(50), `Subtype` varchar(50)?, `CurrentBalance` numeric(18,2)?, `AvailableBalance` numeric(18,2)?, `IsoCurrencyCode` varchar(10)?, `UpdatedAt` timestamptz |
| `finance.change_log` | RLS, append-only | `Id` uuid, `At` timestamptz, `Action` varchar(20), `Kind` varchar(50), `RecordId` uuid, `SubjectId` uuid?, `Before` jsonb?, `After` jsonb?, `Actor` varchar(400), `Origin` varchar(20), `RequestId` varchar(100), `HouseholdId` uuid |
| `finance.credit_report` | RLS | `Id` uuid, `HouseholdId` uuid, `SubjectId` uuid, `Bureau` varchar(20), `ReportDate` date, `PageCount` integer, `ImportedAt` timestamptz, `ContentHash` varchar(64), `ExtractedPages` jsonb, `StructuredSections` jsonb, `LiabilitiesIndexed` boolean, `SourcePdfSha256` varchar(64)? |
| `finance.finance_transaction` | RLS | `Id` uuid, `HouseholdId` uuid, `SubjectId` uuid, `FinanceAccountId` uuid, `PlaidTransactionId` varchar(100), `Version` integer, `IsCurrent` boolean, `Amount` numeric(18,2), `IsoCurrencyCode` varchar(10)?, `Date` date, `AuthorizedDate` date?, `MerchantName` varchar(200)?, `Name` varchar(200), `CategoryPrimary` varchar(100)?, `CategoryDetailed` varchar(100)?, `Pending` boolean, `IngestRunId` uuid, `IngestedAt` timestamptz, `SupersededAt` timestamptz? |
| `finance.ingest_run` | RLS | `Id` uuid, `HouseholdId` uuid, `SubjectId` uuid, `PlaidItemId` uuid, `StartedAt` timestamptz, `FinishedAt` timestamptz?, `Outcome` varchar(20), `Added` integer, `Modified` integer, `Removed` integer, `Warnings` jsonb, `Actor` varchar(400) |
| `finance.investment_holding` | RLS | `Id` uuid, `HouseholdId` uuid, `SubjectId` uuid, `FinanceAccountId` uuid, `PlaidSecurityId` varchar(100), `Name` varchar(200)?, `Ticker` varchar(50)?, `SecurityType` varchar(50)?, `Quantity` numeric(28,10)?, `Price` numeric(28,10)?, `PriceAsOf` date?, `MarketValue` numeric(18,2)?, `IsoCurrencyCode` varchar(10)?, `UpdatedAt` timestamptz, `RemovedAt` timestamptz? |
| `finance.liability` | RLS | `Id` uuid, `HouseholdId` uuid, `SubjectId` uuid |
| `finance.liability_observation` | RLS | `Id` uuid, `HouseholdId` uuid, `SubjectId` uuid, `CreditReportId` uuid, `SourcePosition` integer, `LiabilityId` uuid?, `CreditorKey` varchar(200), `Values` jsonb |
| `finance.plaid_item` | RLS | `Id` uuid, `HouseholdId` uuid, `SubjectId` uuid, `ItemId` varchar(100), `AccessTokenSecretId` varchar(100), `InstitutionName` varchar(200), `Status` varchar(20), `Cursor` varchar(2000)?, `ConnectedAt` timestamptz, `LastSyncedAt` timestamptz?, `LastError` varchar(1000)?, `Investments` boolean |
| `finance.recurring_decision` | RLS | `Id` uuid, `HouseholdId` uuid, `SubjectId` uuid, `SeriesId` varchar(32), `Status` varchar(20)?, `DisplayName` varchar(100)?, `Cadence` varchar(20)?, `CancelledOn` date?, `MergedIntoSeriesId` varchar(32)?, `UpdatedAt` timestamptz |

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

| Table | Rules | Columns (`?` marks a nullable one) |
|---|---|---|
| `health.change_log` | RLS, append-only | `Id` uuid, `At` timestamptz, `Action` varchar(20), `Kind` varchar(50), `RecordId` uuid, `SubjectId` uuid?, `Before` jsonb?, `After` jsonb?, `Actor` varchar(400), `Origin` varchar(20), `RequestId` varchar(100), `HouseholdId` uuid |
| `health.data_deletion` | RLS | `Id` uuid, `HouseholdId` uuid, `SubjectId` uuid, `RequestedBy` uuid, `At` timestamptz, `CompletedAt` timestamptz?, `Counts` jsonb, `Pending` jsonb |
| `health.health_connection` | RLS | `Id` uuid, `HouseholdId` uuid, `SubjectId` uuid, `ProviderId` uuid, `FhirBase` varchar(500), `PatientFhirId` varchar(200), `RefreshTokenSecretId` varchar(100), `Status` varchar(20), `ConnectedAt` timestamptz, `LastSyncedAt` timestamptz?, `LastError` varchar(1000)?, `ClientSecretId` varchar(100)?, `ClientId` varchar(200)?, `PublicClient` boolean, `TrustedAuthorizationHost` varchar(253)? |
| `health.ingest_run` | RLS | `Id` uuid, `HouseholdId` uuid, `SubjectId` uuid, `ProviderId` uuid?, `SourceDocumentId` uuid?, `StartedAt` timestamptz, `FinishedAt` timestamptz?, `Outcome` varchar(20), `Added` integer, `Updated` integer, `Skipped` integer, `Unsupported` integer, `Warnings` jsonb, `MapperVersion` varchar(50), `Actor` varchar(400) |
| `health.provider` | RLS | `Id` uuid, `HouseholdId` uuid, `Name` varchar(200), `Kind` varchar(50)?, `DefaultSensitivity` varchar(20), `Notes` varchar(2000)?, `CreatedAt` timestamptz |
| `health.resource` | RLS | `Id` uuid, `HouseholdId` uuid, `SubjectId` uuid, `ResourceType` varchar(50), `FhirId` varchar(200), `Version` integer, `IsCurrent` boolean, `Resource` jsonb, `EffectiveAt` timestamptz?, `CodeSystem` varchar(300)?, `Code` varchar(100)?, `Display` varchar(500)?, `Sensitivity` varchar(20), `ProviderId` uuid?, `SourceDocumentId` uuid?, `IngestRunId` uuid?, `SourceRecordId` varchar(200)?, `ContentHash` varchar(64), `MappingVersion` varchar(50), `IngestedAt` timestamptz, `SupersededAt` timestamptz?, `SourceKind` varchar(30), `SourceType` varchar(30), `ReporterId` uuid?, `AssertedAt` timestamptz, `ClaimStatus` varchar(20), `FactClaimId` uuid? |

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

| Table | Rules | Columns (`?` marks a nullable one) |
|---|---|---|
| `pets.care_share` | RLS | `Id` uuid, `HouseholdId` uuid, `CreatedBy` uuid, `PetIds` uuid[], `CredentialHash` varchar(64), `CreatedAt` timestamptz, `ExpiresAt` timestamptz, `RevokedAt` timestamptz? |
| `pets.change_log` | RLS, append-only | `Id` uuid, `At` timestamptz, `Action` varchar(20), `Kind` varchar(30), `RecordId` uuid, `PetId` uuid?, `Before` jsonb, `After` jsonb?, `Actor` varchar(300), `Origin` varchar(20), `RequestId` varchar(100), `HouseholdId` uuid |
| `pets.clinic` | RLS | `Id` uuid, `HouseholdId` uuid, `Name` varchar(200), `NameKey` varchar(200), `PortalAddress` varchar(500), `PortalKind` varchar(50)?, `CreatedAt` timestamptz, `UpdatedAt` timestamptz |
| `pets.condition` | RLS | `Id` uuid, `PetId` uuid, `Name` varchar(200), `Status` varchar(20), `OnsetOn` date?, `ResolvedOn` date?, `Notes` text?, `SourceDocumentId` uuid? |
| `pets.extraction_candidate` | RLS | `Id` uuid, `PetId` uuid, `SourceDocumentId` uuid, `Kind` varchar(20), `CandidateKey` varchar(64), `Page` integer, `Sequence` integer, `Excerpt` varchar(600), `ProposedJson` jsonb, `ReviewedJson` jsonb?, `FlagsJson` jsonb, `Status` varchar(20), `RecordId` uuid?, `MatchedRecordId` uuid?, `ExtractedAt` timestamptz, `DecidedAt` timestamptz?, `DecidedBy` varchar(300)?, `DecisionNote` varchar(500)? |
| `pets.measurement` | RLS | `Id` uuid, `PetId` uuid, `Kind` varchar(100), `Value` numeric(14,4), `Unit` varchar(30)?, `ObservedOn` date, `ReferenceRange` text?, `Code` varchar(50)?, `VisitId` uuid?, `SourceDocumentId` uuid? |
| `pets.medication` | RLS | `Id` uuid, `PetId` uuid, `Name` varchar(200), `Dose` text?, `Route` text?, `Frequency` text?, `StartedOn` date?, `EndedOn` date?, `Reason` text?, `SourceDocumentId` uuid?, `NextDueOn` date? |
| `pets.pet` | RLS | `SubjectId` uuid, `Species` varchar(50), `SpeciesCode` varchar(50)?, `Breed` varchar(100)?, `BreedCode` varchar(50)?, `ReproductiveStatus` varchar(20)?, `Sex` varchar(30)?, `Color` varchar(100)?, `BirthDate` date?, `BirthDateApproximate` boolean, `AcquiredOn` date?, `Status` varchar(20), `StatusDate` date?, `Microchip` varchar(50)?, `Notes` text? |
| `pets.pet_alias` | RLS | `Id` uuid, `PetId` uuid, `Alias` varchar(200), `AliasKey` text |
| `pets.vaccination` | RLS | `Id` uuid, `PetId` uuid, `Vaccine` varchar(200), `AdministeredOn` date, `NextDueOn` date?, `LotNumber` text?, `Manufacturer` text?, `VisitId` uuid?, `SourceDocumentId` uuid? |
| `pets.visit` | RLS | `Id` uuid, `PetId` uuid, `Date` date, `Clinic` varchar(200)?, `Veterinarian` varchar(200)?, `Reason` text?, `Summary` text?, `Cost` numeric(10,2)?, `SourceDocumentId` uuid? |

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

| Table | Rules | Columns (`?` marks a nullable one) |
|---|---|---|
| `smarthome.connection` | RLS | `Id` uuid, `HouseholdId` uuid, `Origin` varchar(300), `TokenSecretId` varchar(100)?, `Status` varchar(20), `HubTimeZone` varchar(100)?, `HubVersion` varchar(50)?, `ConnectedBy` varchar(400), `ConnectedAt` timestamptz, `DisconnectedAt` timestamptz?, `LastSyncAt` timestamptz?, `LastSuccessAt` timestamptz?, `LastError` varchar(1000)? |
| `smarthome.control_event` | RLS | `Id` uuid, `HouseholdId` uuid, `RequestId` uuid, `PersonId` uuid, `ExternalId` varchar(255), `Action` varchar(20), `Outcome` varchar(20), `Detail` varchar(1000)?, `At` timestamptz |
| `smarthome.entity` | RLS | `Id` uuid, `HouseholdId` uuid, `ConnectionId` uuid, `ExternalId` varchar(255), `SubjectId` uuid?, `Active` boolean, `Name` varchar(200), `Domain` varchar(50), `State` varchar(255)?, `Attributes` jsonb?, `SourceChangedAt` timestamptz?, `SourceUpdatedAt` timestamptz?, `SourceReportedAt` timestamptz?, `RefreshedAt` timestamptz?, `Missing` boolean, `BaselineUpdatedAt` timestamptz, `HistorySyncedThrough` timestamptz?, `AllowedAt` timestamptz, `ControlEnabledAt` timestamptz?, `ControllerIds` uuid[] |
| `smarthome.state_change` | RLS | `Id` uuid, `HouseholdId` uuid, `EntityId` uuid, `SubjectId` uuid?, `State` varchar(255), `Attributes` jsonb, `SourceChangedAt` timestamptz, `SourceUpdatedAt` timestamptz, `RecordedAt` timestamptz, `SyncRunId` uuid |
| `smarthome.sync_run` | RLS | `Id` uuid, `HouseholdId` uuid, `ConnectionId` uuid, `Actor` varchar(400), `StartedAt` timestamptz, `FinishedAt` timestamptz, `Outcome` varchar(20), `Added` integer, `Error` varchar(1000)? |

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

| Table | Rules | Columns (`?` marks a nullable one) |
|---|---|---|
| `vehicles.odometer_reading` | RLS | `Id` uuid, `ReadOn` date, `Value` integer, `Confidence` varchar(20), `CorrectsId` uuid?, `CorrectionReason` varchar(500)?, `SupersededAt` timestamptz?, `HouseholdId` uuid, `VehicleId` uuid, `Source` varchar(20), `RecordedAt` timestamptz, `RecordedByPersonId` uuid |
| `vehicles.renewal` | RLS | `Id` uuid, `Kind` varchar(30), `DueOn` date, `Note` varchar(500)?, `ClosedAt` timestamptz?, `ClosedAs` varchar(20)?, `HouseholdId` uuid, `VehicleId` uuid, `Source` varchar(20), `RecordedAt` timestamptz, `RecordedByPersonId` uuid |
| `vehicles.service_record` | RLS | `Id` uuid, `Category` varchar(30), `Description` varchar(500), `DescriptionKey` varchar(500), `PerformedOn` date, `Odometer` integer?, `Cost` numeric(12,2)?, `Currency` varchar(3)?, `Vendor` varchar(200)?, `NextDueOn` date?, `NextDueOdometer` integer?, `NextDueBasis` varchar(20)?, `VoidedAt` timestamptz?, `VoidReason` varchar(500)?, `HouseholdId` uuid, `VehicleId` uuid, `Source` varchar(20), `RecordedAt` timestamptz, `RecordedByPersonId` uuid |
| `vehicles.vehicle` | RLS | `Id` uuid, `HouseholdId` uuid, `OwnerPersonId` uuid, `Name` varchar(100), `NameKey` varchar(100), `Make` varchar(100)?, `Model` varchar(100)?, `ModelYear` integer?, `DistanceUnit` varchar(2), `ProtectedVin` bytea?, `CreatedAt` timestamptz |
| `vehicles.vehicle_driver` | RLS | `VehicleId` uuid, `PersonId` uuid, `HouseholdId` uuid |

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

| Table | Rules | Columns (`?` marks a nullable one) |
|---|---|---|
| `wellness.usage_app` | RLS | `DeviceId` uuid, `Date` date, `Package` varchar(255), `HouseholdId` uuid, `SubjectId` uuid, `Seconds` integer, `Label` varchar(100)?, `Category` varchar(20)? |
| `wellness.usage_day` | RLS | `DeviceId` uuid, `Date` date, `HouseholdId` uuid, `SubjectId` uuid, `StartsAt` timestamptz, `EndsAt` timestamptz, `TimeZone` varchar(64), `Complete` boolean, `TotalSeconds` integer, `CollectedAt` timestamptz |
| `wellness.usage_device` | RLS | `Id` uuid, `HouseholdId` uuid, `SubjectId` uuid, `Label` varchar(48)?, `Access` varchar(10), `TimeZone` varchar(64), `LastCollectedAt` timestamptz, `LastSyncedAt` timestamptz, `RemovedAt` timestamptz? |
