import { AccessError, GatewayError, problemText, RequestOutcomeUnknown, SessionError } from "./errors.ts";
import { malformed, object, rows } from "./validation.ts";

export * from "./errors.ts";
export { emptyId, isUuid, object, rows } from "./validation.ts";

/**
 * How a client proves who the member is. The Gateway decides what that member may do either way.
 *
 * `bearer` is for the phone apps: an access token sent to a configured Gateway origin, with cookies omitted.
 * `cookie` is for the web app: the Gateway's session cookie, so requests use relative same-origin paths and
 * the client never holds a token. `headers` supplies anything the Gateway requires with the cookie, such as
 * a CSRF token.
 */
export type GatewayAuth =
  | { kind: "bearer"; origin: string; token: () => Promise<string> }
  | { kind: "cookie"; headers?: () => Record<string, string> | Promise<Record<string, string>> };

/** The name and version a client reports when it initializes. */
export type ClientInfo = { name: string; version: string };

function json(text: string): unknown {
  try {
    return JSON.parse(text);
  } catch {
    throw malformed();
  }
}

// Stateless Streamable HTTP can reply with JSON or a finite SSE stream.
export function responseResult(
  text: string,
  type: string,
  id: number,
): unknown {
  const events = type.startsWith("text/event-stream")
    ? text
        .split(/\r?\n\r?\n/)
        .map((event) =>
          event
            .split(/\r?\n/)
            .filter((l) => l.startsWith("data:"))
            .map((l) => l.slice(5).trimStart())
            .join("\n"),
        )
        .filter(Boolean)
    : type.startsWith("application/json")
      ? [text]
      : [];
  for (const data of events) {
    const envelope = object(json(data));
    if (envelope.id !== id || envelope.jsonrpc !== "2.0") continue;
    if (envelope.error) {
      // The error's own text is not shown or logged: it may repeat what was sent.
      const code = (envelope.error as { code?: unknown }).code;
      throw new GatewayError(
        "Your home server rejected the MCP request (error " +
          (typeof code === "number" && Number.isSafeInteger(code) ? code : "without a code") +
          " at " +
          new Date().toISOString() +
          "). Refresh access and check the server version. If it repeats, ask your home server operator to check the Gateway log around that time.",
      );
    }
    if ("result" in envelope) return envelope.result;
  }
  throw malformed();
}

export type Send = (
  url: string,
  options: {
    method: "GET" | "POST" | "DELETE";
    redirect: "error";
    signal: AbortSignal;
    headers: Record<string, string>;
    body?: string | FormData;
    credentials: "omit" | "same-origin";
  },
) => Promise<Pick<Response, "ok" | "status" | "headers" | "text">>;
export type Arguments = Record<string, string | number | boolean | readonly string[] | readonly Record<string, string>[]>;
const version = "2025-11-25";
export type RequestOptions = {
  missing?: unknown;
  timeoutMs?: number;
  signal?: AbortSignal;
  /** Reads a successful response instead of `decode`, for a body that is not text. */
  read?: (response: Awaited<ReturnType<Send>>) => Promise<unknown>;
};

/** Reads the Gateway's error reply, which already names the cause and next step. */
async function serverReason(response: Pick<Response, "headers" | "text">) {
  try {
    const type = response.headers.get("content-type") ?? "";
    if (!/^application\/(problem\+)?json/.test(type)) return "";
    const text = await response.text();
    return text.length <= 4096 ? problemText(json(text)) : "";
  } catch {
    return "";
  }
}

/** Decodes a JSON response, refusing any other content type. */
export function jsonBody(text: string, type: string) {
  if (!type.toLowerCase().startsWith("application/json")) throw malformed();
  return json(text);
}

/**
 * One member's session with the Gateway: the MCP transport both apps use.
 * It only asks; the Gateway authorizes every request and tool call, whatever this client believes it may do.
 */
export class GatewayClient {
  /** The Gateway origin for a token client; empty for a cookie client, which only calls its own origin. */
  readonly origin: string;
  private readonly auth: GatewayAuth;
  private readonly send: Send;
  private readonly invalidate: (reason: string) => void;
  private readonly info: ClientInfo;
  private readonly pending = new Set<AbortController>();
  private sequence = 0;
  private stopped = false;
  private tools = new Set<string>();

