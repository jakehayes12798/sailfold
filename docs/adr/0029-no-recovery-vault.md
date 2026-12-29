# Sailfold does not store wallet recovery material

- Status: Accepted

## Context

A Recovery Vault was proposed (#153): an optional client-side encrypted backup of seed phrases, private keys and other wallet recovery material.

## Decision

Sailfold does not build a Recovery Vault and never stores wallet recovery material, encrypted or not. Household members use a paper or metal backup, or a password manager.

## Consequences

- Existing tools already cover the need, and no current demand for doing it in Sailfold is recorded ([ADR 0027](0027-prefer-simplicity-and-remove-obsolete-complexity.md)).
- A flaw in such a feature could lose funds permanently. It would also need security and legal reviews and long-term support for its backup format.
- The protection would hold only while the client code is genuine, which a self-built app cannot fully assure.
- The read-only crypto portfolio (#146) is a separate matter and is deferred, not rejected ([architecture](../architecture/crypto-portfolio-architecture.md)).
