// The apps take shared wording from packages/shared rather than keeping their own copy of the rule.
import { test } from "node:test";
import assert from "node:assert/strict";
import { readdirSync, readFileSync } from "node:fs";

const root = new URL("../../", import.meta.url);
// The literal parts of careWords (petCare.ts) and needsHeading (attention.ts).
const copies = ["Overdue by", "Due today", "Nothing needs you today", "need you"];

test("neither app writes its own due or needs-you wording", () => {
  for (const source of ["web/src/", "mobile/src/"]) {
    const directory = new URL(source, root);
    for (const file of readdirSync(directory, { recursive: true }).filter((name) => /\.tsx?$/.test(name))) {
      // Comments may quote the wording.
      const text = readFileSync(new URL(file.replaceAll("\\", "/"), directory), "utf8").replace(/\/\*[\s\S]*?\*\/|^\s*\/\/.*$/gm, "");
      for (const words of copies)
        assert.ok(!text.includes(words), `${source}${file} writes "${words}". Use careWords or needsHeading from packages/shared.`);
    }
  }
});
