import { afterEach, describe, expect, it, vi } from 'vitest';
import { decodeHostEvent, isGhSkillSlug } from '../src/bridge/hostBridge';
import type { BridgeEnvelope, GhWorkbenchState, HostToUiEvent, ParameterControls, UiToHostRequest } from '../src/bridge/protocol';
import { createGhWorkbenchView } from '../src/components/GhWorkbenchView';
import { createHeaderBar } from '../src/components/HeaderBar';
import { setLocale } from '../src/i18n';
import { mountApp } from '../src/main';
import { createInitialState, createStore, reducer } from '../src/state/store';

const inputGuid = '11111111-1111-4111-8111-111111111111';
const errorGuid = '22222222-2222-4222-8222-222222222222';
const warningGuid = '33333333-3333-4333-8333-333333333333';
const markup = '<img src=x onerror=alert(1)>';
const cleanup: (() => void)[] = [];
function controls(cardId = 'capability-1', documentId = '7'): ParameterControls {
  return { cardId, documentId, targetKind: 'Grasshopper', targetId: '42', title: 'Pavilion controls', controls: [
    { name: 'depth', label: 'Depth', min: 0, max: 10, step: 0.25, value: 2, unit: 'm' },
    { name: 'height', label: 'Height', min: 1, max: 20, step: 1, value: 8, unit: 'm' },
    { name: 'closed', label: 'Closed roof', min: 0, max: 1, step: 1, value: 1, kind: 'toggle' },
  ] };
}
function snapshot(cardId = 'capability-1'): GhWorkbenchState {
  const card = controls(cardId);
  return { available: true, documentId: '7', ghDocumentId: '42', documentName: 'Pavilion.ghx',
    stages: [{ id: 'inputs', title: '01 Inputs', colorHex: '#00aaff' }, { id: 'shape', title: '02 Shape', colorHex: '#aaff00' }, { id: 'out', title: '03 Output', colorHex: '#ffaa00' }],
    nodes: [
      { guid: inputGuid, name: 'Number Slider', nickName: 'Depth', stageId: 'inputs', x: 0, y: 0, health: 'ok', solveTimeMs: 0.2, treeBadges: ['{0;0} × 24'], upstreamGuids: [] },
      { guid: errorGuid, name: 'Loft', nickName: markup, stageId: 'shape', x: 300, y: 0, health: 'error', solveTimeMs: 72, treeBadges: [markup], diagnosticMessage: `Invalid curve ${markup}`, upstreamGuids: [inputGuid] },
      { guid: warningGuid, name: 'Output', nickName: 'Roof', stageId: 'out', x: 600, y: 0, health: 'warning', treeBadges: ['{0} × 1'], upstreamGuids: [errorGuid] },
    ],
    wires: [{ fromGuid: inputGuid, toGuid: errorGuid, treeModifier: 'Graft' }, { fromGuid: errorGuid, toGuid: warningGuid, treeModifier: 'Flatten' }],
    groupedControls: [{ stageId: 'inputs', stageTitle: '01 Inputs', controls: [card.controls[0]!] }, { stageId: 'shape', stageTitle: '02 Shape', controls: [card.controls[2]!] },
      { stageId: 'out', stageTitle: '03 Output', controls: [card.controls[1]!] }],
    metrics: { solveTotalMs: 72.2, errorCount: 1, warningCount: 1, gfaM2: 180, wwrPct: 35 }, bakeTargetGuids: [warningGuid], controlsCard: card,
  };
}
const hydrate = (documentId = '7'): HostToUiEvent => ({ type: 'hydrated', payload: {
  locale: 'en', settingsSummary: createInitialState().settings, models: [], skills: [], yolo: false,
  documentName: 'Model.3dm', documentId, units: 'Meters', canUndoLastTurn: false,
} });
const updated = (state = snapshot()): HostToUiEvent => ({ type: 'ghWorkbenchUpdated', payload: { state } });
const envelope = (event: HostToUiEvent) => ({ kind: 'event', id: 'host-event', ...event });
const click = (root: HTMLElement, action: string) => root.querySelector<HTMLButtonElement>(`[data-action="${action}"]`)!.click();
const edit = (input: HTMLInputElement | HTMLTextAreaElement, value: string) => { input.value = value; input.dispatchEvent(new Event('input', { bubbles: true })); };
function fixture(initial = snapshot()) {
  let state = reducer(createInitialState(), hydrate()); state = reducer(state, { type: 'activeTabChanged', payload: { tab: 'workbench' } }); state = reducer(state, updated(initial));
  const store = createStore(state); const send = vi.fn<(request: UiToHostRequest) => boolean | void>(); const focus = vi.fn();
  const view = createGhWorkbenchView(send, store.dispatch, focus);
  const unsubscribe = store.subscribe(next => { setLocale(next.locale); view.update(next); });
  document.body.append(view.element); view.update(store.getState()); cleanup.push(() => { unsubscribe(); view.dispose(); });
  const number = () => view.element.querySelector<HTMLInputElement>('input[type="number"]')!;
  return { view, store, send, focus, number, input: (name: string) => view.element.querySelector<HTMLInputElement | HTMLTextAreaElement>(`[name="${name}"]`)! };
}
function finish(store: ReturnType<typeof createStore>) {
  store.dispatch({ type: 'runStateChanged', payload: { busy: true, canUndoLastTurn: false } });
  store.dispatch({ type: 'runStateChanged', payload: { busy: false, canUndoLastTurn: false } });
}
afterEach(() => { for (const dispose of cleanup.splice(0)) dispose(); document.body.replaceChildren(); setLocale('en'); vi.useRealTimers(); });

