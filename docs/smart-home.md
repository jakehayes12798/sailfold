# Smart Home Lens (Home Assistant)

Reads selected devices from your [Home Assistant](https://www.home-assistant.io/) and answers questions about state and history. It only reads unless the owner [turns control on](#control-lights-and-plugs) for a light or plug; it cannot lock, unlock, open a garage or disarm anything. See [the decision](adr/0023-smart-home-control-is-opt-in-per-device.md). Tested against a fake hub only; not verified on a real hub.

## Before you start

- Home Assistant is running and reachable from the Sailfold host, over HTTPS with a certificate the host trusts (see [Serve Home Assistant over HTTPS](#serve-home-assistant-over-https)). Give it a stable address.
- Make a non-administrator Home Assistant user for Sailfold. A token can do whatever its user can, so Sailfold enforces read-only, and the limits on control, on its own side.
- The Gateway's machine account needs read and write on its [secrets project](configuration.md#gateway-secrets-access).

## Serve Home Assistant over HTTPS

[Tailscale Serve](https://tailscale.com/kb/1312/serve) is one way. It needs no public name or port forwarding.

1. Put the Home Assistant machine and the Sailfold host on the same tailnet, and turn on HTTPS certificates for the tailnet.
2. On the Home Assistant machine, run `tailscale serve --bg 8123`. If that machine already uses port 443 (for example it also runs the Gateway with Funnel), run `tailscale serve --bg --https=8443 8123` instead. Do not use `tailscale funnel` for the hub, which would make it public.
3. Home Assistant refuses requests from a proxy it was not told about. In its `configuration.yaml`, set `http:` `use_x_forwarded_for: true` and list the proxy's address (`127.0.0.1` when Tailscale runs directly on that machine) under `trusted_proxies`, then restart it.
4. List the address Serve prints, such as `https://homeassistant.example.ts.net`, in `Sailfold:SmartHome:AllowedOrigins:0`.

A reverse proxy or Home Assistant's own TLS settings also work if the certificate is trusted by the Sailfold host.

If you connected with an `http` address before, change the setting to the `https` one and republish. Then connect again with a new access token, choose the entities again (a new address is a new connection; recorded history is kept) and delete the old token in Home Assistant.

## Settings

| Setting | Value |
|---|---|
| `Sailfold:SmartHome:AllowedOrigins:0` | Hub address (scheme, host, port). `:1`, `:2` for more. None means the Lens is off |
| `Sailfold:SmartHome:Owner` | `issuer\|subject` allowed to connect and choose entities |
| `Sailfold:SmartHome:TokenProjectId` | The Gateway's secrets project |
| `Sailfold:SmartHome:SyncMinutes` | 1 to 1440, default 5 |

Set them in the Gateway's User Secrets and run `scripts/republish-all.ps1`. Only listed origins are used, redirects are not followed, only `https` addresses with a trusted certificate are accepted, and there is no setting that allows plain `http`. The Gateway does not start while a listed address is `http`.

## Connect and choose devices

1. Ask your assistant to connect (`start_home_assistant_connection`). It returns a one-use link valid for ten minutes.
2. In Home Assistant, as the Sailfold user, create a long-lived access token.
3. Paste it on the linked page, never into chat.
4. Ask to list entities, then allow each one and say who may see it: `household`, `me` or a person's name. There is no default.

Allowed domains: sensor, binary_sensor, light, switch, climate, cover, fan, lock, humidifier, valve, water_heater and alarm_control_panel. People, device trackers, cameras, media players and anything reporting latitude or longitude are refused. A sensor value can still describe a place or person, and door, lock and motion sensors reveal who is home, so look before allowing one.

## Control lights and plugs

Control is off until the owner turns it on, one device at a time.

1. Allow the device as above. Only `light` entities and `switch` entities that Home Assistant marks as Outlet (device class `outlet`) qualify. Locks, garage doors, alarms, other switches and every other type are refused.
2. Ask to turn control on and name who may switch it (`enable_smart_home_control`). The owner is not included unless named, and each person must be able to see the device.
3. Open the link and press **Confirm**. Until then control stays off.
4. A named person asks to turn it on or off (`request_smart_home_action`), opens the link and presses **Confirm**. Links work once and expire after five minutes. Nothing is switched without this.

`disable_smart_home_control` (the owner or a named person) turns control off for everyone at once, with no confirmation, and cancels what is waiting. Changing who sees the device, removing it or disconnecting also turns it off. `get_smart_home_control` lists what you may switch and the recent log of requests and outcomes.

The link is what authorizes the confirmation. Do not let an assistant that can browse the web open it. Home Assistant cannot say what a plug powers, so check before turning control on for one that runs a heater or anything unsafe to start unattended. A command the hub did not answer is logged as unknown: check the device.

## Storage, outages and disconnecting

Changes to chosen entities arrive within seconds over a live connection that Sailfold opens to the hub's WebSocket API (`/api/websocket`), on the same approved address and with the same token. The only messages it sends over it are signing in and subscribing to state changes. The hub pushes every state change to it; anything about an entity you have not chosen is dropped without being stored or logged. The connection closes when you disconnect, and is not opened while nothing is chosen. If it drops, it is reopened (pausing up to a minute between tries) and the gap is filled from the hub's history. Polling every `SyncMinutes` carries on as the fallback.

Each chosen entity keeps its last reading and changes since it was chosen, with limited attributes. A person-scoped record is visible to that person and their guardians. Changing the audience does not change who can see earlier records, and removing an entity or disconnecting keeps history; there is no retention or deletion tool.

If the hub is down the status shows the error, and the next read fills the gap from the hub's history (up to 30 days, as long as its recorder keeps it). A rejected token marks the connection `needs_reconnect`. `disconnect_home_assistant` deletes Sailfold's copy of the token; also delete it in Home Assistant, which Sailfold cannot do. A different hub address needs entities chosen again.

Keep the hub on the home network: it needs no port forwarding or public name, only the Gateway is published.

## Check against your hub

Connect and confirm the link fails on reuse; confirm no states before allowing anything; allow a sensor, a contact sensor and a light and compare values and times; toggle one and confirm the new state appears within seconds, also after restarting Home Assistant; stop the hub and confirm old readings are marked stale and history has no gap afterwards; delete the token and see `needs_reconnect`; confirm Home Assistant's logbook shows no Sailfold actions before control is on; on a demo light, confirm it changes only after you turn control on and press Confirm, and is refused after you turn control off; and check a second household login cannot see a person-scoped entity. Record results without real names or readings.
