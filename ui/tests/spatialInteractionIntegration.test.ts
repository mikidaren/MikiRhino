import { afterEach, describe, expect, it, vi } from 'vitest';
import { decodeHostEvent } from '../src/bridge/hostBridge';
import { isMarkupImage, MAX_MARKUP_DATA_URL_LENGTH } from '../src/bridge/markupImage';
import type { BridgeEnvelope, HostToUiEvent, MarkupCaptured, ParameterControls, UiToHostRequest } from '../src/bridge/protocol';
import { createChatTimeline } from '../src/components/ChatTimeline';
import { createComposer } from '../src/components/Composer';
import { setLocale } from '../src/i18n';
import { mountApp } from '../src/main';
import { createInitialState, createStore, reducer } from '../src/state/store';

// The same small, valid PNG used by the C# bridge contract tests. Canvas paint is mocked in jsdom.
const png = 'data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGP4z8DwHwAFAAH/iZk9HQAAAABJRU5ErkJggg==';
const cleanup: (() => void)[] = [];
const capture = (documentId = '7', captureId = 'capture-1'): MarkupCaptured => ({
  documentId, captureId, viewportName: 'Perspective', cameraSummary: 'eye=(1,2,3); target=(0,0,0); units=m', imageDataUrl: png,
});
const card = (cardId = 'card-1', documentId = '7', targetId = 'definition-1'): ParameterControls => ({
  cardId, documentId, title: 'Facade depth', targetKind: 'Grasshopper', targetId,
  controls: [{ name: 'depth', label: 'Depth', min: 0, max: 10, step: 0.25, value: 2, unit: 'm' }],
});
const hydrate = (documentId = '7', locale: 'en' | 'zh-CN' = 'en'): HostToUiEvent => ({
  type: 'hydrated', payload: { locale, settingsSummary: createInitialState().settings, models: [], skills: [], yolo: false,
    documentName: 'Model', units: 'Meters', documentId, canUndoLastTurn: false },
});
const envelope = (event: HostToUiEvent) => ({ kind: 'event', id: 'host-event', ...event });
const capturedState = () => {
  let state = reducer(createInitialState(), hydrate());
  state = reducer(state, { type: 'markupCaptureRequested', payload: { documentId: '7' } });
  return reducer(state, { type: 'markupCaptured', payload: capture() });
};
const draftState = () => reducer(capturedState(), { type: 'markupAttached', payload: {
  documentId: '7', markupCaptureId: 'capture-1', annotatedViewportImage: png,
  cameraSummary: capture().cameraSummary, markupNote: 'Recess this bay',
} });
const click = (root: HTMLElement, action: string) => root.querySelector<HTMLButtonElement>(`[data-action="${action}"]`)!.click();
const edit = (input: HTMLInputElement, value: string) => { input.value = value; input.dispatchEvent(new Event('input', { bubbles: true })); };

afterEach(() => {
  for (const dispose of cleanup.splice(0)) dispose();
  document.body.replaceChildren(); setLocale('en'); vi.useRealTimers(); vi.restoreAllMocks();
});