describe('workbench bridge and document binding', () => {
  it('decodes exact typed snapshots, toggle capabilities and save feedback', () => {
    for (const event of [updated(), { type: 'ghSkillSaved', payload: { ok: true, slug: 'pavilion-roof', skillPath: '/project/skills/pavilion-roof', message: 'Saved' } } as HostToUiEvent]) {
      expect(decodeHostEvent(JSON.stringify(envelope(event)))).toEqual(event);
    }
    expect(decodeHostEvent(envelope(updated({ available: false, documentId: '7', stages: [], nodes: [], wires: [], groupedControls: [], bakeTargetGuids: [] })))).not.toBeNull();
  });

  it('rejects nonfinite positions, invalid health/GUIDs/colors, unknown properties and forged capabilities', () => {
    const variants = [
      (value: GhWorkbenchState) => { value.nodes[0]!.x = Number.NaN; },
      (value: GhWorkbenchState) => { value.nodes[0]!.guid = 'node-1'; },
      (value: GhWorkbenchState) => { value.nodes[0]!.health = 'unknown' as 'ok'; },
      (value: GhWorkbenchState) => { value.stages[0]!.colorHex = 'url(javascript:alert(1))'; },
      (value: GhWorkbenchState) => { value.metrics!.solveTotalMs = -1; },
      (value: GhWorkbenchState) => { value.controlsCard!.documentId = '8'; },
      (value: GhWorkbenchState) => { value.controlsCard!.controls[2]!.value = 0.5; },
      (value: GhWorkbenchState) => { value.ghDocumentId = errorGuid; },
      (value: GhWorkbenchState) => { Object.assign(value, { apiKey: 'must-not-enter' }); },
    ];
    for (const mutate of variants) { const state = snapshot(); mutate(state); expect(decodeHostEvent(envelope(updated(state)))).toBeNull(); }
    expect(decodeHostEvent({ ...envelope(updated()), payload: snapshot() })).toBeNull();
  });

  it('copies untrusted data, ignores stale documents, invalidates capabilities and preserves tab preference during hydration', () => {
    const f = fixture(); const incoming = snapshot('new-card'); f.store.dispatch(updated(incoming));
    incoming.nodes[0]!.nickName = 'mutated'; incoming.controlsCard!.controls[0]!.value = 9;
    expect(f.store.getState().ghWorkbench?.nodes[0]?.nickName).toBe('Depth');
    expect(f.store.getState().ghWorkbench?.controlsCard?.controls[0]?.value).toBe(2);
    const accepted = f.store.getState().ghWorkbench;
    f.store.dispatch(updated({ ...snapshot(), documentId: '8' })); expect(f.store.getState().ghWorkbench).toBe(accepted);
    f.store.dispatch({ type: 'spatialInteractionsCleared', payload: { documentId: '7' } });
    expect(f.store.getState().ghWorkbench?.controlsCard).toBeUndefined(); expect(f.store.getState().activeParameterCardIds).toEqual([]);
    f.store.dispatch(hydrate('8')); expect(f.store.getState().activeTab).toBe('workbench'); expect(f.store.getState().ghWorkbench).toBeNull();
    f.store.dispatch(updated()); expect(f.store.getState().ghWorkbench).toBeNull();
  });

  it('uses compact roving keyboard tabs while keeping health details in the workbench', () => {
    const f = fixture(); const header = createHeaderBar(f.send, f.store.dispatch, () => {});
    const unsubscribe = f.store.subscribe(header.update); cleanup.push(unsubscribe); document.body.append(header.element); header.update(f.store.getState());
    const workbench = header.element.querySelector<HTMLButtonElement>('[data-tab="workbench"]')!;
    const chat = header.element.querySelector<HTMLButtonElement>('[data-tab="chat"]')!;
    expect(workbench.getAttribute('aria-selected')).toBe('true'); expect(chat.tabIndex).toBe(-1);
    expect(header.element.querySelector('.gh-health-badge')).toBeNull();
    expect(workbench.textContent).toBe('GH');
    expect(f.store.getState().ghWorkbench?.metrics).toMatchObject({ errorCount: 1, warningCount: 1 });
    workbench.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowLeft', bubbles: true }));
    expect(f.store.getState().activeTab).toBe('chat'); expect(document.activeElement).toBe(chat);
    chat.dispatchEvent(new KeyboardEvent('keydown', { key: 'End', bubbles: true })); expect(f.store.getState().activeTab).toBe('workbench');
    const state = snapshot(); state.metrics!.errorCount = 0; f.store.dispatch(updated(state));
    expect(f.store.getState().ghWorkbench?.metrics).toMatchObject({ errorCount: 0, warningCount: 1 });
    state.metrics!.warningCount = 0; f.store.dispatch(updated(state));
    expect(f.store.getState().ghWorkbench?.metrics).toMatchObject({ errorCount: 0, warningCount: 0 });
    expect(header.element.querySelector('.gh-health-badge')).toBeNull();
  });
});

