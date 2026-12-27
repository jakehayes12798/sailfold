# Crypto and Digital Assets Lens: architecture and dependency map

- Status: Draft, awaiting the owner's approval. None of this is built.
- Issue: #146. Recovery Vault design: [threat model](recovery-vault-threat-model.md) (#153).

## Boundaries

- Read only. No signing, sending, trading or withdrawal exists in any interface.
- Wallet connections never ask for or store seed phrases or private keys.
- The Recovery Vault is optional and shares no code path, table or tool with portfolio providers.
- Figures are observations with a source and a time. Insights are not investment advice.

## Placement

A new `Sailfold.Lens.Crypto` hosted in the Gateway ([ADR 0001](../adr/0001-one-gateway-with-in-process-lenses.md)), with its own schema in the household database ([ADR 0002](../adr/0002-one-database-per-household.md)).

- Access: each portfolio is owned by one Person. Others see it only through an explicit grant for a new crypto domain; membership gives nothing ([ADR 0006](../adr/0006-access-is-per-person.md)).
- Secrets: exchange API credentials go in the secrets manager; the database holds identifiers ([ADR 0004](../adr/0004-secrets-stay-on-the-host.md)).
- Provenance: every holding, transaction and price keeps its source and observation time ([ADR 0010](../adr/0010-facts-keep-their-provenance.md)).
- Clients: web, mobile and MCP offer the same read and connection features ([ADR 0007](../adr/0007-web-mobile-and-mcp-parity.md)).

## Domain model (#147)

| Entity | Key points |
|---|---|
| Portfolio | Belongs to one Person. Aggregates wallets. |
| Wallet | A logical wallet (hardware, software, exchange). Not tied to a chain. |
| WalletAccount | An address or exchange account on a Network. |
| Network | Stable chain identifier. Never assumes EVM. Unknown networks are allowed. |
| Asset | Network plus native marker or contract or mint identifier. Never identified by symbol. |
| Connection | Read access through one provider to one or more accounts. Revocable. |
| Holding | Account, asset, quantity, observed time, source. |
| Transaction | Normalized type and legs, plus the provider's own identifiers and raw reference. |
| Price | Asset, currency, value, time, source. |

The CAIP identifier standards are a candidate for network and asset identifiers; they were not reviewed for this draft.

Quantities: store the integer base units and the asset's decimals (for example PostgreSQL `numeric(78,0)`, C# `BigInteger`). C# `decimal` cannot hold every on-chain token amount.

## Providers (#148, #149)

Separate contracts by capability: discover accounts, read balances, read history, read positions. A provider declares what it supports. None has a method that changes anything.

- Kinds: chain adapters (node or RPC), indexer APIs, exchange APIs.
- Each handles paging, rate limits, retries, checkpoints and cancellation, and reports health and freshness.
- Exchange credentials are rejected if the exchange reports trade or withdrawal permission. Where it cannot report permissions, warn and require confirmation.
- Connection fields reject text that looks like a seed phrase or private key, without echoing or logging it.
- Sending an address to a third-party service links that address to the household's network. Each external provider is opt-in, with the disclosure shown first. An extended public key reveals every derived address and is treated as sensitive.
- No paid provider without a separate decision.

## Valuation, aggregation and analytics (#150 to #152)

- A missing price is "unavailable", never zero. A stale price is labelled with its time. Totals say what they leave out.
- Unknown and unsolicited tokens are kept and marked, and left out of totals by default.
- The same on-chain account seen through two connections counts once, keyed by network, address and asset. Exchange balances are separate accounts.
- A transfer between two accounts in one portfolio is internal. Match on transaction identifier or the exchange's withdrawal reference; leave uncertain cases unmatched and say so.
- Imports are idempotent. A failed sync keeps the last good data.
- Insights are fixed rules with visible evidence, such as concentration or stale connections.

## Dependency map

```mermaid
flowchart TD
  A[#146 this architecture] --> M[#147 domain model]
  M --> P[#148 provider contracts]
  M --> V[#150 assets and prices]
  P --> C[#149 connections]
  C --> G[#151 aggregation]
  V --> G
  G --> I[#152 analytics]
  A --> D[#153 vault threat model]
  D --> E[#154 encrypted backups]
  E --> F[#155 vault experience]
```

Suggested order (opinion): #147, then #148 and #150 in parallel, then #149, #151, #152. Start the vault only after its reviews, and treat it as optional.

## Decisions for the owner

1. Approve the boundaries, placement and dependency order?
2. Which networks and exchanges come first?
3. Which price and chain data sources are acceptable, given that free tiers have terms and limits and see the addresses queried? None have been evaluated.
4. Is portfolio data owner-only by default with grants, as proposed, and may guardians see a child's?
5. Should tax or cost-basis reporting be out of scope? This draft leaves it out.
