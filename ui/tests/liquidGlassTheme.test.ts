import { afterEach, describe, expect, it, vi } from 'vitest';
import { readFileSync } from 'node:fs';
import { createThemeEngine } from '../src/styles/themeEngine';
import { createSettingsModal } from '../src/components/SettingsModal';
import { createMockBridge, decodeHostEvent } from '../src/bridge/hostBridge';
import type { HostToUiEvent, UiToHostRequest } from '../src/bridge/protocol';
import { createInitialState, createStore } from '../src/state/store';
import { mountApp } from '../src/main';
import { setLocale } from '../src/i18n';

const css = readFileSync('src/styles/theme.css', 'utf8');
const settingsCss = readFileSync('src/styles/providerSettings.css', 'utf8');

const cleanup: (() => void)[] = [];
afterEach(() => {
  for (const dispose of cleanup.splice(0)) dispose();
  document.body.replaceChildren();
  delete document.documentElement.dataset.themePref;
  delete document.documentElement.dataset.resolvedTheme;
  setLocale('en'); vi.restoreAllMocks(); vi.unstubAllGlobals();
});

function mediaFixture(dark = false) {
  const listeners = new Set<() => void>();
  const media = {
    matches: dark,
    addEventListener: vi.fn((_type: string, listener: () => void) => listeners.add(listener)),
    removeEventListener: vi.fn((_type: string, listener: () => void) => listeners.delete(listener)),
  };
  return { media, listeners, browser: { matchMedia: vi.fn(() => media) } as unknown as Window,
    change(dark: boolean) { media.matches = dark; for (const listener of listeners) listener(); } };
}

describe('adaptive theme lifecycle', () => {
  it.each([false, true])('follows system appearance live (initial dark: %s)', dark => {
    const f = mediaFixture(dark); const engine = createThemeEngine(document.documentElement, f.browser); cleanup.push(engine.dispose);
    expect(f.browser.matchMedia).toHaveBeenCalledWith('(prefers-color-scheme: dark)');
    expect(document.documentElement.dataset).toMatchObject({ themePref: 'system', resolvedTheme: dark ? 'dark' : 'light' });
    f.change(!dark); expect(document.documentElement.dataset.resolvedTheme).toBe(dark ? 'light' : 'dark');
    engine.update('light'); f.change(true); expect(document.documentElement.dataset.resolvedTheme).toBe('light');
    engine.update('dark'); f.change(false); expect(document.documentElement.dataset.resolvedTheme).toBe('dark');
    engine.update('system'); expect(document.documentElement.dataset.resolvedTheme).toBe('light');
    expect(f.listeners.size).toBe(1);
    engine.dispose(); f.change(true); expect(f.listeners.size).toBe(0);
    expect(document.documentElement.dataset.resolvedTheme).toBe('light');
  });

  it('handles missing matchMedia and older WebViews without leaking a legacy listener', () => {
    const fallback = createThemeEngine(document.documentElement, {} as Window); cleanup.push(fallback.dispose);
    expect(document.documentElement.dataset.resolvedTheme).toBe('light');
    const legacy = { matches: true, addListener: vi.fn(), removeListener: vi.fn() };
    const engine = createThemeEngine(document.documentElement, { matchMedia: () => legacy } as unknown as Window);
    expect(document.documentElement.dataset.resolvedTheme).toBe('dark'); engine.dispose();
    expect(legacy.removeListener).toHaveBeenCalledWith(legacy.addListener.mock.calls[0]![0]);
  });

  it('removes the actual app subscription across repeated mount/unmount cycles', () => {
    // This lifecycle test never opens the unrelated canvas editor.
    vi.spyOn(HTMLCanvasElement.prototype, 'getContext').mockReturnValue(null);
    const f = mediaFixture(true); vi.stubGlobal('matchMedia', f.browser.matchMedia);
    const root = document.createElement('div'); document.body.append(root);
    for (let i = 0; i < 3; i++) {
      const unmount = mountApp(root); expect(f.listeners.size).toBe(1);
      f.change(false); expect(document.documentElement.dataset.resolvedTheme).toBe('light');
      unmount(); expect(f.listeners.size).toBe(0); f.change(true);
      expect(document.documentElement.dataset.resolvedTheme).toBe('light');
    }
    expect(f.media.removeEventListener).toHaveBeenCalledTimes(3);
  });
});

