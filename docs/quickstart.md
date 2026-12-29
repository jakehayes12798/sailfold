# Host quickstart (Windows)

Takes a new household's Windows PC from a fresh checkout to a running, authenticated Sailfold Gateway. Use accounts and a Tailscale tailnet controlled by that household, and copy nothing from another installation. For Ubuntu, use the [Linux quickstart](quickstart-linux.md).

The interactive wizard does most of this from an elevated PowerShell window under the host owner's Windows account:

```powershell
.\scripts\setup-sailfold.ps1
```

Use the manual steps below when the wizard points at a missing prerequisite or you need to repair an installation.

## 1. Prepare the PC

You need administrator access, full-disk encryption, and space for PostgreSQL, documents and backups. Install:

| Tool | Check in a new PowerShell window |
| --- | --- |
| Git for Windows | `git --version` |
| .NET SDK named in `global.json` (11) | `dotnet --version` |
| Node.js 26.15.1 or later, to build the [web app](web-app.md) | `node --version` |
| PostgreSQL 18 | `Get-Service postgresql*` shows a running service |
| Bitwarden Secrets Manager CLI (`bws`), on the machine PATH | `bws --version` |
| Tailscale for Windows | `tailscale version` |

Keep the `postgres` superuser password from the PostgreSQL installer in your password manager.

Then clone and build. The build should end with `0 Error(s)`.

```powershell
git clone <repository-url> sailfold
Set-Location sailfold
dotnet build Sailfold.slnx
```

Choose folders for the Gateway and keep them on every later update. Pass them to `install-gateway-service.ps1` and `republish-all.ps1` as `-InstallDir`, `-ConfigDir`, `-LogDir` and `-DocumentRoot`. Attached photos and videos use `-AttachmentRoot`, which defaults to a folder on drive `D:`, so pass another path on a PC without one. The script help lists every default.

## 2. Create the Bitwarden project

In a Bitwarden organization with Secrets Manager, create a project, a machine account for this host with **Can read** on it, and an access token. Keep the token in your password manager.

Set `BWS_ACCESS_TOKEN` in the Windows user environment variables of the account that runs the scripts. Do not paste it into a script, `.env` file, issue or chat. Reopen PowerShell and check, without printing it:

```powershell
if ($env:BWS_ACCESS_TOKEN) { 'Bitwarden token is available' } else { 'Token missing' }
```

## 3. Create the database

```powershell
.\scripts\setup-pets-database.ps1 -HouseholdName "Example Household"
```

The script creates the `sailfold` database and app role, asks you to paste a connection string into a new Bitwarden secret named `Sailfold:Database:ConnectionString`, asks for that secret's ID, and saves the ID in the user variable `Sailfold__Database__ConnectionStringSecretId`. Restart PowerShell, then apply every schema:

```powershell
dotnet run --project Sailfold.Gateway -- --migrate
```

Expect each schema to say `migrated`, then `Database is up to date.` Never open the database port to the internet.

## 4. Choose the public name

Sign in to the household's Tailscale tailnet on the host and name the device something that does not identify a person or address. The name appears in public certificate logs. Your public URL has the form `https://host.example.ts.net`; it is `PUBLIC_URL` below. Do not turn on Funnel yet.

## 5. Create the Auth0 tenant and API

