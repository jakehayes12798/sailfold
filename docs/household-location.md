# Household Location

Open Household Location from Household on Android or on the web. The map shows your observation, current authorized shares and saved places. A pin and its accompanying list entry distinguish a recent observation from a stale one. The timestamp is when the phone observed the position. Horizontal accuracy is shown in metres when a point is available.

## What a grant permits

| Operation | Who can authorize it | What the Gateway returns |
|---|---|---|
| Collect | The signed-in location owner, in the Android app, with Android permission | The signed device session can report under the current consent revision |
| View the map | The location owner grants one linked member map access | The owner’s recent or stale point, accuracy, time and source |
| Check proximity | The location owner grants one linked member a purpose and one saved place the owner controls | A recent result within, outside or uncertain against a 1 km radius, with freshness, time, accuracy and grant ID |
| Pause or turn off | The location owner in either signed-in app | Pause clears the observation and preserves grants. Off also revokes the grants |
| Revoke a grant | The location owner in either signed-in app | The recipient loses the grant on the next request |

A guardian and a Gateway administrator have the same location grant requirements as other household members. App confirmation is required when the owner starts collection, turns it off, grants access or revokes a grant. The server binds changes to the member app session, and the collection revision protects against conflicting mode changes and delayed uploads. Location grants use the existing core access-grant and grant-event tables.

Map, Pulse, Weather and Automation are distinct scopes. Feature grants bind the member, purpose and an owner-controlled saved place. The result accounts for horizontal accuracy and withholds a proximity decision once the observation is stale. A missing or removed saved place invalidates its feature grant. Pulse and other consumers can call `get_location_proximity` with the appropriate grant ID and purpose. Connector clients can discover their feature grants from `get_household_location`. GuardianAI does not use these location tools.

Saved places use the existing personal and shared places from the Weather Lens. Select **Save a place** in either app to enter coordinates for a personal place, such as Home. Shared places are available through the existing Weather Lens controls. You can use a saved place with every member’s sharing off. The map bundles [public-domain Natural Earth land data](https://www.naturalearthdata.com/downloads/110m-physical-vectors/110m-land/) and works without a tile provider, geocoder, key, quota or paid API. It shows land and relative positions. Street-level tiles and routes would need a separate provider and a review of cost, quotas and disclosure. The map source has no access to household observations.

## Android collection and freshness

- While using collects while Sailfold is active on the phone. Reopen Household Location to start collection again after the app stops the collector.
- Background sharing starts only from the Android app after an explicit explanation and permission check. A location foreground service shows an ongoing notification with a **Stop this phone** action. A collection session lasts up to 45 minutes. Android, the token lifetime, device permissions and connectivity can shorten it. Reopen the app to restart after reboot or process termination.
- Android can grant approximate or precise location. The app checks the permission and provider. A denied or unavailable report contains no point. If a provider is disabled or unavailable, the collector retries registration during the sharing session. The phone keeps at most the newest unsent report in memory and retries transient failures within the collection session. Process termination drops that pending report.
- The default Android provider request asks for five minutes between measurements and no minimum distance, so a phone that stays still keeps reporting. A distance above 0 asks Android to skip updates until the phone has moved that far, so a stationary member can show as stale or offline. Operators can set `Gateway:Location:IntervalSeconds` from 120 to 1800 and `Gateway:Location:DistanceMeters` from 0 to 1000. The actual interval depends on the provider and Android.
- Using the observation time, the Gateway marks a point recent for ten minutes and stale up to one hour. After that it shows offline and omits the point. Permission-denied, unavailable, paused and disconnected-device states have no pin. A lost network or killed process can delay the status update. The browser can view and manage authorized shares without collecting location.

Android documents approximate and precise permissions and the visible notification requirement for this foreground service. [Android location permissions](https://developer.android.com/develop/sensors-and-location/location/permissions), [Android location foreground services](https://developer.android.com/develop/background-work/services/fgs/service-types#location).

## Retention, access history and limits

The Gateway stores one latest report per person. It receives the observation and records its own receipt time with the registered source session. Duplicate and out-of-order reports do not replace a newer observation. Changing collection mode clears the previous report. The daily operational pruning job removes expired reports older than 24 hours and reports from revoked or unlinked devices. Readers cannot get a point after a device loses its registration.

The standard Sailfold backup omits precise observations and active collection consent. Following a restore, members start collection from Off and create new grants. Prior location grant and audit metadata may remain in retained backups. A database operator with direct PostgreSQL access can see stored data independently of the Gateway. Keep access to the database, storage and backup locations restricted and use the access log to review Gateway reads and changes. A read records one entry for each other member it returns, and none for your own observation. The admin explorer does not expose raw location tables. Gateway audit records and Android notifications contain no observation coordinates.

A registered phone is the source of an observation. Its estimate can be inaccurate and the Gateway cannot independently verify the phone’s position. Revocation prevents subsequent Gateway reads and cannot erase what an authorized recipient has already seen. Household Location does not provide emergency tracking or dispatch. Use local emergency services when someone needs urgent help.
