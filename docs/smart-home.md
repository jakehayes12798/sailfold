# Smart Home Lens (Home Assistant)

Reads selected devices from your [Home Assistant](https://www.home-assistant.io/) and answers questions about state and history. It only reads: it cannot switch, lock, unlock or disarm anything. See [the decision](adr/0020-smart-home-is-read-only-by-default.md). Tested against a fake hub only; not verified on a real hub.

## Before you start

- Home Assistant is running and reachable from the GuardianEye host, for example at `http://homeassistant.local:8123`. Give it a stable address.
- Make a non-administrator Home Assistant user for GuardianEye. A token can do whatever its user can, so GuardianEye enforces read-only on its own side.
- The Gateway's machine account needs read and write on its [secrets project](configuration.md#gateway-secrets-access).

## Settings

| Setting | Value |
|---|---|
| `GuardianEye:SmartHome:AllowedOrigins:0` | Hub address (scheme, host, port). `:1`, `:2` for more. None means the Lens is off |
| `GuardianEye:SmartHome:Owner` | `issuer\|subject` allowed to connect and choose entities |
| `GuardianEye:SmartHome:TokenProjectId` | The Gateway's secrets project |
| `GuardianEye:SmartHome:SyncMinutes` | 1 to 1440, default 5 |

Set them in the Gateway's User Secrets and run `scripts/republish-all.ps1`. Only listed origins are used, redirects are not followed, plain `http` is allowed only for private or local addresses, and `https` needs a trusted certificate. If a local name does not resolve for the service, list the private IP address.

## Connect and choose devices

1. Ask your assistant to connect (`start_home_assistant_connection`). It returns a one-use link valid for ten minutes.
2. In Home Assistant, as the GuardianEye user, create a long-lived access token.
3. Paste it on the linked page, never into chat.
4. Ask to list entities, then allow each one and say who may see it: `household`, `me` or a person's name. There is no default.

Allowed domains: sensor, binary_sensor, light, switch, climate, cover, fan, lock, humidifier, valve, water_heater and alarm_control_panel. People, device trackers, cameras, media players and anything reporting latitude or longitude are refused. A sensor value can still describe a place or person, and door, lock and motion sensors reveal who is home, so look before allowing one.

## Storage, outages and disconnecting

Changes to chosen entities arrive within seconds over a live connection that GuardianEye opens to the hub's WebSocket API (`/api/websocket`), on the same approved address and with the same token. The only messages it sends are signing in and subscribing to state changes. The hub pushes every state change to it; anything about an entity you have not chosen is dropped without being stored or logged. The connection closes when you disconnect, and is not opened while nothing is chosen. If it drops, it is reopened (pausing up to a minute between tries) and the gap is filled from the hub's history. Polling every `SyncMinutes` carries on as the fallback.

Each chosen entity keeps its last reading and changes since it was chosen, with limited attributes. A person-scoped record is visible to that person and their guardians. Changing the audience does not change who can see earlier records, and removing an entity or disconnecting keeps history; there is no retention or deletion tool.

If the hub is down the status shows the error, and the next read fills the gap from the hub's history (up to 30 days, as long as its recorder keeps it). A rejected token marks the connection `needs_reconnect`. `disconnect_home_assistant` deletes GuardianEye's copy of the token; also delete it in Home Assistant, which GuardianEye cannot do. A different hub address needs entities chosen again.

Keep the hub on the home network: it needs no port forwarding or public name, only the Gateway is published. On plain `http`, other devices on the network could observe the token.

## Check against your hub

Connect and confirm the link fails on reuse; confirm no states before allowing anything; allow a sensor, a contact sensor and a light and compare values and times; toggle one and confirm the new state appears within seconds, also after restarting Home Assistant; stop the hub and confirm old readings are marked stale and history has no gap afterwards; delete the token and see `needs_reconnect`; confirm Home Assistant's logbook shows no GuardianEye actions; and check a second household login cannot see a person-scoped entity. Record results without real names or readings.
