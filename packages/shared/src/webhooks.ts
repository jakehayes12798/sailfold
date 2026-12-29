// How both apps read the inbound webhook setup, its newly issued values and the events other apps sent.
import { GatewayError, object, rows } from './client.ts';
import { serviceLink } from './services.ts';

export type WebhookSetup = {
  configured: boolean;
  issuedAt: string;
  signatureAvailable: boolean;
  addressTemplate: string;
  secretHeaderName: string;
  timestampHeaderName: string;
  signatureHeaderName: string;
  eventTypes: string[];
  samples: string[];
  steps: string[];
};

/** The values shown once, right after they are issued. */
export type WebhookIssued = { address: string; secretHeaderName: string; secretHeader: string; signingSecret: string };

export type AppEvent = {
  id: string;
  type: string;
  title: string;
  detail: string;
  /** Empty unless it is a web address, so it is safe to open. */
  url: string;
  receivedAt: string;
};

const text = (value: unknown) => (typeof value === 'string' ? value : '');
const texts = (value: unknown) => (Array.isArray(value) ? value.map(text).filter(Boolean) : []);
const unsupported = () =>
  new GatewayError('Your home server returned unsupported webhook information. Update the app, or ask your home server operator to update Sailfold.');

export function webhookSetup(data: unknown): WebhookSetup {
  const value = object(data);
  if (typeof value.configured !== 'boolean' || !text(value.addressTemplate)) throw unsupported();
  return {
    configured: value.configured,
    issuedAt: text(value.issuedAt),
    signatureAvailable: value.signatureAvailable === true,
    addressTemplate: text(value.addressTemplate),
    secretHeaderName: text(value.secretHeaderName),
    timestampHeaderName: text(value.timestampHeaderName),
    signatureHeaderName: text(value.signatureHeaderName),
    eventTypes: texts(value.eventTypes),
    samples: texts(value.samples),
    steps: texts(value.steps),
  };
}

export function webhookIssued(data: unknown): WebhookIssued {
  const value = object(data);
  if (!text(value.address) || !text(value.secretHeader)) throw unsupported();
  return {
    address: text(value.address),
    secretHeaderName: text(value.secretHeaderName),
    secretHeader: text(value.secretHeader),
    signingSecret: text(value.signingSecret),
  };
}

const labels: Record<string, string> = {
  'media.added': 'Media added',
  'media.watched': 'Media watched',
  'recipe.planned': 'Recipe planned',
  'system.alert': 'System alert',
};

export const appEventLabel = (type: string) => labels[type] ?? 'Event';

/** The rows of list_webhook_events, newest first. */
export function appEvents(data: unknown): AppEvent[] {
  return rows(object(data).events).flatMap((row) => {
    const id = text(row.id);
    const title = text(row.title);
    if (!id || !title) return [];
    return [{ id, type: text(row.type), title, detail: text(row.detail), url: serviceLink(text(row.url)) ?? '', receivedAt: text(row.receivedAt) }];
  });
}
