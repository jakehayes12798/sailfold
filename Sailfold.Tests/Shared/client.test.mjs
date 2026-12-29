import test from "node:test";
import assert from "node:assert/strict";
import {
  AccessError,
  GatewayClient,
  GatewayError,
  message,
  responseResult,
  SessionError,
} from "../../packages/shared/src/client.ts";

const origin = "https://gateway.example.invalid";
const info = { name: "contract test", version: "0.0.0" };

// A stand-in Gateway: lists `tools`, and answers tools/call with `call`.
function server({ tools = ["list_pets"], status = 200, call } = {}) {
  const requests = [];
  const send = async function (url, options) {
    assert.equal(this, undefined, "browser fetch cannot be invoked as a method");
    const body = JSON.parse(options.body);
    requests.push({ url, ...options, body });
    const result =
      body.method === "initialize"
        ? { protocolVersion: "2025-11-25" }
        : body.method === "tools/list"
          ? { tools: tools.map((name) => ({ name })) }
          : body.method === "tools/call"
            ? (call?.(body.params) ?? { content: [{ type: "text", text: "[]" }] })
            : {};
    return new Response(JSON.stringify({ jsonrpc: "2.0", id: body.id, result }), {
      status,
      headers: { "content-type": "application/json" },
    });
  };
  return { send, requests };
}
const modes = {
  bearer: { kind: "bearer", origin, token: async () => "synthetic-token" },
  cookie: { kind: "cookie", headers: () => ({ "X-CSRF-Token": "synthetic-csrf" }) },
};

test("a bearer client sends its token to the configured origin and no cookies", async () => {
  const { send, requests } = server();
  const client = new GatewayClient(modes.bearer, send, () => {}, info);
  await client.connect();
  assert.deepEqual(await client.call("list_pets"), []);
  for (const request of requests) {
    assert.equal(request.url, origin + "/mcp");
    assert.equal(request.credentials, "omit");
    assert.equal(request.redirect, "error");
    assert.equal(request.headers.Authorization, "Bearer synthetic-token");
  }
  assert.deepEqual(requests[0].body.params.clientInfo, info);
});

test("a cookie client uses same-origin paths and never sends a token", async () => {
  const { send, requests } = server();
  const client = new GatewayClient(modes.cookie, send, () => {}, info);
  await client.connect();
  await client.call("list_pets");
  assert.equal(client.origin, "");
  for (const request of requests) {
    assert.equal(request.url, "/mcp");
    assert.equal(request.credentials, "same-origin");
    assert.equal(request.headers.Authorization, undefined);
    assert.equal(request.headers["X-CSRF-Token"], "synthetic-csrf");
  }
});

test("a cookie client works without extra headers", async () => {
  const { send, requests } = server();
  await new GatewayClient({ kind: "cookie" }, send, () => {}, info).connect();
  assert.equal(requests[0].headers.Authorization, undefined);
});

for (const [mode, auth] of Object.entries(modes))
  test("an expired " + mode + " session closes the client and reports once", async () => {
    const { send } = server({ status: 401 });
    const reasons = [];
    const client = new GatewayClient(auth, send, (reason) => reasons.push(reason), info);
    await assert.rejects(client.connect(), SessionError);
    await assert.rejects(client.connect(), SessionError);
    assert.equal(client.closed, true);
    assert.equal(reasons.length, 1);
    assert.match(reasons[0], /Sign in again/);
  });

test("a refused cookie request says to reload, a refused token request does not", async () => {
  const reason = async (auth) => {
    const client = new GatewayClient(auth, server({ status: 403 }).send, () => {}, info);
    return client.connect().catch((error) => error.message);
  };
  assert.match(await reason(modes.cookie), /reload the page/);
  assert.doesNotMatch(await reason(modes.bearer), /reload the page/);
});

test("an empty token is a session failure and nothing is sent", async () => {
  const { send, requests } = server();
  const client = new GatewayClient(
    { kind: "bearer", origin, token: async () => "" },
    send,
    () => {},
    info,
  );
  await assert.rejects(client.connect(), SessionError);
  assert.equal(requests.length, 0);
});

test("a tool the Gateway did not list is refused before any request", async () => {
  const { send, requests } = server({ tools: ["list_pets"] });
  const client = new GatewayClient(modes.cookie, send, () => {}, info);
  await client.connect();
  const before = requests.length;
  await assert.rejects(client.call("get_health_access_log"), (error) => {
    assert.ok(error instanceof AccessError);
    assert.match(error.message, /unavailable for your account/);
    return true;
  });
  assert.equal(requests.length, before);
});

test("a listed tool is still authorized by the Gateway on each call", async () => {
  const { send } = server({
    call: () => ({ isError: true, content: [{ type: "text", text: "access" }] }),
  });
  const client = new GatewayClient(modes.cookie, send, () => {}, info);
  await client.connect();
  await assert.rejects(client.call("list_pets"), (error) => {
    assert.ok(error instanceof AccessError && error instanceof GatewayError);
    assert.match(error.message, /list pets\. Access denied/);
    return true;
  });
});

test("an MCP error reply names its code and time, and never repeats its text", () => {
  const reply = JSON.stringify({ jsonrpc: "2.0", id: 1, error: { code: -32601, message: "synthetic private text" } });
  assert.throws(
    () => responseResult(reply, "application/json", 1),
    (error) =>
      error instanceof GatewayError &&
      /error -32601 at \d{4}-\d{2}-\d{2}T[\d:.]+Z\).*Gateway log/.test(error.message) &&
      !error.message.includes("synthetic private text"),
  );
});

test("a replaced failure is logged by class name only", () => {
  const warn = console.warn;
  const logged = [];
  console.warn = (...args) => logged.push(args);
  try {
    assert.match(message(new TypeError("synthetic private text")), /could not finish the request/);
    assert.equal(message(new GatewayError("Synthetic cause.")), "Synthetic cause.");
  } finally {
    console.warn = warn;
  }
  assert.deepEqual(logged, [["Sailfold request diagnostic", { name: "TypeError" }]]);
});
