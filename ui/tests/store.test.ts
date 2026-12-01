import { afterEach, describe, expect, it, vi } from 'vitest';
import { createInitialState, createStore, reducer } from '../src/state/store';
import { createHostBridge, createMockBridge, decodeHostEvent } from '../src/bridge/hostBridge';
import type { HostToUiEvent, SettingsSummary, UiToHostRequest } from '../src/bridge/protocol';

afterEach(() => { vi.useRealTimers(); vi.restoreAllMocks(); });

describe('pure state reducer', () => {
  it('appends ordered streaming deltas and replaces the committed message without duplication', () => {
    const initial = createInitialState();
    const first = reducer(initial, { type: 'streamDelta', payload: { messageId: 'a', textDelta: 'Hello ' } });
    const second = reducer(first, { type: 'streamDelta', payload: { messageId: 'a', textDelta: 'world' } });
    expect(initial.messages).toEqual([]);
    expect(first.messages[0]?.text).toBe('Hello ');
    expect(second.messages).toEqual([{ id: 'a', role: 'assistant', text: 'Hello world' }]);
    const committed = reducer(second, { type: 'messageCommitted', payload: { message: { id: 'a', role: 'assistant', text: 'Hello world.' } } });
    expect(committed.messages).toEqual([{ id: 'a', role: 'assistant', text: 'Hello world.' }]);
    expect(second.messages[0]?.text).toBe('Hello world');
  });

  it('retains independent streams and tool/error records', () => {
    let state = reducer(createInitialState(), { type: 'streamDelta', payload: { messageId: 'a', textDelta: 'A' } });
    state = reducer(state, { type: 'streamDelta', payload: { messageId: 'b', textDelta: 'B' } });
    state = reducer(state, { type: 'toolActivity', payload: { toolCallId: 't', name: 'inspect_geometry', status: 'running', summary: '' } });
    state = reducer(state, { type: 'toolActivity', payload: { toolCallId: 't', name: 'inspect_geometry', status: 'error', summary: 'Inspection failed.' } });
    state = reducer(state, { type: 'messageCommitted', payload: { message: { id: 'e', role: 'system', text: 'Inspection failed.', isError: true } } });
    expect(state.messages.map(message => message.id)).toEqual(['a', 'b', 'e']);
    expect(state.messages[2]?.isError).toBe(true);
    expect(state.tools).toHaveLength(1);
    expect(state.tools[0]?.status).toBe('error');
  });

  it('keeps non-bypassable approvals when YOLO is toggled and resolves only the selected approval', () => {
    let state = createInitialState();
    for (const approvalId of ['basis', 'endpoint']) {
      state = reducer(state, { type: 'approvalRequested', payload: { approvalId, kind: 'DesignBasis', title: 'Review', description: 'Exact basis', nonBypassable: true } });
    }
    state = reducer(state, { type: 'executionModeChanged', payload: { yolo: true } });
    expect(state.approvals.map(approval => approval.approvalId)).toEqual(['basis', 'endpoint']);
    state = reducer(state, { type: 'approvalResolved', payload: { approvalId: 'basis' } });
    expect(state.approvals.map(approval => approval.approvalId)).toEqual(['endpoint']);
  });

  it('updates plan, diff, usage snapshots, and run state without mutating event payloads', () => {
    const event: HostToUiEvent = { type: 'diffUpdated', payload: { created: [{ objectId: 'a', label: 'Wall' }], modified: [{ objectId: 'b', label: 'Door' }], deleted: [] } };
    let state = reducer(createInitialState(), event);
    state = reducer(state, { type: 'messageCommitted', payload: { message: { id: 'plan', role: 'assistant', text: 'Plan', plan: [{ id: 'p', title: 'Inspect', status: 'pending' }] } } });
    state = reducer(state, { type: 'metricsUpdated', payload: { inputTokens: null, outputTokens: 13, cachedInputTokens: null, callsWithUsage: 1, callsWithoutUsage: 2, wallTimeMs: 120 } });
    state = reducer(state, { type: 'runStateChanged', payload: { busy: true, canUndoLastTurn: false } });
    expect(state.plan[0]?.title).toBe('Inspect');
    expect(state.metrics.inputTokens).toBeNull();
    expect(state.metrics.callsWithoutUsage).toBe(2);
    expect(state.busy).toBe(true);
    expect(state.diff).toEqual(event.payload);
    expect(state.diff).not.toBe(event.payload);
    expect(state.diff.created[0]).not.toBe(event.payload.created[0]);
    state = reducer(state, { type: 'runStateChanged', payload: { busy: false, outcome: 'cancelled', canUndoLastTurn: false } });
    expect(state.outcome).toBe('cancelled');
  });

  it('whitelists hydrated settings and metadata instead of retaining extra secret fields', () => {
    const unsafeSettings = { providerKind: 'Anthropic', baseUrl: 'https://api.anthropic.com', modelId: 'model', hasApiKey: true, maskedKeyHint: '••••1234', apiKey: 'key-sentinel' };
    const event: HostToUiEvent = { type: 'hydrated', payload: { locale: 'zh-CN', settingsSummary: unsafeSettings as SettingsSummary, models: [], skills: [], yolo: false, documentName: 'Example', units: 'mm', documentId: 'doc-1', canUndoLastTurn: false } };
    const initial = createInitialState();
    const state = reducer(initial, event);
    expect(initial.locale).toBe('en');
    expect(state.locale).toBe('zh-CN');
    expect(state.settings.hasApiKey).toBe(true);
    expect(state.settings.maskedKeyHint).toBe('••••1234');
    expect(JSON.stringify(state)).not.toContain('key-sentinel');
    expect(Object.keys(state.settings).sort()).toEqual(['baseUrl', 'hasApiKey', 'maskedKeyHint', 'modelId', 'providerKind']);
    expect(state.settings).not.toBe(unsafeSettings);
  });

  it('locale switches preserve conversation, approvals, metrics, and settings', () => {
    let state = reducer(createInitialState(), { type: 'streamDelta', payload: { messageId: 'a', textDelta: 'Exact content' } });
    const before = state;
    state = reducer(state, { type: 'localeChanged', payload: { locale: 'zh-CN' } });
    state = reducer(state, { type: 'localeChanged', payload: { locale: 'en' } });
    expect(state).toEqual(before);
  });

  it('new chat clears run state while retaining connection settings and locale', () => {
    let state = reducer(createInitialState(), { type: 'localeChanged', payload: { locale: 'zh-CN' } });
    state = reducer(state, { type: 'streamDelta', payload: { messageId: 'a', textDelta: 'History' } });
    state = reducer(state, { type: 'runStateChanged', payload: { busy: true, canUndoLastTurn: false } });
    const cleared = reducer(state, { type: 'chatCleared', payload: {} });
    expect(cleared.messages).toEqual([]);
    expect(cleared.busy).toBe(false);
    expect(cleared.metrics.inputTokens).toBeNull();
    expect(cleared.locale).toBe('zh-CN');
    expect(cleared.settings).toEqual(state.settings);
  });

  it('notifies subscribers and detaches subscriptions', () => {
    const store = createStore();
    const listener = vi.fn();
    const unsubscribe = store.subscribe(listener);
    store.dispatch({ type: 'executionModeChanged', payload: { yolo: true } });
    expect(listener).toHaveBeenCalledWith(store.getState());
    expect(store.getState().yolo).toBe(true);
    unsubscribe();
    store.dispatch({ type: 'executionModeChanged', payload: { yolo: false } });
    expect(listener).toHaveBeenCalledTimes(1);
  });
});

