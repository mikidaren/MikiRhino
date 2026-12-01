import { afterEach, describe, expect, it, vi } from 'vitest';
import { createSettingsModal } from '../src/components/SettingsModal';
import { createInitialState, createStore } from '../src/state/store';
import type { HostToUiEvent, UiToHostRequest } from '../src/bridge/protocol';
import { setLocale } from '../src/i18n';

const sentinel = 'sk-test-private-sentinel';

function setup(send = vi.fn<(request: UiToHostRequest) => void>()) {
  const state = createInitialState();
  state.settings = { providerKind: 'OpenAiCompatible', baseUrl: 'https://api.example/v1', modelId: 'model-a', hasApiKey: true, maskedKeyHint: '••••abcd' };
  const store = createStore(state);
  const modal = createSettingsModal(send, store.dispatch);
  modal.update(store.getState());
  document.body.append(modal.element);
  modal.open();
  const input = (name: string) => modal.element.querySelector<HTMLInputElement>(`[name="${name}"]`)!;
  const submit = () => modal.element.querySelector('form')!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
  return { modal, store, send, input, submit };
}

afterEach(() => {
  document.body.replaceChildren();
  localStorage.clear();
  setLocale('en');
  vi.restoreAllMocks();
});

describe('settings secret isolation', () => {
  it('never prefills a key from the host and uses a password input', () => {
    const { input, modal } = setup();
    expect(input('apiKey').type).toBe('password');
    expect(input('apiKey').value).toBe('');
    expect(input('apiKey').autocomplete).toBe('new-password');
    expect(modal.element.textContent).not.toContain(sentinel);
  });

  it('sends a secret once and immediately clears it without persisting it', () => {
    const storageWrite = vi.spyOn(Storage.prototype, 'setItem');
    const { input, submit, send, store, modal } = setup();
    input('apiKey').value = sentinel;
    submit();
    expect(send).toHaveBeenCalledExactlyOnceWith({
      type: 'saveSettings',
      payload: { providerKind: 'OpenAiCompatible', baseUrl: 'https://api.example/v1', modelId: 'model-a', apiKey: sentinel, locale: 'en' },
    });
    expect(input('apiKey').value).toBe('');
    expect(JSON.stringify(store.getState())).not.toContain(sentinel);
    expect(JSON.stringify(store.getState())).not.toContain('"apiKey"');
    expect(storageWrite).not.toHaveBeenCalled();
    expect(modal.element.innerHTML).not.toContain(sentinel);
    modal.open();
    expect(input('apiKey').value).toBe('');
  });

  it('omits an empty key so saving other settings retains the host secret', () => {
    const { submit, send } = setup();
    submit();
    const request = send.mock.calls[0]![0];
    expect(request.type).toBe('saveSettings');
    expect(request.payload).not.toHaveProperty('apiKey');
  });

  it('clears the key before any subsequent state notification', () => {
    let observedValue: string | undefined;
    const dispatch = vi.fn(() => {
      observedValue = modal.element.querySelector<HTMLInputElement>('[name="apiKey"]')!.value;
    });
    const modal = createSettingsModal(vi.fn(), dispatch);
    modal.update(createInitialState());
    document.body.append(modal.element);
    modal.open();
    modal.element.querySelector<HTMLInputElement>('[name="apiKey"]')!.value = sentinel;
    modal.element.querySelector('form')!.dispatchEvent(new Event('submit', { cancelable: true }));
    expect(dispatch).toHaveBeenCalledOnce();
    expect(observedValue).toBe('');
  });

  it('clears the password even when transport dispatch throws', () => {
    const send = vi.fn<(request: UiToHostRequest) => void>(() => { throw new Error(sentinel); });
    const { input, submit, modal, store } = setup(send);
    input('apiKey').value = sentinel;
    expect(submit).not.toThrow();
    expect(input('apiKey').value).toBe('');
    expect(modal.element.hidden).toBe(false);
    expect(modal.element.querySelector<HTMLElement>('[role="alert"]')!.hidden).toBe(false);
    expect(modal.element.textContent).not.toContain(sentinel);
    expect(JSON.stringify(store.getState())).not.toContain(sentinel);
  });

  it.each(['cancel', 'escape', 'dispose'])('clears the password on %s', (action) => {
    const { input, modal, send } = setup();
    input('apiKey').value = sentinel;
    if (action === 'cancel') modal.element.querySelector<HTMLButtonElement>('[data-action="cancel"]')!.click();
    if (action === 'escape') input('apiKey').dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }));
    if (action === 'dispose') modal.dispose();
    expect(input('apiKey').value).toBe('');
    expect(send).not.toHaveBeenCalled();
  });

  it('preserves unsent non-secret fields and conversation state across language changes', () => {
    const { input, modal, store } = setup();
    store.dispatch({ type: 'messageCommitted', payload: { message: { id: 'm1', role: 'user', text: 'Keep my drawing context' } } });
    input('baseUrl').value = 'https://custom.example/gateway';
    input('modelId').value = 'draft-model';
    setLocale('zh-CN');
    store.dispatch({ type: 'localeChanged', payload: { locale: 'zh-CN' } });
    modal.update(store.getState());
    expect(input('baseUrl').value).toBe('https://custom.example/gateway');
    expect(input('modelId').value).toBe('draft-model');
    expect(store.getState().messages[0]?.text).toBe('Keep my drawing context');
  });

  it('rejects credential fields in hydrated state even when runtime input bypasses TypeScript', () => {
    const { store, modal, input } = setup();
    store.dispatch({ type: 'hydrated', payload: {
      locale: 'en', settingsSummary: { ...store.getState().settings, apiKey: sentinel },
      models: [], skills: [], yolo: false, documentName: 'A', units: 'mm', documentId: 'doc-1', canUndoLastTurn: false,
    } } as unknown as HostToUiEvent);
    modal.update(store.getState());
    expect(JSON.stringify(store.getState())).not.toContain(sentinel);
    expect(input('apiKey').value).toBe('');
    expect(modal.element.textContent).not.toContain(sentinel);
  });

  it('refreshes model discovery without sending the unsaved API key', () => {
    const { input, modal, send } = setup();
    input('apiKey').value = sentinel;
    modal.element.querySelector<HTMLButtonElement>('[data-action="refresh-models"]')!.click();
    expect(send).toHaveBeenCalledExactlyOnceWith({ type: 'refreshModels', payload: {} });
  });
});
