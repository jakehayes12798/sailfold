/** Keeps the page in the device's light or dark theme, and follows it when it changes. */
export function followSystemTheme(
  root: { dataset: DOMStringMap } = document.documentElement,
  dark: Pick<MediaQueryList, 'matches' | 'addEventListener'> = matchMedia('(prefers-color-scheme: dark)'),
): void {
  const apply = () => {
    root.dataset.theme = dark.matches ? 'dark' : 'light';
  };
  apply();
  dark.addEventListener('change', apply);
}
