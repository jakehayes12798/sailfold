# One gateway serves every client, with domain Lenses in its process

- Status: Accepted

## Context

GuardianEye covers several domains (health, pets, finance and others) and is used from a web app, a phone app and AI assistants. Registering a separate server per domain in every client does not scale, and each extra network service needs its own authentication, deployment and monitoring.

## Decision

- `Sailfold.Gateway`, an ASP.NET Core application, is the one front door. It validates sign-in, maps the caller to a household member, applies a per-tool allow-list that denies anything not listed, writes an audit line for each call and hosts the Lenses in-process.
- Each domain is a Lens: its own project, its own service registration and, where it stores data, its own schema and migrations.
- A Lens is the authority for its records. Another Lens does not read or write its tables or depend on its internal model; it uses an interface the owning Lens exposes. Shared `core` tables belong to the platform.
- Provider adapters and source interfaces stay inside their Lens. Sources that work differently (browser automation, a REST API, a file import) do not share a base interface. Shared behavior goes in `Sailfold.Core` or `Sailfold.Data`.
- Some tools are also, or only, offered by local stdio servers on the host, because they use host files or host-held logins. See the [tool list](../mcp-tools.md).
- A Lens moves to its own process only for an operational reason: a different class of secret or trust level, crash isolation or independent deployment.

## Consequences

- The Lenses share one process boundary. A fault or compromise in the gateway process affects all of them; isolation between Lenses is a code rule, not a security boundary.
- Splitting a Lens out later requires trusted identity propagation from the gateway to it, which does not exist today.
- A cross-Lens feature needs an explicit interface, so one fact keeps one owner.
