# Households host GuardianEye themselves

- Status: Accepted

## Context

A household wants its records on hardware it controls and reachable from members' phones and AI assistants away from home. A home computer is not a datacenter: power, updates, sleep, disks and networks fail.

## Decision

- Each household runs its own host: PostgreSQL, the document store, the gateway and the Lenses. Windows is the primary platform ([quickstart](../quickstart.md)). The [Linux path](../quickstart-linux.md) is not verified on a real host.
- Only the authenticated gateway is exposed, over HTTPS through Tailscale Funnel, with no router port forwarding. Funnel gives reachability, not authentication. Never expose PostgreSQL, the secrets store, document storage or other services through it.
- The host starts its services unattended and does not sleep.
- Backups include the database, documents and attachments, go off the host through an encrypted remote, and are tested by restoring. Backup keys must be recoverable without the failed host ([restore and migrate](../restore-and-migrate.md)).
- Moving to new hardware is a restore and redeploy, not a redesign.

A hosted sign-up service is a possible future and is not built. Any such design must keep the operator from reading household data, never includes the admin database explorer, and lets the household choose its own administrator.

## Consequences

- The host is a single point of failure. While it is off or offline, remote access is unavailable.
- The household or the person it trusts maintains the machine, updates and backups.
- Features must not depend on a service run by the GuardianEye project.
