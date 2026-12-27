# Secrets live in Bitwarden Secrets Manager and only the host reads them

- Status: Accepted

## Context

GuardianEye needs provider credentials, OAuth client secrets, per-connection tokens and a document encryption key. The gateway is the only part reachable from the internet, so it should not be able to read more than it uses. An unlocked password-manager session is lost at reboot and cannot run unattended.

## Decision

- Secrets are kept in Bitwarden Secrets Manager and read with machine-account tokens held on the host. They are never put in the repository, in a client or in a message or log.
- The host uses two machine accounts. The host account reaches the host project and the gateway project. The gateway account reaches only the gateway project, which holds what the gateway reads or creates.
- The gateway's settings carry only its own token. The installer never falls back to the host token unless the operator passes an explicit, warned override.
- Access is checked, not assumed: `scripts/verify-gateway-secrets-access.ps1` confirms what the gateway token can and cannot read.
- Settings and settings files refer to stored secrets by their ID where possible. See [configuration](../configuration.md).

## Consequences

- A compromised gateway reaches only the gateway project, and either token can be rotated on its own.
- The document encryption key is in the gateway project. Losing it loses the encrypted documents, so keep a recovery copy away from the host.
- Bitwarden is an outside dependency for starting and linking services.
