import type { ThemePreference } from '../bridge/protocol';

/** One media subscription per mounted panel; explicit choices ignore OS changes. */
export function createThemeEngine(root: HTMLElement = document.documentElement, browser: Window = window) {
  const media = browser.matchMedia?.('(prefers-color-scheme: dark)');
  let preference: ThemePreference = 'system';
  let disposed = false;
  const apply = (): void => {
    if (disposed) return;
    root.dataset.themePref = preference;
    root.dataset.resolvedTheme = preference === 'system' ? (media?.matches ? 'dark' : 'light') : preference;
  };
  if (media?.addEventListener) media.addEventListener('change', apply);
  else media?.addListener?.(apply);
  apply();
  return {
    update(theme: ThemePreference) { preference = theme; apply(); },
    dispose() {
      disposed = true;
      if (media?.removeEventListener) media.removeEventListener('change', apply);
      else media?.removeListener?.(apply);
    },
  };
}
