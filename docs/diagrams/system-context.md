# System context

- **Status:** Implemented
- **Purpose / scope:** the clients, household host, optional local inference startup, external services and trust boundaries. External services other than sign-in are optional.
- **Source of truth:** [Gateway startup](../../Sailfold.Gateway/Program.cs), [architecture](../architecture.md), [MCP tools](../mcp-tools.md), [self-hosting](../adr/0003-self-hosted-by-the-household.md), [local AI unless opted in](../adr/0009-ai-is-local-unless-the-household-opts-in.md), [Ollama host task](../../scripts/manage-local-inference.ps1)

```mermaid
flowchart LR
  subgraph clients["Clients, outside the host"]
    Web["Web app in a browser"]
    Phone["Mobile app"]
    Assistant["AI assistant"]
  end
  Tunnel["Tailscale Funnel"]

  subgraph host["Household host"]
    Gateway["Gateway, loopback only: sign-in checks, access rules, API and MCP tools"]
    Lenses["Lenses, in the Gateway process"]
    Local["Local stdio Lens servers: Pets, Health, Bills"]
    LocalAI["Ollama, optional local model server"]
    Tasks["Windows Task Scheduler"]
    DB[("PostgreSQL")]
    Files[("Stored files, encrypted when a key is configured")]
  end

  subgraph external["External services"]
    OIDC["OIDC provider"]
    Secrets["Secrets Manager"]
    Services["Plaid, health systems, Gmail, National Weather Service"]
    Home["Home Assistant"]
    Push["Push services"]
    HostedAI["Hosted model for pet questions, when local chat is off and explicitly opted in"]
    Registry["Ollama model registry"]
    Senders["Webhook senders"]
    Billers["Bill provider websites"]
  end

  Web -->|"HTTPS, session cookie"| Tunnel
  Phone -->|"HTTPS, bearer token"| Tunnel
  Assistant -->|"HTTPS MCP, bearer token"| Tunnel
  Tunnel --> Gateway
  Senders -->|"signed webhooks, through the tunnel"| Tunnel
  Gateway --> Lenses
  Gateway -->|"loopback chat and selected-pet questions"| LocalAI
  Tasks -->|"starts a launcher at boot, which retries"| LocalAI
  LocalAI -.->|"operator-initiated model download"| Registry
  Gateway -.->|"token validation and web sign-in"| OIDC
  Gateway -.-> Secrets
  Gateway -.->|"wake-up notices"| Push
  Gateway -.->|"when opted in"| HostedAI
  Lenses --> DB
  Lenses --> Files
  Lenses -.-> Services
  Lenses -.-> Home
  Local -->|"host only tools"| DB
  Local --> Files
  Local -.->|"Bills refresh"| Billers
```

Dotted arrows are calls the Gateway or a Lens makes to a service off the path of a client request, and the model download Ollama makes when the operator asks for one. A hosted AI assistant is outside the household's boundary and receives whatever the tools it calls return.