describe('SVG pipeline and targeted actions', () => {
  it('renders native SVG stages, curved wires, tree badges, metrics and health without HTML injection', () => {
    const data = snapshot(); data.documentName = markup; data.stages[0]!.title = markup; data.wires[0]!.treeModifier = markup;
    data.controlsCard!.controls[0]!.label = markup; data.groupedControls[0]!.stageTitle = markup;
    const f = fixture(data); const root = f.view.element;
    expect(root.querySelector('svg')?.namespaceURI).toBe('http://www.w3.org/2000/svg');
    expect(root.querySelectorAll('.gh-stage')).toHaveLength(3); expect(root.querySelectorAll('.gh-node')).toHaveLength(3);
    expect(root.querySelectorAll('.health-error')).toHaveLength(1); expect(root.querySelectorAll('.health-warning')).toHaveLength(1);
    expect(root.querySelector('.gh-wire path')?.getAttribute('d')).toContain(' C ');
    expect(root.querySelector('.gh-slow-pill')?.textContent).toContain('72'); expect(root.textContent).toContain('{0;0} × 24');
    expect(root.textContent).toContain('GFA 180 m²'); expect(root.textContent).toContain('WWR 35%'); expect(root.textContent).toContain(markup);
    expect(root.querySelector('img, script, iframe, foreignObject, [onerror]')).toBeNull();
  });

  it('falls back to staged positions when host coordinates overlap', () => {
    const state = snapshot(); for (const node of state.nodes) { node.x = 0; node.y = 0; }
    const f = fixture(state); const transforms = [...f.view.element.querySelectorAll('.gh-node')].map(node => node.getAttribute('transform'));
    expect(new Set(transforms).size).toBe(3);
  });

  it('supports keyboard node inspection, safe upstream details, diagnose dispatch, Escape focus and retry', () => {
    const f = fixture(); const root = f.view.element; const node = root.querySelector<SVGGElement>(`[data-node-guid="${errorGuid}"]`)!;
    node.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true }));
    const drawer = root.querySelector<HTMLElement>('.gh-diagnostic-drawer')!;
    expect(drawer.hidden).toBe(false); expect(drawer.textContent).toContain(`Invalid curve ${markup}`); expect(drawer.textContent).toContain('Depth · {0;0} × 24');
    expect(document.activeElement).toBe(drawer.querySelector('h3')); expect(drawer.querySelector('img')).toBeNull();
    f.send.mockReturnValue(false); click(root, 'gh-diagnose'); expect(root.textContent).toContain('The request could not be sent');
    f.send.mockReturnValue(true); click(root, 'gh-diagnose');
    expect(f.send).toHaveBeenLastCalledWith({ type: 'ghDiagnoseNode', payload: { ghDocumentId: '42', nodeGuid: errorGuid } });
    drawer.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true })); expect(drawer.hidden).toBe(true); expect(document.activeElement).toBe(node);
    node.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowLeft', bubbles: true })); expect(document.activeElement?.getAttribute('data-node-guid')).toBe(inputGuid);
  });

  it('dispatches exact output/layer bake requests and preserves layer drafts after failed transport', () => {
    const f = fixture(); edit(f.input('gh-target-layer'), `Facade ${markup}`); f.send.mockReturnValue(false); click(f.view.element, 'gh-bake');
    expect(f.input('gh-target-layer').value).toBe(`Facade ${markup}`);
    f.send.mockReturnValue(true); click(f.view.element, 'gh-bake');
    expect(f.send).toHaveBeenLastCalledWith({ type: 'ghBakeOutputs', payload: { ghDocumentId: '42', targetLayer: `Facade ${markup}`, nodeGuids: [warningGuid] } });
    click(f.view.element, 'gh-bake'); expect(f.send).toHaveBeenCalledTimes(2);
    finish(f.store); edit(f.input('gh-target-layer'), ''); click(f.view.element, 'gh-bake');
    expect(f.send.mock.calls.at(-1)?.[0].payload).not.toHaveProperty('targetLayer');
  });
});

