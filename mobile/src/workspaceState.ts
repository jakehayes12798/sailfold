import { createContext, useContext, useState } from "react";

export const ScreenSession = createContext({ ready: true, revision: 0 });
export const useScreenSession = () => useContext(ScreenSession);

// Kept for the life of the app process, so a dismissed decision doesn't reopen itself.
const dismissed = new Set<string>();

/** Whether a pending decision is open, and whether the person has just closed it. */
export function useOpenUntilDismissed(key: string, opensItself = true) {
  const [choice, setChoice] = useState<boolean>();
  return [
    choice ?? (opensItself && !dismissed.has(key)),
    () => {
      dismissed.add(key);
      setChoice(false);
    },
    () => setChoice(true),
    choice === false,
  ] as const;
}