describe('persisted theme controls', () => {
  it('switches appearance in settings while busy, preserves the chat and localizes the segmented controls', () => {
    const store = createStore({ ...createInitialState(), busy: true, messages: [{ id: 'm', role: 'user', text: 'Keep this draft' }] });
    const send = vi.fn((request: UiToHostRequest) => {
      if (request.type === 'setThemePreference') expect(store.getState().theme).toBe(request.payload.theme);
    });
    const modal = createSettingsModal(send, store.dispatch);
    cleanup.push(modal.dispose, store.subscribe(modal.update)); modal.update(store.getState()); document.body.append(modal.element); modal.open();
    for (const theme of ['light', 'dark', 'system'] as const) {
      const button = modal.element.querySelector<HTMLButtonElement>(`[data-preference="theme"][data-value="${theme}"]`)!;
      button.click(); expect(store.getState().theme).toBe(theme); expect(button.getAttribute('aria-pressed')).toBe('true');
      expect(send).toHaveBeenLastCalledWith({ type: 'setThemePreference', payload: { theme } });
    }
    expect(store.getState().messages[0]?.text).toBe('Keep this draft');
    store.dispatch({ type: 'chatCleared', payload: {} }); expect(store.getState().theme).toBe('system');
    setLocale('zh-CN'); modal.update({ ...store.getState(), theme: 'dark' });
    const dark = modal.element.querySelector<HTMLButtonElement>('[data-preference="theme"][data-value="dark"]')!;
    expect(dark.textContent).toBe('深色'); expect(dark.parentElement!.getAttribute('aria-label')).toBe('外观');
  });

  it.each([false, 'throw'])('restores the last preference when settings theme transport fails (%s)', failure => {
    const store = createStore({ ...createInitialState(), theme: 'dark' });
    const modal = createSettingsModal(() => { if (failure === 'throw') throw new Error(); return false; }, store.dispatch);
    cleanup.push(modal.dispose, store.subscribe(modal.update)); modal.update(store.getState()); modal.open();
    modal.element.querySelector<HTMLButtonElement>('[data-preference="theme"][data-value="light"]')!.click();
    expect(store.getState().theme).toBe('dark');
    expect(modal.element.querySelector('[data-preference="theme"][data-value="dark"]')!.getAttribute('aria-pressed')).toBe('true');
  });

  it('saves the selector through saveSettings, keeps unsaved choices across updates, and allows cancellation', () => {
    const store = createStore(); const send = vi.fn();
    const modal = createSettingsModal(send, store.dispatch); cleanup.push(modal.dispose, store.subscribe(modal.update));
    modal.update(store.getState()); document.body.append(modal.element); modal.open();
    const select = modal.element.querySelector<HTMLSelectElement>('[name="theme"]')!;
    expect([...select.options].map(option => option.text)).toEqual(['System', 'Light Frost', 'Dark Glass']);
    store.dispatch({ type: 'themeChanged', payload: { theme: 'light' } }); expect(select.value).toBe('light');
    select.value = 'dark'; store.dispatch({ type: 'localeChanged', payload: { locale: 'zh-CN' } }); expect(select.value).toBe('dark');
    modal.element.querySelector('form')!.dispatchEvent(new Event('submit', { cancelable: true }));
    expect(send.mock.lastCall?.[0]).toMatchObject({ type: 'saveSettings', payload: { theme: 'dark' } });
    expect(store.getState().theme).toBe('dark'); expect(modal.element.hidden).toBe(true);
    store.dispatch({ type: 'chatCleared', payload: {} }); expect(store.getState().theme).toBe('dark');
    modal.open(); expect(select.value).toBe('dark'); select.value = 'system'; modal.close();
    expect(store.getState().theme).toBe('dark');
  });

  it('keeps settings open and the active theme unchanged when the transport returns false', () => {
    const store = createStore(); const modal = createSettingsModal(() => false, store.dispatch); cleanup.push(modal.dispose);
    modal.update(store.getState()); modal.open(); modal.element.querySelector<HTMLSelectElement>('[name="theme"]')!.value = 'dark';
    modal.element.querySelector('form')!.dispatchEvent(new Event('submit', { cancelable: true }));
    expect(modal.element.hidden).toBe(false); expect(store.getState().theme).toBe('system');
    expect(modal.element.querySelector<HTMLElement>('[role="alert"]')!.hidden).toBe(false);
  });

  it('hydrates all valid preferences, defaults legacy events to system, and rejects invalid bridge values', () => {
    const payload = { locale: 'en', settingsSummary: createInitialState().settings, models: [], skills: [], yolo: false,
      documentName: 'Studio', documentId: 'doc', units: 'mm', canUndoLastTurn: false };
    const store = createStore();
    for (const theme of ['system', 'light', 'dark', undefined]) {
      const event = decodeHostEvent({ kind: 'event', id: 'e', type: 'hydrated', payload: { ...payload, ...(theme ? { theme } : {}) } });
      expect(event).not.toBeNull(); store.dispatch(event!); expect(store.getState().theme).toBe(theme ?? 'system');
    }
    for (const theme of ['neon', 'DARK', null, 1, false, {}])
      expect(decodeHostEvent({ kind: 'event', id: 'e', type: 'hydrated', payload: { ...payload, theme } })).toBeNull();
  });

  it('retains the mock host preference when legacy saveSettings omits it', () => {
    const events: HostToUiEvent[] = []; const bridge = createMockBridge(event => events.push(event)); cleanup.push(bridge.dispose);
    bridge.send({ type: 'setThemePreference', payload: { theme: 'dark' } });
    bridge.send({ type: 'saveSettings', payload: { ...createInitialState().settings, locale: 'en' } });
    expect(events.at(-1)).toMatchObject({ type: 'hydrated', payload: { theme: 'dark' } });
    bridge.send({ type: 'saveSettings', payload: { ...createInitialState().settings, locale: 'en', theme: 'light' } });
    expect(events.at(-1)).toMatchObject({ type: 'hydrated', payload: { theme: 'light' } });
  });
});

