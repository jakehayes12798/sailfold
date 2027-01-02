# Health records: getting data in

Files, portal connections, lab results and lab orders. Records follow [FHIR R4](adr/0013-health-records-follow-fhir-r4.md); see [how a file becomes sourced facts](diagrams/data-ingestion-and-provenance.md). Keep provider names, tenant endpoints and registration details in private configuration.

## Import files

Put a file in `<DocumentRoot>\Pending` and ask the local assistant (Health Lens) to import it for the right person and provider. Register the provider first with `add_health_provider`; mark a provider `sensitive` when everything from it should be. A FHIR bundle (`.json`) becomes records; PDFs, XML and other files are kept as documents. A changed record becomes a new version and nothing is overwritten. File import tools are host only.

A portal download or a records request to the provider works everywhere and needs no approval.

## Providers

`list_health_providers` takes `nameContains`, `kind` and `connectedOnly`. Test-looking entries are hidden unless `includeTestEntries` is set. The provider list is shared by the whole household, so another member can find a system and connect to it; being listed does not mean you or anyone you can see has records there. Sensitive providers are listed only to someone who may see their sensitive records. A near-miss provider name is never guessed; the error lists candidates. `merge_health_providers` and `delete_health_provider` are host only and report their effect until `confirm=true`.

## Sensitive records

A share leaves out sensitive records unless it says otherwise ([ADR-0006](adr/0006-access-is-per-person.md)). A record is classed sensitive when any of these apply; [the rules](../Sailfold.Lens.Health/Services/SensitivityRules.cs) hold the exact codes and words.

- Its provider is marked `sensitive`, or it was imported or entered as sensitive.
- Any coding in it, in any position and including contained resources, is on the ICD-10, SNOMED CT or LOINC lists for mental health, substance use, reproductive health, HIV and sexually transmitted infections, or genetics, on the ICD-9-CM diagnosis list for the same categories, in the CPT ranges for psychiatry, molecular pathology, maternity care, contraception, sterilisation, fertility, pregnancy testing, obstetric ultrasound or tests for HIV and sexually transmitted infections, mental and substance use screening, drug testing, genetic counseling or proprietary laboratory analyses, in the HCPCS ranges for those services and medicines, or is an RxNorm code for a listed substance use treatment medicine. A condition's evidence is read too. A `urn:oid:` system name is read the same as its URL.
- Its name, category, note type or list entry uses wording for one of those, or it names a listed psychiatric, ADHD, sleep, addiction, HIV or contraceptive medicine.
- It is a medication record that gives a medicine only as a code, with no name.
- It carries a restricted FHIR `meta.security` or `securityLabel` code.

Before applying expanded rules to existing records, run the Health Lens with `--preview-reflag-sensitive`. It shows an aggregate count that includes affected versions and source documents, without saving changes. Review the count before running `--reflag-sensitive`, which only raises sensitivity. Broad inherited-condition ICD families such as G12 and E74 are intentionally conservative and need clinical review.

A file that holds a sensitive entry has its document entry classed sensitive too. These rules can miss records: SNOMED CT and LOINC codes match only as listed (the lists do not hold every code in a category), vaccine codes are not read, and text inside a PDF or other attachment is not read. Review before sharing, and mark what they miss with `sensitive` on `import_health_file`, `import_lab_results` or a self-reported entry. A level is never lowered by these tools.

Importing a file as sensitive, or a C-CDA document that is restricted or has a sensitive type or title, covers every entry read from it, including entries already stored. Marking or correcting a record also raises its earlier versions.

After updating, run the published Health Lens once with `--reflag-sensitive` to apply the current rules to records already stored, then once with `--reimport-documents`: a C-CDA document's confidentiality code, type and title are only in the file, so re-flagging alone cannot see them.

## Connect a health system