  constructor(
    auth: GatewayAuth,
    send: Send,
    invalidate: (reason: string) => void,
    info: ClientInfo,
  ) {
    this.auth = auth;
    this.origin = auth.kind === "bearer" ? auth.origin : "";
    this.send = send;
    this.invalidate = invalidate;
    this.info = info;
  }
  /** True once the session ended; a closed client sends nothing. */
  get closed() {
    return this.stopped;
  }
  /** Ends the session: aborts pending requests and forgets the advertised tools. */
  close() {
    this.stopped = true;
    this.tools.clear();
    for (const request of this.pending) request.abort();
  }
  /** Whether the Gateway listed this tool at connect. Use it to choose what to show, never to decide access. */
  has(name: string) {
    return !this.closed && this.tools.has(name);
  }

  /** Sends one authenticated request and turns every failure into a member-readable error. */
  protected async request(
    path: string,
    method: "GET" | "POST" | "DELETE",
    body: string | FormData | undefined,
    decode?: (text: string, contentType: string) => unknown,
    beforeSend?: () => Promise<void>,
    options: RequestOptions = {},
  ): Promise<unknown> {
    if (this.closed) throw new SessionError();
    const controller = new AbortController();
    this.pending.add(controller);
    const cancel = () => controller.abort();
    options.signal?.addEventListener("abort", cancel);
    if (options.signal?.aborted) cancel();
    const timeout = setTimeout(
      () => controller.abort(),
      options.timeoutMs ?? 15000,
    );
    try {
      const identity = await this.identity();
      if (this.closed) throw new SessionError();
      await beforeSend?.();
      if (this.closed) throw new SessionError();
      if (controller.signal.aborted) throw new RequestOutcomeUnknown(
        "The home server request timed out before it could be sent. Check the connection and try again.",
      );
      // Called as a plain function: a browser refuses fetch invoked as a method of another object.
      const send = this.send;
      const response = await send(this.origin + path, {
        method,
        credentials: identity.credentials,
        redirect: "error",
        signal: controller.signal,
        headers: {
          ...identity.headers,
          ...(typeof body === "string"
            ? { "Content-Type": "application/json" }
            : {}),
          Accept:
            path === "/mcp"
              ? "application/json, text/event-stream"
              : "application/problem+json, application/json",
          "Cache-Control": "no-store",
          ...(path === "/mcp" ? { "MCP-Protocol-Version": version } : {}),
        },
        body,
      });
      if (this.closed) throw new SessionError();
      if (response.status === 401)
        throw new SessionError(
          response.headers.get("Sailfold-Session-Reference"),
        );
      if (response.status === 404 && "missing" in options)
        return options.missing;
      // The MCP endpoint's error replies are not the JSON API's, so their text is not shown.
      const reason = !response.ok && path !== "/mcp" ? await serverReason(response) : "";
      if (response.status === 403)
        throw new AccessError(
          reason ||
            "Home server access denied. Check the account allow-list and API permissions with your administrator." +
              (this.auth.kind === "cookie"
                ? " If they are correct, reload the page to renew this browser session."
                : ""),
        );
      if (response.status === 429)
        throw new GatewayError(
          reason || "The home server request limit was reached. Wait a minute before retrying.",
        );
      if (reason) throw new GatewayError(reason);
      if (!response.ok)
        throw new GatewayError(
          "Home server HTTP " +
            response.status +
            ". Check that the home server is running before retrying.",
        );
      if (options.read) {
        const value = await options.read(response);
        if (this.closed) throw new SessionError();
        return value;
      }
      if (!decode) return;
      const text = await response.text();
      if (this.closed) throw new SessionError();
      return decode(text, response.headers.get("content-type") ?? "");
    } catch (error) {
      if (error instanceof SessionError && !this.closed) {
        this.close();
        this.invalidate(error.message);
      }
      if (error instanceof GatewayError) throw error;
      throw new RequestOutcomeUnknown(
        controller.signal.aborted
          ? "The home server request timed out or was cancelled. Refresh to check the outcome before retrying."
          : "Your home server could not be reached. Check the network and configured HTTPS address.",
      );
    } finally {
      clearTimeout(timeout);
      options.signal?.removeEventListener("abort", cancel);
      this.pending.delete(controller);
    }
  }