const hostEvents: HostToUiEvent[] = [
  { type: 'hydrated', payload: { locale: 'en', settingsSummary: { hasApiKey: false, providerKind: 'OpenAiCompatible', baseUrl: 'https://api.openai.com/v1', modelId: 'example' }, models: [{ id: 'example', displayName: 'Example', providerKind: 'OpenAiCompatible' }], skills: [{ id: 'audit', slashCommand: '/audit', name: 'Audit', nameZh: '审查', description: 'Inspect geometry', descriptionZh: '检查几何', scope: 'BuiltIn' }], yolo: false, documentName: 'Example.3dm', units: 'mm', documentId: 'doc-1', canUndoLastTurn: false } },
  { type: 'streamDelta', payload: { messageId: 'a', textDelta: 'Hello' } },
  { type: 'messageCommitted', payload: { message: { id: 'a', role: 'assistant', text: 'Hello', plan: [{ id: 'p', title: 'Inspect', status: 'done' }] } } },
  { type: 'toolActivity', payload: { toolCallId: 't', name: 'get_scene_summary', status: 'done', summary: 'Readback ready' } },
  { type: 'approvalRequested', payload: { approvalId: 'approval', kind: 'DesignBasis', title: 'Confirm basis', description: 'Review dimensions', nonBypassable: true } },
  { type: 'diffUpdated', payload: { created: [{ objectId: 'wall', label: 'Wall' }], modified: [], deleted: [] } },
  { type: 'metricsUpdated', payload: { inputTokens: null, outputTokens: 10, cachedInputTokens: null, callsWithUsage: 1, callsWithoutUsage: 2, wallTimeMs: 250 } },
  { type: 'runStateChanged', payload: { busy: false, outcome: 'completed', canUndoLastTurn: false } },
];

