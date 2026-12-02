import { afterEach, describe, expect, it, vi } from 'vitest';
import { decodeHostEvent } from '../src/bridge/hostBridge';
import type { UiToHostRequest } from '../src/bridge/protocol';
import { createSettingsModal } from '../src/components/SettingsModal';
import { createInitialState, createStore, reducer } from '../src/state/store';
import { en } from '../src/i18n/en';
import { zhCN } from '../src/i18n/zh-CN';

afterEach(() => vi.useRealTimers());

describe('Magpie bridge settings and closed contracts', () => {
  it('applies the local preset, discovers groups and never sends the API-key field', () => {
    const store = createStore(); const send = vi.fn<(request: UiToHostRequest) => void>();
    const modal = createSettingsModal(send, store.dispatch);
    const off = store.subscribe(modal.update); modal.update(store.getState()); modal.open();
    const field = (name: string) => modal.element.querySelector<HTMLInputElement>(`[name="${name}"]`)!;
    field('apiKey').value = 'private-key-fixture';
    field('preset').value = 'magpie-gateway'; field('preset').dispatchEvent(new Event('change'));
    expect(field('providerKind').value).toBe('MagpieGateway');
    expect(field('baseUrl').value).toBe('http://127.0.0.1:8787/v1'); expect(field('modelId').value).toBe('default');
    const probe = send.mock.calls[0][0];
    expect(probe.type).toBe('probeMagpieGateway');
    if (probe.type !== 'probeMagpieGateway') throw new Error();
    expect(probe.payload).toEqual({ baseUrl: 'http://127.0.0.1:8787/v1' });
    const payload = { reachable: true, normalizedBaseUrl: 'http://127.0.0.1:8787/v1', models: [{ id: 'default', group: 'architecture', strategy: '<img src=x>' }] };
    store.dispatch({ type: 'magpieGatewayProbed', requestId: 'stale', payload });
    expect(modal.element.querySelector('[data-role=magpie-models]')!.textContent).toBe('');
    store.dispatch({ type: 'magpieGatewayProbed', requestId: probe.requestId, payload });
    expect(modal.element.querySelector('[data-role=magpie-models]')!.textContent).toContain('architecture');
    expect(modal.element.querySelector('[data-role=magpie-models]')!.textContent).toContain('<img src=x>');
    expect(modal.element.querySelector('img')).toBeNull();
    expect(modal.element.querySelector('datalist option')!.getAttribute('value')).toBe('default');
    expect(JSON.stringify(store.getState())).not.toContain('private-key-fixture');
    expect(field('apiKey').value).toBe('');
    expect(field('apiKey').disabled).toBe(true);
    off(); modal.dispose();
  });

  it('persists an auto-start toggle and starts/stops only through native requests with authoritative status', () => {
    const store = createStore(); const requests: UiToHostRequest[] = [];
    const modal = createSettingsModal(request => { requests.push(request); }, store.dispatch);
    const off = store.subscribe(modal.update); modal.update(store.getState()); modal.open();
    const auto = modal.element.querySelector<HTMLInputElement>('[name=autoStartMcpBridge]')!;
    expect(auto.checked).toBe(true);
    store.dispatch({ type: 'mcpBridgeStatusUpdated', payload: { running: false, autoStart: false } });
    expect(auto.checked).toBe(false); auto.checked = true; auto.dispatchEvent(new Event('change'));
    expect(requests).toEqual([{ type: 'setMcpBridgeAutoStart', payload: { autoStart: true } }]);
    expect(auto.disabled).toBe(true);
    store.dispatch({ type: 'mcpBridgeStatusUpdated', payload: { running: true, autoStart: true,
      endpointUrl: 'http://127.0.0.1:9876/mcp', activeDocumentName: '<b>Tower.3dm</b>', pid: 42 } });
    expect(auto.checked).toBe(true); expect(auto.disabled).toBe(false);
    expect(store.getState().settings.autoStartMcpBridge).toBe(true);
    expect(modal.element.querySelector('[data-role=mcp-details]')!.textContent).toContain('http://127.0.0.1:9876/mcp');
    expect(modal.element.querySelector('[data-role=mcp-details] b')).toBeNull();
    const start = modal.element.querySelector<HTMLButtonElement>('[data-action=start-mcp-bridge]')!;
    const stop = modal.element.querySelector<HTMLButtonElement>('[data-action=stop-mcp-bridge]')!;
    expect(start.disabled).toBe(true); stop.click(); expect(requests.at(-1)).toEqual({ type: 'stopMcpBridge', payload: {} });
    store.dispatch({ type: 'mcpBridgeStatusUpdated', payload: { running: false, autoStart: true } });
    expect(modal.element.querySelector('[data-role=mcp-details]')!.textContent).toBe('');
    start.click(); expect(requests.at(-1)).toEqual({ type: 'startMcpBridge', payload: {} });
    off(); modal.dispose();
  });

  it('recovers from failed transport and local probe deadlines without stale status', () => {
    vi.useFakeTimers();
    const state = createInitialState(); state.settings.providerKind = 'MagpieGateway'; state.settings.baseUrl = 'http://127.0.0.1:8787/v1';
    const modal = createSettingsModal(() => false, () => undefined); modal.update(state); modal.open();
    const auto = modal.element.querySelector<HTMLInputElement>('[name=autoStartMcpBridge]')!;
    auto.checked = false; auto.dispatchEvent(new Event('change'));
    expect(auto.disabled).toBe(false); expect(auto.checked).toBe(true);
    expect(modal.element.textContent).toContain(en['magpie.changeFailed']);
    modal.dispose();
    const waiting = createSettingsModal(() => undefined, () => undefined); waiting.update(state); waiting.open();
    const button = waiting.element.querySelector<HTMLButtonElement>('[data-action=discover-magpie]')!;
    button.click(); expect(button.disabled).toBe(true); vi.advanceTimersByTime(3000);
    expect(button.disabled).toBe(false); expect(waiting.element.textContent).toContain(en['magpie.timeout']); waiting.dispose();
  });

  it('rejects injected credentials, extra properties and remote endpoint statuses before reduction', () => {
    const event = (payload: unknown) => decodeHostEvent({ kind: 'event', id: '1', type: 'mcpBridgeStatusUpdated', payload });
    const status = { running: true, autoStart: false, endpointUrl: 'http://127.0.0.1:8000/mcp', pid: 12 };
    expect(event(status)).not.toBeNull();
    for (const extra of ['token', 'Token', 'authorization', 'authScheme', 'extra']) expect(event({ ...status, [extra]: 'private-bearer' })).toBeNull();
    for (const endpointUrl of ['https://remote.example/mcp', 'http://127.1/mcp', 'http://127.0.0.2/mcp', 'http://localhost/mcp?token=private-bearer'])
      expect(event({ ...status, endpointUrl })).toBeNull();
    const initial = createInitialState();
    expect(reducer(initial, { type: 'mcpBridgeStatusUpdated', payload: { ...status, token: 'private-bearer' } } as never)).toBe(initial);
    expect(decodeHostEvent({ kind: 'event', id: '1', type: 'magpieGatewayProbed', payload: { reachable: true,
      normalizedBaseUrl: 'http://localhost:8787/v1', models: [{ id: 'default', token: 'private-bearer' }] } })).toBeNull();
  });

  it.each(['magpie.connectionMissing', 'magpie.connectionUnsafePath', 'magpie.connectionTooLarge',
    'magpie.connectionInvalid', 'magpie.connectionReadFailed', 'magpie.invalidApiKey'] as const)
  ('accepts and displays the native reconnect instruction for %s', errorKey => {
    const store = createStore(); const send = vi.fn<(request: UiToHostRequest) => void>();
    const modal = createSettingsModal(send, store.dispatch); const off = store.subscribe(modal.update);
    try {
      modal.update(store.getState()); modal.open();
      const preset = modal.element.querySelector<HTMLSelectElement>('[name="preset"]')!;
      preset.value = 'magpie-gateway'; preset.dispatchEvent(new Event('change'));
      const probe = send.mock.calls.at(-1)![0]; if (probe.type !== 'probeMagpieGateway') throw new Error();
      const event = decodeHostEvent({ kind: 'event', id: probe.requestId, type: 'magpieGatewayProbed',
        payload: { reachable: false, normalizedBaseUrl: '', models: [], errorKey } });
      expect(event).not.toBeNull();
      store.dispatch(event!);
      expect(store.getState().magpieGateway?.errorKey).toBe(errorKey);
      expect(modal.element.querySelector('[data-role="magpie-gateway"]')!.textContent).toContain(en[errorKey as keyof typeof en]);
      expect(en[errorKey as keyof typeof en]).toMatch(/reconnect Magpie-Rhino/iu);
      expect(zhCN[errorKey as keyof typeof zhCN]).toContain('重新连接 Magpie-Rhino');
      expect(modal.element.querySelector<HTMLButtonElement>('[data-action="discover-magpie"]')!.disabled).toBe(false);
    } finally { off(); modal.dispose(); }
  });

  it('hydrates auto-start and group metadata with full bilingual parity', () => {
    const state = createInitialState();
    const envelope = { kind: 'event', id: 'h', type: 'hydrated', payload: { locale: 'en',
      settingsSummary: { ...state.settings, autoStartMcpBridge: true }, models: [{ id: 'default', displayName: 'default', providerKind: 'MagpieGateway', group: 'AEC', strategy: 'fallback' }],
      skills: [], yolo: false, documentName: 'Tower', documentId: '42', units: 'm', canUndoLastTurn: false, mcpBridge: { running: false, autoStart: true } } };
    const event = decodeHostEvent(envelope); expect(event).not.toBeNull();
    const next = reducer(state, event!); expect(next.mcpBridge.autoStart).toBe(true); expect(next.models[0].group).toBe('AEC');
    expect(reducer(next, { type: 'chatCleared', payload: {} }).mcpBridge).toEqual(next.mcpBridge);
    expect(decodeHostEvent({ ...envelope, payload: { ...envelope.payload, mcpBridge: { ...envelope.payload.mcpBridge, token: 'private' } } })).toBeNull();
    expect(Object.keys(en).sort()).toEqual(Object.keys(zhCN).sort());
    for (const key of Object.keys(en).filter(key => key.startsWith('magpie.')) as (keyof typeof en)[]) {
      expect(en[key].trim().length).toBeGreaterThan(0); expect(zhCN[key].trim().length).toBeGreaterThan(0);
    }
  });
});
