import test from "node:test";
import assert from "node:assert/strict";
import {
  blankService,
  moveService,
  saveService,
  serviceWritten,
  toggleService,
} from "../../packages/shared/src/services.ts";

const service = (id, name, enabled = true) => ({
  id, name, subtitle: "", url: "https://apps.example.test", icon: "app", enabled,
});

test("a save adds without an id, edits with one, and never sends the enabled flag", () => {
  const values = { name: "Books", subtitle: "", url: "", icon: "books" };
  assert.deepEqual(saveService(values), { tool: "add_connected_service", args: values, done: "Added Books." });
  assert.deepEqual(saveService({ ...values, id: "1", enabled: false }), {
    tool: "update_connected_service",
    args: { id: "1", ...values },
    done: "Saved Books.",
  });
  assert.equal(blankService.id, undefined);
});

test("disabling, enabling and moving send only the change", () => {
  assert.deepEqual(toggleService(service("1", "Books")), {
    tool: "update_connected_service", args: { id: "1", enabled: false }, done: "Books is now hidden.",
  });
  assert.equal(toggleService(service("1", "Books", false)).args.enabled, true);
  const list = [service("1", "A"), service("2", "B"), service("3", "C")];
  assert.deepEqual(moveService(list, 2, -1).args, { ids: ["1", "3", "2"] });
  assert.deepEqual(moveService(list, 0, 1).args, { ids: ["2", "1", "3"] });
});

test("a repeated add is reported as nothing added", () => {
  const write = saveService({ ...blankService, name: "Books" });
  assert.equal(serviceWritten({ alreadyListed: true }, write), "It was already listed, so nothing was added.");
  assert.equal(serviceWritten({}, write), "Added Books.");
  assert.equal(serviceWritten(null, write), "Added Books.");
});