const uiRequests: UiToHostRequest[] = [
  { type: 'ready', payload: {} },
  { type: 'sendPrompt', payload: { text: 'Inspect', slashCommand: '/audit', architecturalMode: true } },
  { type: 'stopRun', payload: {} },
  { type: 'newChat', payload: {} },
  { type: 'setExecutionMode', payload: { yolo: false } },
  { type: 'resolveApproval', payload: { approvalId: 'approval', approved: true, mode: 'preview' } },
  { type: 'focusObject', payload: { objectId: 'wall' } },
  { type: 'previewDiff', payload: { enabled: true } },
  { type: 'saveSettings', payload: { providerKind: 'Anthropic', baseUrl: 'https://api.anthropic.com', modelId: 'example', locale: 'zh-CN', apiKey: 'outbound-only-secret' } },
  { type: 'refreshModels', payload: {} },
];

function envelope(event: HostToUiEvent) {
  return { kind: 'event', id: 'host-1', ...event };
}

describe('bridge protocol boundary', () => {
  it.each(hostEvents.map(event => [event.type, event] as const))('decodes %s from an object or serialized envelope', (_type, event) => {
    expect(decodeHostEvent(envelope(event))).toEqual(event);
    expect(decodeHostEvent(JSON.stringify(envelope(event)))).toEqual(event);
  });

  it('rejects malformed, misdirected, unknown, or invalid event payloads', () => {
    expect(decodeHostEvent('{broken')).toBeNull();
    expect(decodeHostEvent(null)).toBeNull();
    expect(decodeHostEvent({ kind: 'request', id: 'ui-1', type: 'ready', payload: {} })).toBeNull();
    expect(decodeHostEvent({ kind: 'event', id: 'host-1', type: 'unexpected', payload: {} })).toBeNull();
    expect(decodeHostEvent({ kind: 'event', id: 'host-1', type: 'streamDelta', payload: { messageId: 3, textDelta: 'Hello' } })).toBeNull();
    expect(decodeHostEvent({ kind: 'event', id: 'host-1', type: 'metricsUpdated', payload: { inputTokens: -1, outputTokens: null, cachedInputTokens: null, callsWithUsage: 0, callsWithoutUsage: 1, wallTimeMs: 0 } })).toBeNull();
  });

  it.each(['payload', 'summary', 'model', 'skill'])('rejects secret-bearing hydrated %s fields', (location) => {
    const hydrated = structuredClone(envelope(hostEvents[0]!));
    const payload = hydrated.payload as unknown as Record<string, unknown>;
    const target = location === 'summary' ? payload.settingsSummary
      : location === 'model' ? (payload.models as unknown[])[0]
        : location === 'skill' ? (payload.skills as unknown[])[0] : payload;
    (target as Record<string, unknown>).apiKey = 'incoming-secret-sentinel';
    expect(decodeHostEvent(hydrated)).toBeNull();
  });

  it('sends all ten request envelopes through WebView2 and detaches inbound listeners on disposal', () => {
    const postMessage = vi.fn();
    const addMessageListener = vi.fn((_type: 'message', _listener: (event: MessageEvent) => void) => {});
    const removeMessageListener = vi.fn();
    const surface = Object.assign(new EventTarget(), {
      chrome: { webview: { postMessage, addEventListener: addMessageListener, removeEventListener: removeMessageListener } },
      __mikiRhinoReceive: undefined as ((message: unknown) => void) | undefined,
    });
    const receive = vi.fn();
    const bridge = createHostBridge(receive, surface as unknown as Window);
    expect(bridge.isMock).toBe(false);
    for (const request of uiRequests) bridge.send(request);
    expect(postMessage).toHaveBeenCalledTimes(10);
    const sentIds = new Set<string>();
    postMessage.mock.calls.forEach(([sent], index) => {
      expect(sent).toEqual({ kind: 'request', id: expect.any(String), ...uiRequests[index] });
      sentIds.add((sent as { id: string }).id);
    });
    expect(sentIds.size).toBe(10);
    const chromeListener = addMessageListener.mock.calls[0]?.[1];
    chromeListener?.(new MessageEvent('message', { data: envelope(hostEvents[1]!) }));
    expect(receive).toHaveBeenCalledWith(hostEvents[1]);
    const callback = surface.__mikiRhinoReceive;
    bridge.dispose();
    expect(removeMessageListener).toHaveBeenCalledWith('message', chromeListener);
    expect(surface.__mikiRhinoReceive).toBeUndefined();
    callback?.(envelope(hostEvents[1]!));
    expect(receive).toHaveBeenCalledTimes(1);
  });

  it('uses WebKit postMessage and the explicit host callback without retaining its replacement', () => {
    const postMessage = vi.fn();
    const previousReceiver = vi.fn();
    const surface = Object.assign(new EventTarget(), {
      webkit: { messageHandlers: { mikiRhino: { postMessage } } },
      __mikiRhinoReceive: previousReceiver as (message: unknown) => void,
    });
    const receive = vi.fn();
    const bridge = createHostBridge(receive, surface as unknown as Window);
    bridge.send({ type: 'ready', payload: {} });
    expect(postMessage).toHaveBeenCalledWith({ kind: 'request', id: expect.any(String), type: 'ready', payload: {} });
    surface.__mikiRhinoReceive(JSON.stringify(envelope(hostEvents[7]!)));
    expect(receive).toHaveBeenCalledWith(hostEvents[7]);
    bridge.dispose();
    expect(surface.__mikiRhinoReceive).toBe(previousReceiver);
  });

  it('sanitizes transport exceptions instead of exposing host credentials or payloads', () => {
    const surface = Object.assign(new EventTarget(), {
      webkit: { messageHandlers: { mikiRhino: { postMessage: () => { throw new Error('private-host-key'); } } } },
    });
    const bridge = createHostBridge(() => {}, surface as unknown as Window);
    expect(() => bridge.send({ type: 'ready', payload: {} })).toThrow('The request could not be sent to the host.');
    expect(() => bridge.send({ type: 'ready', payload: {} })).not.toThrow('private-host-key');
    bridge.dispose();
  });

  it('runs a standalone mock with unknown usage and no credential persistence', () => {
    vi.useFakeTimers();
    const persist = vi.spyOn(Storage.prototype, 'setItem');
    const store = createStore();
    const received: HostToUiEvent[] = [];
    const bridge = createMockBridge(event => { received.push(event); store.dispatch(event); });
    expect(bridge.isMock).toBe(true);
    bridge.send({ type: 'ready', payload: {} });
    bridge.send({ type: 'saveSettings', payload: { providerKind: 'Anthropic', baseUrl: 'https://api.anthropic.com', modelId: 'example', apiKey: 'mock-key-sentinel', locale: 'en' } });
    expect(store.getState().settings.hasApiKey).toBe(true);
    bridge.send({ type: 'sendPrompt', payload: { text: 'Audit the document', slashCommand: '/audit', architecturalMode: true } });
    vi.runAllTimers();
    expect(store.getState().busy).toBe(false);
    expect(store.getState().metrics.callsWithoutUsage).toBe(1);
    expect(store.getState().metrics.inputTokens).toBeNull();
    expect(store.getState().messages.some(message => message.role === 'assistant')).toBe(true);
    bridge.send({ type: 'refreshModels', payload: {} });
    expect(JSON.stringify(received)).not.toContain('mock-key-sentinel');
    expect(JSON.stringify(store.getState())).not.toContain('mock-key-sentinel');
    expect(persist).not.toHaveBeenCalled();
    bridge.dispose();
  });
});
