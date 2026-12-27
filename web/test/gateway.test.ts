import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';
import { SessionError, type Send } from '@sailfold/shared/client';
import { webGateway } from '../src/gateway.ts';
import { csrfHeader } from '../src/session.ts';

function reply(status = 200) {
  const requests: Array<{ url: string } & Parameters<Send>[1]> = [];
  const send: Send = async (url, options) => {
    requests.push({ url, ...options });
    const { id, method } = JSON.parse(options.body as string);
    const result = method === 'initialize' ? { protocolVersion: '2025-11-25' } : { tools: [{ name: 'list_pets' }] };
    return new Response(JSON.stringify({ jsonrpc: '2.0', id, result }), {
      status,
      headers: { 'content-type': 'application/json' },
    });
  };
  return { send, requests };
}

test('the browser calls same-origin /mcp with the cookie and CSRF token, never a bearer token', async () => {
  const { send, requests } = reply();
  const gateway = webGateway('synthetic-token', () => assert.fail('the session did not expire'), send);
  await gateway.connect();
  assert.ok(gateway.has('list_pets'));
  assert.equal(requests.length, 3);
  for (const request of requests) {
    assert.equal(request.url, '/mcp');
    assert.equal(request.credentials, 'same-origin');
    assert.equal(request.redirect, 'error');
    assert.equal(request.headers[csrfHeader], 'synthetic-token');
    assert.equal(request.headers.Authorization, undefined);
  }
});

test('an expired browser session is reported and nothing more is sent', async () => {
  const { send, requests } = reply(401);
  let reports = 0;
  const gateway = webGateway('synthetic-token', () => reports++, send);
  await assert.rejects(gateway.connect(), SessionError);
  await assert.rejects(gateway.connect(), SessionError);
  assert.equal(reports, 1);
  assert.equal(requests.length, 1);
});

test('the CSRF header is the one the Gateway checks', () => {
  const source = readFileSync(new URL('../../Sailfold.Gateway/WebSignIn.cs', import.meta.url), 'utf8');
  assert.equal(/const string CsrfHeader = "([^"]+)"/.exec(source)?.[1], csrfHeader);
});
