# GuardianEye only reads the smart home

- Status: Superseded by [ADR-0023](0023-smart-home-control-is-opt-in-per-device.md)

## Context

Households want answers about temperature, doors, leaks, energy and device availability from Home Assistant. A Home Assistant access token cannot be limited to reading, so the hub cannot be relied on to enforce that.

## Decision

- A separate Lens with its own `smarthome` schema, hosted in the gateway and off until the operator lists an allowed hub origin.
- Readings come from periodic REST polling with history backfill. The client can send only GET requests to a few read paths, and anything else is refused in code.
- Changes to allowlisted entities also arrive over a WebSocket that GuardianEye opens to the hub, under the same address and token rules. It can send only the sign-in and the state-change subscription; other entities' changes are dropped unstored and unlogged. Polling remains the catch-up path.
- No control exists. Adding it needs a new decision, its own opt-in and separately permissioned tools; reading never implies control, and locks and alarms need their own decision.
- Callers can choose only an allowed origin. Redirects, proxies and cookies are off, only HTTPS is used, and IPv4 link-local, cloud-metadata, unspecified and multicast addresses are refused.
- The token is pasted into a one-use gateway page, never chat, and kept in the secrets manager.
- Nothing is read until an entity is allowlisted with an audience. People, device trackers, cameras, media players and entities reporting location are refused.
- One configured login connects the hub and chooses entities. That does not let it read another adult's entities.
- History keeps the audience in force when captured; widening sharing does not share the past.

## Consequences

- A compromised gateway holds a token that could control devices. Revoke it in Home Assistant.
- Readings arrive within seconds, or minutes while the live connection is down; history starts at allowlisting, and long outages leave gaps.
- Behavior against a real hub is not verified.
