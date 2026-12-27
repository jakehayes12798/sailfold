# GuardianEye terms

GuardianEye is a household record keeper that a household runs for itself. This file is the glossary. Decisions are in [docs/adr](docs/adr/README.md).

## System

GuardianEye:
The product as a whole: the Lenses behind one Gateway, the web app, the mobile app and the MCP tools.
Avoid: hub

Household node:
The household's own host and system of record. It runs the Gateway and PostgreSQL, keeps documents and provider credentials, and makes every access decision.

Gateway:
The one authenticated entry point. It signs callers in, hosts the Lenses in its own process and serves the web app, the mobile API and MCP.

Lens:
The part of GuardianEye for one life domain, such as Health, Pets or Finance. A Lens owns its data and its access rules.

Source:
An adapter inside a Lens for one provider or account. Each Lens defines its own; there is no shared source interface.

Provider connection:
An authenticated external account used to retrieve data. It can expose records for more than one data subject.

Sailfold.Core:
Shared infrastructure for configuration, secret resolution, logging and narrow cross-cutting contracts.

## People and records

Household:
The unit that owns one database and one document store. Membership alone does not grant access to another adult's records.

Caller:
The signed-in person making a request, identified by the issuer-qualified OIDC subject.

Person:
A human in the household's records. The caller's identity is distinct from the person whose records are read.

Data subject:
The person, pet or household a record belongs to. "My records" resolves from the caller's linked Person.

Guardian:
A person with narrowly defined authority over another person's records, such as a parent for a child.

Grant:
Explicit, revocable permission from one person to another for a domain or category of records.

Pet:
An animal in the household's records, visible to the household.

Vehicle:
A household vehicle owned by one Person, who may add drivers. Its records follow the owner's access.

Attached media:
A copy of a photo or video a member picked, kept on one record or on its data subject. Whoever can see that record or subject can see it.
Avoid: library photo, synced photo

Profile photo:
The attached photo that stands for a person or pet. A pet's is shared by the household; a person's is seen only by them, their guardians and those they share with.
Avoid: avatar

Call recording:
Stored audio of a phone call, kept with the person or pet it concerns. Recordings have their own access domain.

Fact claim:
What one source says about a fact. Conflicting claims are kept with their provenance.

FHIR:
HL7 FHIR R4 (4.0.1), the model for health data only. Bills, finance and pets have their own models.

## Planning

Goal:
One person's measurable target per day, week or month. A habit is a daily or repeating goal. A check-in is what the person says they did on a date; corrections add entries and never overwrite.
Avoid: task, streak (a streak is derived from check-ins)

Commitment:
A household obligation with one owner, a visibility, a status and an optional due date.