describe('spatial bridge validation', () => {
  it('decodes markup, standalone controls, nested message controls and document-bound invalidation', () => {
    const events: HostToUiEvent[] = [
      { type: 'markupCaptured', payload: capture() }, { type: 'parameterControls', payload: card() },
      { type: 'messageCommitted', payload: { message: { id: 'm', role: 'assistant', text: 'Adjust the facade', parameterControls: card() } } },
      { type: 'spatialInteractionsCleared', payload: { documentId: '7' } },
    ];
    for (const event of events) expect(decodeHostEvent(JSON.stringify(envelope(event)))).toEqual(event);
    expect(isMarkupImage(png)).toBe(true);
  });

  it.each([
    { step: 0 }, { step: -1 }, { step: 11 }, { max: Number.POSITIVE_INFINITY }, { value: Number.NaN },
    { min: 10 }, { value: -0.25 }, { value: 10.25 }, { value: 2.1 }, { unit: 'm'.repeat(33) },
    { min: 1e16, max: 1e16 + 100, step: 0.25, value: 1e16 }, { step: 1e-20 },
  ])('rejects unsafe or off-grid controls %j', patch => {
    const data = card(); Object.assign(data.controls[0]!, patch);
    expect(decodeHostEvent(envelope({ type: 'parameterControls', payload: data }))).toBeNull();
  });

  it('enforces the 32-control bound, unique names, closed objects, and host-only assistant cards', () => {
    const data = card(); data.controls = Array.from({ length: 32 }, (_, index) => ({ ...data.controls[0]!, name: `p${index}` }));
    expect(decodeHostEvent(envelope({ type: 'parameterControls', payload: data }))).not.toBeNull();
    data.controls.push({ ...data.controls[0]!, name: 'overflow' });
    expect(decodeHostEvent(envelope({ type: 'parameterControls', payload: data }))).toBeNull();
    const duplicate = card(); duplicate.controls.push({ ...duplicate.controls[0]! });
    expect(decodeHostEvent(envelope({ type: 'parameterControls', payload: duplicate }))).toBeNull();
    expect(decodeHostEvent({ ...envelope({ type: 'parameterControls', payload: card() }), payload: { ...card(), apiKey: 'must-not-enter-state' } })).toBeNull();
    expect(decodeHostEvent(envelope({ type: 'messageCommitted', payload: { message: { id: 'm', role: 'user', text: '', parameterControls: card() } } }))).toBeNull();
  });

  it('rejects oversized, malformed and unbounded markup before loading an image', () => {
    const alteredHeader = (width: number, height: number) => {
      const bytes = Uint8Array.from(atob(png.slice(22)), char => char.charCodeAt(0));
      const view = new DataView(bytes.buffer); view.setUint32(16, width); view.setUint32(20, height);
      return `data:image/png;base64,${btoa(String.fromCharCode(...bytes))}`;
    };
    for (const imageDataUrl of [png + 'A'.repeat(MAX_MARKUP_DATA_URL_LENGTH), 'https://example.test/image.png',
      'data:image/png;base64,iVBORw0KGgo=', alteredHeader(1281, 720), alteredHeader(1280, 1281), alteredHeader(0, 1)]) {
      expect(decodeHostEvent(envelope({ type: 'markupCaptured', payload: { ...capture(), imageDataUrl } }))).toBeNull();
    }
    expect(decodeHostEvent(envelope({ type: 'markupCaptured', payload: { ...capture(), cameraSummary: 'x'.repeat(2049) } }))).toBeNull();
    expect(decodeHostEvent({ kind: 'event', id: 'e', type: 'spatialInteractionsCleared', payload: { documentId: '7', cardId: 'extra' } })).toBeNull();
  });
});

