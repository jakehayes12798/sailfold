import assert from "node:assert/strict";
import { test } from "node:test";
import { isUuid, uuidPattern } from "../../packages/shared/src/validation.ts";

test("a UUID is accepted in either case, and anything around or short of it is refused", () => {
  const id = "1a2b3c4d-1111-4222-8333-abcdefabcdef";
  assert.ok(isUuid(id));
  assert.ok(isUuid(id.toUpperCase()));
  for (const bad of [id.slice(1), id + "0", "x" + id, id.replaceAll("-", ""), id.replace("a", "g"), "", undefined, 7])
    assert.equal(isUuid(bad), false, String(bad));
  assert.ok(new RegExp("/pet/" + uuidPattern, "i").test("/pet/" + id));
});