describe('full-capability grouped parameter deck', () => {
  it('blocks Bake and Save immediately on local edits, preserves the guard through preview telemetry, and clears it for a new committed capability', () => {
    vi.useFakeTimers(); const f = fixture(); const root = f.view.element;
    click(root, 'gh-open-save'); edit(f.input('gh-skill-slug'), 'pavilion-roof'); edit(f.input('gh-skill-name'), 'Pavilion'); edit(f.input('gh-skill-description'), 'Roof definition');
    edit(f.number(), '4'); click(root, 'gh-bake'); click(root, 'gh-open-save');
    root.querySelector('form')!.dispatchEvent(new Event('submit', { cancelable: true, bubbles: true }));
    expect(f.send).not.toHaveBeenCalled();
    expect(root.querySelector<HTMLButtonElement>('[data-action="gh-save-skill"]')!.disabled).toBe(true);
    expect(root.querySelector<HTMLButtonElement>('[data-action="apply-parameters"]')!.disabled).toBe(false);
    expect(root.querySelector<HTMLElement>('.gh-preview-guard')!.hidden).toBe(false);
    vi.advanceTimersByTime(250); expect(f.send).toHaveBeenLastCalledWith(expect.objectContaining({ type: 'applyParameters' }));
    const preview = snapshot(); preview.previewOnly = true; preview.controlsCard!.controls[0]!.value = 4; f.store.dispatch(updated(preview));
    f.send.mockClear(); click(root, 'gh-bake'); expect(f.send).not.toHaveBeenCalled();
    click(root, 'gh-refresh'); expect(f.send).toHaveBeenLastCalledWith({ type: 'ghInspectWorkbench', payload: { documentId: '7' } });
    const committed = snapshot('committed-card'); committed.controlsCard!.controls[0]!.value = 4; f.store.dispatch(updated(committed));
    expect(root.querySelector<HTMLElement>('.gh-preview-guard')!.hidden).toBe(true);
    expect(root.querySelector<HTMLButtonElement>('[data-action="gh-open-save"]')!.disabled).toBe(false);
    click(root, 'gh-bake'); expect(f.send).toHaveBeenLastCalledWith(expect.objectContaining({ type: 'ghBakeOutputs' }));
  });

  it('blocks a host-only preview before any local edit while keeping Apply available', () => {
    const state = snapshot(); state.previewOnly = true; expect(decodeHostEvent(envelope(updated(state)))).not.toBeNull();
    const f = fixture(state); click(f.view.element, 'gh-bake'); click(f.view.element, 'gh-open-save'); expect(f.send).not.toHaveBeenCalled();
    click(f.view.element, 'apply-parameters'); expect(f.send).toHaveBeenLastCalledWith(expect.objectContaining({ type: 'applyParameters', payload: expect.objectContaining({ commit: true }) }));
  });

  it('debounces one complete value set including toggles and ungrouped controls; Apply cancels its preview', () => {
    vi.useFakeTimers(); const f = fixture();
    expect(f.view.element.querySelectorAll('.gh-control-group')).toHaveLength(3);
    edit(f.number(), '3.1'); vi.advanceTimersByTime(150); edit(f.number(), '3.3'); vi.advanceTimersByTime(249); expect(f.send).not.toHaveBeenCalled();
    vi.advanceTimersByTime(1); expect(f.send).toHaveBeenLastCalledWith({ type: 'applyParameters', payload: {
      cardId: 'capability-1', targetKind: 'Grasshopper', targetId: '42', values: { depth: 3.25, height: 8, closed: 1 }, commit: false,
    } });
    const toggle = f.input('closed') as HTMLInputElement; toggle.checked = false; toggle.dispatchEvent(new Event('change', { bubbles: true }));
    click(f.view.element, 'apply-parameters'); vi.advanceTimersByTime(1000);
    expect(f.send).toHaveBeenCalledTimes(2); expect(f.send).toHaveBeenLastCalledWith({ type: 'applyParameters', payload: {
      cardId: 'capability-1', targetKind: 'Grasshopper', targetId: '42', values: { depth: 3.25, height: 8, closed: 0 }, commit: true,
    } });
  });

  it('preserves focus, draft, collapsed stages and debounce through older same-capability preview telemetry and locale updates', () => {
    vi.useFakeTimers(); const f = fixture(); const input = f.number(); input.focus(); edit(input, '4');
    const group = f.view.element.querySelector<HTMLDetailsElement>('.gh-control-group')!; group.open = false;
    vi.advanceTimersByTime(100);
    const earlierPreview = snapshot(); earlierPreview.controlsCard!.controls[0]!.value = 3; earlierPreview.metrics!.solveTotalMs = 88;
    f.store.dispatch(updated(earlierPreview)); f.store.dispatch({ type: 'localeChanged', payload: { locale: 'zh-CN' } });
    expect(f.number()).toBe(input); expect(input.value).toBe('4'); expect(document.activeElement).toBe(input); expect(group.open).toBe(false);
    expect(f.view.element.textContent).toContain('求解 88 毫秒'); expect(f.view.element.querySelector('[data-action="apply-parameters"]')?.textContent).toBe('应用更改');
    vi.advanceTimersByTime(150); expect(f.send).toHaveBeenCalledTimes(1); expect(f.send.mock.calls[0]?.[0].payload).toMatchObject({ values: { depth: 4 }, commit: false });
  });

  it.each(['hidden', 'busy', 'cleared', 'replaced', 'document', 'disposed'])('cancels a queued preview when %s', reason => {
    vi.useFakeTimers(); const f = fixture(); const input = f.number(); edit(input, '5');
    if (reason === 'hidden') f.store.dispatch({ type: 'activeTabChanged', payload: { tab: 'chat' } });
    else if (reason === 'busy') f.store.dispatch({ type: 'runStateChanged', payload: { busy: true, canUndoLastTurn: false } });
    else if (reason === 'cleared') f.store.dispatch({ type: 'spatialInteractionsCleared', payload: { documentId: '7' } });
    else if (reason === 'replaced') f.store.dispatch(updated(snapshot('new-card')));
    else if (reason === 'document') f.store.dispatch(hydrate('8'));
    else f.view.dispose();
    vi.advanceTimersByTime(1000); expect(f.send).not.toHaveBeenCalled();
    if (reason === 'hidden' || reason === 'busy') expect(input.disabled).toBe(true);
    else expect(input.isConnected).toBe(false);
  });

  it('never authorizes controls from display metadata and retains a draft when sending fails', () => {
    const data = snapshot(); delete data.controlsCard; const unbound = fixture(data);
    expect(unbound.view.element.querySelector('input[type="range"]')).toBeNull(); expect(unbound.view.element.textContent).toContain('Refresh to obtain');
    const f = fixture(); edit(f.number(), '6'); f.send.mockReturnValue(false); click(f.view.element, 'apply-parameters');
    expect(f.number().value).toBe('6'); expect(f.view.element.textContent).toContain('The parameters could not be sent');
    f.send.mockReturnValue(true); click(f.view.element, 'apply-parameters'); expect(f.send).toHaveBeenCalledTimes(2);
  });
});

