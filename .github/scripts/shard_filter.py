#!/usr/bin/env python3
"""Prints the `dotnet test --filter` expression for one CI test shard.

Reads `dotnet test --list-tests` output on stdin, so every discovered test class lands in exactly one shard.
"""
import sys

PREFIX = "Sailfold.Tests."


def class_counts(listing):
    """Counts the listed tests of each test class. Theory arguments are ignored."""
    counts = {}
    for line in listing.splitlines():
        name = line.strip().split("(", 1)[0]
        if line.startswith("    ") and name.startswith(PREFIX):
            test_class = name.rsplit(".", 1)[0]
            counts[test_class] = counts.get(test_class, 0) + 1
    return counts


def split(counts, shards):
    """Gives each class, largest first, to the shard that has the fewest tests so far."""
    groups = [[] for _ in range(shards)]
    totals = [0] * shards
    for test_class in sorted(counts, key=lambda c: (-counts[c], c)):
        lightest = totals.index(min(totals))
        groups[lightest].append(test_class)
        totals[lightest] += counts[test_class]
    return groups


def shard_filter(listing, index, shards):
    """Returns the filter for shard `index`, counted from 1."""
    if not 1 <= index <= shards:
        raise ValueError(f"Shard {index} is outside 1 to {shards}. Fix the matrix in .github/workflows/ci.yml.")
    counts = class_counts(listing)
    if len(counts) < shards:
        raise ValueError(
            f"Found {len(counts)} test classes starting with '{PREFIX}' for {shards} shards. "
            "Check the `dotnet test --list-tests` output in this step's log."
        )
    # The trailing dot keeps `FooTests.` from also matching `FooTestsExtra`.
    return "|".join(f"FullyQualifiedName~{c}." for c in split(counts, shards)[index - 1])


if __name__ == "__main__":
    try:
        print(shard_filter(sys.stdin.read(), int(sys.argv[1]), int(sys.argv[2])))
    except (ValueError, IndexError) as error:
        sys.exit(f"Could not pick the test shard: {error} Usage: shard_filter.py <shard> <shards> < listing")
