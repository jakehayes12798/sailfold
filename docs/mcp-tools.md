# MCP tool surface

Every MCP tool in the repository and where it can be called. The descriptions are the first sentence of each tool's own `[Description]`; the full text is what a client receives. When you add, remove or move a tool, update this file.

- **Remote** tools are served by the gateway over HTTPS. A read account sees only read tools; a write account also sees write tools. A native mobile token, and any other token when `Gateway:EnforceConnectorScopes` is on, also needs `guardianeye:read` for read tools and `guardianeye:write` for write tools ([setup](configuration.md#require-oauth-scopes-from-connectors)). The rules are `GatewayPolicy` in `Sailfold.Gateway/GatewayOptions.cs`, and the registered types are listed in `Sailfold.Gateway/GatewayToolSurface.cs`.
- **Mobile sessions only** tools are hidden from other remote clients, such as AI connectors.
- **Phone and web app sessions only** tools are offered to a member signed in to a Sailfold app and hidden from AI connectors. For the reminder monitor (`get_mobile_authority`, `change_mobile_monitor`, `run_mobile_monitor`) the reason is consent the assistant must not give itself ([parity decision](adr/0007-web-mobile-and-mcp-parity.md)).
- **Host only** tools are served over stdio on the household PC and are never remote. The Pets and Health stdio servers also serve their Lens's remote tools.
- `get_sailfold_version` reports the hosted Lenses: Pets, Health, Finance, Mail, Goals, Vehicles, Coordination, Digital Wellness, Weather, Media, Bills (stored history only), and Smart Home when enabled.

Every tool that replies with JSON writes it compactly, with camelCase property names.

**Breaking change for older clients.** `list_pets`, `get_pet_record`, the other Pets tools, the bill tools, call recordings, commitments and mailboxes used to reply with PascalCase names such as `Id`, `Species` and `FetchedAt`. They now reply with `id`, `species` and `fetchedAt`, and the old names are not sent. Update the web app and the mobile app together with the server: an installed client built before this change shows these fields as missing until it is updated. A script that reads these replies must read the new names.

## GuardianAI chat eligibility

Stage 2 member chat can select **Member-safe read** tools and the named **Side-effecting read** tools below. The Gateway selects by question using the same access level and session rules as direct MCP. Lens checks still determine which members may use a tool and which records its invocation may return. A tool classified as a member-safe read may use private data the member is authorized to see. Ordinary read auditing remains active. A row that gives only its classification has the reason in the matching definition below.

- **Member-safe read** reads stored data or app metadata under the existing permissions. Billing history, Smart Home entity names, and phone session tools retain the narrower rules in their rows.
- **Side-effecting read** can contact a provider or refresh local reminder state during a read. Gmail receives queries or message identifiers. The National Weather Service may receive the coordinates of a saved location. The reminder reads can refresh local derived reminder rows for authorized writers. The Smart Home owner's entity listing calls the household's Home Assistant with the saved token. The Gateway does not send the chat transcript to those services.
- **Proposed write** marks a candidate for the separate [confirmed-action policy](https://github.com/jakehayes12798/sailfold/issues/324). Each needs an approved operation, an application-held proposal with its exact effect, and explicit member confirmation. The model's tool selector offers reads only. This is a wider pool than the first set proposed in [#324](https://github.com/jakehayes12798/sailfold/issues/324): a row here is not approved, or necessarily in that first set. The first set may also use actions of the confirmation service that have no row of this class, such as pausing the reminder monitor.
- **Privileged/operator-only** covers host stdio, server diagnostics, and owner-level provider configuration. Use the documented operator workflow.
- **Unsupported** covers separate consent and setup workflows, changes outside the proposed set, and hosted inference. Use the documented app or direct MCP workflow where one is available.

The [selector suite](../Sailfold.Tests/ChatToolSelectorTests.cs) checks the inventory against real Gateway tool registrations. The [selector report](../scripts/chat-eval/selection.py) prints the pass rate by category and lists missing and forbidden offers from synthetic held-out questions. The CI bar is at least 95% of positive cases meeting all required tool groups, each eligible read offered in at least one case that explicitly requires it, and zero forbidden offers. The upgraded-host evaluation still needs the selected-tool model run.

## Gateway

| Tool | Availability | Purpose | GuardianAI chat eligibility |
| --- | --- | --- | --- |
| `add_connected_service` | Remote, write accounts | Adds one app to the household's launcher, at the end. | Unsupported. Changes the household's shared launcher. |
| `ask_hosted_about_pet` | Remote, read and write accounts, mobile sessions only, when hosted pet Ask is configured | Answer one selected-pet question with the configured external AI provider. | Unsupported. Sends the question and selected records to a hosted model. |
| `ask_local_about_pet` | Remote, read and write accounts, mobile sessions only, when local chat is configured | Answer one selected-pet question with the household's local model. This phone-only entry duplicates a connected assistant. | Unsupported. Uses the separate selected-pet assistant. |
| `change_mobile_monitor` | Remote, write accounts, phone and web app sessions only | Prepare a daily or weekly reminder check, approve or deny that pending version, pause, revoke, or emergency-stop all foreground monitors on your own login. | Unsupported. Requires separate, versioned member consent. |
| `confirm_sailfold_action` | Remote, write accounts, phone and web app sessions only | Confirm the exact prepared proposal only after the member explicitly approves its displayed effect. | Unsupported. Requires an explicit member action in the app. |
| `create_pet_care_share` | Remote, write accounts, pet care share owner only | Create a private, read-only care link for selected pets. | Unsupported. Discloses records or widens access. |
| `deny_sailfold_action` | Remote, write accounts, phone and web app sessions only | Deny a prepared proposal. | Unsupported. Requires an explicit member action in the app. |
| `disconnect_bank_connection` | Remote, write accounts, not from phone or web app sessions (those use `prepare_sailfold_action` with action `disconnect_bank_connection`, then `confirm_sailfold_action`) | Disconnects one linked bank and keeps its saved history. Without `confirm=true` it only returns the effect and a `previewCode`; disconnecting needs `confirm=true` and that code. | Unsupported. Deletes data or revokes access. |
| `disconnect_mailbox` | Remote, write accounts | Disconnects a mailbox: revokes Sailfold's Google sign-in and deletes the stored token. | Unsupported. Deletes data or revokes access. |
| `get_activity_notification_preferences` | Remote, read and write accounts, phone and web app sessions only | Read your own care reminder notification choices and quiet hours. | Member-safe read |
| `get_attachment` | Remote, read and write accounts | Returns ONE attached photo's details, link and image, or a video's details and link only. The image is a re-encoded copy without the embedded location. | Member-safe read. Reads media for a record the member may view. |
| `get_email_message` | Remote, read and write accounts | Reads one message, as plain text, from a connected mailbox. | Side-effecting read. Fetches the identified message from Gmail. |
| `get_storage_status` | Remote, read and write accounts, home server administrators only | Administrators only. | Privileged/operator-only. Reserved for home server operations. |
| `get_file_check` | Remote, read and write accounts, home server administrators only | Administrators only. Reads the last daily check; it does not start one. | Privileged/operator-only. Reserved for home server operations. |
| `get_my_first_name` | Remote, read and write accounts | Get the signed-in person's own first name, for greeting them. | Member-safe read |
| `get_sailfold_version` | Remote, read and write accounts | Reports which build of Sailfold is running: the gateway and each enabled Lens (pets, health, finance, mail, goals, bills, vehicles, coordination, wellness, weather, media, and smart home when enabled), as release versions like v2026.12.08, with a suffix when it is newer than that release. | Member-safe read |
| `get_mobile_authority` | Remote, read and write accounts, phone and web app sessions only | Show your personal reminder monitor, pending consent and action history. | Member-safe read. Reads the member's own reminder-monitor state. |
| `get_push_device_status` | Remote, read and write accounts, mobile sessions only | Read whether this phone session is enrolled for push and whether notification permission is on. | Member-safe read. Requires the member's phone session. |
| `get_webhook_setup` | Remote, read and write accounts | Says how another app sends events to the household: whether an address is issued, the address shape, header names, accepted types and sample payloads. | Member-safe read. Reads setup instructions and placeholders. |
| `list_activity_events` | Remote, read and write accounts, phone and web app sessions only | List recent care reminder activity for your own Health Lens and your household's Pets Lens in the signed-in phone or web app. | Member-safe read |
| `list_attachments` | Remote, read and write accounts | Lists the photos and videos attached to a pet, a pet record, a health record or a call recording, and the profile photo of a pet or person: file name, media type, caption, what each is attached to and a link to view or play it. | Member-safe read |
| `list_connected_services` | Remote, read and write accounts | Lists the other apps the household opens from Sailfold's launcher, in launcher order: id, name, subtitle, address (null when none is entered), icon and whether it is enabled. | Member-safe read |
| `list_sailfold_action_history` | Remote, read and write accounts, phone and web app sessions only | List recent action proposals with status (pending, applied, denied, expired, resource-changed, sync-running, disconnect-pending or cleanup-pending) and whose authority was used. | Member-safe read. Reads the member's own action history. |
| `list_sailfold_actions` | Remote, read and write accounts, phone and web app sessions only | List supported actions and their approval rules. | Member-safe read. Reads the app's action catalog for this member. |
| `list_mailboxes` | Remote, read and write accounts | Lists the connected Google mailboxes you may search: your own, and shared ones if you are an adult. | Member-safe read |
| `list_mobile_devices` | Remote, read and write accounts, mobile sessions only | List the current member's active mobile sessions and last contact times. | Member-safe read. Requires the member's phone session. |
| `get_household_location` | Remote, read and write accounts | Read Household Location and authorized saved places. | Unsupported. Can return a precise member observation after an owner grant. |
| `get_location_proximity` | Remote, read and write accounts | Check proximity to the saved place authorized by a Pulse, Weather or Automation grant. | Unsupported. Uses an active purpose-scoped location grant. |
| `set_location_sharing_mode` | Remote, write accounts, phone and web app sessions only | Set your location sharing mode after reviewing the effect in a signed-in Sailfold app. | Unsupported. Changes explicit owner consent. Collection starts on the registered phone. |
| `grant_location_access` | Remote, write accounts, phone and web app sessions only | Allow a household member to view your location on the map, or use a proximity result for one purpose and owned saved place. | Unsupported. Changes explicit owner consent. |
| `revoke_location_access` | Remote, write accounts, phone and web app sessions only | Revoke your location grant for the selected member and purpose. | Unsupported. Changes an approved location grant. |
| `list_timeline_events` | Remote, read and write accounts | Use this for 'what happened, when and to whom' questions that span Lenses, such as what happened around an appointment (set from and to). | Member-safe read |
| `list_webhook_events` | Remote, read and write accounts | Lists the newest events the household's own apps sent in: media added or watched, recipes planned and system alerts. | Member-safe read |
| `mark_activity_event_read` | Remote, write accounts, phone and web app sessions only | Mark an event as read for your own account. | Unsupported. Changes personal notification or activity state in the app. |
| `prepare_sailfold_action` | Remote, write accounts, phone and web app sessions only | Prepare a supported action for review. | Unsupported. Reserved for the app-owned proposal workflow. |
| `register_push_device` | Remote, write accounts, mobile sessions only | Enroll this phone session for push notifications. | Unsupported. Requires the phone's own push registration. |
| `remove_attachment` | Remote, write accounts | Removes one attached photo or video and Sailfold's copy of it. | Unsupported. Deletes data or revokes access. |
| `rename_mobile_device` | Remote, write accounts, mobile sessions only | Rename a mobile session identified by list_mobile_devices. | Unsupported. Changes account device state in the app. |
| `reorder_connected_services` | Remote, write accounts | Sets the order of the household's launcher. | Unsupported. Changes the household's shared launcher. |
| `revoke_mobile_device` | Remote, write accounts, mobile sessions only | Disconnect one of your active mobile sessions. | Unsupported. Revokes account access. |
| `revoke_pet_care_share` | Remote, write accounts, pet care share owner only | Revokes a pet care share by the share ID from create_pet_care_share. | Unsupported. Deletes data or revokes access. |
| `run_mobile_monitor` | Remote, write accounts, phone and web app sessions only | Run the foreground reminder monitor only if the signed-in member has approved it and the interval elapsed. | Unsupported. Runs only in its separately authorized workflow. |
| `search_email` | Remote, read and write accounts | Searches one connected mailbox using Gmail search syntax. | Side-effecting read. Sends the generated query to Gmail. |
| `set_activity_notification_preferences` | Remote, write accounts, phone and web app sessions only | Save your own care reminder notification choices; quiet hours are two distinct local minutes of day or both null. dailyLimit caps notifications per 24 hours (1 to 100, 0 for no limit, omit to keep the saved value). | Unsupported. Changes personal notification or activity state in the app. |
| `set_attachment_caption` | Remote, write accounts | Sets or clears the caption of one attached photo or video (at most 500 characters). | Unsupported. Changes the saved description of attached media. |
| `snooze_activity_event` | Remote, write accounts, phone and web app sessions only | Snooze one activity event's notifications for your own account for 1 to 720 hours, or send 0 to end the snooze. | Unsupported. Changes personal notification or activity state in the app. |
| `start_mailbox_connection` | Remote, write accounts | Returns a one-use link that connects a Google mailbox, read-only. The person who asked opens it while signed in to the web app. | Unsupported. Starts a separate sign-in and connection workflow. |
| `update_connected_service` | Remote, write accounts | Changes one app in the household's launcher, or disables or enables it. | Unsupported. Changes the household's shared launcher. |
| `verify_sailfold_setup` | Remote, write accounts | Reports pass or fail and next steps for the Sailfold installation, without including credentials or household records. | Privileged/operator-only. Runs operator diagnostics. |

Adding an attached photo or video (`POST /api/v1/attachments` and `/api/v1/attachments/videos`, [media decision](adr/0012-attached-media-is-picked-and-copied.md)) has no tool and is open to phone and web app sessions only: the file is on the member's device, where they pick it, and an assistant would have to carry it through the conversation to upload it. Playing a video has no tool either: assistants get its details and a link, never its content.

Changing the server address the Android app connects to has no tool: it is a setting stored on the phone itself. An MCP client is repointed by adding its connector again.

Releasing a phone's health and app usage owner (**Release this phone** in the Android app) has no tool: the claim is stored on the phone itself.

The web app's local chat (`/api/v1/web/chat`) has no tool: an assistant connected over MCP already asks questions with the read tools, so a tool would only duplicate it.

Browser notification enrollment (`/api/v1/web/push`) has no tool: it needs the browser itself, which holds the subscription and asks for permission.

Issuing or replacing the webhook address and secrets has no tool: the assistant must not hold a secret that lets a sender add events. A member does it on the web or phone screen, through `POST /api/v1/webhooks/inbound` ([webhooks](webhooks.md)).

## Pets Lens

| Tool | Availability | Purpose | GuardianAI chat eligibility |
| --- | --- | --- | --- |
| `add_pet` | Remote, write accounts | Adds a pet to the household. | Unsupported. Changes the pet's recorded profile or health history. |
| `add_pet_clinic` | Host only (Pets stdio server) | Saves a veterinary clinic and the https address of its online pet portal. | Privileged/operator-only. Requires the local stdio workflow. |
| `approve_pet_extraction_candidate` | Host only (Pets stdio server) | Saves ONE reviewed candidate as a pet record, linked to its source PDF. | Privileged/operator-only. Requires the local stdio workflow. |
| `complete_pet_care_reminder` | Remote, write accounts | Marks a pet care reminder completed without changing its vaccination or medication record. | Proposed write. Changes reminder state only. |
| `delete_record` | Host only (Pets stdio server) | Deletes ONE record by id: kind is visit, vaccination, medication, condition or measurement. | Privileged/operator-only. Requires the local stdio workflow. |
| `dismiss_pet_care_reminder` | Remote, write accounts | Dismisses a pet care reminder without changing its vaccination or medication record. | Proposed write. Changes reminder state only. |
| `export_pet_fhir` | Remote, read and write accounts | Exports one pet's recorded profile and structured medical history as a FHIR R4 collection Bundle JSON. | Member-safe read |
| `extract_pet_pdf_records` | Host only (Pets stdio server) | Reads a clinic-record PDF for one pet and stages candidate vaccinations, weights, visits, medications and conditions for the user to review. | Privileged/operator-only. Requires the local stdio workflow. |
| `get_change_log` | Host only (Pets stdio server) | Shows recent creates, updates, imports and deletions (newest first) with actor, origin and request id. | Privileged/operator-only. Requires the local stdio workflow. |
| `get_measurement_history` | Remote, read and write accounts | Pets-only: returns every recorded value of one measurement kind (for example, weight or creatinine) for the named pet, oldest first, for trend questions. | Member-safe read |
| `get_pet_record` | Remote, read and write accounts | Use this for any question about one pet's health, vet visits, vaccines, medications, weight or labs. | Member-safe read |
| `get_upcoming_due` | Remote, read and write accounts | Pets-only: lists scheduled vaccine and medication reminders that are overdue or due within the next N days (default 60) across this household's living pets. | Side-effecting read. May refresh stored reminder rows for a caller who may change them. |
| `import_document` | Host only (Pets stdio server) | Imports a PDF, image, or text file (up to 50 MB) from the configured Pending folder. | Privileged/operator-only. Requires the local stdio workflow. |
| `import_pet_portal_records` | Host only (Pets stdio server) | Imports visits, weights, and vaccinations copied from one pet's user-visible clinic portal into the local Pets record. | Privileged/operator-only. Requires the local stdio workflow. |
| `list_documents` | Remote, read and write accounts | Pets-only: lists source documents attached to pet records (for example, vet PDFs) and the pet each belongs to. | Member-safe read |
| `list_pet_clinics` | Host only (Pets stdio server) | Lists the household's veterinary clinics with the address of each online pet portal. | Privileged/operator-only. Requires the local stdio workflow. |
| `list_pet_extraction_candidates` | Host only (Pets stdio server) | Lists candidates staged from PDFs, each beside its source page and excerpt. | Privileged/operator-only. Requires the local stdio workflow. |
| `list_pets` | Remote, read and write accounts | Use this for any question about the user's pets (cats, dogs, anything): who they have, ages, breeds. | Member-safe read |
| `record_condition` | Remote, write accounts | Pets-only: records a diagnosis or ongoing condition for the named pet. | Unsupported. Changes the pet's recorded profile or health history. |
| `record_measurement` | Remote, write accounts | Pets-only: records one measured value for the named pet, such as weight, a lab result, or temperature. | Unsupported. Changes the pet's recorded profile or health history. |
| `record_medication` | Remote, write accounts | Records a medication a pet is or was on, including an optional explicit review or renewal due date. | Unsupported. Changes the pet's recorded profile or health history. |
| `record_vaccination` | Remote, write accounts | Records a vaccination, with the next due date if the record gives one. | Unsupported. Changes the pet's recorded profile or health history. |
| `record_visit` | Remote, write accounts | Records a vet visit. | Unsupported. Changes the pet's recorded profile or health history. |
| `reject_pet_extraction_candidate` | Host only (Pets stdio server) | Rejects ONE staged candidate: no pet record is created, and the candidate is kept only as a record of the decision. | Privileged/operator-only. Requires the local stdio workflow. |
| `set_pet_care_reminder_opt_in` | Remote, write accounts | Opts in or out of reminders for a scheduled pet care item. | Proposed write. Changes reminder preferences only. |
| `update_condition` | Host only (Pets stdio server) | Corrects a condition by id; also use it to mark one Resolved (status plus resolvedOn). | Privileged/operator-only. Requires the local stdio workflow. |
| `update_measurement` | Host only (Pets stdio server) | Corrects a measurement by id. | Privileged/operator-only. Requires the local stdio workflow. |
| `update_medication` | Host only (Pets stdio server) | Corrects a medication by id; also use it to set endedOn when a course finishes and nextDueOn when a review or renewal is due. | Privileged/operator-only. Requires the local stdio workflow. |
| `update_pet` | Remote, write accounts | Updates fields on an existing pet. | Unsupported. Changes the pet's recorded profile or health history. |
| `update_pet_clinic` | Host only (Pets stdio server) | Changes a saved clinic's name, portal address or portal kind. | Privileged/operator-only. Requires the local stdio workflow. |
| `update_vaccination` | Host only (Pets stdio server) | Corrects a vaccination by id. | Privileged/operator-only. Requires the local stdio workflow. |
| `update_visit` | Host only (Pets stdio server) | Corrects a vet visit by id (from get_pet_record). | Privileged/operator-only. Requires the local stdio workflow. |

`get_pet_record` replies compactly by default: lab values, long visit text, empty fields and internal link ids are left out, and record ids stay. Pass `full=true` for everything, or use `get_measurement_history` for one lab test.

## Health Lens

| Tool | Availability | Purpose | GuardianAI chat eligibility |
| --- | --- | --- | --- |
| `add_health_provider` | Host only (Health stdio server) | Registers an organization that produces health records. defaultSensitivity is standard or sensitive; everything imported from a 'sensitive' provider is treated as sensitive (for example a psychiatry practice). | Privileged/operator-only. Requires the local stdio workflow. |
| `add_self_reported_health_fact` | Remote, write accounts | Adds a self-reported medication, condition, allergy, immunization or laboratory order as a FHIR R4 resource. | Unsupported. Changes a person's health records or recorded conflicts. |
| `complete_health_reminder` | Remote, write accounts | Marks a Health Lens reminder completed without changing the imported health record. | Proposed write. Changes reminder state only. |
| `correct_self_reported_health_fact` | Remote, write accounts | Corrects a self-reported health record by id from get_health_record or search_health_records. | Unsupported. Changes a person's health records or recorded conflicts. |
| `delete_call_recording` | Remote, write accounts | Permanently deletes one call recording: its encrypted audio file, metadata and any derived transcript. | Unsupported. Deletes data or revokes access. |
| `delete_health_data` | Remote, write accounts, not from phone or web app sessions (those use `prepare_sailfold_action` with action `delete_health_data`, then `confirm_sailfold_action`) | Permanently deletes everything the Health Lens stores about one person (the caller, or their ward). Without `confirm=true` it only returns counts, what is kept and a `previewCode`; deleting needs `confirm=true` and that code. | Unsupported. Deletes data or revokes access. |
| `delete_health_provider` | Host only (Health stdio server) | Removes a provider that has no records, sync history or connections, such as a leftover test entry. provider is an exact name or id. | Privileged/operator-only. Requires the local stdio workflow. |
| `disconnect_health_connection` | Remote, write accounts, not from phone or web app sessions (those use `prepare_sailfold_action` with action `disconnect_health_connection`, then `confirm_sailfold_action`) | Disconnects one person's connection to one health system (the caller, or their ward; never a share holder) and destroys its saved sign-in, keeping imported records. Without `confirm=true` it only returns the effect and a `previewCode`; disconnecting needs `confirm=true` and that code. | Unsupported. Deletes data or revokes access. |
| `dismiss_health_reminder` | Remote, write accounts | Dismisses a Health Lens reminder without changing the imported health record. | Proposed write. Changes reminder state only. |
| `get_call_recording_transcript` | Host only (Health stdio server) | Read a machine-generated call transcript only when the user explicitly requests its text. | Privileged/operator-only. Requires the local stdio workflow. |
| `get_conflicts` | Remote, read and write accounts | Lists unresolved health fact disagreements, showing both claim values, their source kinds, sources and assertion times. person is a name or 'me'. | Member-safe read |
| `get_current_health_list` | Remote, read and write accounts | Use this for what a person has NOW, as opposed to ever: kind is 'medications', 'problems' (conditions), 'allergies' or 'vaccinations' (immunizations). | Member-safe read |
| `get_health_access_log` | Remote, read and write accounts | Shows who has looked at the signed-in person's data (and their children's) in every area, including refused attempts, newest first. Each row names its domain. The name keeps `health` for existing clients. | Member-safe read. Only returns audit entries the member may see. |
| `get_health_record` | Remote, read and write accounts | Returns one health record in full (the FHIR resource as the source sent it, plus where it came from) by id from search_health_records. | Member-safe read |
| `get_health_reminders` | Remote, read and write accounts | Lists upcoming and overdue vaccine, medication and lab-order follow-up reminders for a person the caller may access. | Side-effecting read. May refresh stored reminder rows for a caller who may change them. |
| `get_lab_orders` | Remote, read and write accounts | Lists laboratory and other test orders with preparation, status history, linked results and local follow-up state. | Side-effecting read. May refresh stored follow-up reminders for a caller who may change them. |
| `import_call_recording` | Host only (Health stdio server) | Imports a phone call recording from the host's Pending folder and links it to a person or a pet. | Privileged/operator-only. Requires the local stdio workflow. |
| `import_health_file` | Host only (Health stdio server) | Imports a file from the host PC's health import Pending folder (give the file name only, not a path) for a person: a FHIR R4 Bundle (.json) becomes records; PDFs, XML and other files are kept as documents. | Privileged/operator-only. Requires the local stdio workflow. |
| `list_call_recording_shares` | Host only (Health stdio server) | Lists active call recording shares you created or received. | Privileged/operator-only. Requires the local stdio workflow. |
| `list_call_recordings` | Remote, read and write accounts | Lists phone call recordings the caller may see, newest call first: subject, counterparty, call time, direction, duration, how it was captured, consent note, notes and any expiry date. | Member-safe read |
| `import_lab_results` | Remote, write accounts | Previews, then saves on confirmation, lab results a person read from their own report. | Unsupported. Changes a person's health records or recorded conflicts. |
| `list_connectable_health_systems` | Remote, read and write accounts | Use this before start_health_connection, and to answer 'which health systems can I connect?'. | Member-safe read |
| `list_health_documents` | Remote, read and write accounts | Lists imported health document records (FHIR DocumentReference entries, such as clinical PDFs and health-system exports) for a person the signed-in person may see. | Member-safe read |
| `list_health_people` | Remote, read and write accounts | Use this to find out whose health records the signed-in person may see: themself, their children, and anyone who has shared with them. | Member-safe read |
| `list_health_providers` | Remote, read and write accounts | Use this to find out which health systems the household has records from (for example 'which health systems do I have?') and which records refresh on their own: for each connected person and system it gives the status, when it last synced, whether it needs a new sign-in, and any last error with a next step. | Member-safe read |
| `list_health_shares` | Remote, read and write accounts | Shows who the signed-in person shares their health records with, who shares with them, and any guardian relationships, with each share's id so it can be revoked. | Member-safe read |
| `merge_health_providers` | Host only (Health stdio server) | Folds a duplicate or leftover provider (from) into the one to keep (into): its records, sync history and connections move to the kept provider and the duplicate is removed. from and into are exact names or ids (see list_health_providers with includeTestEntries to find leftovers). | Privileged/operator-only. Requires the local stdio workflow. |
| `resolve_conflict` | Remote, write accounts | Resolves an open health conflict by choosing one claimId returned by get_conflicts, or by supplying newValueJson as a FHIR R4 resource. | Unsupported. Changes a person's health records or recorded conflicts. |
| `revoke_call_recording_share` | Host only (Health stdio server) | Revokes read access granted to another person for your own recordings. | Privileged/operator-only. Requires the local stdio workflow. |
| `revoke_health_share` | Remote, write accounts, not from phone or web app sessions (those use `prepare_sailfold_action` with action `revoke_health_share`, then `confirm_sailfold_action`) | Withdraws a share by id (from list_health_shares). | Unsupported. Deletes data or revokes access. |
| `search_call_recording_transcripts` | Host only (Health stdio server) | Search literal words or phrases in the generated text of recordings the caller may read. | Privileged/operator-only. Requires the local stdio workflow. |
| `search_health_records` | Remote, read and write accounts | Use this for any question about a person's health: conditions, medications, allergies, immunizations, lab results and vitals, visits, procedures. person is a name or 'me' (default). | Member-safe read |
| `set_health_reminder_due_date` | Remote, write accounts | Sets a date for a vaccine, medication or lab-order reminder when the source record has no explicit due date. | Proposed write. Changes the local reminder date only. |
| `set_health_reminder_opt_in` | Remote, write accounts | Opts in or out of a scheduled Health Lens reminder. | Proposed write. Changes reminder preferences only. |
| `share_call_recordings` | Host only (Health stdio server) | Gives another adult in the household read access to your own call recordings. | Privileged/operator-only. Requires the local stdio workflow. |
| `share_health_data` | Host only (Health stdio server) | Lets another person see a person's health records. | Privileged/operator-only. Requires the local stdio workflow. |
| `start_health_connection` | Remote, write accounts | Use this to connect a person's patient-portal health record so it refreshes on its own. person is a name or 'me'; provider is a provider already known to Sailfold, given by its exact name or its id from list_health_providers (a near-miss name is not guessed: the error lists close matches to confirm with the person); systemSlug is that system's slug, taken from list_connectable_health_systems (it must be one the server is set up for; its display name also works). | Unsupported. Starts a separate sign-in and connection workflow. |
| `stop_self_reported_health_fact` | Remote, write accounts | Stops a current self-reported health record by id from get_health_record or search_health_records. | Unsupported. Changes a person's health records or recorded conflicts. |
| `transcribe_call_recording` | Host only (Health stdio server) | Run local-only speech-to-text on an authorized call recording. | Privileged/operator-only. Requires the local stdio workflow. |

## Finance Lens

| Tool | Availability | Purpose | GuardianAI chat eligibility |
| --- | --- | --- | --- |
| `delete_credit_report` | Remote, write accounts, not from phone or web app sessions (those use `prepare_sailfold_action` with action `delete_credit_report`, then `confirm_sailfold_action`) | Use this to permanently delete one imported credit report and all of its extracted text (reportId comes from list_credit_reports; person is a name or 'me'). | Unsupported. Deletes data or revokes access. |
| `get_account_balances` | Remote, read and write accounts | Use this for how much is in a person's accounts (person is 'me', a personId from list_finance_shares, or the exact, unambiguous name of an accessible person). | Member-safe read |
| `get_credit_report_data` | Remote, read and write accounts | Use this to retrieve one page of a person's reviewed credit-report text and its best-effort structured section fields (person is a name or 'me'; reportId comes from list_credit_reports; page is 1-based). | Member-safe read |
| `get_liability_history` | Remote, read and write accounts | Show one liability's dated history using a liability ID from list_liabilities. | Member-safe read |
| `get_recurring_charge_history` | Remote, read and write accounts | Show the stored charges behind one recurring charge. | Member-safe read |
| `get_spending_summary` | Remote, read and write accounts | Summarizes stored gross spending by calendar month, Plaid category, and top merchants. | Member-safe read |
| `get_transactions` | Remote, read and write accounts | Use this for any question about a person's spending or deposits (person is 'me', a personId from list_finance_shares, or the exact, unambiguous name of an accessible person). | Member-safe read |
| `list_credit_reports` | Remote, read and write accounts | Use this to list a person's imported credit-report snapshots and check whether an in-context refresh reminder is due (person is a name or 'me'). | Member-safe read |
| `list_finance_accounts` | Remote, read and write accounts | Use this to list a person's bank and card accounts (person is 'me', a personId from list_finance_shares, or the exact, unambiguous name of an accessible person), with each account's id, institution, type, last four digits and latest balance. | Member-safe read |
| `list_finance_shares` | Remote, read and write accounts | Lists the people whose Finance records you can access, including yourself, children you are a guardian for, and people who shared Finance access with you. | Member-safe read |
| `list_investment_holdings` | Remote, read and write accounts | Use this for what investment accounts a person has, what they are worth and what they hold (person is 'me', a personId from list_finance_shares, or the exact, unambiguous name of an accessible person). | Member-safe read |
| `list_liabilities` | Remote, read and write accounts | List a person's liabilities from reviewed credit reports and any observations requiring a match decision. | Member-safe read |
| `list_plaid_connections` | Remote, read and write accounts | Use this to see which banks are linked for a person (person is 'me', a personId from list_finance_shares, or the exact, unambiguous name of an accessible person): each connection's institution, status, when it last synced and any error. | Member-safe read |
| `list_recurring_charges` | Remote, read and write accounts | Subscriptions and other recurring charges found in stored transactions, with cadence, confidence, predicted next date and price or cadence changes. | Member-safe read |
| `resolve_liability_match` | Remote, write accounts | Record an explicit liability match decision from the person or an active guardian. | Unsupported. Changes links in a person's financial records. |
| `search_credit_report_data` | Remote, read and write accounts | Use this to find text within a person's reviewed credit report (person is a name or 'me'; reportId comes from list_credit_reports; query is a phrase such as a creditor or account status). | Member-safe read |
| `start_credit_report_import` | Remote, write accounts | Use this to import a manually obtained credit report for a person (person is a name or 'me'). | Unsupported. Starts a separate sensitive document upload. |
| `start_plaid_link` | Remote, write accounts | Use this to link a person's bank so their accounts and transactions refresh on their own, or to reconnect one that list_plaid_connections shows as needs-reconnect (pass that connection's itemId as reconnectItemId). person is 'me', a personId from list_finance_shares, or the exact, unambiguous name of an accessible person. | Unsupported. Starts a separate bank-linking workflow. |
| `sync_finance_item` | Remote, write accounts | Use this to pull the latest transactions and balances now for a person's linked banks (person is 'me', a personId from list_finance_shares, or the exact, unambiguous name of an accessible person; institution optionally limits it to one bank). | Unsupported. Contacts a linked financial provider and updates stored records. |
| `update_recurring_charge` | Remote, write accounts | Confirm, dismiss, edit, merge, mark cancelled or reset a recurring charge. Only the person or their guardian. It never cancels a service or pays. | Unsupported. Changes stored financial records or charge relationships. |

## Coordination Lens

| Tool | Availability | Purpose | GuardianAI chat eligibility |
| --- | --- | --- | --- |
| `add_commitment` | Remote, write accounts | Adds a household commitment with an owner (you, or a child you are guardian of). | Proposed write. An app could show the new private commitment before creation. |
| `get_commitment` | Remote, read and write accounts | Reads one commitment and its history: who created, changed, completed, reopened or cancelled it, and when. | Member-safe read |
| `list_commitments` | Remote, read and write accounts | Lists household commitments you may see (yours, your children's, and ones shared with you), soonest due first, with overdue ones marked. | Member-safe read |
| `set_commitment_status` | Remote, write accounts | Marks a commitment you own, or your child's, done or cancelled, or open to reopen it. | Proposed write. An app could show the exact status change, which can be reversed. |
| `set_commitment_visibility` | Remote, write accounts | Shares or unshares a commitment you own, or your child's: private, selected (sharedWith replaces the whole list) or household. | Unsupported. Changes what other household members may read. |
| `update_commitment` | Remote, write accounts | Changes the title or due date of a commitment you own, or your child's. | Proposed write. An app could show the exact title or due date change. |

## Goals Lens

| Tool | Availability | Purpose | GuardianAI chat eligibility |
| --- | --- | --- | --- |
| `accept_goal_suggestion` | Remote, write accounts | Records one suggested day as a check-in, keeping its source, after the person accepts it. | Unsupported. Creates or changes a goal or its activity records. |
| `correct_goal_check_in` | Remote, write accounts | Corrects the amount, date or note of a check-in, or withdraws it with remove=true. | Unsupported. Creates or changes a goal or its activity records. |
| `create_goal` | Remote, write accounts | Creates a private goal or habit with a measurable target per day, week (Monday to Sunday) or month. | Unsupported. Creates or changes a goal or its activity records. |
| `get_goal_progress` | Remote, read and write accounts | Progress of one goal: each recent period with its status and explanation, plus counts and streaks over its whole history. | Member-safe read |
| `list_goal_check_ins` | Remote, read and write accounts | Lists a goal's check-ins, newest first, at most 200. | Member-safe read |
| `list_goals` | Remote, read and write accounts | Lists your goals, your children's goals and goals others shared with you. | Member-safe read |
| `record_goal_check_in` | Remote, write accounts | Records what the person says they did, in the goal's unit; 0 records that nothing was done. | Unsupported. Creates or changes a goal or its activity records. |
| `revoke_goal_share` | Remote, write accounts | Ends a person's access to one shared goal. | Unsupported. Deletes data or revokes access. |
| `set_goal_state` | Remote, write accounts | pause, resume, archive or restore a goal. | Proposed write. An app could show the exact goal state change, which can be reversed. |
| `share_goal` | Remote, write accounts | Lets one household person read one goal: its definition, progress and check-in amounts, never its notes. | Unsupported. Discloses records or widens access. |
| `suggest_goal_check_ins` | Remote, read and write accounts | Suggests check-ins from the stored phone usage of one app; records nothing. | Member-safe read |

## Vehicles Lens

| Tool | Availability | Purpose | GuardianAI chat eligibility |
| --- | --- | --- | --- |
| `add_vehicle` | Remote, write accounts | Add a vehicle. | Unsupported. Changes recorded vehicle data. |
| `add_vehicle_driver` | Remote, write accounts | Add a household person as a driver of a vehicle: they can see its history and renewals and record odometer readings and service. | Unsupported. Discloses records or widens access. |
| `add_vehicle_renewal` | Remote, write accounts | Add a renewal date. | Unsupported. Changes recorded vehicle data. |
| `close_vehicle_renewal` | Remote, write accounts | Close a renewal (renewalId from get_vehicle_history): outcome completed when it was renewed, or cancelled when the date was entered in error or no longer applies. | Unsupported. Changes recorded vehicle data. |
| `correct_vehicle_odometer` | Remote, write accounts | Correct a wrong odometer reading (readingId from get_vehicle_history). | Unsupported. Changes recorded vehicle data. |
| `get_vehicle_due` | Remote, read and write accounts | List vehicle renewals and scheduled service that are overdue or due within the next days (default 30) or distance units (default 500), for one vehicle or all. | Member-safe read |
| `get_vehicle_history` | Remote, read and write accounts | Get one vehicle's odometer readings (including corrected ones), service and repair records, renewal dates and total recorded service cost per year and currency. | Member-safe read |
| `get_vehicle_vin` | Remote, read and write accounts | Reveal one vehicle's VIN to its owner or the owner's guardian. | Member-safe read. Only for the vehicle's owner or the owner's guardian. |
| `list_vehicles` | Remote, read and write accounts | List the household vehicles the signed-in person owns, manages for a child, or drives, with owner, drivers and latest odometer. | Member-safe read |
| `record_vehicle_odometer` | Remote, write accounts | Record an odometer reading. | Unsupported. Changes recorded vehicle data. |
| `record_vehicle_service` | Remote, write accounts | Record vehicle service. | Unsupported. Changes recorded vehicle data. |
| `remove_vehicle_driver` | Remote, write accounts | Remove a driver from a vehicle, ending their access to it. | Unsupported. Deletes data or revokes access. |
| `set_vehicle_vin` | Remote, write accounts | Save a vehicle's VIN, encrypted, or remove it by leaving vin blank. | Unsupported. Changes recorded vehicle data. |
| `void_vehicle_service` | Remote, write accounts | Void a mistaken service record (serviceId from get_vehicle_history). | Unsupported. Deletes data or revokes access. |

## Digital Wellness Lens

| Tool | Availability | Purpose | GuardianAI chat eligibility |
| --- | --- | --- | --- |
| `delete_usage_device` | Remote, write accounts | Permanently delete all stored app usage from one phone and disconnect it. | Unsupported. Deletes data or revokes access. |
| `get_app_usage` | Remote, read and write accounts | Foreground time per app or Android category over a period, largest first. | Member-safe read |
| `get_screen_time` | Remote, read and write accounts | Screen time by day and for the period, from an Android phone's usage statistics. | Member-safe read |
| `list_usage_devices` | Remote, read and write accounts | The Android phones reporting app usage for a person, with Usage Access state and last sync. | Member-safe read |

## Weather Lens

| Tool | Availability | Purpose | GuardianAI chat eligibility |
| --- | --- | --- | --- |
| `add_weather_location` | Remote, write accounts | Saves a named place (such as home, work or a trip) for weather, using decimal coordinates the person chose; they are rounded to about 100 metres. | Unsupported. Stores personal location data. |
| `get_weather_alerts` | Remote, read and write accounts | Gets active official National Weather Service alerts for a saved location, with source, last-updated time and a stale flag. | Side-effecting read. May send saved coordinates to the National Weather Service. |
| `get_weather_forecast` | Remote, read and write accounts | Gets the National Weather Service forecast (about seven days) for a saved location, in that location's time zone, with source, last-updated time and a stale flag. | Side-effecting read. May send saved coordinates to the National Weather Service. |
| `list_weather_locations` | Remote, read and write accounts | Lists the named weather locations you may use: your own and the household's shared ones. | Member-safe read |
| `remove_weather_location` | Remote, write accounts | Removes a saved weather location by name: your own, or a shared one if you are an adult. | Unsupported. Deletes data or revokes access. |

## Media Lens

| Tool | Availability | Purpose | GuardianAI chat eligibility |
| --- | --- | --- | --- |
| `add_to_watch_list` | Remote, write accounts | Adds a movie or show to the household's shared watch list. | Proposed write. An app could show the exact title and shared destination. |
| `list_watch_list` | Remote, read and write accounts | Lists the household's shared watch list, oldest first. | Member-safe read |
| `remove_from_watch_list` | Remote, write accounts | Removes one entry from the household's shared watch list, using its id from list_watch_list. | Unsupported. Deletes data or revokes access. |

## Smart Home Lens

Registered only when a Home Assistant address is approved ([setup](smart-home.md)). Control is off until the owner turns it on per light or plug, and no tool switches anything: a person confirms on a gateway page ([ADR-0023](adr/0023-smart-home-control-is-opt-in-per-device.md)). That confirmation is deliberately not a tool.

| Tool | Availability | Purpose | GuardianAI chat eligibility |
| --- | --- | --- | --- |
| `allow_smart_home_entity` | Remote, write accounts, Smart Home owner only | Owner only. Starts reading one Home Assistant entity and sets who may see it. | Privileged/operator-only. Configures entity access as the Smart Home owner. |
| `disconnect_home_assistant` | Remote, write accounts, Smart Home owner only | Owner only. Stops reading Home Assistant and deletes Sailfold's copy of the token. | Privileged/operator-only. Revokes the owner's provider connection. |
| `disable_smart_home_control` | Remote, write accounts | Turns control of one device off for everyone at once. For the owner or someone who may switch it. | Unsupported. Revokes device control for people who may switch it. |
| `enable_smart_home_control` | Remote, write accounts, Smart Home owner only | Owner only. Returns a link to confirm who may switch one light or plug. | Privileged/operator-only. Configures device control as the Smart Home owner. |
| `get_smart_home_control` | Remote, read and write accounts | Which lights and plugs you may switch, and the recent control log. | Member-safe read |
| `get_smart_home_history` | Remote, read and write accounts | Recorded history and numeric trend of one smart home entity. | Member-safe read |
| `get_smart_home_states` | Remote, read and write accounts | Current readings of the household's selected smart home entities that you may see: temperature, humidity, doors, leak sensors, energy, lights and so on. | Member-safe read |
| `get_smart_home_status` | Remote, read and write accounts | Reports whether Home Assistant is connected, when it was last read successfully and why not. | Member-safe read |
| `list_home_assistant_entities` | Remote, Smart Home owner only | Owner only. Lists the Home Assistant entities that could be shared with Sailfold, without their values. | Side-effecting read. Only for the configured Smart Home owner. Calls Home Assistant and returns entity names without their values, including entities not yet shared with Sailfold. |
| `remove_smart_home_entity` | Remote, write accounts, Smart Home owner only | Owner only. Stops reading one entity. | Privileged/operator-only. Changes which entities the owner has allowed. |
| `request_smart_home_action` | Remote, write accounts, people named for the device | Returns a link to confirm turning a light or plug on or off. It switches nothing itself. | Unsupported. Starts a separate physical-device confirmation workflow. |
| `start_home_assistant_connection` | Remote, write accounts, Smart Home owner only | Connects the household's Home Assistant (owner only, or replaces its token). | Privileged/operator-only. Requires the owner's connection setup. |
| `sync_smart_home` | Remote, write accounts, Smart Home owner only | Owner only. Reads the allowlisted entities now instead of waiting for the next automatic read. | Privileged/operator-only. Forces a provider refresh as the Smart Home owner. |

## Bills Lens

| Tool | Availability | Purpose | GuardianAI chat eligibility |
| --- | --- | --- | --- |
| `get_all_bills` | Host only (Bills stdio server) | Runs every configured bill source and returns a consolidated, JSON-encoded list of bills: name, amount due, due date, payment URL, and success/error status for each. | Privileged/operator-only. Runs provider sign-ins using host-held credentials. |
| `list_bill_history` | Remote, read and write accounts of adult household members; also on the Bills stdio server | Lists up to 250 recent stored household bill observations without contacting bill providers. Children and sign-ins not linked to a person are refused. | Member-safe read. Only for an adult household member. Reads stored observations. |

## Household timeline

`list_timeline_events` (Gateway only, read only) lists dated Health and Pets events in one chronological list. Events are built from the source records at query time and nothing extra is stored, so a correction shows at once, deleting a person's Health data removes their Health events, and each source record gives one event with a stable ID.

- Listed: Health encounters, appointments, immunizations, conditions, medication requests and statements, procedures, diagnostic reports, documents and allergies; Pets visits, vaccinations, medication start and end, and condition onset and resolution.
- Not listed: observations and pet measurements, undated records, superseded or refuted or entered-in-error records, and things that did not happen (cancelled or missed appointments, procedures not done, medications not taken).
- Access follows the source Lens: your own Health events, a child's as guardian, or a person's who shared them (sensitive records only if the share includes them); Pets events are visible to the household. Reading another person's events is logged.
- Filters: `person` (name, `me` or a pet's name), `domain`, `eventTypes`, `source`, `from`, `to`, `limit`, `oldestFirst`. Each event carries its provenance and the tool call that opens the source record. `truncated` says more matched. `relatedGroups` lists same-subject, same-day events and does not imply cause.
- Not covered: other Lenses, manually created events and grouping across days.
