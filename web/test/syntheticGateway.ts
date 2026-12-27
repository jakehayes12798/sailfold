// A made-up household behind the web app's own addresses, for checks in a real browser. Every value is synthetic.
// Names are deliberately long and unbroken, so a layout that cannot wrap them shows it.
import type { IncomingMessage, ServerResponse } from 'node:http';

export const petId = '00000000-0000-4000-8000-000000000001';
const id = (n: number) => `00000000-0000-4000-8000-${String(n).padStart(12, '0')}`;
const long = 'Synthetic-Unbroken-Value-'.repeat(5);
const many = <T>(count: number, make: (n: number) => T) => Array.from({ length: count }, (_, n) => make(n + 1));

const due = () =>
  many(4, (n) => ({ item: n === 1 ? long : `Synthetic booster ${n}`, dueOn: '2027-01-05', status: 'due', pet: 'Synthetic pet', kind: 'vaccine' }));

const tools: Record<string, (args: Record<string, unknown>) => unknown> = {
  get_health_reminders: due,
  get_upcoming_due: due,
  search_health_records: () => ({
    records: many(14, (n) => ({
      id: id(100 + n),
      display: n === 1 ? long : `Synthetic record ${n}`,
      date: '2026-01-02',
      type: 'Observation',
      provider: 'Synthetic Clinic',
      status: 'final',
    })),
  }),
  list_finance_accounts: () => ({
    accounts: [{ name: long, currentBalance: 123456789.12, currency: 'USD', institution: 'Synthetic Bank', type: 'checking', retrievedAt: '2026-12-01T10:00:00Z' }],
  }),
  list_pets: () => [{ id: petId, name: 'Synthetic pet', Species: 'Cat', Breed: long, Status: 'Active' }],
  get_pet_record: () => ({
    profile: { id: petId, name: 'Synthetic pet', Species: 'Cat', Color: long },
    visits: [{ Id: id(201), Date: '2026-02-03', Clinic: 'Synthetic Vet', Summary: long }],
    vaccinations: [{ Id: id(202), Vaccine: 'Synthetic vaccine', AdministeredOn: '2026-02-03', NextDueOn: '2027-02-03' }],
    latestMeasurements: [{ Id: id(203), Kind: 'Weight', ObservedOn: '2026-02-03', Value: 4.2, Unit: 'kg' }],
  }),
  list_health_people: () => ({ people: [{ id: id(301), name: long, relationship: 'self', canManage: true }] }),
  list_finance_shares: () => ({ people: [{ name: 'Sam Synthetic', relationship: 'partner' }] }),
  list_attachments: (args) =>
    args.subjectId ? [] : [{ id: id(401), kind: 'pet', recordId: petId, fileName: `${long}.jpg`, contentType: 'image/jpeg', caption: long, addedAt: '2026-03-04T00:00:00Z' }],
  set_attachment_caption: () => ({}),
  delete_attachment: () => ({}),
  list_activity_events: () => ({
    schemaVersion: 1,
    events: many(3, (n) => ({ id: id(500 + n), updatedAt: '2026-12-01T10:00:00Z', type: 'care-reminder', lens: 'health', title: n === 1 ? long : `Synthetic check-up ${n}`, read: false })),
  }),
  mark_activity_event_read: () => ({}),
  snooze_activity_event: () => ({}),
  list_webhook_events: () => ({ events: [{ id: id(601), title: long, type: 'synthetic', detail: long, url: 'https://apps.example/synthetic', receivedAt: '2026-12-01T10:00:00Z' }] }),
  get_health_access_log: () => [{ records: long, outcome: 'denied', tool: 'search_health_records', origin: 'web', at: '2026-12-01T10:00:00Z' }],
  list_guardianeye_action_history: () => [{ proposalId: id(701), action: 'revoke_health_share', status: 'applied', preparedAt: '2026-12-01T10:00:00Z' }],
  list_health_shares: () => ({ sharedByYouOrYourChildren: [{ shareId: id(801), records: long, with: 'Sam Synthetic' }], sharedWithYou: [] }),
  prepare_guardianeye_action: () => ({
    proposalId: id(1),
    idempotencyKey: id(2),
    hash: 'a'.repeat(64),
    action: 'revoke_health_share',
    effect: `Synthetic effect: ${long}`,
    expiresAt: new Date(Date.now() + 300_000).toISOString(),
  }),
  confirm_guardianeye_action: () => ({}),
  deny_guardianeye_action: () => ({ outcome: 'denied' }),
  get_activity_notification_preferences: () => ({ careReminders: true, timeZone: 'America/New_York', dailyLimit: 3 }),
  set_activity_notification_preferences: () => ({}),
  list_call_recordings: () => ({
    recordings: many(3, (n) => ({
      Id: id(900 + n),
      Subject: 'Synthetic pet',
      Counterparty: n === 1 ? long : `Synthetic caller ${n}`,
      ContentType: 'audio/mpeg',
      DurationSeconds: 245,
      ImportedAt: '2026-12-01T10:00:00Z',
      Notes: long,
    })),
  }),
  list_connected_services: () => ({
    services: [
      { id: id(951), name: long, subtitle: long, url: 'https://apps.example/synthetic', icon: 'video', enabled: true },
      { id: id(952), name: 'Synthetic books', url: '', icon: 'books', enabled: false },
    ],
  }),
  add_connected_service: () => ({}),
  update_connected_service: () => ({}),
  reorder_connected_services: () => ({}),
};

