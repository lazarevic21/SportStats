import { useCallback, useEffect, useState } from 'react';

/** A request only exposes data for its exact source, selection and page key. */
export function useCompetitionResource<T>(key: string, enabled: boolean, load: (signal: AbortSignal) => Promise<T>) {
  const [attempt, setAttempt] = useState(0);
  const [result, setResult] = useState<{ scope: string; enabled: boolean; key: string; data?: T; error?: boolean }>({ scope: key, enabled, key: '' });
  const requestKey = `${key}:${attempt}`;
  const retry = useCallback(() => setAttempt(value => value + 1), []);
  // Discard a previous source/selection synchronously, including API → demo → API.
  if (result.scope !== key || result.enabled !== enabled) setResult({ scope: key, enabled, key: '' });

  useEffect(() => {
    if (!enabled) return;
    const controller = new AbortController();
    let active = true;
    void Promise.resolve().then(() => {
      if (controller.signal.aborted) return undefined;
      return load(controller.signal);
    }).then(data => {
      if (active && !controller.signal.aborted && data !== undefined) setResult({ scope: key, enabled: true, key: requestKey, data });
    }).catch(() => {
      if (active && !controller.signal.aborted) setResult({ scope: key, enabled: true, key: requestKey, error: true });
    });
    return () => { active = false; controller.abort(); };
  }, [enabled, key, load, requestKey]);

  const current = enabled && result.scope === key && result.enabled && result.key === requestKey ? result : undefined;
  return { data: current?.data, error: current?.error ?? false, loading: enabled && !current, retry };
}
