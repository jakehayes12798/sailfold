// The privacy notice both apps show, and what has to stay true for it to be honest.
import test from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { privacyNotice } from "../../packages/shared/src/privacy.ts";

const read = (path) => readFileSync(new URL(`../../${path}`, import.meta.url), "utf8");

test("the notice names who can read records and does not call chats private", () => {
  assert.match(privacyNotice, /person who runs this Sailfold can read the records it stores/);
  assert.match(privacyNotice, /does not save your chats/);
  assert.match(privacyNotice, /AI service you use may keep them/);
  assert.doesNotMatch(privacyNotice, /private|cannot|never|only you/i);
});

test("both apps show the shared notice instead of their own copy", () => {
  for (const path of ["web/src/components.tsx", "mobile/src/Settings.tsx"]) {
    assert.match(read(path), /@sailfold\/shared\/privacy/, path);
    assert.match(read(path), /\{privacyNotice\}/, path);
  }
});

test("hosted pet Ask asks the provider not to store, and tool arguments are not logged", () => {
  assert.match(read("Sailfold.Gateway/HostedPetModel.cs"), /store = false/);
  assert.match(read("Sailfold.Gateway/GatewayToolFilters.cs"), /Arguments and results are deliberately not logged/);
});