type Color = [number, number, number, number];
function color(value: string): Color {
  if (value.startsWith('#')) return [parseInt(value.slice(1, 3), 16), parseInt(value.slice(3, 5), 16), parseInt(value.slice(5, 7), 16), 1];
  const values = value.match(/[\d.]+/g)!.map(Number);
  return [values[0], values[1], values[2], values[3] ?? 1];
}
function over(foreground: Color, background: Color): Color {
  return [...foreground.slice(0, 3).map((channel, i) => channel * foreground[3] + background[i] * (1 - foreground[3])), 1] as Color;
}
function ratio(a: Color, b: Color): number {
  const luminance = (value: Color) => value.slice(0, 3).map(channel => {
    const s = channel / 255; return s <= .04045 ? s / 12.92 : ((s + .055) / 1.055) ** 2.4;
  }).reduce((sum, n, i) => sum + n * [.2126, .7152, .0722][i], 0);
  const x = luminance(a); const y = luminance(b); return (Math.max(x, y) + .05) / (Math.min(x, y) + .05);
}

describe('glass accessibility contracts', () => {
  it.each(['light', 'dark'] as const)('checks locked tokens and AA on %s canvas, glass and control layers', theme => {
    const palette = css.match(new RegExp(`:root\\[data-resolved-theme="${theme}"\\]\\s*\\{([^}]+)\\}`))![1];
    const tokens = Object.fromEntries([...palette.matchAll(/--([\w-]+):\s*([^;]+);/g)].map(match => [match[1], match[2]]));
    const expected = theme === 'light' ? {
      'ambient-base': '#F5F6FA', 'ambient-halo': 'rgba(185, 217, 255, 0.24)',
      'glass-bg': 'rgba(255, 255, 255, 0.78)', 'glass-bg-elevated': 'rgba(255, 255, 255, 0.90)',
      border: 'rgba(0, 0, 0, 0.08)', 'control-border': 'rgba(0, 0, 0, 0.11)',
      'glass-specular': 'inset 0 1px 0 rgba(255, 255, 255, 0.92)',
      text: '#1D1D1F', muted: '#636366', accent: '#0066CC', 'accent-solid': '#0066CC',
      'accent-ink': '#FFFFFF', 'pill-active-bg': 'rgba(0, 102, 204, 0.11)', focus: '#0066CC',
      green: '#1E8E3E', 'status-green': '#28CD41', amber: '#B25E00', red: '#C62828',
    } : {
      'ambient-base': '#101114', 'ambient-halo': 'rgba(34, 68, 119, 0.22)',
      'glass-bg': 'rgba(30, 32, 39, 0.80)', 'glass-bg-elevated': 'rgba(38, 41, 50, 0.92)',
      border: 'rgba(255, 255, 255, 0.10)', 'control-border': 'rgba(255, 255, 255, 0.14)',
      'glass-specular': 'inset 0 1px 0 rgba(255, 255, 255, 0.14)',
      text: '#F5F5F7', muted: '#A1A1A6', accent: '#409CFF', 'accent-solid': '#0071E3',
      'accent-ink': '#FFFFFF', 'pill-active-bg': 'rgba(10, 132, 255, 0.20)', focus: '#409CFF',
      green: '#30D158', 'status-green': '#30D158', amber: '#FFD60A', red: '#FF6961',
    };
    expect(tokens).toMatchObject(expected);
    const read = (key: string) => color(tokens[key]);
    const base = read('ambient-base');
    const canvas = [base, over(read('ambient-halo'), base)];
    const surfaces = ['ambient-base', 'surface', 'surface-raised', 'surface-input'].map(key => ({ key, value: read(key) }));
    for (const [index, backdrop] of canvas.entries()) {
      surfaces.push({ key: `canvas-${index}`, value: backdrop });
      for (const key of ['glass-bg', 'glass-bg-elevated']) {
        const glass = over(read(key), backdrop);
        surfaces.push({ key, value: glass }, { key: `${key} nested`, value: over(read(key), glass) });
      }
    }
    for (const surface of surfaces) {
      for (const foreground of ['text', 'muted', 'accent'])
        expect(ratio(read(foreground), surface.value), `${theme}: ${foreground} on ${surface.key}`).toBeGreaterThanOrEqual(4.5);
      const active = over(read('pill-active-bg'), surface.value);
      const neutral = over([127, 127, 127, .09], surface.value);
      expect(ratio(read('text'), active)).toBeGreaterThanOrEqual(4.5);
      expect(ratio(read('text'), neutral)).toBeGreaterThanOrEqual(4.5);
      expect(ratio(read('muted'), neutral)).toBeGreaterThanOrEqual(4.5);
      for (const status of ['green', 'amber', 'red']) {
        const tint = over([...read(status).slice(0, 3), .12] as Color, surface.value);
        expect(ratio(read('text'), tint)).toBeGreaterThanOrEqual(4.5);
      }
    }
    // Green and amber are status markers, not text colors; dark links and
    // the solid Sapphire button intentionally use different locked tokens.
    expect(ratio(read('accent-ink'), read('accent-solid'))).toBeGreaterThanOrEqual(4.5);
    expect(ratio(color('#1D1D1F'), read('status-green'))).toBeGreaterThanOrEqual(4.5);
    expect(css + settingsCss).not.toMatch(/(?<![-\w])color:\s*var\(--(?:green|amber|red)\)\s*;/);
  });

  it('keeps the header and input row compact and only allows a wide debug split', () => {
    expect(css).not.toMatch(/--ambient-(?:cyan|warm|indigo)|#07594e|#9de4d4|\.header-brand::before/i);
    expect(css).toContain('--glass-blur: blur(20px) saturate(180%)');
    expect(css).toMatch(/\.header-bar\s*\{[^}]*height: 44px;[^}]*padding: 0 12px/);
    expect(css).toMatch(/\.composer-controls\s*\{[^}]*flex-wrap: nowrap;[^}]*height: 32px/);
    expect(css).toMatch(/@media \(min-width: 780px\)\s*\{\s*\.workspace\.show-developer-details/);
    expect(settingsCss).toMatch(/\.provider-catalog\s*\{[^}]*grid-template-columns: repeat\(3, minmax\(0, 1fr\)\)/);
  });

  it('includes opaque reduced-transparency and zero-motion fallbacks', () => {
    const reduced = css.slice(css.indexOf('@media (prefers-reduced-transparency: reduce)'));
    expect(reduced).toContain('--glass-blur: none');
    const opacities = [...reduced.matchAll(/--glass-bg(?:-elevated)?: rgba\([^,]+,[^,]+,[^,]+,\s*([\d.]+)\)/g)];
    expect(opacities).toHaveLength(4);
    for (const match of opacities) expect(Number(match[1])).toBeGreaterThanOrEqual(.96);
    expect(css).toMatch(/@media \(prefers-reduced-motion: reduce\)[\s\S]*animation: none !important; transition: none !important/);
    expect(css).toContain('@supports not ((backdrop-filter: blur(1px))');
  });
});
