# Sailfold

Sailfold is a private record keeper a household runs for itself. It keeps health, pet, finance, vehicle and other household records in one place, with each person's access decided on the household's own machine. You reach it from a web app, an Android app, or an AI assistant through the Model Context Protocol (MCP).

Sailfold was called GuardianEye. A few identifiers that stored files and the identity provider depend on keep the old name; see [Moving a host to the Sailfold names](docs/rename-to-sailfold.md).

It is a personal project, published for portfolio review. The source is visible, but all rights are reserved: see [LICENSE](LICENSE). No real household data is stored in this repository.

## What is in it

One Gateway serves the web app, the mobile app and MCP, and hosts the Lenses, one per life domain.

| Lens or feature | What it does |
|---|---|
| Health | Imports and keeps FHIR R4 records, lab results and orders, reminders, sharing, and connections to health systems |
| Pets | Visits, vaccinations, medications, measurements, documents, and reviewed extraction from clinic PDFs |
| Finance | Bank balances and transactions through Plaid, recurring charges, and liabilities from reviewed credit reports |
| Bills | Stored bill history in the Gateway; live provider refresh in a separate local MCP server |
| Vehicles | Odometer, service history and renewal dates |
| Mail | Read-only Gmail search; no message content is stored |
| Goals and Coordination | Personal goals and habits, and household commitments |
| Digital Wellness | Screen time uploaded from a member's Android phone |
| Weather | Forecasts and alerts from the US National Weather Service |
| Smart Home | Optional Home Assistant states, read-only unless the owner turns on confirmed control of a light or plug; not verified against a real hub |
| Media | A shared household watch list |
| Call recordings | Encrypted audio kept with the person or pet it concerns, with local transcription |

[The MCP tool surface](docs/mcp-tools.md) lists every tool and where it can be called. [The capability matrix](docs/capability-matrix.md) shows what the web, Android and iOS apps offer. iOS code is shared with Android and has not been verified on a device.

## Architecture

<!-- repo-diagram:start -->
```mermaid
flowchart TD
    Clients["AI assistants"] -->|"HTTPS MCP /mcp"| Gateway
    Browser["Web app (web/)"] -->|"HTTPS, session cookie"| Gateway
    Phone["Mobile app (mobile/)"] -->|"HTTPS"| Gateway

    subgraph GatewayProcess["Sailfold.Gateway process"]
        Gateway["Authenticated Gateway"]
        Lenses["Pets, Health, Finance, Mail, Goals, Vehicles,\nCoordination, Wellness, Weather and Media Lenses"]
        SmartHome["Optional Smart Home Lens"]
        BillHistory["Bill history"]
        Gateway --> Lenses
        Gateway -->|"when configured"| SmartHome
        Gateway --> BillHistory
    end

    Lenses --> PostgreSQL[("PostgreSQL, one database per household")]
    BillHistory --> PostgreSQL
    SmartHome --> PostgreSQL
    Lenses --> External["Bank, health system, mail and weather services"]
    SmartHome -->|"REST and WebSocket reads; opt-in light and plug control"| HomeAssistant["Home Assistant"]
    BillsClient["Local MCP client"] -->|"stdio"| Bills["Standalone Bills Lens"]
    Bills --> BillHistory
    Bills --> Providers["Bill provider websites"]
```
<!-- repo-diagram:end -->

## Privacy boundary

The database, documents and provider credentials stay on the household's host. Only the authenticated HTTPS endpoint is meant to be reachable from outside. A hosted AI assistant receives whatever the tools it calls return, so keeping records at home does not keep those replies local. See [SECURITY.md](SECURITY.md).

## Get started

To try it on a developer machine with no accounts, follow [Run it locally](docs/quickstart-local.md).

Sailfold is designed to be self-hosted. These guides document how that works and do not grant permission to run it. Start with the [Windows quickstart](docs/quickstart.md) or the [Linux quickstart](docs/quickstart-linux.md), then:

- [Operations](docs/operations.md) and [configuration](docs/configuration.md)
- [Restore and migrate](docs/restore-and-migrate.md)
- [Web app](docs/web-app.md) and [mobile setup](docs/mobile-setup.md)
- [Events from your apps](docs/webhooks.md)
- [Read your own database by hand](docs/database-by-hand.md), without any AI service

## Learn more

- [CONTEXT.md](CONTEXT.md): the project's terms
- [Architecture](docs/architecture.md) and [decision records](docs/adr/README.md)
- [ROADMAP.md](ROADMAP.md): ideas that are not built
- [CONTRIBUTING.md](CONTRIBUTING.md): how the project is built and tested