const table = {
  name: 'synthetic.SyntheticTableWithAVeryLongNameThatCannotBreakAnywhere',
  schema: 'synthetic',
  view: false,
  columns: many(8, (n) => ({ name: `SyntheticColumn${n}`, type: 'text', nullable: true, primaryKey: n === 1, visible: true, queryable: true })),
  foreignKeys: [],
  referencedBy: [],
  indexes: [],
  constraints: [],
};

const admin: Record<string, unknown> = {
  tables: { tables: [table] },
  status: {
    migrations: [{ schema: 'synthetic', applied: 3, latest: long }],
    freshness: [{ table: table.name, rows: 12, latest: '2026-12-01T10:00:00Z' }],
    failures: [{ table: table.name, key: { SyntheticColumn1: id(1) }, error: long }],
  },
};

/** What the next session request answers. Tests change it to show the signed-out and admin pages. */
export const state = { signedIn: true, adminSite: false };

/** Answers the session, chat, admin and MCP requests. Other requests go on to the dev server. */
export function handle(request: IncomingMessage, response: ServerResponse, next: () => void) {
  const url = (request.url ?? '').split('?')[0];
  const send = (body: unknown, status = 200) => {
    response.writeHead(status, { 'content-type': 'application/json' });
    response.end(JSON.stringify(body));
  };
  if (url === '/api/v1/web/session')
    return send(
      state.signedIn
        ? {
            configured: true,
            signedIn: true,
            access: 'write',
            name: 'Alexandria Synthetic-Longname',
            csrfToken: 'synthetic-token',
            ...(state.adminSite ? { adminSite: true, admin: { here: true, url: '/dashboard/admin' } } : {}),
          }
        : { configured: true, signedIn: false },
    );
  if (url === '/api/v1/web/chat') return send({ enabled: true });
  if (url.startsWith('/api/v1/web/admin/')) return send(admin[url.slice('/api/v1/web/admin/'.length)] ?? {});
  if (url.startsWith('/api/')) return send({ detail: 'Synthetic gateway: nothing is stored here.' }, 404);
  if (url !== '/mcp') return next();
  let body = '';
  request.on('data', (chunk) => (body += chunk));
  request.on('end', () => {
    const { id: call, method, params } = JSON.parse(body);
    const reply = (result: unknown) => send({ jsonrpc: '2.0', id: call, result });
    if (method === 'initialize') return reply({ protocolVersion: '2025-11-25' });
    if (method === 'notifications/initialized') return send({}, 202);
    if (method === 'tools/list') return reply({ tools: Object.keys(tools).map((name) => ({ name })) });
    return reply({ content: [{ type: 'text', text: JSON.stringify(tools[params.name](params.arguments ?? {})) }] });
  });
}
