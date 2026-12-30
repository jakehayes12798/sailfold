# Data ownership and sharing

- **Status:** Implemented
- **Purpose / scope:** record access, GuardianAI read tool selection and approval for eligible chat changes. [Household Lenses](../adr/0021-household-lenses.md) describes vehicles, app usage and other areas. Smart home control has its own [decision](../adr/0023-smart-home-control-is-opt-in-per-device.md).
- **Source of truth:** [per-person access](../adr/0006-access-is-per-person.md), [health disconnection](../../Sailfold.Lens.Health/Services/HealthConnectionDisconnectService.cs), [shared rules](../../Sailfold.Data/HouseholdAccess.cs), [Health](../../Sailfold.Lens.Health/Services/AccessService.cs), [Finance](../../Sailfold.Lens.Finance/Services/AccessService.cs), [call recordings](../../Sailfold.Data/CallRecordingService.cs), [commitments](../../Sailfold.Lens.Coordination/CommitmentService.cs), [mailboxes](../../Sailfold.Lens.Mail/MailboxService.cs), [smart home reads](../../Sailfold.Lens.SmartHome/Services/SmartHomeQueries.cs), [pet care links](../../Sailfold.Gateway/PetCareShareEndpoint.cs), [admin explorer](../web-app.md), [chat selector](../../Sailfold.Gateway/ChatToolSelector.cs), [chat runner](../../Sailfold.Gateway/LocalChat.cs)

```mermaid
flowchart TD
  subgraph signin["Sign-in: may this account use the server, and which tools?"]
    Token["Signed-in account: issuer and subject"] --> Allow{"On the member list?"}
    Allow -->|"no"| Refused["Refused"]
    Allow -->|"yes: read or write"| Tools["Allowed tools"]
  end

  Tools --> Link["Person linked to the account"]
  Tools --> Select["GuardianAI selects eligible reads using the question, session and Lens restrictions"]
  Select --> Model["Local model receives read schemas and, for write-enabled app sessions, an eligible change suggestion schema"]
  Model -->|Requests an offered read| Call["Gateway invokes the tool as the member"]
  Call --> Link
  Call --> Pets

  subgraph private["One person's records: health, finance, call recordings"]
    Self["The person"]
    Guardian["Active guardian"]
    Grantee["Holder of an active grant for that area. Sensitive health records and credit report data need a grant that includes them"]
    Records[("That person's records")]
    Disconnect["Disconnect a health system connection"]
    Self --> Disconnect
    Guardian --> Disconnect
    Self --> Records
    Guardian --> Records
    Grantee -->|"read"| Records
  end

  subgraph chosen["Owner chooses the audience"]
    Commitment["Commitment: private, selected people or household, sharing is read only"]
    Mailbox["Mailbox: personal, or shared with every adult"]
  end

  subgraph smart["Smart home entity"]
    Audience["Audience: whole household, or one person and their guardians"]
    Now["Current readings: audience now"]
    History["History: audience when captured"]
    Audience --> Now
    Audience --> History
  end

  subgraph shared["Household-wide"]
    Pets[("Pet records")]
  end

  Link --> Self
  Link --> Guardian
  Link --> Grantee
  Link --> Commitment
  Link --> Mailbox
  Link --> Audience
  Tools --> Pets
  ShareLink["Holder of a pet care share link"] -->|"care summaries of selected pets, until expiry or revocation"| Pets
  Admin["Named administrator, only if the database explorer is set up"] -.->|"read only, every member's records, logged"| Records
```

Being on the member list decides which tools an account may call. It does not change who owns a record or who may see it, and living in the same household grants no access to another person's health or finance records. The subject or their guardian creates a grant, and only they can disconnect a health system connection: a share never allows it. Refusals and reads of another person's records are written to the access log.

Chat excludes host and operator tools and direct writes. A selected read can still require a per-record permission or make a provider request as documented in the [tool inventory](../mcp-tools.md#guardianai-chat-eligibility).

The [chat runner](../../Sailfold.Gateway/LocalChat.cs) can ask the [confirmation service](../../Sailfold.Gateway/ConfirmedActionTools.cs) to hold a reminder pause, an owned goal or commitment change, or a shared watch list addition. The review and decision use the same write-enabled app session.

```mermaid
sequenceDiagram
  actor Member
  participant App
  participant GW as Gateway
  participant Model as Local model
  participant Actions as Confirmation service
  participant DB as Sailfold database
  Member->>App: Ask to make an eligible change
  App->>GW: Send question as signed-in member
  GW->>Model: Offer the eligible change suggestion
  Model-->>GW: Suggest an action and its details
  GW->>Actions: Validate and prepare the action
  Actions->>DB: Store proposal with reviewed state
  Actions-->>App: Exact effect and pending proposal via Gateway
  App-->>Member: Show effect and approval buttons
  Member->>App: Approve or decline
  App->>Actions: Submit decision under current session via Gateway
  alt Accept and reviewed state still matches
    Actions->>DB: Save change and receipt together
  else Declined, expired, or record changed
    Actions->>DB: Save outcome
  end
  Actions-->>App: Recorded outcome
```
