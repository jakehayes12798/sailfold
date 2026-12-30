// A made-up household behind the web app's own addresses, for checks in a real browser. Every value is synthetic.
// Names are deliberately long and unbroken, so a layout that cannot wrap them shows it.
import type { IncomingMessage, ServerResponse } from 'node:http';

export const petId = '00000000-0000-4000-8000-000000000001';
const id = (n: number) => `00000000-0000-4000-8000-${String(n).padStart(12, '0')}`;
const long = 'Synthetic-Unbroken-Value-'.repeat(5);
const many = <T>(count: number, make: (n: number) => T) => Array.from({ length: count }, (_, n) => make(n + 1));

const due = () =>
  many(4, (n) => ({ item: n === 1 ? long : `Synthetic booster ${n}`, dueOn: '2027-01-05', status: 'due', pet: 'Synthetic pet', petId, id: id(150 + n), kind: 'vaccine' }));

export const tools: Record<string, (args: Record<string, unknown>) => unknown> = {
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
  complete_pet_care_reminder: () => ({}),
  list_pets: () =>
    many(state.pets, (n) => ({ id: n === 1 ? petId : id(20 + n), name: n === 1 ? 'Synthetic pet' : `Synthetic pet ${n}`, species: 'Cat', breed: long, status: 'Active' })),
  get_pet_record: () => ({
    profile: { id: petId, name: 'Synthetic pet', species: 'Cat', color: long },
    visits: [{ id: id(201), date: '2026-02-03', clinic: 'Synthetic Vet', summary: long }],
    vaccinations: [{ id: id(202), vaccine: 'Synthetic vaccine', administeredOn: '2026-02-03', nextDueOn: '2027-02-03' }],
    latestMeasurements: [{ id: id(203), kind: 'Weight', observedOn: '2026-02-03', value: 4.2, unit: 'kg' }],
  }),
  list_health_people: () => ({ people: [{ id: id(301), name: long, relationship: 'you', canManage: true }] }),
  list_finance_shares: () => ({ people: [{ name: 'Sam Synthetic', relationship: 'partner' }] }),
  list_attachments: (args) =>
    args.subjectId ? [] : [{ id: id(401), kind: 'pet', recordId: petId, fileName: `${long}.jpg`, contentType: 'image/jpeg', caption: long, addedAt: '2026-03-04T00:00:00Z' }],
  set_attachment_caption: () => ({}),
  remove_attachment: () => ({}),
  list_activity_events: () => ({
    schemaVersion: 1,
    events: many(3, (n) => ({ id: id(500 + n), updatedAt: '2026-12-01T10:00:00Z', type: 'care-reminder', lens: 'health', title: n === 1 ? long : `Synthetic check-up ${n}`, read: false })),
  }),
  mark_activity_event_read: () => ({}),
  snooze_activity_event: () => ({}),
  list_webhook_events: () => ({ events: [{ id: id(601), title: long, type: 'synthetic', detail: long, url: 'https://apps.example/synthetic', receivedAt: '2026-12-01T10:00:00Z' }] }),
  get_health_access_log: () => [{ records: long, outcome: 'denied', tool: 'search_health_records', origin: 'web', at: '2026-12-01T10:00:00Z' }],
  list_sailfold_action_history: () => [{ proposalId: id(701), action: 'revoke_health_share', status: 'applied', preparedAt: '2026-12-01T10:00:00Z' }],
  list_health_shares: () => ({ sharedByYouOrYourChildren: [{ shareId: id(801), records: long, with: 'Sam Synthetic' }], sharedWithYou: [] }),
  prepare_sailfold_action: () => ({
    proposalId: id(1),
    idempotencyKey: id(2),
    hash: 'a'.repeat(64),
    action: 'revoke_health_share',
    effect: `Synthetic effect: ${long}`,
    expiresAt: new Date(Date.now() + 300_000).toISOString(),
  }),
  confirm_sailfold_action: () => ({}),
  deny_sailfold_action: () => ({ outcome: 'denied' }),
  get_activity_notification_preferences: () => ({ careReminders: true, timeZone: 'America/New_York', dailyLimit: 3 }),
  set_activity_notification_preferences: () => ({}),
  list_call_recordings: () => ({
    recordings: many(3, (n) => ({
      id: id(900 + n),
      subject: 'Synthetic pet',
      counterparty: n === 1 ? long : `Synthetic caller ${n}`,
      contentType: 'audio/mpeg',
      durationSeconds: 245,
      importedAt: '2026-12-01T10:00:00Z',
      notes: long,
    })),
  }),
  list_connected_services: () => ({
    services: [
      { id: id(951), name: long, subtitle: long, url: 'https://apps.example/synthetic', icon: 'video', enabled: true },
      { id: id(952), name: 'Synthetic books', url: '', icon: 'books', enabled: false },
    ],
  }),
  get_mobile_authority: () => ({
    version: id(1001),
    scope: long,
    trigger: 'While the app is open.',
    state: 'active',
    intervalDays: 1,
    history: [{ operation: long, at: '2026-12-01T10:00:00Z', intervalDays: 1, reference: 'a'.repeat(32) }],
  }),
  change_mobile_monitor: () => ({}),
  list_plaid_connections: () => ({
    connections: [{ itemId: long, institution: 'Synthetic Credit Union', status: 'needs-reconnect', lastSyncedAt: '2026-12-01T10:00:00Z' }],
  }),
  start_plaid_link: () => ({}),
  start_credit_report_import: () => ({}),
  list_health_providers: () => ({
    connections: [{ person: long, provider: 'Synthetic Portal Clinic', status: 'connected', lastSyncedAt: '2026-12-01T10:00:00Z', connectionId: id(170), canDisconnect: true }],
    providers: [],
  }),
  list_connectable_health_systems: () => [{ name: long, slug: 'synthetic-portal', fhirBase: 'https://fhir.example/r4' }],
  start_health_connection: () => ({}),
  get_webhook_setup: () => ({}),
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
  rows: {
    table: table.name,
    total: 2,
    items: many(2, (n) => Object.fromEntries(table.columns.map((column) => [column.name, `Synthetic value ${n}`]))),
    nextCursor: null,
    hasMore: false,
    hidden: ['SyntheticSecret'],
  },
  status: {
    migrations: [{ schema: 'synthetic', applied: 3, latest: long }],
    freshness: [{ table: table.name, rows: 12, latest: '2026-12-01T10:00:00Z' }],
    failures: [{ table: table.name, key: { SyntheticColumn1: id(1) }, error: long }],
  },
};