describe('ephemeral document-bound state', () => {
  it('accepts only a requested capture from the active document and requires its exact camera/capability when attaching', () => {
    const initial = reducer(createInitialState(), hydrate());
    expect(reducer(initial, { type: 'markupCaptured', payload: capture() }).markupCapture).toBeNull();
    const waiting = reducer(initial, { type: 'markupCaptureRequested', payload: { documentId: '7' } });
    expect(reducer(waiting, { type: 'markupCaptured', payload: capture('8') }).markupCapture).toBeNull();
    const missingIds = { ...capture() }; delete missingIds.captureId; delete missingIds.documentId;
    expect(reducer(waiting, { type: 'markupCaptured', payload: missingIds }).markupCapture).toBeNull();
    const captured = reducer(waiting, { type: 'markupCaptured', payload: capture() });
    expect(captured.markupCapture?.captureId).toBe('capture-1');
    for (const patch of [{ documentId: '8' }, { markupCaptureId: 'other' }, { cameraSummary: 'different camera' }]) {
      expect(reducer(captured, { type: 'markupAttached', payload: {
        documentId: '7', markupCaptureId: 'capture-1', annotatedViewportImage: png,
        cameraSummary: capture().cameraSummary, markupNote: '', ...patch,
      } }).markupDraft).toBeNull();
    }
  });

  it('drops late captures after cancellation, chat reset, or switching documents', () => {
    const waiting = reducer(reducer(createInitialState(), hydrate()), { type: 'markupCaptureRequested', payload: { documentId: '7' } });
    const resets = [reducer(waiting, { type: 'markupCaptureCancelled', payload: {} }),
      reducer(waiting, { type: 'chatCleared', payload: {} }), reducer(waiting, hydrate('8'))];
    for (const state of resets) expect(reducer(state, { type: 'markupCaptured', payload: capture() }).markupCapture).toBeNull();
    expect(reducer(draftState(), hydrate('8')).markupDraft).toBeNull();
    expect(reducer(draftState(), { type: 'chatCleared', payload: {} }).markupDraft).toBeNull();
  });

  it('keeps drafts for locale/settings hydration and unrelated clears, but clears matching native invalidation', () => {
    let state = reducer(draftState(), hydrate('7', 'zh-CN'));
    expect(state.markupDraft?.markupCaptureId).toBe('capture-1');
    state = reducer(state, { type: 'parameterControls', payload: card() });
    state = reducer(state, { type: 'spatialInteractionsCleared', payload: { documentId: '8' } });
    expect(state.markupDraft).not.toBeNull(); expect(state.activeParameterCardIds).toEqual(['card-1']);
    state = reducer(state, { type: 'spatialInteractionsCleared', payload: { documentId: '7' } });
    expect(state.markupDraft).toBeNull(); expect(state.markupCapture).toBeNull(); expect(state.activeParameterCardIds).toEqual([]);
    expect(state.messages[0]?.parameterControls?.cardId).toBe('card-1');
  });

  it('clones controls, ignores other documents, replaces the same target and expires the oldest of 16 capabilities', () => {
    let state = reducer(createInitialState(), hydrate()); const data = card();
    state = reducer(state, { type: 'parameterControls', payload: data });
    data.controls[0]!.value = 9; expect(state.messages[0]?.parameterControls?.controls[0]?.value).toBe(2);
    const previousId = state.messages[0]!.id;
    state = reducer(state, { type: 'parameterControls', payload: card('other-doc', '8') }); expect(state.messages).toHaveLength(1);
    state = reducer(state, { type: 'parameterControls', payload: card('card-2') });
    expect(state.messages).toHaveLength(1); expect(state.messages[0]?.id).toBe(previousId);
    expect(state.messages[0]?.parameterControls?.cardId).toBe('card-2');
    for (let index = 3; index <= 17; index++) state = reducer(state, { type: 'parameterControls', payload: card(`card-${index}`, '7', `target-${index}`) });
    expect(state.activeParameterCardIds).toHaveLength(16); expect(state.activeParameterCardIds).not.toContain('card-1');
  });
});

function composerFixture() {
  const store = createStore(draftState()); const send = vi.fn<(request: UiToHostRequest) => boolean | void>();
  const composer = createComposer(send, store.dispatch); const unsubscribe = store.subscribe(composer.update);
  composer.update(store.getState()); document.body.append(composer.element);
  cleanup.push(() => { unsubscribe(); composer.dispose(); });
  const input = composer.element.querySelector<HTMLTextAreaElement>('[name="prompt"]')!;
  const submit = () => composer.element.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
  return { store, send, composer, input, submit };
}

