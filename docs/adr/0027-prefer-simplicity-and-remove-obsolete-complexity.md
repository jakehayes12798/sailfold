# Prefer simplicity and remove obsolete complexity

- Status: Accepted

## Context

Software accumulates complexity over time: compatibility paths, legacy routes, duplicate implementations, speculative abstractions, unused probes, and layers that once served a purpose but no longer do.

Keeping every historical path working can make a small feature disproportionately expensive to maintain. A handful of useful lines should not require hundreds or thousands of lines of scaffolding when a simpler implementation can meet the actual requirements. Compatibility is valuable when it serves real consumers; it is not an end in itself.

Sailfold is maintained to serve its current, supported use cases and to remain understandable and adaptable. It should not be burdened indefinitely by hypothetical future needs or integrations that nobody uses.

## Decision

Sailfold favors the simplest architecture that satisfies current, demonstrated requirements. Complexity must have a clear purpose and an owner; it is not preserved merely because it already exists.

- Prefer direct, cohesive implementations over unnecessary layers, wrappers, duplicate pathways, and speculative abstractions.
- Remove obsolete, unused, experimental, or unsupported code when it no longer provides clear value. This includes routes, API shapes, integrations, adapters, configuration, probes, tests, and documentation that exist only to support removed behavior.
- Backward compatibility is not mandatory for unsupported or obsolete behavior. Sailfold may intentionally break an integration, route, or contract that is no longer supported, even when that causes a temporary disruption, if replacing it produces a materially simpler and more maintainable system.
- When a behavior or integration is being retired, mark it **Obsolete** in the relevant documentation, issue, or code where appropriate. State what is replacing it (if anything), what will stop working, and the planned removal point. Obsolete is a retirement signal, not a promise to maintain the old path indefinitely.
- Before removing a path, make a proportionate effort to identify known active consumers and dependencies. Update supported first-party consumers and documentation. If a known active consumer is intentionally being left behind, make that trade-off explicit rather than silently assuming it is unused.
- Do not add compatibility shims, dual-write paths, fallback implementations, or migration layers solely to avoid a breaking change to obsolete or unsupported consumers. Add them only when a real, supported requirement justifies their cost.
- Prefer a clean replacement over indefinitely layering new behavior on top of an implementation that is fundamentally no longer suitable.
- Preserve data and meet security, privacy, legal, and explicit retention obligations. Simplifying application code does not justify careless data loss or bypassing required safeguards.
- Keep tests aligned with supported behavior. Remove tests for retired contracts along with the implementation, while retaining or adding coverage for the replacement and any required migration.
- Communicate breaking changes in the appropriate release notes, issue, or operator documentation when there are affected users or deployments. The amount of ceremony should be proportional to the actual impact.

The goal is not minimal line count at any cost. The goal is the smallest understandable solution that reliably meets the requirements we actually intend to support.

## Consequences

- Sailfold may deliberately remove obsolete interfaces and integrations rather than carrying compatibility code forever.
- A deployment or external integration may need to be updated, and a short period of disruption may be accepted when the long-term reduction in complexity justifies it.
- Contributors should verify known consumers and clearly describe intentional breakage, but should not treat every historical path as a permanent contract.
- Architecture reviews should ask whether each layer, abstraction, and compatibility path earns its ongoing maintenance cost.
- Some complexity remains necessary where it protects data, security, correctness, or a demonstrated supported use case. Simplicity is a design constraint, not an excuse to skip those responsibilities.
