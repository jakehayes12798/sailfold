/** Indents a JSON value for reading. A value that is not whole JSON, such as a shortened one, is returned unchanged. */
export function formatJson(value: string): string {
  try {
    return JSON.stringify(JSON.parse(value), null, 2);
  } catch {
    return value;
  }
}
