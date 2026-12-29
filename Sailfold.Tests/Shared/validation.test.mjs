import assert from "node:assert/strict";
import { test } from "node:test";
import { emptyId, isUuid, uuidPattern } from "../../packages/shared/src/validation.ts";

test("a UUID is accepted in either case, and anything around or short of it is refused", () => {
  const id = "1a2b3c4d-1111-4222-8333-abcdefabcdef";
  assert.ok(isUuid(id));
  assert.ok(isUuid(id.toUpperCase()));
  assert.ok(isUuid(emptyId));
  for (const bad of [id.slice(1), id + "0", "x" + id, emptyId + "0", "-".repeat(36), "a".repeat(36), id.replaceAll("-", ""), id.replace("a", "g"), "", undefined, 7])
    assert.equal(isUuid(bad), false, String(bad));
  assert.ok(new RegExp("/pet/" + uuidPattern, "i").test("/pet/" + id));
});