The administrator first [configures the system](configuration.md#opt-in-to-a-health-system). Then:

1. Ask for `list_connectable_health_systems`. The provider must already exist.
2. Ask to connect the record. The assistant calls `start_health_connection` and returns a one-use link (about 10 minutes). The patient or guardian who asked opens it in a browser [signed in to the web app](web-app.md) as themself, checks whose record it names and signs in to the portal. Opened any other way it connects nothing. A connection keeps its patient: signing in a different one later changes nothing until the connection is disconnected.
3. Check status with `list_health_providers` or `--health-status`; failures are in the Gateway log.

On the host, the same can be done with the published Health Lens: `--health-connect --health-base <FHIR address> --person "Name" --provider "Name"`, adding `--health-secret-id` for a confidential client. When the address matches a configured system, its client id, public-client setting, secret and trusted authorization host apply as they do from chat. `--health-sync-all` refreshes every connection, and `scripts\sync-health-connections.ps1 -Register` schedules it daily. Some systems retire a refresh token on each use and limit unused sign-ins, so a connection that cannot refresh is marked needs-reconnect until the person signs in again. Test with synthetic sandboxes only; do not connect a sandbox as household data.

Access depends on each health system enabling patient apps. A vendor's public capability does not show that a particular tenant works.

## Disconnect a health system

The person, or their active guardian, can remove one connection that is wrong or stuck with `disconnect_health_connection` (never someone holding only a share). Call it first without `confirm` to see the effect and get a `previewCode`; the phone and web apps use `prepare_sailfold_action` with the `connectionId` from `list_health_providers`, then `confirm_sailfold_action`. In those apps, choose **Disconnect** beside the connection (the web app's Health Lens, or Connections on the phone). The button is shown only where `list_health_providers` says `canDisconnect`.

Disconnecting destroys the saved sign-in, removes the connection and cancels pending sign-in links for it. It is refused while a sync runs. If the sign-in cannot be destroyed, the connection shows `disconnecting` and is no longer synced; repeat the call to finish. Imported records, documents, reminders, the provider and the history stay, and only `delete_health_data` removes records. Sailfold does not revoke access at the health system, so also remove it in the patient portal. A new connection afterwards may name any patient.

As with other previews, a `previewCode` shows that a preview was made, not that a person approved it.

## Host commands

Run the published Health Lens with these on the host. `--reflag-sensitive` applies the current sensitivity rules to stored records and only ever raises them (`--reflag-medications` is its old name). `--reimport-documents` runs stored XML documents through the current mapper again. `--check-health` exits 0 when the Lens can reach its database.

`--health-sync` signs in once and imports your own record. Without `--health-base` it uses Epic's sandbox, which holds made-up patients and needs `--dry-run`. The sandbox reads `Sailfold:HealthSystems:NonProdClientId` and `SandboxClientSecretId`; add `--save-sample <path>` to keep the records as a FHIR bundle.

## Lab results from a report

Ask the assistant to read a report and call `import_lab_results`. The first call only previews; check every row against the report, correct, then confirm. Values, units, ranges, flags and dates are stored as printed, with LOINC only when printed. Commentary and scores are not results. A result is identified by provider, test name, collection date and specimen number, so resending adds nothing and a changed row becomes a new version. Withdraw a wrong row with `enteredInError`; history is kept. Reading a report in an AI chat sends it to that service, so rows can also be typed by hand. A report can be kept as a document with `import_health_file`.

## Lab orders

An order is a FHIR `ServiceRequest`. Enter one from a requisition with `add_self_reported_health_fact`, or import it in a FHIR bundle. `get_lab_orders` shows status, history, preparation, linked results and follow-up state; status is `unknown` unless stated. A result links to an order only through its own reference, never by name. A missing order does not mean none was placed. Follow-up reminders are local and do not change the order. Live connections do not request orders, and imported orders are superseded by a later `entered-in-error` version, not deleted.

## Phone summaries

Android can collect Health Connect summaries on the phone; see [the decision](adr/0015-collect-health-summaries-on-the-phone.md). Not verified on a device.
