# .NET naming and code organization

Applies to new projects and code touched by a change. Do not make rename-only changes to meet it. `.editorconfig`, analyzers and compiler settings are the executable baseline; this file covers what they do not.

## Projects and namespaces

- Root names at `GuardianEye` and name a project for its owner and responsibility, such as `Sailfold.Lens.Pets` or `Sailfold.Lens.Bills.History`. Avoid `Common`, `Utils` and `Helpers`.
- Keep project, assembly and root namespace names aligned. Use file-scoped namespaces that follow ownership, not every folder.
- Keep implementation details out of public contract namespaces. Project references and visibility enforce boundaries, not folders.

## Types and members

- PascalCase for types, public and internal members, constants and enum members; camelCase for parameters and locals; `_camelCase` for private instance fields. Interfaces start with `I`.
- Name types for the domain concept or responsibility. Avoid `Manager`, `Processor` and `Helper` when a precise name exists.
- Capitalize acronyms as words (`HttpClient`, `UuidParser`). Avoid other abbreviations.
- Booleans read as predicates (`IsArchived`, `CanShare`). Awaitable methods end in `Async`.
- Use records for immutable data and classes for identity-bearing or behavior-rich objects.

## Files and contracts

- One primary public type per file, named after it. Group folders by domain responsibility.
- Do not hand-edit generated files.
- Contract names state the consumer-facing meaning and stay free of persistence and provider types. Queries ask, commands request an action, events say something happened. Do not put version suffixes on type names.

## Tests

- Test classes are the subject followed by `Tests`; method names state the scenario and expected result.
- Use synthetic fixtures. Names never expose real data or identifiers.