/** What the next session request answers. Tests change it to show the signed-out and admin pages. */
export const state = {
  signedIn: true,
  adminSite: false,
  /** Whether the admin address names this member as an administrator. */
  adminHere: true,
  /** An administrator on the public address, where the explorer is not served. */
  adminElsewhere: false,
  /** How many pets the household has; past seven the switcher offers "+N more". */
  pets: 1,
  /** Tools and admin paths that fail until a test clears them, and ones that never answer. */
  failing: new Set<string>(),
  stalled: new Set<string>(),
  /** Tools whose answer waits for {@link release}, so a test can choose when content arrives. */
  held: new Set<string>(),
};

const waiting: (() => void)[] = [];

/** Sends the answers that `state.held` kept back, and keeps none back after this. */
export function release() {
  state.held.clear();
  for (const answer of waiting.splice(0)) answer();
}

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
            ...(state.adminSite ? { adminSite: true, ...(state.adminHere ? { admin: { here: true, url: '/dashboard/admin' } } : {}) } : {}),
            ...(state.adminElsewhere ? { admin: { here: false, url: 'https://sailfold.example/dashboard/admin' } } : {}),
          }
        : { configured: true, signedIn: false },
    );
  if (url === '/api/v1/web/chat') return send({ enabled: true });
  if (url.startsWith('/api/v1/web/admin/')) {
    const path = url.slice('/api/v1/web/admin/'.length);
    if (state.stalled.has(path)) return;
    if (state.failing.has(path)) return send({ error: 'Synthetic failure. Try again.' }, 500);
    return send(admin[path] ?? {});
  }
  if (url === '/api/v1/webhooks/inbound')
    return send({
      configured: true,
      issuedAt: '2026-12-01T10:00:00Z',
      signatureAvailable: true,
      addressTemplate: `https://gateway.example.test/api/webhooks/inbound/${long}`,
      secretHeaderName: 'X-Webhook-Secret',
      timestampHeaderName: 'X-Webhook-Timestamp',
      signatureHeaderName: 'X-Webhook-Signature',
      eventTypes: ['system.alert'],
      samples: [`{"id":"${long}"}`],
      steps: ['Issue the address.', long],
    });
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
    if (state.stalled.has(params.name)) return;
    if (state.failing.has(params.name))
      return reply({ isError: true, content: [{ type: 'text', text: 'Synthetic failure. Try again.' }] });
    const answer = () => reply({ content: [{ type: 'text', text: JSON.stringify(tools[params.name](params.arguments ?? {})) }] });
    if (state.held.has(params.name)) return void waiting.push(answer);
    return answer();
  });
}