describe('save-as-skill popover', () => {
  const submit = (f: ReturnType<typeof fixture>) => f.view.element.querySelector('form')!.dispatchEvent(new Event('submit', { cancelable: true, bubbles: true }));
  function draft(f: ReturnType<typeof fixture>, slug = 'pavilion-roof') {
    click(f.view.element, 'gh-open-save'); edit(f.input('gh-skill-slug'), slug); edit(f.input('gh-skill-name'), 'Pavilion Roof');
    edit(f.input('gh-skill-name-zh'), '亭子屋顶'); edit(f.input('gh-skill-description'), `Parametric roof ${markup}`);
  }
  it.each(['../escape', 'UPPER', '', 'a', 'CON', 'con', 'nul', 'com1', 'lpt9', 'builtin', 'examples', 'system'])('rejects invalid or reserved slug %j without sending', slug => {
    const f = fixture(); draft(f, slug); submit(f); expect(f.send).not.toHaveBeenCalled(); expect(isGhSkillSlug(slug)).toBe(false);
    expect(f.input('gh-skill-slug').getAttribute('aria-invalid')).toBe('true');
  });

  it('preserves fields on failed transport, sends bilingual metadata, and renders feedback/path as inert text', () => {
    const f = fixture(); draft(f); f.send.mockReturnValue(false); submit(f);
    expect(f.view.element.textContent).toContain('Your draft is ready to retry'); expect(f.input('gh-skill-description').value).toContain(markup);
    f.send.mockReturnValue(true); submit(f);
    expect(f.send).toHaveBeenLastCalledWith({ type: 'ghSaveAsSkill', payload: { ghDocumentId: '42', slug: 'pavilion-roof', name: 'Pavilion Roof', nameZh: '亭子屋顶', description: `Parametric roof ${markup}` } });
    expect(f.view.element.querySelector<HTMLButtonElement>('[data-action="gh-save-skill"]')!.disabled).toBe(true);
    f.store.dispatch({ type: 'ghSkillSaved', payload: { ok: false, slug: 'pavilion-roof', message: `Failed ${markup}` } });
    expect(f.view.element.querySelector('.gh-save-feedback')?.textContent).toBe(`Failed ${markup}`);
    submit(f); f.store.dispatch({ type: 'ghSkillSaved', payload: { ok: true, slug: 'pavilion-roof', skillPath: `/skills/${markup}`, message: `Saved ${markup}` } });
    expect(f.view.element.querySelector('.gh-save-feedback')?.textContent).toContain(`/skills/${markup}`);
    expect(f.view.element.querySelector('img, script, [onerror]')).toBeNull();
    f.view.element.querySelector('form')!.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }));
    expect(f.view.element.querySelector<HTMLFormElement>('form')!.hidden).toBe(true);
    expect(document.activeElement).toBe(f.view.element.querySelector('[data-action="gh-open-save"]'));
  });

  it('discards old-document drafts and ignores late save feedback', () => {
    const f = fixture(); draft(f); submit(f); f.store.dispatch(hydrate('8'));
    f.store.dispatch({ type: 'ghSkillSaved', payload: { ok: true, slug: 'pavilion-roof', message: 'Old document saved' } });
    expect(f.input('gh-skill-slug').value).toBe(''); expect(f.view.element.querySelector('.gh-save-feedback')?.textContent).toBe('');
  });
  it('keeps the successful receipt visible across a same-document host context reset', () => {
    const f = fixture(); draft(f); submit(f);
    f.store.dispatch(updated({ available: false, documentId: '7', stages: [], nodes: [], wires: [], groupedControls: [], bakeTargetGuids: [] }));
    f.store.dispatch({ type: 'ghSkillSaved', payload: { ok: true, slug: 'pavilion-roof', skillPath: '/project/skills/pavilion-roof/SKILL.md', message: 'Saved' } });
    const receipt = f.view.element.querySelector<HTMLElement>('.gh-save-feedback')!;
    expect(receipt.hidden).toBe(false); expect(receipt.textContent).toContain('/project/skills/pavilion-roof/SKILL.md');
    expect(receipt.closest('.gh-content')).toBeNull();
    f.store.dispatch(updated(snapshot('rebound-capability')));
    expect(receipt.textContent).toContain('Saved'); expect(receipt.hidden).toBe(false);
  });
});

