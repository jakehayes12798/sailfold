import { message } from '@sailfold/shared/client';
import {
  blankService,
  connectedServices,
  moveService,
  saveService,
  serviceIcons,
  servicePresets,
  serviceWritten,
  toggleService,
  type ConnectedService,
  type ServiceDraft,
  type ServiceIcon,
  type ServiceWrite,
} from '@sailfold/shared/services';
import { useRef, useState, type FormEvent } from 'react';
import { Button, Empty, Failed, Loading, Note, PageHeader } from '../components.tsx';
import type { WebGateway } from '../gateway.ts';
import { useToolQuery } from '../useToolQuery.ts';
import { iconFor } from './icons.ts';
import { AppEventSetup } from './AppEventSetup.tsx';

/** Where the household says which other apps the Services menu opens. */
export function ServiceSettings({ gateway, canWrite }: { gateway: WebGateway; canWrite: boolean }) {
  const [refresh, setRefresh] = useState(0);
  const list = useToolQuery<ConnectedService>(gateway, 'list_connected_services', undefined, connectedServices, refresh);
  const [draft, setDraft] = useState<ServiceDraft>(blankService);
  const [problem, setProblem] = useState('');
  const [saved, setSaved] = useState('');
  const [busy, setBusy] = useState(false);
  // State alone lets a second click in before the first redraw.
  const sending = useRef(false);

  async function send(write: ServiceWrite) {
    if (sending.current) return false;
    sending.current = true;
    setBusy(true);
    setProblem('');
    setSaved('');
    try {
      setSaved(serviceWritten(await gateway.call(write.tool, write.args), write));
      return true;
    } catch (cause) {
      setProblem(message(cause));
      return false;
    } finally {
      sending.current = false;
      setBusy(false);
      setRefresh((count) => count + 1);
    }
  }

  async function save(event: FormEvent) {
    event.preventDefault();
    if (await send(saveService(draft))) setDraft(blankService);
  }

  const services = list.items;

  return (
    <>
      <PageHeader title="Services" context="The other apps in your household's Services menu" />
      {!canWrite && <Note>Your account can see this list but not change it.</Note>}
      {problem && <Note tone="danger">{problem}</Note>}
      {saved && <Note tone="success">{saved}</Note>}
      {list.error && <Failed message={list.error} onRetry={list.retry} />}
      {!services && !list.error && <Loading what="your services" />}
      {services?.length === 0 && <Empty title="No services yet">Add the apps your household uses, then open them from Services.</Empty>}
      {services?.map((service, index) => {
        const Glyph = iconFor[service.icon];
        return (
          <div className="row" key={service.id}>
            <span className="tile">
              <Glyph size={20} strokeWidth={1.7} aria-hidden="true" focusable="false" />
            </span>
            <div className="row-text">
              <h3>{service.name}</h3>
              <p className="muted small">{[service.subtitle, service.url || 'No address yet'].filter(Boolean).join(' · ')}</p>
              {!service.enabled && <p className="small">Hidden from the Services menu</p>}
            </div>
            {canWrite && (
              <div className="actions" role="group" aria-label={`Change ${service.name}`}>
                <Button aria-label={`Move ${service.name} up`} disabled={busy || index === 0} onClick={() => void send(moveService(services, index, -1))}>
                  Up
                </Button>
                <Button
                  aria-label={`Move ${service.name} down`}
                  disabled={busy || index === services.length - 1}
                  onClick={() => void send(moveService(services, index, 1))}
                >
                  Down
                </Button>
                <Button aria-label={`Edit ${service.name}`} disabled={busy} onClick={() => setDraft({ ...service })}>
                  Edit
                </Button>
                <Button
                  aria-label={`${service.enabled ? 'Disable' : 'Enable'} ${service.name}`}
                  disabled={busy}
                  onClick={() => void send(toggleService(service))}
                >
                  {service.enabled ? 'Disable' : 'Enable'}
                </Button>
              </div>
            )}
          </div>
        );
      })}
      {canWrite && (
        <form className="service-form" onSubmit={(event) => void save(event)}>
          <h2>{draft.id ? 'Edit service' : 'Add a service'}</h2>
          {!draft.id && (
            <label className="field">
              Start from
              <select
                value={servicePresets.some((preset) => preset.name === draft.name) ? draft.name : ''}
                onChange={(event) => {
                  const preset = servicePresets.find((item) => item.name === event.target.value);
                  setDraft(preset ? { ...preset, url: '' } : blankService);
                }}
              >
                <option value="">Something else</option>
                {servicePresets.map((preset) => (
                  <option key={preset.name}>{preset.name}</option>
                ))}
              </select>
            </label>
          )}
          <label className="field">
            Name
            <input required maxLength={60} value={draft.name} onChange={(event) => setDraft({ ...draft, name: event.target.value })} />
          </label>
          <label className="field">
            What it is for
            <input maxLength={120} value={draft.subtitle} onChange={(event) => setDraft({ ...draft, subtitle: event.target.value })} />
          </label>
          <label className="field">
            Address
            <input
              inputMode="url"
              maxLength={500}
              placeholder="https://"
              value={draft.url}
              onChange={(event) => setDraft({ ...draft, url: event.target.value })}
            />
          </label>
          <label className="field">
            Icon
            <select value={draft.icon} onChange={(event) => setDraft({ ...draft, icon: event.target.value as ServiceIcon })}>
              {serviceIcons.map((icon) => (
                <option key={icon}>{icon}</option>
              ))}
            </select>
          </label>
          <div className="actions">
            <button type="submit" className="button button-primary" disabled={busy}>
              {draft.id ? 'Save changes' : 'Add service'}
            </button>
            {draft.id && <Button onClick={() => setDraft(blankService)}>Cancel</Button>}
          </div>
        </form>
      )}
      {gateway.has('get_webhook_setup') && <AppEventSetup gateway={gateway} canWrite={canWrite} />}
    </>
  );
}