describe('composer attachment integration', () => {
  it.each(['false', 'throw'])('keeps both prompt and attachment when transport reports %s', failure => {
    const f = composerFixture(); f.input.value = 'Recess the marked bay';
    f.send.mockImplementation(() => { if (failure === 'throw') throw new Error('secret transport content'); return false; });
    f.submit();
    expect(f.input.value).toBe('Recess the marked bay'); expect(f.store.getState().markupDraft?.markupCaptureId).toBe('capture-1');
    expect(f.composer.element.textContent).toContain('The prompt could not be sent'); expect(f.composer.element.textContent).not.toContain('secret transport content');
    f.send.mockReturnValue(true); f.submit();
    expect(f.send).toHaveBeenLastCalledWith({ type: 'sendPrompt', payload: {
      text: 'Recess the marked bay', architecturalMode: true, includeSelection: true, documentId: '7',
      annotatedViewportImage: png, cameraSummary: capture().cameraSummary, markupNote: 'Recess this bay', markupCaptureId: 'capture-1',
    } });
    expect(f.input.value).toBe(''); expect(f.store.getState().markupDraft).toBeNull();
    f.input.value = 'Next prompt'; f.submit();
    expect(f.send.mock.calls.at(-1)?.[0].payload).not.toHaveProperty('annotatedViewportImage');
  });

  it('removes attachments explicitly and keeps the previous draft when a replacement capture cannot be sent', () => {
    const f = composerFixture(); f.send.mockReturnValue(false); click(f.composer.element, 'capture-for-markup');
    expect(f.send).toHaveBeenLastCalledWith({ type: 'captureForMarkup', payload: { documentId: '7' } });
    expect(f.store.getState().markupCapturePendingDocumentId).toBeNull(); expect(f.store.getState().markupDraft).not.toBeNull();
    click(f.composer.element, 'remove-markup'); expect(f.store.getState().markupDraft).toBeNull();
    expect(f.composer.element.querySelector<HTMLElement>('.markup-attachment')!.hidden).toBe(true);
  });
});

function timelineFixture() {
  vi.useFakeTimers(); const store = createStore(reducer(createInitialState(), hydrate()));
  const send = vi.fn<(request: UiToHostRequest) => boolean | void>();
  const timeline = createChatTimeline(() => {}, send);
  const unsubscribe = store.subscribe(state => { setLocale(state.locale); timeline.update(state); });
  document.body.append(timeline.element); store.dispatch({ type: 'parameterControls', payload: card() });
  cleanup.push(() => { unsubscribe(); timeline.dispose(); });
  const input = () => timeline.element.querySelector<HTMLInputElement>('.inline-slider-card input[type="number"]')!;
  return { store, send, timeline, input };
}

