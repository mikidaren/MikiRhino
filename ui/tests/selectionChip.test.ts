import { afterEach, describe, expect, it, vi } from 'vitest';
import type { HostToUiEvent, SelectionSummary } from '../src/bridge/protocol';
import { decodeHostEvent } from '../src/bridge/hostBridge';
import { createComposer } from '../src/components/Composer';
import { createInitialState, createStore, reducer } from '../src/state/store';
import { setLocale } from '../src/i18n';

function selection(count = 2): SelectionSummary {
  return {
    count, objectIds: Array.from({ length: Math.min(count, 64) }, (_, index) => `${(index + 1).toString(16).padStart(8, '0')}-0000-0000-0000-000000000001`),
    truncated: count > 64, geometryCountsByType: count ? { Brep: count } : {}, layerNames: count ? ['Facade'] : [],
  };
}

function hydrate(value?: SelectionSummary, documentId = '7'): HostToUiEvent {
  return { type: 'hydrated', payload: { locale: 'en', settingsSummary: createInitialState().settings, models: [], skills: [], yolo: false,
    documentName: 'Project', units: 'Meters', documentId, canUndoLastTurn: false, ...(value ? { selection: value } : {}) } };
}

function setup(value = selection()) {
  const store = createStore({ ...createInitialState(), selection: value, documentId: '7' });
  const send = vi.fn();
  const composer = createComposer(send, store.dispatch);
  const unsubscribe = store.subscribe(composer.update);
  composer.update(store.getState()); document.body.append(composer.element);
  const button = (action: string) => composer.element.querySelector<HTMLButtonElement>(`[data-action="${action}"]`)!;
  const chip = composer.element.querySelector<HTMLElement>('.selection-chip')!;
  const input = composer.element.querySelector('textarea')!;
  const submit = () => { input.value = 'align these'; composer.element.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true })); };
  return { store, send, composer, button, chip, input, submit, dispose: () => { unsubscribe(); composer.dispose(); } };
}

afterEach(() => { document.body.replaceChildren(); setLocale('en'); });

describe('selection state and bridge', () => {
  it('hydrates and updates a defensive snapshot without changing the include preference', () => {
    const value = { ...selection(), boundingBoxMinMaxM: [1, 2, 3, 4, 5, 6] };
    let state = reducer(createInitialState(), hydrate(value));
    value.objectIds[0] = 'changed'; value.layerNames[0] = 'changed'; value.geometryCountsByType.Brep = 99; value.boundingBoxMinMaxM[0] = -10;
    expect(state.selection.objectIds[0]).not.toBe('changed'); expect(state.selection.layerNames).toEqual(['Facade']);
    expect(state.selection.geometryCountsByType).toEqual({ Brep: 2 }); expect(state.selection.boundingBoxMinMaxM).toEqual([1, 2, 3, 4, 5, 6]);
    state = reducer(state, { type: 'selectionInclusionChanged', payload: { includeSelection: false } });
    state = reducer(state, { type: 'selectionChanged', payload: { selection: selection(65) } });
    expect(state.selection.count).toBe(65); expect(state.selection.objectIds).toHaveLength(64); expect(state.selection.truncated).toBe(true);
    expect(state.includeSelection).toBe(false);
    state = reducer(state, { type: 'chatCleared', payload: {} });
    expect(state.selection.count).toBe(65); expect(state.includeSelection).toBe(false);
    state = reducer(state, hydrate(selection(1), '8'));
    expect(state.selection.count).toBe(1); expect(state.includeSelection).toBe(false);
  });

  it('accepts older hydration without selection and clears stale state', () => {
    const previous = { ...createInitialState(), selection: selection(), documentId: '7' };
    const event = hydrate();
    expect(decodeHostEvent({ kind: 'event', id: 'e', ...event })).toEqual(event);
    expect(reducer(previous, event).selection.count).toBe(0);
  });

  it('decodes bounded selection events and hydrated selection', () => {
    const event = { type: 'selectionChanged', payload: { selection: selection(70) } };
    expect(decodeHostEvent(JSON.stringify({ kind: 'event', id: 'e', ...event }))).toEqual(event);
    const hydrated = hydrate(selection());
    expect(decodeHostEvent({ kind: 'event', id: 'e', ...hydrated })).toEqual(hydrated);
  });

  it.each([
    { count: -1 }, { count: 2.5 }, { objectIds: [] }, { truncated: 'false' },
    { geometryCountsByType: { Brep: 3 } }, { layerNames: ['a\nname'] }, { layerNames: ['x'.repeat(121)] },
    { boundingBoxMinMaxM: [0, 0, 0, 1, 1] }, { boundingBoxMinMaxM: [0, 0, 0, Number.NaN, 1, 1] },
    { boundingBoxMinMaxM: [2, 0, 0, 1, 1, 1] }, { apiKey: 'never-propagate' },
  ])('rejects malformed or unbounded selection state %j', (patch) => {
    expect(decodeHostEvent({ kind: 'event', id: 'e', type: 'selectionChanged', payload: { selection: { ...selection(), ...patch } } })).toBeNull();
  });
});