interface TestWindow extends Window { mikiRhinoHost?: { postMessage(message: string): void }; __mikiRhinoReceive?: (message: unknown) => void }
function appFixture() {
  // This test does not use viewport markup; make jsdom's unavailable canvas explicit.
  vi.spyOn(HTMLCanvasElement.prototype, 'getContext').mockReturnValue(null);
  const browser = window as TestWindow; const requests: BridgeEnvelope[] = [];
  browser.mikiRhinoHost = { postMessage: message => requests.push(JSON.parse(message) as BridgeEnvelope) };
  const root = document.createElement('div'); document.body.append(root); const dispose = mountApp(root);
  cleanup.push(() => { dispose(); delete browser.mikiRhinoHost; });
  const receive = (event: HostToUiEvent) => browser.__mikiRhinoReceive!(envelope(event)); receive(hydrate());
  return { root, requests, receive };
}
describe('mounted workbench integration', () => {
  it('refresh discovers a newly active GH document while later mutations bind its new identity', () => {
    const f = appFixture(); f.receive(updated());
    f.root.querySelector<HTMLButtonElement>('[data-tab="workbench"]')!.click();
    click(f.root, 'gh-refresh');
    expect(f.requests.at(-1)?.payload).toEqual({ documentId: '7' });
    const next = snapshot('new-document-capability'); next.ghDocumentId = '43'; next.documentName = 'Another graph';
    next.controlsCard!.targetId = '43'; f.receive(updated(next));
    expect(f.root.querySelector('.gh-workbench')!.textContent).toContain('Another graph');
    click(f.root, 'gh-bake');
    expect(f.requests.at(-1)).toMatchObject({ type: 'ghBakeOutputs', payload: { ghDocumentId: '43' } });
  });

  it('inspects on tab entry and starts parametric chat from empty state with prompt focus', () => {
    const f = appFixture(); f.root.querySelector<HTMLButtonElement>('[data-tab="workbench"]')!.click();
    expect(f.requests.at(-1)).toMatchObject({ type: 'ghInspectWorkbench', payload: { documentId: '7' } });
    expect(f.root.querySelector<HTMLElement>('.conversation')!.hidden).toBe(true);
    click(f.root, 'gh-start-parametric');
    expect(f.root.querySelector<HTMLElement>('.conversation')!.hidden).toBe(false);
    expect(f.root.querySelector('[data-action="toggle-parametric"]')?.getAttribute('aria-pressed')).toBe('true');
    expect(document.activeElement).toBe(f.root.querySelector('[name="prompt"]'));
    const prompt = f.root.querySelector<HTMLTextAreaElement>('[name="prompt"]')!; prompt.value = 'Create a lofted roof';
    f.root.querySelector('.composer')!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
    expect(f.requests.at(-1)).toMatchObject({ type: 'sendPrompt', payload: { parametricMode: true, documentId: '7' } });
  });

  it('keeps real approval/stop actions visible during workbench commits and rejects stale document events', () => {
    const f = appFixture(); f.receive(updated()); f.root.querySelector<HTMLButtonElement>('[data-tab="workbench"]')!.click();
    click(f.root, 'gh-bake'); expect(f.requests.at(-1)?.type).toBe('ghBakeOutputs');
    f.receive({ type: 'runStateChanged', payload: { busy: true, canUndoLastTurn: false } });
    f.receive({ type: 'approvalRequested', payload: { approvalId: 'bake-approval', kind: 'DestructiveChange', title: 'Bake outputs', description: 'Create objects on the selected layer.', nonBypassable: true } });
    expect(f.root.querySelector<HTMLElement>('.inspector')!.hidden).toBe(false);
    expect(f.root.querySelector('.workspace')?.classList.contains('has-approvals')).toBe(true);
    const approve = [...f.root.querySelectorAll<HTMLButtonElement>('.approval-actions button')].find(button => button.textContent === 'Apply')!; approve.click();
    expect(f.requests.at(-1)).toMatchObject({ type: 'resolveApproval', payload: { approvalId: 'bake-approval', approved: true, mode: 'apply' } });
    click(f.root, 'gh-stop'); expect(f.requests.at(-1)?.type).toBe('stopRun');
    f.receive(hydrate('8')); f.receive(updated());
    expect(f.root.querySelector<HTMLElement>('.gh-content')!.hidden).toBe(true);
    expect(f.root.querySelector<HTMLButtonElement>('[data-action="gh-bake"]')!.disabled).toBe(true);
  });
});

