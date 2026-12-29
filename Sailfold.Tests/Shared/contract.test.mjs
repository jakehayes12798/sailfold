// Holds the shared package to the Gateway's source, so a renamed or newly restricted tool fails here.
import test from "node:test";
import assert from "node:assert/strict";
import { readdirSync, readFileSync } from "node:fs";
import { capabilities, capabilityMatrix } from "../../packages/shared/src/capabilities.ts";
import { views } from "../../packages/shared/src/lensViews.ts";
import { people } from "../../packages/shared/src/dashboard.ts";
import { petDetails } from "../../packages/shared/src/petDetails.ts";

const root = new URL("../../", import.meta.url);
const read = (path) => readFileSync(new URL(path, root), "utf8").replaceAll("\r\n", "\n");

const csharp = readdirSync(root, { withFileTypes: true })
  .filter((entry) => entry.isDirectory() && /^Sailfold\.(Gateway$|Core$|Lens\.)/.test(entry.name))
  .flatMap((entry) =>
    readdirSync(new URL(entry.name + "/", root), { recursive: true })
      .filter((file) => file.endsWith(".cs") && !/(^|[\\/])(bin|obj)[\\/]/.test(file))
      .map((file) => read(entry.name + "/" + file.replaceAll("\\", "/"))),
  );

// Tool names are declared as literals or as constants such as `Name = ListTool`.
const constants = new Map();
for (const source of csharp)
  for (const [, name, value] of source.matchAll(/const string (\w+)\s*=\s*"([a-z_]+)"/g))
    constants.set(name, [...(constants.get(name) ?? []), value]);
const served = new Set(
  csharp.flatMap((source) =>
    [...source.matchAll(/McpServerTool\(\s*Name = (?:"([a-z_]+)"|(?:\w+\.)*(\w+))/g)].flatMap(
      ([, literal, name]) => (literal ? [literal] : (constants.get(name) ?? [])),
    ),
  ),
);

test("every tool the shared package names is served by the Gateway", () => {
  const sources = readdirSync(new URL("packages/shared/src/", root)).map((file) =>
    read("packages/shared/src/" + file),
  );
  const named = new Set([
    ...capabilities.flatMap((entry) => entry.tools),
    ...views.map((view) => view.tool),
    ...people.map((view) => view.tool),
    petDetails("00000000-0000-4000-8000-000000000001").tool,
    ...sources.flatMap((source) =>
      [...source.matchAll(/(?:\.call|\.has)\(\s*"([a-z_]+)"/g)].map(([, name]) => name),
    ),
  ]);
  assert.ok(named.size > 20, "expected to find the tools the package names");
  assert.deepEqual([...named].filter((tool) => !served.has(tool)), []);
});

test("nothing limited to a registered phone session is marked available on the web", () => {
  const source = read("Sailfold.Gateway/SessionToolFilter.cs");
  const start = source.indexOf("MobileOnly = new HashSet");
  const list = source.slice(source.indexOf("{", start), source.indexOf("};", start));
  // Entries are `Class.Constant`; several classes share a constant name, so each is read from its own class.
  const phoneOnly = new Set(
    [...list.matchAll(/(\w+)\.(\w+)/g)].map(([entry, type, name]) => {
      const declared = csharp
        .find((file) => new RegExp(`\\bclass ${type}\\b`).test(file))
        ?.match(new RegExp(`const string ${name}\\s*=\\s*"([a-z_]+)"`));
      assert.ok(declared, `no tool name found for ${entry} in SessionToolFilter.MobileOnly`);
      return declared[1];
    }),
  );
  assert.ok(phoneOnly.has("list_mobile_devices") && phoneOnly.has("register_push_device"));
  const wrong = capabilities.filter(
    (entry) => entry.support.web.status === "available" && entry.tools.some((tool) => phoneOnly.has(tool)),
  );
  assert.deepEqual(wrong.map((entry) => entry.id), []);
});

test("docs/capability-matrix.md matches the capability metadata", () => {
  assert.ok(
    read("docs/capability-matrix.md").includes("\n" + capabilityMatrix() + "\n"),
    "docs/capability-matrix.md is out of date. Replace its table with capabilityMatrix() from packages/shared/src/capabilities.ts:\n" +
      capabilityMatrix(),
  );
});

test("the shared package depends on no app, framework or platform module", () => {
  for (const file of readdirSync(new URL("packages/shared/src/", root))) {
    const imports = [...read("packages/shared/src/" + file).matchAll(/(?:from|import)\s+"([^"]+)"/g)];
    for (const [, specifier] of imports) assert.match(specifier, /^\.\/\w+\.ts$/, file + " imports " + specifier);
  }
});

test("an id is a whole UUID, and nothing that only looks like one", async () => {
  const { emptyId, isId } = await import("../../packages/shared/src/validation.ts");
  assert.ok(isId("0F8FAD5B-D9CB-469F-A165-70867728950E"));
  assert.ok(isId(emptyId));
  for (const refused of ["-".repeat(36), "a".repeat(36), emptyId + "0", "", undefined, 7])
    assert.equal(isId(refused), false, String(refused));
});
