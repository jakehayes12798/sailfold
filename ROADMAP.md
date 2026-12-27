# Roadmap

Draft. Ideas worth pursuing, none of them promised or scheduled. Everything here is planned or under consideration, not built.

## Connecting a household's own apps

- A connected-services link (planned): the web app links to other services the household runs.
- Webhooks (planned): those services send events to GuardianEye, and GuardianEye can notify them, without either side reading the other's database.

## Household intelligence

- Cross-domain questions with explicit source, freshness and partial-result markers, so a missing Lens is never read as "nothing found".
- More proactive checks, each a fixed rule with evidence, quiet hours and deduplication.
- Longitudinal views: what changed, when, from which source, and what is still believed true.
- Finer sharing: narrower and time-limited grants, with a per-person review of who saw what.
- More actions an assistant can prepare and a person confirms, reversible ones first.

## Crypto and digital assets

A possible Crypto Lens tracking holdings, positions and risk. Two rules constrain any future work: wallet and exchange connections are read-only (never signing, moving assets or holding seed phrases or private keys), and access reuses household authorization. A public address never implies ownership or permission to view.

## Platform

Shared contracts between Lenses, user-defined rules and risk warnings, better observability and separated environments.

## Hosted sign-up

A hosted sign-up service is a future idea; households self-host today. It would need security and legal review first. It must not let the operator read household data, it would never include the admin database viewer, and each household would choose its own administrator.

## Hosted chat

Chat uses a local model. A household opting into a hosted AI service with its own account, after being told what is sent, is planned; hosted chat is not built.