it('binds tidy to the displayed graph and displays the bounded explanation verbatim', () => {
  const { view, send, store } = fixture();
  click(view.element, 'gh-tidy');
  expect(send).toHaveBeenCalledWith({ type: 'ghTidyCanvas', payload: { ghDocumentId: '42', applyLayout: true, renameGenericSliders: true } });
  const payload = { ghDocumentId: '42', applied: true, movedCount: 3, renamedCount: 1, groupCount: 5,
    markdownSummary: '<script>alert(1)</script>' };
  const event: HostToUiEvent = { type: 'ghCanvasExplained', payload };
  expect(decodeHostEvent(envelope(event))).toEqual(event);
  store.dispatch(event);
  expect(view.element.querySelector('.gh-explanation')?.textContent).toBe(payload.markdownSummary);
  expect(view.element.querySelector('.gh-explanation script')).toBeNull();
  store.dispatch({ type: 'spatialInteractionsCleared', payload: { documentId: '7' } });
  click(view.element, 'gh-tidy'); expect(send).toHaveBeenCalledTimes(1);
  store.dispatch(event); expect(store.getState().ghExplanation).toBeNull();
  store.dispatch(updated({ ...snapshot(), ghDocumentId: '88', controlsCard: undefined, groupedControls: [] }));
  store.dispatch(event); expect(store.getState().ghExplanation).toBeNull();
  expect(decodeHostEvent(envelope({ ...event, payload: { ...payload, markdownSummary: '界'.repeat(6000) } }))).toBeNull();
});