describe('live selection chip', () => {
  it('renders counts, geometry types and layers, and hides for an empty selection', () => {
    const ui = setup();
    expect(ui.chip.hidden).toBe(false); expect(ui.chip.textContent).toContain('Selected: 2 objects');
    expect(ui.chip.textContent).toContain('2 Brep'); expect(ui.chip.textContent).toContain('Facade');
    ui.store.dispatch({ type: 'selectionChanged', payload: { selection: selection(0) } });
    expect(ui.chip.hidden).toBe(true); ui.dispose();
  });

  it('toggles inclusion accessibly and sends the choice with the prompt', () => {
    const ui = setup();
    expect(ui.button('toggle-selection').getAttribute('aria-pressed')).toBe('true');
    ui.input.value = 'draft'; ui.button('toggle-selection').click();
    expect(ui.input.value).toBe('draft'); expect(ui.store.getState().includeSelection).toBe(false);
    expect(ui.button('toggle-selection').getAttribute('aria-pressed')).toBe('false');
    expect(ui.chip.textContent).toContain('Excluded from prompt');
    ui.submit();
    expect(ui.send).toHaveBeenLastCalledWith({ type: 'sendPrompt', payload: { text: 'align these', architecturalMode: true, includeSelection: false, documentId: '7' } });
    ui.button('toggle-selection').click(); ui.submit();
    expect(ui.send).toHaveBeenLastCalledWith({ type: 'sendPrompt', payload: { text: 'align these', architecturalMode: true, includeSelection: true, documentId: '7' } });
    ui.dispose();
  });

  it('focuses and clears through document-bound host actions, waiting for native selection updates', () => {
    const ui = setup();
    ui.button('focus-selection').click(); expect(ui.send).toHaveBeenLastCalledWith({ type: 'focusSelection', payload: { documentId: '7' } });
    ui.button('clear-selection').click(); expect(ui.send).toHaveBeenLastCalledWith({ type: 'clearSelection', payload: { documentId: '7' } });
    expect(ui.store.getState().selection.count).toBe(2);
    ui.store.dispatch({ type: 'selectionChanged', payload: { selection: selection(0) } }); expect(ui.chip.hidden).toBe(true);
    ui.dispose();
  });

  it('shows truncation, renders labels as text, and localizes without losing the draft', () => {
    const ui = setup({ ...selection(70), layerNames: ['<img src=x onerror=alert(1)>'] });
    expect(ui.chip.textContent).toContain('First 64 IDs included'); expect(ui.chip.querySelector('img')).toBeNull();
    ui.input.value = 'draft'; setLocale('zh-CN'); ui.store.dispatch({ type: 'localeChanged', payload: { locale: 'zh-CN' } });
    expect(ui.chip.textContent).toContain('已选：70 个对象'); expect(ui.chip.textContent).toContain('包含前 64 个对象标识');
    expect(ui.input.value).toBe('draft'); ui.dispose();
  });

  it('keeps the current chip and localizes a rejected host action', () => {
    const ui = setup(); ui.send.mockImplementation(() => { throw new Error('secret transport details'); });
    ui.button('clear-selection').click();
    expect(ui.chip.hidden).toBe(false); expect(ui.composer.element.textContent).toContain('Check the active document');
    expect(ui.composer.element.textContent).not.toContain('secret transport details'); ui.dispose();
  });
});
