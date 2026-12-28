# Health records: getting data in

Files, portal connections, lab results and lab orders. Records follow [FHIR R4](adr/0013-health-records-follow-fhir-r4.md). Keep provider names, tenant endpoints and registration details in private configuration.

## Import files

Put a file in `<DocumentRoot>\Pending` and ask the local assistant (Health Lens) to import it for the right person and provider. Register the provider first with `add_health_provider`; mark a provider `sensitive` when everything from it should be. A FHIR bundle (`.json`) becomes records; PDFs, XML and other files are kept as documents. A changed record becomes a new version and nothing is overwritten. File import tools are host only.

A portal download or a records request to the provider works everywhere and needs no approval.

## Providers

`list_health_providers` takes `nameContains`, `kind` and `connectedOnly`. Test-looking entries are hidden unless `includeTestEntries` is set. A near-miss provider name is never guessed; the error lists candidates. `merge_health_providers` and `delete_health_provider` are host only and report their effect until `confirm=true`.

## Connect a health system

The administrator first [configures the system](configuration.md#opt-in-to-a-health-system). Then:

1. Ask for `list_connectable_health_systems`. The provider must already exist.
2. Ask to connect the record. The assistant calls `start_health_connection` and returns a one-use link (about 10 minutes) that the patient or guardian opens to sign in.
3. Check status with `list_health_providers` or `--health-status`; failures are in the Gateway log.

On the host, the same can be done with the published Health Lens: `--health-connect --health-base <FHIR address> --person "Name" --provider "Name"`, adding `--health-secret-id` for a confidential client. `--health-sync-all` refreshes every connection, and `scripts\sync-health-connections.ps1 -Register` schedules it daily. Some systems retire a refresh token on each use and limit unused sign-ins, so a connection that cannot refresh is marked needs-reconnect until the person signs in again. Test with synthetic sandboxes only; do not connect a sandbox as household data.

Access depends on each health system enabling patient apps. A vendor's public capability does not show that a particular tenant works.

## Host commands

Run the published Health Lens with these on the host. `--reflag-medications` raises existing psychiatric, ADHD and sleep medication records to sensitive. `--reimport-documents` runs stored XML documents through the current mapper again. `--check-health` exits 0 when the Lens can reach its database.

`--health-sync` signs in once and imports your own record. Without `--health-base` it uses Epic's sandbox, which holds made-up patients and needs `--dry-run`. The sandbox reads `Sailfold:HealthSystems:NonProdClientId` and `SandboxClientSecretId`; add `--save-sample <path>` to keep the records as a FHIR bundle.

## Lab results from a report

Ask the assistant to read a report and call `import_lab_results`. The first call only previews; check every row against the report, correct, then confirm. Values, units, ranges, flags and dates are stored as printed, with LOINC only when printed. Commentary and scores are not results. A result is identified by provider, test name, collection date and specimen number, so resending adds nothing and a changed row becomes a new version. Withdraw a wrong row with `enteredInError`; history is kept. Reading a report in an AI chat sends it to that service, so rows can also be typed by hand. A report can be kept as a document with `import_health_file`.

## Lab orders

An order is a FHIR `ServiceRequest`. Enter one from a requisition with `add_self_reported_health_fact`, or import it in a FHIR bundle. `get_lab_orders` shows status, history, preparation, linked results and follow-up state; status is `unknown` unless stated. A result links to an order only through its own reference, never by name. A missing order does not mean none was placed. Follow-up reminders are local and do not change the order. Live connections do not request orders, and imported orders are superseded by a later `entered-in-error` version, not deleted.

## Phone summaries

Android can collect Health Connect summaries on the phone; see [the decision](adr/0015-collect-health-summaries-on-the-phone.md). Not verified on a device.
