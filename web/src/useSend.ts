import { message } from '@sailfold/shared/client';
import { useCallback, useRef, useState } from 'react';

/**
 * One send at a time, for a button or form that changes something. `run` ignores a call made while another is still
 * out, `busy` is true while it is, and `problem` holds why the last one failed.
 */
export function useSend() {
  // A ref, not state: two clicks in one frame must still send once.
  const pending = useRef(false);
  const [busy, setBusy] = useState(false);
  const [problem, setProblem] = useState('');

  /**
   * Runs `work` unless a send is already out. `explain` turns the cause of a failure into the sentence shown.
   * Resolves true only when this call ran the work and it succeeded.
   */
  const run = useCallback(async (work: () => Promise<unknown>, explain: (cause: string) => string = (cause) => cause) => {
    if (pending.current) return false;
    pending.current = true;
    setBusy(true);
    setProblem('');
    try {
      await work();
      return true;
    } catch (cause) {
      setProblem(explain(message(cause)));
      return false;
    } finally {
      pending.current = false;
      setBusy(false);
    }
  }, []);

  return { run, busy, problem, setProblem };
}
