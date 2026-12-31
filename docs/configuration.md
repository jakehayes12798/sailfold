# Configuration

Secrets, sign-in and integrations. Settings live in .NET User Secrets on the host (`dotnet user-secrets set "<key>" "<value>" --project Sailfold.Gateway`); the installer copies what the service needs into a protected `gateway.settings.json`. After changing them run `.\scripts\install-gateway-service.ps1 -SkipPublish`, or `republish-all.ps1` when a new migration is involved. Never commit tenant names, private URLs, IDs or secrets.

## Gateway settings

| Key | Meaning |
|---|---|
| `Gateway:Authority` | OIDC issuer URL |
| `Gateway:Audience` | API identifier tokens must carry, normally `<PublicUrl>/mcp` |
| `Gateway:PublicUrl` | Public HTTPS address ([changing it](operations.md#change-the-gateways-address)) |
| `Gateway:Users:N:Subject` / `Name` / `Access` | Allow-list entry: `issuer\|sub`, and `read` or `write` |
| `Gateway:EnforceConnectorScopes` | Hold AI connectors to token scopes. Default `false` |
| `Gateway:MobileClientIds`, `Gateway:MobileSessionClaim` | [Mobile app](mobile-setup.md) |
| `Gateway:Web:*` | [Web app](web-app.md) |
| `Gateway:Admin:*` | [Admin database explorer](web-app.md#admin-database-explorer) |
| `Gateway:DevSigningKey` | Development only; refused elsewhere |

The household's day, which decides what is due, overdue, expired or in effect "today", is the date in the host computer's time zone. Set that time zone to where the household lives; a Linux host left on UTC changes days at UTC midnight. Goals keep the time zone set on each goal.

Provider return addresses (`Sailfold:Plaid:PublicUrl`, `Sailfold:HealthSystems:RedirectUri` and `Sailfold:Google:RedirectUri`) must use the same host as `Gateway:PublicUrl`. Bank, patient portal, mailbox and credit report links are finished in the requester's web session ([web app](web-app.md)), and a browser sends its cookies only to the host that set them. The Gateway logs a warning at startup for a setting on another host. Without web sign-in, the tools that make these links are refused.

## Secrets

| Secret | Where it lives | If lost |
|---|---|---|
| Database connection string | Secrets Manager `Sailfold:Database:ConnectionString`; the secret's ID (not a secret) is in the user variable `Sailfold__Database__ConnectionStringSecretId` | Reset the role in PostgreSQL and update the secret |
| Gateway's own Secrets Manager token | Password manager and the protected settings file | Create a new token, reinstall, revoke the old one |
| `postgres` password | Your password manager only | Reset through PostgreSQL |
| rclone remotes | `%APPDATA%\rclone\rclone.conf` | Recreate with the saved crypt password and salt |
| Document encryption key | Secrets Manager | Without it, encrypted files cannot be read. Do not replace it |
| Provider client secrets and tokens | Secrets Manager, one per system or connection; the database holds only IDs | Regenerate at the provider, or reconnect |

Every Lens and the Gateway resolve the database the same way. An explicit connection string wins over the ID, which is how the installed service uses its own limited role.

Name secrets as labels for people (`<Service>:<Environment>:<Field>`, or `<Service>:<Instance>:<Environment>:<Field>`); configuration refers to them by ID. When a script searches by name, it expects the setting key without `Sailfold:` and the trailing `Id`.

## Services menu checks

The web app's Services menu can mark a service "Not responding". It needs a reverse proxy in front of the Gateway that serves two things on the web app's own address:

- `/_ge/services.json`: a list of apps, each with a `health` name and either the `path` it is served under or the `port` it has to itself.
- `/_ge/health/<name>`: a route that asks the app's own health address and passes on only up (204) or down (503), without the visitor's cookies or sign-in.

A service is checked when its address matches a listed `path` (on the web app's address) or `port` (on the same host name). Without these, nothing is checked.

## Gateway secrets access

The Gateway is the only internet-facing part, so it gets its own machine account limited to its own project. Review this against your own Secrets Manager setup.

| | Host account | Gateway account |
|---|---|---|
| Used by | Installer, migrations, local Lenses, sync scripts | The service only |
| Reaches | The host project (read) and the Gateway project (read and write) | The Gateway project (read and write) only |

The Gateway project holds what the service reads or creates: the document key, Plaid, health system and Google client secrets, per-connection tokens, the Home Assistant token and the push key. The database connection secret and bill provider logins stay in the host project. Set each `*:TokenProjectId` setting to the Gateway project's ID.

1. Create the Gateway project and a machine account with **Can read, write** on it only. Save its token in your password manager.
2. Give the host account **Can read, write** on that project too.
3. Move the secrets above into it (moving keeps their IDs).
4. Install with the Gateway token. The installer refuses to run without it, or with a token equal to the host's:

   ```powershell
   $gatewayToken = Read-Host 'Gateway machine-account token' -AsSecureString
   .\scripts\install-gateway-service.ps1 -SkipPublish -GatewayBwsAccessToken $gatewayToken
   .\scripts\verify-gateway-secrets-access.ps1 -IncludeConnectionSecrets -CheckWrite -OutsideProjectId '<host project id>'
   ```

`SAILFOLD_GATEWAY_BWS_ACCESS_TOKEN` works instead of the parameter. `-UseHostBwsToken` copies the broad host token instead, warns every run and is not recommended.

To rotate the Gateway token, create a new one, reinstall, verify, then revoke the old one. If the Gateway may be compromised, revoke its token first, then regenerate every client secret it could read and have people reconnect banks and health records. If the host may be compromised, treat both projects as exposed.

To keep the host token out of the user environment, `. .\scripts\host-bws-token.ps1` provides `Save-HostBwsToken`, which stores it with Windows DPAPI for the installer scripts. Local Lenses and sync scripts still need the environment variable.

## Sign-in and people

Two lists must allow a person: the Auth0 Action (who can sign in) and `Gateway:Users` (whom the Gateway accepts).

### Add a household member

1. The member signs in once. This is expected to be refused; it creates their Auth0 user.
2. In an elevated PowerShell as the installing user, set `AUTH0_MANAGEMENT_TOKEN` to a short-lived Management API token with `read:actions`, `update:actions` and `deploy:actions`, and keep `BWS_ACCESS_TOKEN` available.
3. Run:

   ```powershell
   .\scripts\add-household-member.ps1 -Name "<display name>" -Subject "https://<tenant>.auth0.com/|<connection>|<user-id>" -Access read
   ```

   It creates the person and login link, updates `Gateway:Users` and the Action's `ALLOWED_USERS`, and reinstalls the service. `-DryRun` previews. Re-running with the same name and login is safe. A name already in the household is refused, because a login reaches the records of the person it is linked to; add `-LinkExistingPerson` only when the login really is theirs.
4. Have them sign in and confirm they see only what they should. Sharing a household grants no access to another adult's records.

### Remove a household member

1. Delete their ID from the Action's `ALLOWED_USERS` secret and deploy the Action.
2. Remove their slot from User Secrets (`N` is the slot number), then reinstall. If their login is also listed in `Gateway:Admin:Users` or `Gateway:HostWatch:Administrators`, remove it there first: the Gateway does not start while either lists a login that has no `Gateway:Users` slot.

   ```powershell
   foreach ($field in 'Subject', 'Name', 'Access') { dotnet user-secrets remove "Gateway:Users:N:$field" --project Sailfold.Gateway }
   .\scripts\install-gateway-service.ps1 -SkipPublish
   ```

3. Remove their login links and revoke shares:

   ```powershell
   dotnet run --project Sailfold.Lens.Health -- --remove-member "<display name>"
   ```

   This removes their login links and revokes every active access grant (health, recordings, finance and any other domain) and goal share, both those given to them and those covering their records. Their records stay. It does not end guardianships. It does not revoke pet care links, which only the first owner can create; revoke those from the owner's account.

### Who can see what

- A person sees their own records, their children's as guardian, and what others have shared with them.
- A child never sees a parent's records unless shared.
- Sensitive records are left out of a share unless it says otherwise.
- Reading someone else's records is logged; see `get_health_access_log`.
- Sharing health records is host-only (`share_health_data`), so a remote assistant cannot widen access. Review and revoke with `list_health_shares` and `revoke_health_share`.

Manage people on the host with `dotnet run --project Sailfold.Lens.Health -- --add-person "Child"`, `--add-guardian "Parent" --child "Child"` and `--rename-person "Old" --to "New"`.

### Require OAuth scopes from connectors

Sailfold's own apps always need `guardianeye:read` to reach anything and `guardianeye:write` to write. AI connectors are held to the same only when `Gateway:EnforceConnectorScopes` is `true`. A scope never raises access above the allow-list.

Turning it on refuses every tool to a connector whose token lacks `guardianeye:read`, and leaves one that lacks `guardianeye:write` able only to read. Grant the permissions first.

1. Add both permissions to the Auth0 API and allow them for each connector application. A token carries only the permissions the application requests and is allowed.
2. Reconnect each connector, make one request and check the log line `Connector ... guardianeye:read=True guardianeye:write=...`. The Gateway writes it once per member and connector until it restarts. A connector with no line since the last restart has not been checked.
3. Turn enforcement on and reinstall:

   ```powershell
   dotnet user-secrets set "Gateway:EnforceConnectorScopes" "true" --project Sailfold.Gateway
   ```

   ```powershell
   .\scripts\install-gateway-service.ps1 -SkipPublish
   ```

   Run the second from an elevated prompt. `-SkipPublish` keeps the published Gateway, so use it only when the scripts match that version. Otherwise use `republish-all.ps1`, which applies pending migrations.
4. Check that each connector still works and that a read-only connector is refused a write. To undo, set the value to `false` and reinstall.

### Close open connector registration

With Dynamic Client Registration (DCR) on, anyone can register an application on the tenant. Import each connector's published client metadata (CIMD) instead, then turn DCR off. Auth0 menu names change, so check its documentation.

1. List the connectors in use (the Gateway log names each client). `scripts\auth0-claude-clients.ps1` lists Claude registrations; `Get-Help` describes its credentials.
2. Under **Settings → Advanced**, enable **Client ID Metadata Document Registration** only. Do not enable Dynamic CIMD Registration.
3. Under **Applications → Create Application → Import from URL**, import the client's metadata URL, after checking the domain is the vendor's own, and grant it API access. For claude.ai and the Claude apps the URL is `https://claude.ai/oauth/mcp-oauth-client-metadata` (checked 2026-12-27).
4. Remove and re-add each connector, choosing its published identity rather than automatic registration, and confirm it works.
5. Turn DCR off, then delete old registrations (`-Prune`), and confirm refusal with `-CheckRegistrationRefused`. If a connector you need stops working, turn DCR back on while you fix it.

Claude normally uses its published identity only when the tenant's metadata at `https://<tenant>/.well-known/openid-configuration` has `client_id_metadata_document_supported` set to `true` and lists `"none"` in `token_endpoint_auth_methods_supported`; otherwise it falls back to DCR ([Claude connector authentication](https://claude.com/docs/connectors/building/authentication)). Confirm both before turning DCR off; `scripts\auth0-claude-clients.ps1 -Domain <tenant>` reports them.

If the metadata also lists `private_key_jwt`, Claude can instead present a second identity, `https://claude.ai/oauth/mcp-oauth-client-metadata/confidential_client`. If a sign-in fails after DCR is off and the identity provider's log shows that client id, import that URL too and grant it the same access.

#### Add a connector after DCR is off

A client can no longer register itself, so create its application first:

1. If the client publishes a metadata document, import it as in step 3 above. Otherwise create an application with the client's exact callback URL.
2. Allow that application the Auth0 API's `guardianeye:read` permission, and `guardianeye:write` only if it should change data.
3. Add the connector and choose its published identity (in Claude, `Use Claude's published identity`) or [your own OAuth client](https://claude.com/docs/connectors/custom/add-unlisted). Sign-in settings cannot be changed afterward; to change them, remove the connector and add it again.
4. Make one request and check its `Connector ...` log line.

If the connector is refused after sign-in, check these:

- The permissions are granted on that application itself (user-delegated access), matching the client id in the identity provider's sign-in log. A sign-in can request both scopes and still get a token with neither.
- **Allow Offline Access** is on in the API's settings, so the client can get a refresh token and stay signed in.
- A reverse proxy in front of the Gateway sends `X-Forwarded-Proto: https`. Without it the sign-in challenge points to an `http://` address.

## Opt in to a health system

Get the patient-facing SMART on FHIR R4 endpoint and register an OAuth client with the callback `https://host.example.ts.net/health-systems/callback`. A portal login alone does not grant API access. Choose a lowercase slug per tenant:

```powershell
$system = 'Sailfold:HealthSystems:Systems:example-clinic'
dotnet user-secrets set 'Sailfold:HealthSystems:RedirectUri' 'https://host.example.ts.net/health-systems/callback' --project Sailfold.Gateway
dotnet user-secrets set 'Sailfold:HealthSystems:TokenProjectId' '<project id>' --project Sailfold.Gateway
dotnet user-secrets set "$($system):Name" 'Example Clinic' --project Sailfold.Gateway
dotnet user-secrets set "$($system):FhirBase" 'https://fhir.example.invalid/r4' --project Sailfold.Gateway
dotnet user-secrets set "$($system):ClientId" '<client id>' --project Sailfold.Gateway
```

The host's `--health-connect` and `--health-sync` commands read `Sailfold:HealthSystems:ClientId` and, for a confidential client, `Sailfold:HealthSystems:ClientSecretId` (the secret's ID) from the Health Lens project's User Secrets, not from a system's entry. A sandbox dry run reads `NonProdClientId` and `SandboxClientSecretId` instead ([health import](health-import.md#host-commands)).

Set `PublicClient` to `true` for a public PKCE client. For a confidential client set `ClientSecretId` to the secret's ID. Set `TrustedAuthorizationHost` when verified SMART metadata uses a different authorization host. Only systems the operator defines appear to assistants; with none, chat-based connections are off. Connecting is described in [health import](health-import.md#connect-a-health-system).

## Connect Google mailboxes

Read-only Gmail access through Google's Gmail MCP server. Do not enroll in a paid tier.

1. In a Google Cloud project, enable the Gmail API and Gmail MCP API.
2. Under **Google Auth platform**, add scope `https://www.googleapis.com/auth/gmail.readonly`. An unverified app shows a warning and is limited to 100 users; verification of restricted scopes can cost money. The privacy page is at `https://<host>/privacy`.
3. Create a **Web application** OAuth client with redirect URI `https://<host>/google/callback` and select **Use this client for an AI-powered agent**.
4. Store the client ID and secret in the Gateway project, and set `Sailfold:Google:ClientIdSecretId`, `ClientSecretId`, `RedirectUri` and `TokenProjectId`.
5. Run `republish-all.ps1`, then ask your assistant to connect a mailbox under a short name, not the address.

A personal mailbox is visible only to whoever connected it; a shared one to every adult. Disconnecting revokes the Google sign-in.

## Banks, investments and credit reports

Plaid: set `Sailfold:Plaid:ClientId` directly, `ClientSecretSecretId` to the secret's ID and `TokenProjectId` to the Gateway project. `Environment` is `Production` by default; `Sandbox` is for test data and needs its own client ID and secret, and banks linked there must be relinked in Production. `PublicUrl` defaults to `Gateway:PublicUrl`. Check your Plaid plan's cost first.

Ask your assistant to link a bank: it returns a one-use link to the Gateway's page. Only the person or a guardian can link, and they finish it in a browser [signed in to the web app](web-app.md) as themself (the same applies to health, mailbox and credit report links). Transactions arrive by signed webhook, with a background sync as a safety net; `sync_finance_item` pulls on demand and `list_plaid_connections` shows errors and `needs-reconnect`.

A new bank link asks for 730 days of transaction history. Some banks return less, and a link made earlier keeps the length it was made with.

Investments are off by default (`Sailfold:Plaid:InvestmentsEnabled`). Confirm the plan includes them at no cost before enabling, because holdings can be billed per connection; disconnecting is what ends a connection's cost.

Credit reports need no provider account. Set `Gateway:PublicUrl`, then ask to import one: you get a link, opened while signed in to the web app, to upload a text-based bureau PDF (up to 25 MB and 100 pages), review the redacted text and confirm. The PDF is processed in memory and not stored. Get reports yourself from [AnnualCreditReport.com](https://www.annualcreditreport.com/); Sailfold never asks for bureau credentials.

## Bills

Run `dotnet run --project Sailfold.Lens.Bills -- --migrate` once. `get_all_bills` runs only on the host, with provider logins the Gateway never holds. The Gateway serves stored history (`list_bill_history`) to adults only, so remote values are as old as the last host refresh.

Each provider login is a Bitwarden secret whose ID goes in the Bills project's User Secrets (`scripts/setup-bitwarden-secrets-manager.sh` can set them):

| Setting | Meaning |
|---|---|
| `Sailfold:Lens:Bills:SecretIds:<Source>.<Field>` | Secret ID; the shipped sources use `FirstEnergy.Username`, `FirstEnergy.Password`, `FamilyMobile.PhoneNumber` and `FamilyMobile.Password` |
| `Sailfold:Lens:Bills:Headless` | Whether the browser is hidden; default `true` |
| `Sailfold:Lens:Bills:MaxConcurrency` | Sources fetched at once, 1 to 8; default 2 |

The process also needs `BWS_ACCESS_TOKEN` and the `bws` CLI.

## Weather

Forecasts and alerts use the US National Weather Service: free, no key, US only. Add places by name and coordinates, which are rounded to about 100 metres. `Sailfold:Weather:UserAgent` can replace the generic client name. It does not replace official emergency warnings.

## Local chat

The Ask page of the web app and of the mobile app answers free-text questions with a model on the Gateway's own computer. It reads records directly and stores no conversation. It can also propose four changes (pausing your reminder monitor, changing the state of your own goal, updating the status of your own commitment, and adding a title to the household watch list), and each is applied only after you approve it in the app.

1. Install [Ollama](https://ollama.com), keep it listening on this computer only, disable its hosted models (`OLLAMA_NO_CLOUD=1`), and download a model that supports tools (tested choice: `qwen3.5:4b`).
2. Set `Sailfold:LocalChat:Endpoint` to `http://127.0.0.1:11434` and `Sailfold:LocalChat:Model`, then reinstall.

Only loopback endpoints are accepted and hosted models are refused. Optional: `ContextLength` (12288 to 262144, default 16384), `TimeoutSeconds` (5 to 600, default 120), `Think` (default `true`). The model is offered at most 40 read tools the member may call, with the normal permission checks and audit. Some questions reach the service the data comes from, such as email search or weather.

## Hosted questions about a pet

The phone's selected-pet questions use the configured local chat model. If local chat is off, the operator can explicitly opt into a hosted provider by setting `Sailfold:HostedPetAsk:Enabled` to `true`, then setting `Endpoint` (HTTPS, ending `/chat/completions`), `Model` and `ApiKeySecretId` after reviewing the provider's terms. Existing provider settings alone leave hosted Ask off. Each member reviews the disclosure before sending. See [AI consumers and outbound data](ai-consumers.md).

## Pet care share

Set `Gateway:PetCareShareOwner` to the owner's login and reinstall. The owner can then create a read-only care link for chosen pets lasting 1 to 168 hours and revoke it early.
