# Authenticated request lifecycle

- **Status:** Implemented
- **Purpose / scope:** the phone's app usage upload, local chat requests, decisions on chat proposals and the MCP response cache policy. Browser sessions use cookies with a CSRF check, and MCP tools add a per-tool access check.
- **Source of truth:** [pipeline order](../../Sailfold.Gateway/WebHosting.cs), [endpoint mapping](../../Sailfold.Gateway/Program.cs), [versioned routes](../../Sailfold.Gateway/ApiRoutes.cs), [access claim](../../Sailfold.Gateway/GatewayOptions.cs), [session check](../../Sailfold.Gateway/MemberSession.cs), [phone and web session linking](../../Sailfold.Gateway/MemberSessionChecks.cs), [chat routes](../../Sailfold.Gateway/LocalChatEndpoint.cs), [local chat](../../Sailfold.Gateway/LocalChat.cs), [confirmed actions](../../Sailfold.Gateway/ConfirmedActionTools.cs), [upload checks](../../Sailfold.Gateway/PhoneUpload.cs), [importer](../../Sailfold.Lens.Wellness/Services/UsageImporter.cs), [HTTP API decision](../adr/0008-versioned-http-api.md)

```mermaid
sequenceDiagram
  autonumber
  participant Phone as Mobile app
  participant OIDC as OIDC provider
  participant GW as Gateway pipeline
  participant Upload as Upload endpoint
  participant Lens as Wellness importer
  participant DB as PostgreSQL

  Phone->>OIDC: Sign in
  OIDC-->>Phone: Access token
  Phone->>GW: POST /api/v1/wellness/usage/import with bearer token
  Note over GW: Answers 503 until the listening addresses are checked
  GW->>GW: Validate signature, issuer, audience and expiry
  GW->>GW: Add access level if issuer and subject are on the member list
  alt Rate limit exceeded
    GW-->>Phone: 429
  else No valid token
    GW-->>Phone: 401
  else Not on the member list, or member has read-only access
    GW-->>Phone: 403
  else Known member with write access
    GW->>DB: Check the phone session and its person link
    alt Session missing, revoked or unlinked
      GW-->>Phone: 401
    else Session current
      GW->>Upload: Request with member session
      Upload->>Upload: Require HTTPS, write access, JSON and a bounded body
      alt A check fails
        Upload-->>Phone: 400, 403, 413 or 415
      else Checks pass
        Upload->>Lens: Batch and the session's person
        Lens->>Lens: Validate every field
        alt Invalid batch
          Lens-->>Phone: 400
        else Valid batch
          Lens->>DB: Open a transaction and find the device
          alt Device belongs to another person
            Lens->>DB: Write a denied access log entry
            Lens-->>Phone: 403
          else Device was removed
            Lens-->>Phone: 400
          else Accepted
            Lens->>DB: Add or replace whole days, then commit
            Lens-->>Phone: 200 with day counts
          end
        end
      end
    end
  end
```

The person comes from the signed-in session, never from the request body. The unversioned path `/wellness/usage/import` runs the same handler for older app builds. Sending the same batch again adds nothing.

The Gateway sets `Cache-Control: no-store` on MCP responses before the transport starts writing. An MCP event stream can start before the requested tool runs.

## Phone chat

Phone chat uses the same phone-session verification and accepts read and write accounts. [The chat endpoint](../../Sailfold.Gateway/LocalChatEndpoint.cs) answers under the verified member's authority, using [the local model and tool dispatcher](../../Sailfold.Gateway/LocalChat.cs). A write-enabled phone can decide an eligible reminder pause, owned goal or commitment change, or household watch list addition through [the confirmation service](../../Sailfold.Gateway/ConfirmedActionTools.cs). Both status and answers use `Cache-Control: no-store`.

```mermaid
sequenceDiagram
  participant Phone as Mobile app
  participant GW as Gateway
  participant Lens as Authorized read tools
  participant Model as Loopback model server
  participant Actions as Confirmation service
  Phone->>GW: POST /api/v1/mobile/chat with bearer token and question
  GW->>GW: Require HTTPS and verify the current phone session
  alt Verified member and configured model
    GW->>Model: Check local model, then ask with permitted tools
    Model-->>GW: Answer or lookup requests
    opt Allowed lookups
      GW->>Lens: Run under the same member's access
      Lens-->>GW: Authorized records
      GW->>Model: Supply bounded lookup results
      Model-->>GW: Answer
    end
    alt Model suggests an eligible change
      GW->>Actions: Verify and prepare a pending change for this phone session
      GW-->>Phone: Exact effect and proposal fields
      Phone->>Actions: Send explicit approval or decline via Gateway
      Actions-->>Phone: Recorded outcome
    else Question was read only
      GW-->>Phone: Answer and sources
    end
  else Request refused or model unavailable
    GW-->>Phone: Status and actionable error
  end
```
