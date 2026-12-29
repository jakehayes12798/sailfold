import { useSyncExternalStore } from "react";

let writes = 0;
const listeners = new Set<() => void>();

/** Records that pet care was written here, so a list that stays loaded behind another screen asks again. */
export function careChanged() {
  writes++;
  listeners.forEach((listen) => listen());
}

const subscribe = (listen: () => void) => {
  listeners.add(listen);
  return () => void listeners.delete(listen);
};

/** How many times pet care has been written since the app started. */
export const useCareWrites = () => useSyncExternalStore(subscribe, () => writes);
