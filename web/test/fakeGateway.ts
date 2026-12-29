// A fetch that answers the session and MCP requests the whole app makes, from synthetic tool handlers.

export type Handler = (args: Record<string, unknown>) => unknown;
export type Fake = {
  calls: Array<{ tool: string; args: Record<string, unknown> }>;
  handlers: Record<string, Handler>;
  signedIn: boolean;
};

/** Answers a request the fake does not know, such as a push or sign-out address. Undefined leaves it to the fake. */
export type Route = (url: string, options?: RequestInit) => Response | undefined;

export const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'content-type': 'application/json' } });

/** Replaces `fetch`. A handler that throws a `TypeError` is a dropped connection. */
export function gatewayFor(tools: Record<string, Handler>, route?: Route): Fake {
  const fake: Fake = { calls: [], handlers: tools, signedIn: true };
  globalThis.fetch = (async (url: string, options?: RequestInit) => {
    const routed = route?.(url, options);
    if (routed) return routed;
    if (url === '/api/v1/web/session')
      return json(
        fake.signedIn
          ? { configured: true, signedIn: true, access: 'write', name: 'Alex', csrfToken: 'synthetic-token' }
          : { configured: true, signedIn: false },
      );
    if (!fake.signedIn) return json({}, 401);
    const request = JSON.parse(options!.body as string);
    const reply = (result: unknown) => json({ jsonrpc: '2.0', id: request.id, result });
    if (request.method === 'initialize') return reply({ protocolVersion: '2025-11-25' });
    if (request.method === 'notifications/initialized') return json({}, 202);
    if (request.method === 'tools/list') return reply({ tools: Object.keys(fake.handlers).map((name) => ({ name })) });
    const { name, arguments: args } = request.params;
    fake.calls.push({ tool: name, args });
    return reply({ content: [{ type: 'text', text: JSON.stringify(await fake.handlers[name](args)) }] });
  }) as typeof fetch;
  return fake;
}

export const called = (fake: Fake, tool: string) => fake.calls.filter((call) => call.tool === tool);