  /** How to send events to the household. It holds no secret; read it with `webhookSetup`. */
  webhookGuide(): Promise<unknown> {
    return this.request("/api/v1/webhooks/inbound", "GET", undefined, jsonBody);
  }

  /** Issues the webhook address and secrets, shown once. `replace` stops the old ones; read the answer with `webhookIssued`. */
  issueWebhook(replace: boolean): Promise<unknown> {
    return this.request("/api/v1/webhooks/inbound", "POST", JSON.stringify({ replace }), jsonBody);
  }

  /** Reads the token or cookie headers for one request. */
  private async identity(): Promise<{
    credentials: "omit" | "same-origin";
    headers: Record<string, string>;
  }> {
    if (this.auth.kind === "cookie")
      return { credentials: "same-origin", headers: (await this.auth.headers?.()) ?? {} };
    const access = await this.auth.token();
    if (!access) throw new SessionError();
    return { credentials: "omit", headers: { Authorization: "Bearer " + access } };
  }

  private post(method: string, params: object, notification = false, options?: Pick<RequestOptions, "timeoutMs">) {
    const id = notification ? undefined : ++this.sequence;
    return this.request(
      "/mcp",
      "POST",
      JSON.stringify({ jsonrpc: "2.0", id, method, params }),
      id === undefined ? undefined : (text, type) => responseResult(text, type, id),
      undefined,
      options,
    );
  }

  async connect() {
    const hello = object(
      await this.post("initialize", {
        protocolVersion: version,
        capabilities: {},
        clientInfo: this.info,
      }),
    );
    if (hello.protocolVersion !== version) throw malformed();
    await this.post("notifications/initialized", {}, true);
    const available = new Set<string>();
    let cursor: unknown;
    const cursors = new Set<string>();
    do {
      const page = object(await this.post("tools/list", { cursor }));
      for (const tool of rows(page.tools)) {
        if (typeof tool.name !== "string") throw malformed();
        available.add(tool.name);
      }
      cursor = page.nextCursor;
      if (cursor != null) {
        if (
          typeof cursor !== "string" ||
          cursors.has(cursor) ||
          cursors.size >= 20
        )
          throw malformed();
        cursors.add(cursor);
      }
    } while (cursor);
    this.tools = available;
  }

  async call(name: string, args: Arguments = {}, options?: Pick<RequestOptions, "timeoutMs">): Promise<unknown> {
    if (!this.has(name))
      throw new AccessError(
        "This operation is unavailable for your account. Reconnect to refresh permissions.",
      );
    const result = object(
      await this.post("tools/call", { name, arguments: args }, false, options),
    );
    if (result.isError) {
      const messages = Array.isArray(result.content)
        ? result.content.map((block) =>
            typeof block?.text === "string" ? block.text : "",
          )
        : [];
      const reference = messages.find((text) =>
        /^Sailfold reference [a-f0-9]{32}$/.test(text),
      );
      const reason = messages.some(
        (text) =>
          text === "invalid-date" ||
          text.endsWith("is not a valid yyyy-MM-dd date."),
      )
        ? "Invalid date. Enter a calendar date in yyyy-MM-dd format."
        : messages.some(
              (text) => text === "access" || text.startsWith("Not permitted:"),
            )
          ? "Access denied. Check your account permissions and reconnect."
          : messages.includes("input")
            ? "Your home server rejected an argument. Check required fields and formats."
            : "The tool failed. Check the outcome before retrying.";
      const Rejection = reason.startsWith("Access denied")
        ? AccessError
        : GatewayError;
      throw new Rejection(
        name.replaceAll("_", " ") +
          ". " +
          reason +
          (reference
            ? " Give the operator this " + reference + "."
            : " Ask your home server operator to inspect the Gateway tool audit for this request time."),
      );
    }
    const block = rows(result.content).find((row) => row.type === "text");
    if (typeof block?.text !== "string") throw malformed();
    return json(block.text);
  }
}
