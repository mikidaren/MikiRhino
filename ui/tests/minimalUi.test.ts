import { afterEach, describe, expect, it, vi } from 'vitest';
import { mountApp } from '../src/main';
import { createInitialState, createStore } from '../src/state/store';
import { createSettingsModal } from '../src/components/SettingsModal';
import { createHeaderBar } from '../src/components/HeaderBar';
import { createChatTimeline } from '../src/components/ChatTimeline';
import { createComposer } from '../src/components/Composer';
import { createPlanAndApprovalCard } from '../src/components/PlanAndApprovalCard';
import { decodeHostEvent } from '../src/bridge/hostBridge';
import type { UiToHostRequest } from '../src/bridge/protocol';
import { setLocale } from '../src/i18n';

const cleanup: (() => void)[] = [];
afterEach(() => { cleanup.splice(0).forEach(dispose => dispose()); document.body.replaceChildren(); vi.restoreAllMocks(); vi.unstubAllGlobals(); setLocale('en'); });

function visible(control: Element): boolean {
  return !control.closest('[hidden]') && !control.closest('details:not([open])');
}

describe('minimal architect workspace', () => {
  it('shows one compact header, welcome line and three working prompts without developer furniture', () => {
    vi.spyOn(HTMLCanvasElement.prototype, 'getContext').mockReturnValue(null);
    const root = document.createElement('div'); document.body.append(root); cleanup.push(mountApp(root));
    expect(root.querySelector('.connection-status,.header-selectors,.document-context,.composer-hint')).toBeNull();
    expect(root.querySelector('.header-bar [name="header-provider"],.header-bar [data-action="cycle-theme"],.header-bar .locale-button')).toBeNull();
    expect(root.querySelector('.header-brand p')).toBeNull();
    expect(root.querySelector('.header-bar [data-action="choose-model"], .header-bar select, .message-role')).toBeNull();
    expect(root.querySelector('.composer-controls > :first-child')?.getAttribute('data-action')).toBe('choose-model');
    expect(root.querySelector('.header-brand svg path')?.getAttribute('d')).toBe('M13 33V16L24 26L35 16V33');
    expect(root.querySelector('.chat-empty svg path')?.getAttribute('d')).toBe('M13 33V16L24 26L35 16V33');
    expect(root.querySelector('.header-brand svg')?.getAttribute('width')).toBe('20');
    for (const selector of ['.meter-footer', '.constraints-pinboard', '.diff-panel', '.plan-panel']) {
      const control = root.querySelector(selector); if (control) expect(visible(control)).toBe(false);
    }
    const prompts = root.querySelectorAll<HTMLButtonElement>('.starter-prompt');
    expect(prompts).toHaveLength(3); prompts[0].click();
    expect(root.querySelector<HTMLTextAreaElement>('textarea[name="prompt"]')!.value.length).toBeGreaterThan(0);
    expect(root.querySelector('[name="architecturalMode"]')?.closest('.settings-advanced')).not.toBeNull();
  });

  it('opens model selection from the capsule and keeps undo conditional', () => {
    const send = vi.fn(); const open = vi.fn(); const store = createStore();
    const header = createHeaderBar(send, store.dispatch, open); header.update(store.getState());
    const composer = createComposer(send, store.dispatch, open); cleanup.push(composer.dispose); composer.update(store.getState());
    expect(header.element.querySelector('[data-action="choose-model"]')).toBeNull();
    composer.element.querySelector<HTMLButtonElement>('[data-action="choose-model"]')!.click(); expect(open).toHaveBeenCalledOnce();
    composer.update({ ...store.getState(), settings: { ...store.getState().settings, modelId: 'default-without-a-key' } });
    expect(composer.element.querySelector('[data-action="choose-model"]')!.textContent).toBe('Connect a model');
    expect(composer.element.querySelector('[data-action="choose-model"]')!.getAttribute('data-connected')).toBe('false');
    const undo = header.element.querySelector<HTMLButtonElement>('[data-action="undo-last-turn"]')!;
    expect(undo.hidden).toBe(true); header.update({ ...store.getState(), canUndoLastTurn: true }); expect(undo.hidden).toBe(false);
    const connected = { ...store.getState(), models: [{ providerKind: 'MagpieGateway' as const, id: 'claude-sonnet', displayName: 'Claude Sonnet' }], settings: { ...store.getState().settings, providerKind: 'MagpieGateway' as const, modelId: 'claude-sonnet', magpieFollowing: true } };
    composer.update(connected);
    expect(composer.element.querySelector('[data-action="choose-model"]')!.textContent).toBe('Magpie · claude-sonnet');
    expect(composer.element.querySelector('[data-action="choose-model"]')!.getAttribute('data-connected')).toBe('true');
    composer.update({ ...connected, magpieGateway: { reachable: false, normalizedBaseUrl: connected.settings.baseUrl, models: [], errorKey: 'magpie.unreachable' } });
    expect(composer.element.querySelector('[data-action="choose-model"]')!.getAttribute('data-connected')).toBe('false');
  });

  it('keeps tool details behind a single closed summary and preserves explicit expansion', () => {
    const view = createChatTimeline(); cleanup.push(view.dispose);
    const state = createInitialState();
    state.messages = [{ id: 'u', role: 'user', text: 'Build a wall' }, { id: 'a', role: 'assistant', text: 'Wall created' }];
    state.tools = [
      { toolCallId: 'one', name: 'private-operation-name', status: 'done', summary: 'Raw operation detail' },
      { toolCallId: 'two', name: 'other-operation', status: 'done', summary: 'Other detail' },
    ]; view.update(state);
    const group = view.element.querySelector<HTMLDetailsElement>('details.tool-list')!;
    expect(group).not.toBeNull(); expect(group.open).toBe(false); expect(group.querySelector('summary')!.textContent).toContain('2');
    expect(group.nextElementSibling?.classList.contains('message-assistant')).toBe(true);
    expect(view.element.querySelector('.message-role')).toBeNull();
    expect(group.querySelector('summary')!.textContent).not.toContain('private-operation-name');
    group.open = true;
    const insert = vi.spyOn(group.parentElement!, 'insertBefore');
    const remove = vi.spyOn(group, 'remove');
    view.update(state); expect(group.open).toBe(true);
    expect(insert).not.toHaveBeenCalled(); expect(remove).not.toHaveBeenCalled();
    // A real anchor change may reposition the same group, but a stable
    // message sequence must never detach or reinsert it.
    state.messages.push({ id: 'u2', role: 'user', text: 'Continue' });
    view.update(state);
    expect(group.nextSibling).toBeNull(); expect(group.open).toBe(true);
    expect(Array.from(group.parentElement!.children).filter(child => child !== group).map(child => (child as HTMLElement).dataset.messageId)).toEqual(['u', 'a', 'u2']);
    insert.mockClear(); view.update(state);
    expect(insert).not.toHaveBeenCalled(); expect(remove).not.toHaveBeenCalled();
    expect(group.textContent).toContain('Raw operation detail');
    state.tools[0].status = 'error'; view.update(state);
    expect(group.querySelector('summary')!.textContent).toBe('Needs attention · 1');
  });

  it('keeps architectural mode enabled without a main-screen checkbox and uses four composer actions and the model capsule', () => {
    const store = createStore(); const send = vi.fn<(request: UiToHostRequest) => void>();
    const view = createComposer(send, store.dispatch); cleanup.push(view.dispose); view.update(store.getState());
    expect(view.element.querySelector('[name="architecturalMode"],.composer-hint')).toBeNull();
    expect([...view.element.querySelectorAll('.composer-controls > *')].filter(visible)).toHaveLength(5);
    expect(view.element.querySelector('textarea')!.rows).toBe(2);
    view.element.querySelector<HTMLTextAreaElement>('textarea')!.value = 'Build a courtyard';
    view.element.dispatchEvent(new Event('submit', { cancelable: true }));
    expect(send).toHaveBeenCalledWith(expect.objectContaining({ type: 'sendPrompt', payload: expect.objectContaining({ architecturalMode: true }) }));
  });

  it('shows a required approval even with developer details disabled and preserves the explicit decision', () => {
    const store = createStore(); const send = vi.fn(); const panel = createPlanAndApprovalCard(send, store.dispatch);
    cleanup.push(store.subscribe(panel.update));
    store.dispatch({ type: 'approvalRequested', payload: { approvalId: 'basis', kind: 'DesignBasis', title: 'Confirm dimensions', description: 'Height 12 m', nonBypassable: true } });
    expect(panel.element.hidden).toBe(false); expect(panel.element.querySelector<HTMLElement>('.plan-steps')!.hidden).toBe(true);
    expect(panel.element.querySelector('.approval-card')!.textContent).toContain('Height 12 m');
    expect(send).not.toHaveBeenCalled();
    panel.element.querySelector<HTMLButtonElement>('.approval-actions .primary-button')!.click();
    expect(send).toHaveBeenCalledWith({ type: 'resolveApproval', payload: { approvalId: 'basis', approved: true, mode: 'apply' } });
  });
});

