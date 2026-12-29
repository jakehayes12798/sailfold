# Security policy

Sailfold handles private household data on a machine the household runs. Security reports are welcome.

## Reporting a vulnerability

Report privately, not in a public issue or pull request: open the repository's Security tab and choose Report a vulnerability. Say what you found, how to reproduce it with synthetic data, and what an attacker could reach. Do not include real personal, health or financial data.

This is a one-person project, so replies are best effort and no response time is guaranteed. Only the latest `main` is supported.

## Scope

In scope:

- The Gateway: sign-in, token validation, sessions, provider callbacks and webhooks.
- Authorization between household members, including guardianship, grants and sensitive records.
- Handling of secrets, and logs that might contain them.
- The scripts in `scripts/` that install, back up or restore the system.

Out of scope:

- Findings that need prior access to the host or the household's signed-in operating system account.
- Denial of service against a single home host.
- Flaws in third-party services themselves; report those to the vendor.

## Protections

| Surface | Protections |
|---|---|
| Public entry point | Data requests need a signed-in person on the household's allow-list, with token issuer, audience and expiry checked; the exception is a pet care summary shared by link, which needs only that link's credential. The unauthenticated routes (such as sign-in and provider callbacks, webhooks and a health check) are limited to what each needs; callbacks take one-use, short-lived values; sign-in and upload links are finished only in the requester's web session; Plaid webhooks require a valid signature, and [events from the household's apps](docs/webhooks.md) need either the secret issued for them, sent as a header, or a signature. Rate limits apply. The Gateway listens only on loopback and is published through a tunnel. |
| Access between people | Per-person records, guardianship and explicit grants, enforced on the host. Tools are allow-listed by access level, and tools that read local files or widen access are restricted. Each household has its own database. |
| Secrets | Provider secrets and tokens are kept in a secrets manager, and settings refer to them by identifier. Some host files hold live secrets: `gateway.settings.json` holds the database role password and, when an integration needs it, a Secrets Manager token (readable by SYSTEM, administrators and the service account on Windows, and by root and the service user on Linux). The token belongs to the Gateway's own narrower machine account unless the operator overrides it with `-UseHostBwsToken`. The host's broader token is in `/etc/sailfold/backup.env` on Linux (root only) and, on Windows, in the operator's user environment or a DPAPI-protected file. The rclone configuration holds the backup remote's credentials. Treat copies of these files, including in support bundles and machine images, as secrets. |
| Database | The service uses a least-privilege role separate from the administrator's. Schema changes are versioned migrations. |
| Documents | Encrypted by the application with AES-256-GCM once a [document key is configured](docs/document-encryption.md). Call recordings are refused without it. |
| Imports | Files come from a staging folder or an authenticated upload, names are checked against path tricks, and each import records its source. |
| Logs | Tool calls are audited by caller and outcome, without the request or result. Sign-in secrets are filtered out. |
| Backups | Sent off the host only through an rclone `crypt` remote that the operator configures; other remote types are refused. |
| Supply chain | GitHub Actions and service images are pinned by commit SHA or digest. NuGet, npm, pnpm and CI Python packages are locked with content hashes. The release build runs with a read-only token. Dependency updates are automated. |

Known limits: these protections have been reviewed statically, not by an independent assessment or penetration test. A hosted AI assistant receives whatever the tools it calls return.

The repository is public. Never commit secrets, connection strings, real records or logs from a live system. See [CONTRIBUTING.md](CONTRIBUTING.md).
