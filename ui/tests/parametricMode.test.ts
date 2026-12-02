import { afterEach, describe, expect, it, vi } from 'vitest';
import { createComposer } from '../src/components/Composer';
import { createInitialState, createStore } from '../src/state/store';
import { setLocale } from '../src/i18n';

afterEach(() => { document.body.replaceChildren(); setLocale('en'); });

function fixture() {
  const store = createStore(); const send = vi.fn();
  const composer = createComposer(send, store.dispatch);
  const unsubscribe = store.subscribe(composer.update);
  composer.update(store.getState()); document.body.append(composer.element);
  const toggle = composer.element.querySelector<HTMLButtonElement>('[data-action="toggle-parametric"]')!;
  const input = composer.element.querySelector('textarea')!;
  const submit = () => { input.value = 'Explore a tower'; composer.element.dispatchEvent(new Event('submit', { cancelable: true })); };
  return { store, send, composer, toggle, input, submit, dispose: () => { unsubscribe(); composer.dispose(); } };
}

describe('Parametric Mode', () => {
  it('defaults off, toggles in store and includes the enabled choice in the real sendPrompt request', () => {
    const f = fixture();
    expect(f.store.getState().parametricMode).toBe(false);
    expect(f.toggle.getAttribute('aria-pressed')).toBe('false');
    f.submit(); expect(f.send.mock.lastCall?.[0].payload).not.toHaveProperty('parametricMode');
    f.input.value = 'keep my draft'; f.toggle.click();
    expect(f.store.getState().parametricMode).toBe(true); expect(f.input.value).toBe('keep my draft');
    expect(f.toggle.getAttribute('aria-pressed')).toBe('true');
    f.submit(); expect(f.send).toHaveBeenLastCalledWith({ type: 'sendPrompt', payload: {
      text: 'Explore a tower', architecturalMode: true, includeSelection: true, parametricMode: true,
    } });
    f.toggle.click(); f.submit(); expect(f.send.mock.lastCall?.[0].payload).not.toHaveProperty('parametricMode'); f.dispose();
  });

  it('preserves the preference across chat reset, document hydration, and component remount', () => {
    const f = fixture(); f.toggle.click(); f.store.dispatch({ type: 'chatCleared', payload: {} });
    f.store.dispatch({ type: 'hydrated', payload: { locale: 'en', settingsSummary: createInitialState().settings,
      models: [], skills: [], yolo: false, documentId: '42', documentName: 'Tower', units: 'Meters', canUndoLastTurn: false } });
    expect(f.store.getState().parametricMode).toBe(true);
    const mounted = createComposer(f.send, f.store.dispatch); mounted.update(f.store.getState());
    expect(mounted.element.querySelector('[data-action="toggle-parametric"]')?.getAttribute('aria-pressed')).toBe('true');
    mounted.dispose(); f.dispose();
  });

  it('localizes the pill and explanation without losing the draft and disables it during a run', () => {
    const f = fixture(); f.input.value = 'draft'; setLocale('zh-CN'); f.store.dispatch({ type: 'localeChanged', payload: { locale: 'zh-CN' } });
    expect(f.toggle.getAttribute('aria-label')).toBe('参数化'); expect(f.toggle.querySelector('svg')).not.toBeNull(); expect(f.toggle.title).toContain('Grasshopper'); expect(f.input.value).toBe('draft');
    f.store.dispatch({ type: 'runStateChanged', payload: { busy: true, canUndoLastTurn: false } });
    expect(f.toggle.disabled).toBe(true); f.toggle.click(); expect(f.store.getState().parametricMode).toBe(false);
    f.store.dispatch({ type: 'runStateChanged', payload: { busy: false, canUndoLastTurn: false } });
    f.toggle.click(); expect(f.store.getState().parametricMode).toBe(true); f.dispose();
  });
});