describe('persistent timeline slider cards', () => {
  it('preserves focused edits and debounce across stream, metrics and locale updates', () => {
    const f = timelineFixture(); const input = f.input(); input.focus(); edit(input, '3'); vi.advanceTimersByTime(100);
    f.store.dispatch({ type: 'streamDelta', payload: { messageId: 'answer', textDelta: 'Working on it' } });
    f.store.dispatch({ type: 'metricsUpdated', payload: { ...f.store.getState().metrics, wallTimeMs: 12 } });
    f.store.dispatch({ type: 'localeChanged', payload: { locale: 'zh-CN' } });
    expect(f.input()).toBe(input); expect(document.activeElement).toBe(input); expect(input.value).toBe('3');
    expect(f.timeline.element.querySelector('[data-action="apply-parameters"]')?.textContent).toBe('应用参数');
    vi.advanceTimersByTime(149); expect(f.send).not.toHaveBeenCalled(); vi.advanceTimersByTime(1);
    expect(f.send).toHaveBeenCalledExactlyOnceWith({ type: 'applyParameters', payload: {
      cardId: 'card-1', targetKind: 'Grasshopper', targetId: 'definition-1', values: { depth: 3 }, commit: false,
    } });
  });

  it('sends one explicit Apply and cancels the queued preview', () => {
    const f = timelineFixture(); edit(f.input(), '4'); click(f.timeline.element, 'apply-parameters'); vi.advanceTimersByTime(1000);
    expect(f.send).toHaveBeenCalledExactlyOnceWith({ type: 'applyParameters', payload: {
      cardId: 'card-1', targetKind: 'Grasshopper', targetId: 'definition-1', values: { depth: 4 }, commit: true,
    } });
  });

  it('replaces refreshed same-target capabilities and disposes the previous timer', () => {
    const f = timelineFixture(); const previous = f.input(); edit(previous, '5');
    f.store.dispatch({ type: 'messageCommitted', payload: { message: { id: 'new-message', role: 'assistant', text: 'Refreshed', parameterControls: card('card-2') } } });
    expect(f.timeline.element.querySelectorAll('.inline-slider-card')).toHaveLength(1); expect(previous.isConnected).toBe(false);
    expect(f.input().value).toBe('2'); vi.advanceTimersByTime(1000); expect(f.send).not.toHaveBeenCalled();
    edit(f.input(), '6'); vi.advanceTimersByTime(250);
    expect(f.send.mock.calls[0]?.[0].payload).toMatchObject({ cardId: 'card-2', values: { depth: 6 }, commit: false });
  });

  it('cancels pending previews for busy, stale, removed and disposed views', () => {
    const f = timelineFixture(); edit(f.input(), '3');
    f.store.dispatch({ type: 'runStateChanged', payload: { busy: true, canUndoLastTurn: false } });
    vi.advanceTimersByTime(500); expect(f.send).not.toHaveBeenCalled(); expect(f.input().disabled).toBe(true);
    f.store.dispatch({ type: 'runStateChanged', payload: { busy: false, canUndoLastTurn: false } });
    expect(f.input().disabled).toBe(false); edit(f.input(), '4');
    f.store.dispatch({ type: 'spatialInteractionsCleared', payload: { documentId: '7' } });
    vi.advanceTimersByTime(500); expect(f.send).not.toHaveBeenCalled(); expect(f.input().disabled).toBe(true);
    expect(f.timeline.element.textContent).toContain('Ask for fresh parameter controls');
    f.store.dispatch({ type: 'parameterControls', payload: card('card-2') }); edit(f.input(), '5');
    f.store.dispatch({ type: 'chatCleared', payload: {} }); vi.advanceTimersByTime(500); expect(f.send).not.toHaveBeenCalled();
    f.store.dispatch({ type: 'parameterControls', payload: card('card-3') }); edit(f.input(), '6');
    f.timeline.dispose(); vi.advanceTimersByTime(500); expect(f.send).not.toHaveBeenCalled();
  });

  it('surfaces a rejected transport locally and keeps edited values available for retry', () => {
    const f = timelineFixture(); f.send.mockReturnValue(false); edit(f.input(), '3'); click(f.timeline.element, 'apply-parameters');
    expect(f.timeline.element.textContent).toContain('The parameters could not be sent'); expect(f.input().value).toBe('3');
    f.send.mockReturnValue(true); click(f.timeline.element, 'apply-parameters');
    expect(f.send).toHaveBeenCalledTimes(2);
  });
});

interface TestHostWindow extends Window {
  mikiRhinoHost?: { postMessage(message: string): void };
  __mikiRhinoReceive?: (message: unknown) => void;
}

