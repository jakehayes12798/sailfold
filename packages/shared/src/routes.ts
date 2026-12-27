const stablePetId = /^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/i;
const petPrefix = "pet/";

export function petRoute(id?: string) {
  return id && stablePetId.test(id) ? petPrefix + id.toLowerCase() : undefined;
}

export function petIdFromRoute(detail?: string) {
  if (!detail?.startsWith(petPrefix)) return undefined;
  const id = detail.slice(petPrefix.length);
  return petRoute(id) === detail ? id : undefined;
}