it('settles a rejected setup, preserves an unrelated busy run, and retries after same-graph refresh', () => {
  const { view, store, send } = fixture();
  click(view.element, 'gh-tidy');
  expect(store.getState().ghTidyState).toBe('pending');
  store.dispatch({ type: 'runStateChanged', payload: { busy: true, canUndoLastTurn: false } });
  store.dispatch({ type: 'ghTidyRejected', payload: { ghDocumentId: '99' } });
  expect(store.getState().ghTidyState).toBe('pending');
  const rejected: HostToUiEvent = { type: 'ghTidyRejected', payload: { ghDocumentId: '42' } };
  expect(decodeHostEvent(envelope(rejected))).toEqual(rejected);
  store.dispatch(rejected);
  expect(store.getState().ghTidyState).toBe('stale'); expect(store.getState().busy).toBe(true);
  store.dispatch({ type: 'runStateChanged', payload: { busy: false, canUndoLastTurn: false } });
  click(view.element, 'gh-tidy'); expect(send).toHaveBeenCalledTimes(1);
  click(view.element, 'gh-refresh'); expect(send).toHaveBeenLastCalledWith({ type: 'ghInspectWorkbench', payload: { documentId: '7' } });
  store.dispatch(updated(snapshot('new-capability')));
  click(view.element, 'gh-tidy');
  expect(store.getState().ghTidyState).toBe('pending');
  expect(send.mock.calls.filter(([message]) => message.type === 'ghTidyCanvas')).toHaveLength(2);
});

it.each([
  'Grasshopper has edits available to redo. Applying this layout would clear that history. You can still inspect the tidy plan.',
  'Grasshopper 有可重做的编辑。应用布局会清除重做历史。您仍可查看整理计划。',
])('displays one graph-bound redo refusal in the active Workbench', message => {
  const f = appFixture(); f.receive(updated());
  f.root.querySelector<HTMLButtonElement>('[data-tab="workbench"]')!.click();
  click(f.root, 'gh-tidy');
  f.receive({ type: 'runStateChanged', payload: { busy: true, canUndoLastTurn: false } });
  const rejection = (ghDocumentId: string): HostToUiEvent => ({ type: 'ghTidyRejected', payload: { ghDocumentId, message } });
  f.receive(rejection('99'));
  expect(f.root.textContent).not.toContain(message);
  f.receive(rejection('42'));
  f.receive({ type: 'runStateChanged', payload: { busy: false, canUndoLastTurn: false } });
  const status = f.root.querySelector<HTMLElement>('.gh-explanation')!;
  expect(status.hidden).toBe(false); expect(status.textContent).toBe(message);
  expect(f.root.textContent?.split(message)).toHaveLength(2);
  expect(f.root.querySelector<HTMLButtonElement>('[data-action="gh-tidy"]')!.disabled).toBe(true);
  f.receive(updated(snapshot('fresh')));
  expect(status.hidden).toBe(true);
  expect(f.root.querySelector<HTMLButtonElement>('[data-action="gh-tidy"]')!.disabled).toBe(false);
});
