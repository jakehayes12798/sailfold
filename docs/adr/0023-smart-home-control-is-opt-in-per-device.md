# Smart home control is opt-in per device and confirmed on a gateway page

- Status: Accepted
- Supersedes: [ADR-0020](0020-smart-home-is-read-only-by-default.md)

## Context

Households want answers from Home Assistant, and the owner may want Sailfold to switch some devices. A Home Assistant access token cannot be limited to reading or to certain devices, so the hub cannot be relied on to enforce either. Control acts on physical things, and an assistant that reads mail, documents and device names can be steered by what it reads.

## Decision

Reading is unchanged from ADR-0020:

- A separate Lens with its own `smarthome` schema, hosted in the gateway and off until the operator lists an allowed hub origin.
- The read client can send only GET requests to a few read paths. The live connection can send only the sign-in and the state-change subscription; other entities' changes are dropped unstored and unlogged. Polling remains the catch-up path.
- Callers can choose only an allowed origin. Redirects, proxies and cookies are off, only HTTPS is used, and IPv4 link-local, cloud-metadata, unspecified and multicast addresses are refused.
- The token is pasted into a one-use gateway page, never chat, and kept in the secrets manager.
- Nothing is read until an entity is allowlisted with an audience. People, device trackers, cameras, media players and entities reporting location are refused.
- One configured login connects the hub and chooses entities. That does not let it read another adult's entities.
- History keeps the audience in force when captured; widening sharing does not share the past.

Control is added:

- It is off for every entity. The owner turns it on for one device by naming who may switch it; nobody is included by default, and each named person must be able to see the device.
- Only `light` entities and `switch` entities that Home Assistant marks `outlet` can be controlled, and only turned on or off. Locks, covers (including garage doors), alarms, unmarked switches and every other domain are refused. Changing that needs a new decision.
- No tool switches a device or turns control on. A tool returns a one-use link, valid for five minutes, and the change happens only when a person presses Confirm on that gateway page, after the person, the device and its type are checked again. This is consent the assistant must not give itself (ADR-0007).
- Turning control off needs no confirmation, takes effect at once and cancels what is waiting. Changing a device's audience, removing it or disconnecting the hub also turns it off.
- A separate client, the only code that writes to the hub, can send only `turn_on` and `turn_off` for `light` and `switch`, once, with no retry.
- Requests, refusals, cancellations and outcomes are appended to a control log without tokens.

## Consequences

- The confirmation link is itself the credential, as with the other one-use gateway pages. An assistant that can also browse to the gateway could open it and press Confirm; do not give one that ability where control is on.
- Home Assistant cannot say what a plug or light powers. Anything marked as one can be switched.
- A compromised gateway holds a token that could control devices. Revoke it in Home Assistant.
- When the hub does not answer after a command was sent, the outcome is logged as unknown.
- Readings arrive within seconds, or minutes while the live connection is down; history starts at allowlisting, and long outages leave gaps.
- Behavior against a real hub is not verified.