1. Create an [Auth0](https://auth0.com/) tenant for this household. Under **Settings → Advanced**, turn on **Resource Parameter Compatibility Profile** and **Include Issuer in Authorization Responses**.
2. Under **Applications → APIs**, create an API whose identifier is exactly `<PUBLIC_URL>/mcp`, with RS256 access tokens. Authorize the intended applications and allow offline access.
3. Create the first owner and copy their Auth0 user ID. The login you configure is `<issuer>|<user ID>`, where the issuer is `https://<tenant>.auth0.com/` including the slash.
4. Optionally add a post-login Action that denies anyone outside a private allow-list.

Dashboard labels change; check Auth0's current documentation if a screen differs.

## 6. Configure and install the Gateway

```powershell
dotnet user-secrets set "Gateway:Authority" "https://<tenant>.auth0.com/" --project Sailfold.Gateway
dotnet user-secrets set "Gateway:Audience" "https://host.example.ts.net/mcp" --project Sailfold.Gateway
dotnet user-secrets set "Gateway:PublicUrl" "https://host.example.ts.net" --project Sailfold.Gateway
dotnet user-secrets set "Gateway:Users:0:Subject" "https://<tenant>.auth0.com/|<user-id>" --project Sailfold.Gateway
dotnet user-secrets set "Gateway:Users:0:Name" "Host owner" --project Sailfold.Gateway
dotnet user-secrets set "Gateway:Users:0:Access" "write" --project Sailfold.Gateway
```

Never set `Gateway:DevSigningKey` on a real host, and keep the Gateway listening on loopback.

If you will use document encryption, Plaid or a health system, first create the Gateway's own machine account and project as in [Gateway secrets access](configuration.md#gateway-secrets-access). Then, in an elevated PowerShell signed in as the same Windows user:

```powershell
$gatewayToken = Read-Host 'Gateway machine-account token' -AsSecureString   # skip if none is needed
.\scripts\install-gateway-service.ps1 -DryRun -GatewayBwsAccessToken $gatewayToken
.\scripts\install-gateway-service.ps1 -GatewayBwsAccessToken $gatewayToken
```

The installer publishes the Gateway, creates the limited `sailfold_gateway` database role, writes a protected `gateway.settings.json` and starts the `SailfoldGateway` service. It should report that `/healthz` answers 200. If not, read `sailfold-gateway.log` in the `gateway` subfolder of the log folder. Redact logs before sharing them.

## 7. Turn on Funnel and verify

```powershell
tailscale funnel --bg 5180
tailscale funnel status
```

The HTTPS URL must match `Gateway:PublicUrl`. From a device outside the tailnet:

```powershell
Invoke-WebRequest https://host.example.ts.net/healthz -UseBasicParsing   # 200, {"status":"ok"}
Invoke-WebRequest https://host.example.ts.net/mcp -Method Post -ContentType application/json -Body '{}' -UseBasicParsing   # 401
```

If `/mcp` answers anything but 401 without a token, run `tailscale funnel --bg 5180 off` and investigate. No router port forwarding is needed.

## Keep the host available

After installing the Gateway, check the host, then apply what failed from an elevated PowerShell signed in as the Windows user who set up Tailscale:

```powershell
.\scripts\set-host-always-on.ps1            # check only, changes nothing
.\scripts\set-host-always-on.ps1 -Apply     # elevated
```

It turns off sleep and hibernation on AC power, sets PostgreSQL and Tailscale to start automatically and restart after a failure, turns on Tailscale's [Run unattended](https://tailscale.com/kb/1088/run-unattended) so it connects before anyone signs in, and sets Windows Update active hours to 06:00 to 00:00, so automatic restarts happen overnight. Other hours: `-ActiveHoursStart` and `-ActiveHoursEnd` (at most 18 hours). It only reports the Gateway service, which the installer sets up. `Get-Help .\scripts\set-host-always-on.ps1` describes each item.

- The power settings apply to the active power plan, so run the check again after changing plans. A laptop's lid and power button actions are not covered.
- Windows can still restart during active hours once an update's deadline has passed, and the 03:00 backup falls in the overnight restart window.
- Tailscale node keys expire. Consider disabling key expiry for the host in the Tailscale admin console.
- Restart once during setup and check the public `/healthz` from another device before signing in to the host.

## Set up Lenses

Connect an AI assistant after the host passes. To have Claude guide you, ask it to read this section. Choose only the Lenses you want, and ask before creating records, linking providers or banks, or changing who can see data. Sign in to Auth0 and providers yourself; never paste passwords, tokens or statements into a conversation.

For remote tools, add a connector for `<PUBLIC_URL>/mcp` and sign in with the linked account (see [connector registration](configuration.md#close-open-connector-registration)). For tools that run only on the host, build and register the local server once:

```powershell
.\scripts\publish-pets-lens.ps1
claude mcp add sailfold-pets -- dotnet "<PetsLensDir>/Sailfold.Lens.Pets.dll"
.\scripts\publish-health-lens.ps1
claude mcp add sailfold-health -- dotnet "<HealthLensDir>/Sailfold.Lens.Health.dll"
```

| Lens | First check | Next step |
| --- | --- | --- |
| Pets | `list_pets` (empty is expected) | `add_pet` |
| Health | `list_health_people` shows the signed-in person | [Health records](health-import.md) |
| Finance | `list_finance_accounts` | [Banks and credit reports](configuration.md#banks-investments-and-credit-reports) |
| Bills | `list_bill_history` | [Bills](configuration.md#bills) |

## Before adding real records

Run `scripts/setup-backup-role.ps1`, set up the [encrypted off-host backup](operations.md#backups), and pass a restore test. Keep Windows, PostgreSQL, .NET and Tailscale updated. Only the authenticated Gateway should be reachable through Funnel.
