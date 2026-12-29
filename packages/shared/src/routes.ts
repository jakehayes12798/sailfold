import { isUuid } from "./validation.ts";

const petPrefix = "pet/";

export function petRoute(id?: string) {
  return id && isUuid(id) ? petPrefix + id.toLowerCase() : undefined;
}

export function petIdFromRoute(detail?: string) {
  if (!detail?.startsWith(petPrefix)) return undefined;
  const id = detail.slice(petPrefix.length);
  return petRoute(id) === detail ? id : undefined;
}