function appFixture() {
  const images: HTMLImageElement[] = [];
  const context = { clearRect: vi.fn(), drawImage: vi.fn(), save: vi.fn(), restore: vi.fn(), beginPath: vi.fn(), moveTo: vi.fn(),
    lineTo: vi.fn(), stroke: vi.fn(), strokeRect: vi.fn(), arc: vi.fn(), fill: vi.fn(), fillText: vi.fn() };
  vi.spyOn(globalThis, 'Image').mockImplementation(() => { const image = document.createElement('img'); images.push(image); return image; });
  vi.spyOn(HTMLCanvasElement.prototype, 'getContext').mockReturnValue(context as unknown as CanvasRenderingContext2D);
  const exportImage = vi.spyOn(HTMLCanvasElement.prototype, 'toDataURL').mockReturnValue(png);
  const storage = vi.spyOn(Storage.prototype, 'setItem');
  const target = window as TestHostWindow; const requests: BridgeEnvelope[] = []; const reject = new Set<string>();
  const emit = (event: HostToUiEvent) => target.__mikiRhinoReceive?.(envelope(event));
  const previousHost = target.mikiRhinoHost;
  target.mikiRhinoHost = { postMessage(message) {
    const request = JSON.parse(message) as BridgeEnvelope;
    if (reject.has(request.type)) throw new Error('secret native transport content');
    requests.push(request); if (request.type === 'ready') emit(hydrate());
  } };
  const root = document.createElement('div'); document.body.append(root); const dispose = mountApp(root);
  cleanup.push(() => { dispose(); if (previousHost) target.mikiRhinoHost = previousHost; else delete target.mikiRhinoHost; });
  const load = () => {
    const image = images.at(-1)!;
    Object.defineProperties(image, { naturalWidth: { value: 1 }, naturalHeight: { value: 1 } }); image.dispatchEvent(new Event('load'));
  };
  const open = () => { click(root, 'capture-for-markup'); emit({ type: 'markupCaptured', payload: capture() }); load(); };
  const input = root.querySelector<HTMLTextAreaElement>('[name="prompt"]')!;
  const submit = () => root.querySelector('form.composer')!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
  return { root, requests, reject, emit, images, load, open, input, submit, context, exportImage, storage, dispose };
}

