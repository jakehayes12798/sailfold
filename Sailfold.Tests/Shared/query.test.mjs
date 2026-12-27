import { test } from "node:test";
import assert from "node:assert/strict";
import { AccessError, GatewayError } from "../../packages/shared/src/client.ts";
import { loadQuery } from "../../packages/shared/src/query.ts";

const states = async (failure) => {
  const published = [];
  loadQuery(
    () => Promise.reject(failure),
    (data) => [data],
    (state) => published.push(state),
  );
  await new Promise((resolve) => setImmediate(resolve));
  return published.at(-1);
};

test("a refusal is marked denied, and another failure is not", async () => {
  assert.deepEqual(await states(new AccessError("Synthetic refusal.")), { error: "Synthetic refusal.", denied: true });
  assert.deepEqual(await states(new GatewayError("Synthetic failure.")), { error: "Synthetic failure." });
});