describe('two-level settings', () => {
  it('collapses all technical controls under Advanced and expands them on request', () => {
    const store = createStore(); const modal = createSettingsModal(vi.fn(), store.dispatch); cleanup.push(modal.dispose);
    modal.update(store.getState()); document.body.append(modal.element); modal.open();
    const advanced = modal.element.querySelector<HTMLDetailsElement>('details.settings-advanced')!;
    expect(advanced).not.toBeNull(); expect(advanced.open).toBe(false);
    for (const selector of ['[name="baseUrl"]', '[name="modelId"]', '[name="clientId"]', '[name="autoStartMcpBridge"]', '[name="showDeveloperDetails"]', '[name="architecturalMode"]']) {
      expect(modal.element.querySelector(selector)!.closest('details.settings-advanced')).toBe(advanced);
    }
    advanced.open = true;
    expect(visible(modal.element.querySelector('[name="baseUrl"]')!)).toBe(true);
    expect(visible(modal.element.querySelector('[name="clientId"]')!)).toBe(true);
    expect(visible(modal.element.querySelector('[data-preset="deepseek"]')!)).toBe(true);
    expect(visible(modal.element.querySelector('[name="apiKey"]')!)).toBe(true);
  });

  it('shows automatic Magpie connection and available models without a key or endpoint', () => {
    const store = createStore(); const modal = createSettingsModal(vi.fn(), store.dispatch); cleanup.push(modal.dispose);
    const state = store.getState(); state.settings = { ...state.settings, providerKind: 'MagpieGateway', baseUrl: 'http://127.0.0.1:8787/v1', modelId: 'local-model', magpieFollowing: true };
    state.models = [{ providerKind: 'MagpieGateway', id: 'local-model', displayName: 'Local model' }];
    modal.update(state); document.body.append(modal.element); modal.open();
    expect(modal.element.querySelector('[data-role="automatic-magpie"]')!.textContent).toContain('Automatically connected to Magpie');
    const models = modal.element.querySelector<HTMLSelectElement>('[name="modelChoice"]')!;
    expect(models.value).toBe('local-model'); expect(visible(models)).toBe(true);
    expect(models.closest('.automatic-magpie-card')).not.toBeNull();
    expect(modal.element.querySelector('.settings-titlebar [data-action="cancel"]')?.textContent).toBe('×');
    expect(visible(modal.element.querySelector('[name="apiKey"]')!)).toBe(false);
    expect(visible(modal.element.querySelector('[name="baseUrl"]')!)).toBe(false);
  });

  it('never labels an offline followed endpoint as connected', () => {
    const state = createInitialState(); state.settings = { ...state.settings, providerKind: 'MagpieGateway', baseUrl: 'http://127.0.0.1:8787/v1', modelId: 'local-model', magpieFollowing: true };
    const modal = createSettingsModal(vi.fn(), vi.fn()); cleanup.push(modal.dispose); modal.update(state); modal.open();
    const status = modal.element.querySelector<HTMLElement>('[data-role="automatic-magpie"]')!; expect(status.hidden).toBe(true);
    state.models = [{ providerKind: 'MagpieGateway', id: 'local-model', displayName: 'Local model' }];
    state.magpieGateway = { reachable: false, normalizedBaseUrl: state.settings.baseUrl, models: [], errorKey: 'magpie.unreachable' };
    modal.update(state); expect(status.hidden).toBe(true);
  });

  it('saves developer preferences through the native settings request and leaves cancelled changes unapplied', () => {
    const store = createStore(); const send = vi.fn(); const modal = createSettingsModal(send, store.dispatch);
    cleanup.push(modal.dispose, store.subscribe(modal.update)); modal.update(store.getState()); modal.open();
    const developer = modal.element.querySelector<HTMLInputElement>('[name="showDeveloperDetails"]')!;
    const architecture = modal.element.querySelector<HTMLInputElement>('[name="architecturalMode"]')!;
    expect(developer.checked).toBe(false); expect(architecture.checked).toBe(true);
    developer.checked = true; architecture.checked = false; modal.close();
    expect(store.getState().settings.showDeveloperDetails).toBe(false); expect(store.getState().settings.architecturalMode).toBe(true);
    modal.open(); developer.checked = true; architecture.checked = false;
    modal.element.querySelector('form')!.dispatchEvent(new Event('submit', { cancelable: true }));
    expect(send).toHaveBeenLastCalledWith(expect.objectContaining({ type: 'saveSettings', payload: expect.objectContaining({ showDeveloperDetails: true, architecturalMode: false }) }));
    expect(store.getState().settings).toMatchObject({ showDeveloperDetails: true, architecturalMode: false });
  });

  it('hydrates only boolean developer preferences from the closed bridge contract', () => {
    const state = createInitialState(); const payload = { locale: 'en', settingsSummary: state.settings, models: [], skills: [], yolo: false, documentName: '', units: '', documentId: '', canUndoLastTurn: false };
    const envelope = { kind: 'event', id: 'h', type: 'hydrated', payload };
    expect(decodeHostEvent(envelope)).not.toBeNull();
    for (const key of ['showDeveloperDetails', 'architecturalMode']) {
      for (const value of ['true', 1, null, { secret: 'sensitive' }])
        expect(decodeHostEvent({ ...envelope, payload: { ...payload, settingsSummary: { ...state.settings, [key]: value } } })).toBeNull();
    }
  });
});