describe('mounted application markup flow', () => {
  it.each(['declined', 'cancelled', 'failed'])('allows the same mounted parameter card to retry after Apply is %s', outcome => {
    vi.useFakeTimers(); const f = appFixture(); f.emit({ type: 'parameterControls', payload: card() });
    const input = f.root.querySelector<HTMLInputElement>('.inline-slider-card input[type="number"]')!;
    const apply = f.root.querySelector<HTMLButtonElement>('[data-action="apply-parameters"]')!;
    edit(input, '5'); apply.click(); expect(apply.disabled).toBe(true);
    f.emit({ type: 'runStateChanged', payload: { busy: true, canUndoLastTurn: false } });
    if (outcome === 'failed') f.emit({ type: 'messageCommitted', payload: { message: { id: 'failure', role: 'system', text: 'Apply failed', isError: true } } });
    f.emit({ type: 'runStateChanged', payload: { busy: false, outcome, canUndoLastTurn: false } });
    expect(f.root.querySelector('.inline-slider-card input[type="number"]')).toBe(input);
    expect(input.value).toBe('5'); expect(apply.disabled).toBe(false);
    vi.advanceTimersByTime(1000);
    expect(f.requests.filter(request => request.type === 'applyParameters')).toHaveLength(1);
    apply.click();
    const requests = f.requests.filter(request => request.type === 'applyParameters'); expect(requests).toHaveLength(2);
    for (const request of requests) expect(request.payload).toEqual({
      cardId: 'card-1', targetKind: 'Grasshopper', targetId: 'definition-1', values: { depth: 5 }, commit: true,
    });
  });

  it('opens the real modal, attaches its composite/camera/capture ID, and consumes the image once on Send', () => {
    const f = appFixture(); const opener = f.root.querySelector<HTMLButtonElement>('[data-action="capture-for-markup"]')!;
    opener.focus(); f.open();
    expect(f.requests.at(-1)).toMatchObject({ type: 'captureForMarkup', payload: { documentId: '7' } });
    expect(f.root.querySelector<HTMLElement>('.markup-overlay')!.hidden).toBe(false);
    expect(f.context.drawImage).toHaveBeenCalledWith(f.images[0], 0, 0, 1, 1);
    f.root.querySelector<HTMLTextAreaElement>('[name="markup-note"]')!.value = '  Recess this bay  ';
    click(f.root, 'attach-markup');
    expect(f.exportImage).toHaveBeenCalledExactlyOnceWith('image/png');
    expect(f.root.querySelector<HTMLElement>('.markup-overlay')!.hidden).toBe(true);
    expect(f.root.querySelector<HTMLImageElement>('.markup-attachment img')!.src).toBe(png);
    expect(document.activeElement).toBe(opener);
    f.input.value = 'Recess the marked bay'; f.submit();
    expect(f.requests.at(-1)).toMatchObject({ type: 'sendPrompt', payload: {
      text: 'Recess the marked bay', architecturalMode: true, includeSelection: true, documentId: '7',
      annotatedViewportImage: png, cameraSummary: capture().cameraSummary, markupNote: 'Recess this bay', markupCaptureId: 'capture-1',
    } });
    expect(f.input.value).toBe(''); expect(f.root.querySelector<HTMLElement>('.markup-attachment')!.hidden).toBe(true);
    f.input.value = 'Continue'; f.submit(); expect(f.requests.at(-1)?.payload).not.toHaveProperty('annotatedViewportImage');
    expect(f.storage).not.toHaveBeenCalled();
  });

  it('retains prompt and attachment through the actual main transport error handler', () => {
    const f = appFixture(); f.open(); click(f.root, 'attach-markup'); f.input.value = 'Keep this draft'; f.reject.add('sendPrompt'); f.submit();
    expect(f.input.value).toBe('Keep this draft'); expect(f.root.querySelector<HTMLElement>('.markup-attachment')!.hidden).toBe(false);
    expect(f.root.textContent).toContain('The request could not be sent'); expect(f.root.textContent).not.toContain('secret native transport content');
    f.reject.clear(); f.submit(); expect(f.requests.at(-1)?.payload).toMatchObject({ text: 'Keep this draft', markupCaptureId: 'capture-1' });
    expect(f.root.querySelector<HTMLElement>('.markup-attachment')!.hidden).toBe(true);
  });

  it('localizes an open draft without reopening it, then cancels with Escape and restores focus', () => {
    const f = appFixture(); const opener = f.root.querySelector<HTMLButtonElement>('[data-action="capture-for-markup"]')!;
    opener.focus(); f.open(); const note = f.root.querySelector<HTMLTextAreaElement>('[name="markup-note"]')!; note.value = 'Keep my note';
    f.emit(hydrate('7', 'zh-CN')); expect(f.images).toHaveLength(1); expect(note.value).toBe('Keep my note');
    expect(f.root.querySelector('[data-action="attach-markup"]')?.textContent).toBe('附到提示词');
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }));
    expect(f.root.querySelector<HTMLElement>('.markup-overlay')!.hidden).toBe(true); expect(document.activeElement).toBe(opener);
    expect(f.root.querySelector<HTMLElement>('.markup-attachment')!.hidden).toBe(true);
  });

  it('closes on document change and ignores late capture/image callbacks from the previous document', () => {
    const f = appFixture(); click(f.root, 'capture-for-markup'); f.emit({ type: 'markupCaptured', payload: capture() });
    const image = f.images[0]!; const oldLoad = image.onload;
    f.emit(hydrate('8')); f.emit({ type: 'markupCaptured', payload: capture() }); oldLoad?.call(image, new Event('load'));
    expect(f.root.querySelector<HTMLElement>('.markup-overlay')!.hidden).toBe(true);
    expect(f.root.querySelector<HTMLElement>('.markup-attachment')!.hidden).toBe(true);
    f.input.value = 'New document'; f.submit(); expect(f.requests.at(-1)?.payload).toMatchObject({ documentId: '8' });
    expect(f.requests.at(-1)?.payload).not.toHaveProperty('annotatedViewportImage');
    f.dispose(); f.emit({ type: 'markupCaptured', payload: capture('8') }); expect(f.root.childElementCount).toBe(0);
  });
});
