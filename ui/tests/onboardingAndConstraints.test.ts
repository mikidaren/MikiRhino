import { describe, expect, it, vi } from 'vitest';
import { createConstraintsPinboard } from '../src/components/ConstraintsPinboard';
import { createSettingsModal } from '../src/components/SettingsModal';
import { createInitialState, createStore } from '../src/state/store';
import type { UiToHostRequest } from '../src/bridge/protocol';
import { decodeHostEvent } from '../src/bridge/hostBridge';

describe('provider onboarding and document constraints', () => {
  it('clears credentials when applying presets, probes once and drops stale replies', () => {
    const store = createStore();
    const send = vi.fn<(request: UiToHostRequest) => void>();
    const modal = createSettingsModal(send, store.dispatch);
    const unsubscribe = store.subscribe(modal.update);
    modal.update(store.getState()); modal.open();
    const field = (name: string) => modal.element.querySelector<HTMLInputElement>(`[name="${name}"]`)!;
    field('apiKey').value = 'private-sentinel';
    field('preset').value = 'gemini'; field('preset').dispatchEvent(new Event('change'));
    expect(field('providerKind').value).toBe('Gemini');
    expect(field('apiKey').value).toBe('');
    expect(field('baseUrl').value).toContain('generativelanguage.googleapis.com');
    expect(field('modelId').value).toMatch(/^gemini-/);
    field('apiKey').value = 'gemini-private-sentinel';
    const test = modal.element.querySelector<HTMLButtonElement>('[data-action="test-connection"]')!;
    test.click();
    const probe = send.mock.calls[0][0];
    expect(probe.type).toBe('testConnection');
    if (probe.type !== 'testConnection') throw new Error();
    expect(probe.payload.apiKey).toBe('gemini-private-sentinel');
    expect(field('apiKey').value).toBe('');
    const reply = (id?: string) => store.dispatch({ type: 'connectionTested', requestId: id, payload: { ok: true, latencyMs: 23, modelCount: 4, message: 'Connected' } });
    reply('stale'); expect(test.disabled).toBe(true);
    reply(probe.requestId); expect(test.disabled).toBe(false);
    expect(modal.element.querySelector('.connection-pill')?.textContent).toContain('23 ms');
    test.click(); field('modelId').dispatchEvent(new Event('input'));
    const second = send.mock.calls.at(-1)![0]; if (second.type !== 'testConnection') throw new Error();
    reply(probe.requestId); expect(test.disabled).toBe(true);
    expect(modal.element.querySelector('.connection-pill')?.textContent).not.toContain('23 ms');
    reply(second.requestId); expect(test.disabled).toBe(false);
    test.click();
    const current = send.mock.calls.at(-1)![0];
    if (current.type !== 'testConnection') throw new Error();
    modal.update({ ...store.getState(), documentId: 'new-document' });
    reply(current.requestId);
    expect(modal.element.hidden).toBe(true);
    expect(modal.element.querySelector('.connection-pill')?.textContent).toBe('');
    expect(JSON.stringify(store.getState())).not.toContain('private-sentinel');
    modal.close(); expect(field('apiKey').value).toBe(''); unsubscribe(); modal.dispose();
  });

  it('hydrates an unreadable document, drops the previous pins and requires explicit replacement', () => {
    const store = createStore(); const send = vi.fn();
    const pin = createConstraintsPinboard(send); const unsubscribe = store.subscribe(pin.update);
    pin.update(store.getState());
    const base = { locale: 'en' as const, settingsSummary: store.getState().settings, models: [], skills: [], yolo: false,
      documentName: 'Model', units: 'm', canUndoLastTurn: false };
    store.dispatch({ type: 'hydrated', payload: { ...base, documentId: '1', constraints: [{ id: 'old', label: 'Old', ruleText: 'Old pin', enabled: true, status: 'Unknown' }] } });
    store.dispatch({ type: 'hydrated', payload: { ...base, documentId: '2', constraintsUnavailable: true } });
    expect(pin.element.textContent).not.toContain('Old pin');
    expect(pin.element.open).toBe(true);
    expect(pin.element.querySelector('form')!.hidden).toBe(true);
    expect(send).not.toHaveBeenCalled();
    pin.element.querySelector<HTMLButtonElement>('button:not([type=submit])')!.click();
    expect(send).toHaveBeenCalledWith({ type: 'updateConstraints', payload: { documentId: '2', constraints: [], replaceUnreadable: true } });
    store.dispatch({ type: 'constraintsUpdated', payload: { documentId: '2', constraints: [] } });
    expect(pin.element.querySelector('form')!.hidden).toBe(false);
    unsubscribe(); pin.dispose();
  });

  it('adds, disables and removes rules with authoritative updates scoped to the current document', () => {
    const initial = createInitialState(); initial.documentId = '7';
    const store = createStore(initial);
    const sent: UiToHostRequest[] = [];
    const pin = createConstraintsPinboard(request => {
      sent.push(request);
      if (request.type === 'updateConstraints') store.dispatch({ type: 'constraintsUpdated', payload: request.payload });
    });
    const unsubscribe = store.subscribe(pin.update);
    pin.update(store.getState());
    const rule = pin.element.querySelector<HTMLInputElement>('[name=constraintRule]')!;
    rule.value = 'H ≤ 120 m <img src=x>';
    pin.element.querySelector('form')!.dispatchEvent(new Event('submit', { cancelable: true }));
    expect(store.getState().constraints[0].ruleText).toBe('H ≤ 120 m <img src=x>');
    expect(pin.element.querySelector('img')).toBeNull();
    pin.element.querySelector<HTMLButtonElement>('button[aria-pressed]')!.click();
    expect(store.getState().constraints[0].enabled).toBe(false);
    store.dispatch({ type: 'chatCleared', payload: {} });
    expect(store.getState().constraints).toHaveLength(1);
    store.dispatch({ type: 'constraintsUpdated', payload: { documentId: 'other', constraints: [] } });
    expect(store.getState().constraints).toHaveLength(1);
    pin.element.querySelector<HTMLButtonElement>('button[aria-label^=Remove]')!.click();
    expect(store.getState().constraints).toEqual([]); expect(sent).toHaveLength(3);
    expect(decodeHostEvent({ kind: 'event', id: '1', type: 'constraintsUpdated', payload: { documentId: '7',
      constraints: [{ id: 'x', label: 'x', ruleText: 'a'.repeat(257), enabled: true, status: 'Pass' }] } })).toBeNull();
    unsubscribe(); pin.dispose();
  });
});
