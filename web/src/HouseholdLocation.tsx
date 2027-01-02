import { useEffect, useState } from 'react';
import { message, type GatewayClient } from '@sailfold/shared/client';
import {
  grantLocation, loadLocation, locationGrant, locationMap, locationMode, locationRead,
  locationRevoke, locationStatus, locationUpdateMs, modeLabels, purposeLabels,
  revokeLocation, savePlace, savePlaceTool, setLocationMode, type HouseholdLocation, type LocationPurpose,
} from '@sailfold/shared/location';
import { Failed, Loading } from './components.tsx';
import { locationLand } from '@sailfold/shared/locationLand';
import './location.css';

export function HouseholdLocationPage({ gateway }: { gateway: GatewayClient }) {
  const [data, setData] = useState<HouseholdLocation>();
  const [error, setError] = useState<string>();
  const [editError, setEditError] = useState<string>();
  const [busy, setBusy] = useState(false);
  const [overview, setOverview] = useState(false);
  const [refresh, setRefresh] = useState(0);
  const [member, setMember] = useState('');
  const [purpose, setPurpose] = useState<LocationPurpose>('map');
  const [place, setPlace] = useState('');
  const [placeName, setPlaceName] = useState('');
  const [latitude, setLatitude] = useState('');
  const [longitude, setLongitude] = useState('');
  const enabled = gateway.has(locationRead);

  useEffect(() => {
    if (!enabled) return;
    let serial = 0;
    const load = () => {
      const request = ++serial;
      if (document.visibilityState === 'hidden') {
        setData(undefined);
        return;
      }
      void loadLocation(gateway).then((next) => {
        if (request !== serial) return;
        setData(next);
        setError(undefined);
      }, (cause) => {
        if (request !== serial) return;
        setData(undefined);
        setError(message(cause));
      });
    };
    load();
    const timer = setInterval(load, locationUpdateMs);
    document.addEventListener('visibilitychange', load);
    window.addEventListener('online', load);
    return () => {
      serial++;
      clearInterval(timer);
      document.removeEventListener('visibilitychange', load);
      window.removeEventListener('online', load);
    };
  }, [enabled, gateway, refresh]);

  async function change(action: () => Promise<unknown>) {
    setBusy(true);
    setEditError(undefined);
    try {
      await action();
    } catch (cause) {
      setEditError(message(cause));
    } finally {
      setRefresh((value) => value + 1);
      setBusy(false);
    }
  }

  if (!enabled) return <p>Household Location is unavailable. Ask the home server operator to check this account’s access and Gateway version.</p>;
  if (error) return <Failed message={error} onRetry={() => setRefresh((value) => value + 1)} />;
  if (!data) return <Loading what="Household Location" />;

  const { pins, viewBox, landTransforms } = locationMap(data, overview);
  const owned = data.places.filter((item) => item.owned);
  return (
    <div className="household-location">
      <header>
        <h1>Household Location</h1>
        <button type="button" onClick={() => setRefresh((value) => value + 1)}>Refresh location</button>
      </header>
      <section aria-label="Household map">
        {pins.length ? (
          <figure className="location-map">
            <div className="location-grid" aria-hidden="true">
              <svg className="location-land" viewBox={viewBox} preserveAspectRatio="none" aria-hidden="true">
                {landTransforms.map((transform) => <path key={transform} transform={transform} d={locationLand} fillRule="evenodd" />)}
              </svg>
              <span className="location-north">↑ N</span>
              {pins.map((pin) => (
                <span className={'location-pin ' + pin.kind} key={pin.id} style={{ left: pin.left + '%', top: pin.top + '%' }}>
                  {pin.number}
                </span>
              ))}
            </div>
            <figcaption>
              <button type="button" onClick={() => setOverview(!overview)}>{overview ? 'Fit map to pins' : 'Show wider area'}</button>
              <ol>{pins.map((pin) => <li key={pin.id}>{pin.name} · {pin.kind === 'place' ? 'Saved place' : pin.kind === 'recent' ? 'Recent' : 'Stale'}</li>)}</ol>
            </figcaption>
          </figure>
        ) : <p>No authorized positions or saved places are available to show.</p>}
        <ul className="location-members">
          {data.members.map((reading) => <li key={reading.personId}><strong>{reading.name}</strong><span>{locationStatus(reading)}</span></li>)}
        </ul>
      </section>
      {gateway.has(savePlaceTool) && <details className="panel">
        <summary>Save a place</summary>
        <form className="location-actions" onSubmit={(event) => {
          event.preventDefault();
          void change(async () => {
            await savePlace(gateway, placeName, latitude, longitude);
            setPlaceName('');
            setLatitude('');
            setLongitude('');
          });
        }}>
          <label>Name<input required value={placeName} onChange={(event) => setPlaceName(event.target.value)} /></label>
          <label>Latitude<input type="number" min="-90" max="90" step="any" required value={latitude}
            onChange={(event) => setLatitude(event.target.value)} /></label>
          <label>Longitude<input type="number" min="-180" max="180" step="any" required value={longitude}
            onChange={(event) => setLongitude(event.target.value)} /></label>
          <button type="submit" disabled={busy}>Save personal place</button>
        </form>
      </details>}
      {editError && <p role="alert">{editError}</p>}
      <section className="panel" aria-label="Your location sharing">
        <h2>Your sharing</h2>
        <p>Mode · {modeLabels[data.sharing.mode]}</p>
        <p>Start collection on a registered Android phone. Updates can be delayed by permissions, battery settings and connectivity.</p>
        {gateway.has(locationMode) && data.sharing.mode !== 'off' && (
          <div className="location-actions">
            {data.sharing.mode !== 'paused' && <button type="button" disabled={busy}
              onClick={() => void change(() => setLocationMode(gateway, 'paused', data.sharing.revision))}>Pause sharing</button>}
            <button type="button" disabled={busy} onClick={() => {
              if (window.confirm('Turn off location sharing, delete your last observation and revoke all your location grants?'))
                void change(() => setLocationMode(gateway, 'off', data.sharing.revision));
            }}>Turn off sharing</button>
          </div>
        )}
        <h3>People and purposes with access</h3>
        {data.grants.length === 0 ? <p>No active location grants.</p> : (
          <ul>
            {data.grants.map((grant) => (
              <li key={grant.id} className="location-grant">
                <span>{grant.member} · {purposeLabels[grant.purpose]}{grant.place && (' · ' + grant.place)}</span>
                {gateway.has(locationRevoke) && <button type="button" disabled={busy} onClick={() => {
                  if (window.confirm('Revoke ' + purposeLabels[grant.purpose] + ' access for ' + grant.member + '?'))
                    void change(() => revokeLocation(gateway, grant.id));
                }}>Revoke</button>}
              </li>
            ))}
          </ul>
        )}
        {gateway.has(locationGrant) && data.sharing.mode !== 'off' && data.shareWith.length > 0 && (
          <form className="location-actions" onSubmit={(event) => {
            event.preventDefault();
            const name = data.shareWith.find((person) => person.id === member)?.name;
            if (name && window.confirm('Grant ' + purposeLabels[purpose] + ' access to ' + name +
              (purpose === 'map' ? ' so they can see your shared position?' : ' for the selected saved place?')))
              void change(() => grantLocation(gateway, member, purpose, place));
          }}>
            <label>Member<select required value={member} onChange={(event) => setMember(event.target.value)}>
              <option value="">Choose a member</option>
              {data.shareWith.map((person) => <option key={person.id} value={person.id}>{person.name}</option>)}
            </select></label>
            <label>Purpose<select value={purpose} onChange={(event) => setPurpose(event.target.value as LocationPurpose)}>
              {Object.entries(purposeLabels).map(([key, label]) => <option key={key} value={key}>{label}</option>)}
            </select></label>
            {purpose !== 'map' && <label>Owned saved place<select required value={place} onChange={(event) => setPlace(event.target.value)}>
              <option value="">Choose a place</option>
              {owned.map((item) => <option key={item.id} value={item.id}>{item.name}</option>)}
            </select></label>}
            <button type="submit" disabled={busy || !member || (purpose !== 'map' && !place)}>Grant access</button>
          </form>
        )}
      </section>
    </div>
  );
}
