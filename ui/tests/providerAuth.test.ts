import { afterEach, describe, expect, it, vi } from 'vitest';
import { createHostBridge, decodeHostEvent } from '../src/bridge/hostBridge';
import { isAllowedExternalUrl, magpieGuideUrl, openProviderDocs, providerPresets } from '../src/bridge/providerPresets';
import type { HostToUiEvent, OAuthProfile, SettingsSummary, UiToHostRequest } from '../src/bridge/protocol';
import { createSettingsModal } from '../src/components/SettingsModal';
import { createInitialState, createStore, reducer } from '../src/state/store';
import { en, setLocale, zhCN } from '../src/i18n';

const dispose: (() => void)[] = [];
afterEach(() => { dispose.splice(0).forEach(stop => stop()); document.body.replaceChildren(); setLocale('en'); vi.restoreAllMocks(); });
function setup(send = vi.fn<(request: UiToHostRequest) => void | boolean>()) {
  const store = createStore(); const modal = createSettingsModal(send, store.dispatch);
  dispose.push(store.subscribe(modal.update), modal.dispose); modal.update(store.getState()); document.body.append(modal.element); modal.open();
  const field = (name: string) => modal.element.querySelector<HTMLInputElement>(`[name="${name}"]`)!;
  const click = (action: string) => modal.element.querySelector<HTMLButtonElement>(`[data-action="${action}"]`)!.click();
  const hydrate = (settings: Partial<SettingsSummary>) => store.dispatch({ type: 'hydrated', payload: {
    locale: 'en', settingsSummary: { ...store.getState().settings, ...settings }, models: [], skills: [], yolo: false,
    documentName: '', units: '', documentId: '', canUndoLastTurn: false,
  } });
  return { store, modal, send, field, click, hydrate };
}
const profile: OAuthProfile = { providerId: 'company', authorizationEndpoint: 'https://auth.example/authorize',
  tokenEndpoint: 'https://auth.example/token', clientId: 'public-client', scope: 'openid models', apiBaseUrl: 'https://api.example/v1' };

describe('provider matrix and connection paths', () => {
  it('offers sixteen compact platform chips plus a custom endpoint and applies the requested defaults', () => {
    const { modal, field } = setup();
    expect(providerPresets).toHaveLength(16);
    expect(modal.element.querySelectorAll('.provider-chip[data-preset]:not([data-preset="custom"])')).toHaveLength(16);
    expect(modal.element.querySelectorAll('.provider-chip[data-preset]:not([hidden])')).toHaveLength(8);
    const more = modal.element.querySelector<HTMLButtonElement>('[data-action="more-providers"]')!;
    expect(more.getAttribute('aria-expanded')).toBe('false'); more.click();
    expect(modal.element.querySelectorAll('.provider-chip[data-preset]:not([hidden])')).toHaveLength(17);
    expect(modal.element.querySelector('.provider-catalog')!.closest('details')).toBeNull();
    expect(modal.element.querySelector('.provider-badge,.provider-card code')).toBeNull();
    for (const id of ['opencode-go', 'deepseek', 'magpie-gateway', 'openai']) {
      modal.element.querySelector<HTMLButtonElement>(`[data-preset="${id}"]`)!.click();
      const preset = providerPresets.find(row => row.id === id)!;
      expect(field('baseUrl').value).toBe(preset.defaultBaseUrl); expect(field('modelId').value).toBe(preset.suggestedModelId);
      expect(field('providerKind').value).toBe(preset.providerKind);
      expect(modal.element.querySelector(`[data-preset="${id}"]`)?.getAttribute('aria-pressed')).toBe('true');
      expect(field('apiKey').disabled).toBe(!preset.requiresApiKey);
    }
    modal.element.querySelector<HTMLButtonElement>('[data-preset="custom"]')!.click();
    expect(field('providerKind').value).toBe('OpenAiCompatible'); expect(field('baseUrl').disabled).toBe(false);
    expect(Object.keys(en).sort()).toEqual(Object.keys(zhCN).sort());
  });

  it('follows Magpie through the native request and renders only safe authoritative connection fields', () => {
    const { click, send, store, modal, hydrate, field } = setup();
    click('follow-magpie'); expect(send).toHaveBeenLastCalledWith({ type: 'followMagpie', payload: {} });
    store.dispatch({ type: 'magpieGatewayProbed', payload: { reachable: true, normalizedBaseUrl: 'http://127.0.0.1:9911/v1',
      models: [{ id: 'my-full/routing-group' }], modelId: 'my-full/routing-group', following: true } });
    expect(modal.element.querySelector('[data-role="magpie-follow-details"]')!.textContent).toContain('my-full/routing-group');
    hydrate({ providerKind: 'MagpieGateway', baseUrl: 'http://127.0.0.1:9911/v1', modelId: 'my-full/routing-group', magpieFollowing: true });
    expect(field('baseUrl').value).toBe('http://127.0.0.1:9911/v1'); expect(field('modelId').value).toBe('my-full/routing-group');
    click('magpie-guide'); expect(send).toHaveBeenLastCalledWith({ type: 'openExternalUrl', payload: { url: magpieGuideUrl } });
  });

  it('stops claiming Magpie is active after the authoritative selection switches to OpenAI', () => {
    const { store, hydrate, modal } = setup();
    hydrate({ providerKind: 'MagpieGateway', baseUrl: 'http://127.0.0.1:9911/v1', magpieFollowing: true });
    store.dispatch({ type: 'magpieGatewayProbed', payload: { reachable: true, normalizedBaseUrl: 'http://127.0.0.1:9911/v1',
      models: [], modelId: 'gateway-model', following: true } });
    const status = modal.element.querySelector('[data-role="magpie-follow-status"]')!;
    expect(status.textContent).toBe(en['auth.following']);
    hydrate({ providerKind: 'OpenAiCompatible', baseUrl: 'https://api.openai.com/v1', magpieFollowing: false });
    expect(status.textContent).toBe(en['magpie.reachable']);
  });

  it.each([
    { providerKind: 'OpenAiCompatible', magpieFollowing: false },
    { providerKind: 'OpenAiCompatible', magpieFollowing: true },
    { providerKind: 'MagpieGateway', magpieFollowing: false },
  ])('does not treat a candidate probe as active follow mode for $providerKind/$magpieFollowing', selection => {
    const { store, hydrate, modal } = setup(); hydrate(selection);
    store.dispatch({ type: 'magpieGatewayProbed', payload: { reachable: true, normalizedBaseUrl: 'http://127.0.0.1:9911/v1',
      models: [], following: true } });
    expect(modal.element.querySelector('[data-role="magpie-follow-status"]')!.textContent).toBe(en['magpie.reachable']);
  });

  it('requires an own OAuth profile, supports browser login and safe account/logout display', () => {
    const { modal, field, click, send, hydrate } = setup();
    const login = modal.element.querySelector<HTMLButtonElement>('[data-action="oauth-login"]')!;
    expect(login.disabled).toBe(true); expect(field('clientId').value).toBe(''); expect(field('authorizationEndpoint').value).toBe('');
    for (const [name, value] of Object.entries(profile)) field(name).value = value;
    click('save-oauth-profile'); expect(send).toHaveBeenLastCalledWith({ type: 'saveOAuthProfile', payload: profile });
    hydrate({ oauthProfile: profile, oauthStatus: { configured: true, signedIn: false } });
    expect(login.disabled).toBe(false); click('oauth-login'); expect(send).toHaveBeenLastCalledWith({ type: 'oauthLogin', payload: {} });
    hydrate({ oauthStatus: { configured: true, signedIn: true, accountLabel: '<img src=x> architect@example.test' } });
    expect(modal.element.querySelector('[data-role="oauth-status"]')!.textContent).toContain('architect@example.test');
    expect(modal.element.querySelector('img')).toBeNull(); click('oauth-logout');
    expect(send).toHaveBeenLastCalledWith({ type: 'oauthLogout', payload: {} });
    hydrate({ oauthStatus: { configured: true, signedIn: false } });
    expect(modal.element.querySelector<HTMLButtonElement>('[data-action="oauth-logout"]')!.hidden).toBe(true);
    expect(modal.element.querySelector('[name="clientSecret"]')).toBeNull();
  });

  it('keeps login pending when unrelated hydration confirms that the browser flow is still active', () => {
    const { click, hydrate, modal } = setup();
    hydrate({ oauthProfile: profile, oauthStatus: { configured: true, signedIn: false, signingIn: false } });
    click('oauth-login');
    hydrate({ oauthStatus: { configured: true, signedIn: false, signingIn: true } });
    const login = modal.element.querySelector<HTMLButtonElement>('[data-action="oauth-login"]')!;
    expect(login.disabled).toBe(true);
    hydrate({ modelId: 'updated-model', oauthStatus: { configured: true, signedIn: false, signingIn: true } });
    expect(login.disabled).toBe(true);
    expect(modal.element.querySelector('[data-role="oauth-status"]')!.textContent).toBe(en['auth.waiting']);
  });

  it('settles a denied browser flow as soon as native signingIn becomes false', () => {
    const { click, hydrate, modal } = setup();
    hydrate({ oauthProfile: profile, oauthStatus: { configured: true, signedIn: false, signingIn: false } });
    click('oauth-login'); hydrate({ oauthStatus: { configured: true, signedIn: false, signingIn: true } });
    hydrate({ oauthStatus: { configured: true, signedIn: false, signingIn: false } });
    expect(modal.element.querySelector<HTMLButtonElement>('[data-action="oauth-login"]')!.disabled).toBe(false);
    expect(modal.element.querySelector('[data-role="oauth-status"]')!.textContent).toBe(en['auth.signedOut']);
    expect(modal.element.querySelector('.connection-choices .error-banner')!.textContent).toBe(en['auth.failed']);
    expect(modal.element.querySelector<HTMLElement>('.connection-choices .error-banner')!.hidden).toBe(false);
  });

  it('uses the official key page and tests a write-only key while immediately loading candidate model choices', () => {
    const storage = vi.spyOn(Storage.prototype, 'setItem'); const { click, send, field, modal, store } = setup();
    click('get-openai-key'); expect(send).toHaveBeenLastCalledWith({ type: 'openExternalUrl', payload: { url: 'https://platform.openai.com/api-keys' } });
    click('use-openai-key'); expect(document.activeElement).toBe(field('apiKey'));
    field('apiKey').value = 'private-api-sentinel'; click('test-connection');
    const request = send.mock.calls.at(-1)![0]; if (request.type !== 'testConnection') throw new Error();
    expect(request.payload.apiKey).toBe('private-api-sentinel'); expect(field('apiKey').value).toBe('');
    store.dispatch({ type: 'connectionTested', requestId: request.requestId, payload: { ok: true, latencyMs: 12, modelCount: 1, message: 'Connected',
      models: [{ id: 'account-model', displayName: 'Account model', providerKind: 'OpenAiCompatible' }] } });
    expect(modal.element.querySelector('datalist option')?.getAttribute('value')).toBe('account-model');
    expect(store.getState().settings.modelId).toBe(''); expect(store.getState().models).toEqual([]);
    expect(JSON.stringify(store.getState())).not.toContain('private-api-sentinel'); expect(modal.element.innerHTML).not.toContain('private-api-sentinel');
    expect(storage).not.toHaveBeenCalled();
    field('modelId').value = 'account-model'; field('modelId').dispatchEvent(new Event('input'));
    modal.element.querySelector('form')!.dispatchEvent(new Event('submit', { cancelable: true }));
    const save = send.mock.calls.at(-1)![0]; expect(save.type).toBe('saveSettings'); expect(save.payload).not.toHaveProperty('apiKey');
    expect(save.payload).toHaveProperty('modelId', 'account-model');
    expect(send.mock.calls.some(([request]) => request.type === 'discardTestCredential')).toBe(false);
  });

  it.each(['throw', 'false'] as const)('clears a tested key after %s transport failure', failure => {
    const send = vi.fn<(request: UiToHostRequest) => void | boolean>(() => { if (failure === 'throw') throw new Error('private-api-sentinel'); return false; });
    const { field, click, modal } = setup(send); field('apiKey').value = 'private-api-sentinel'; click('test-connection');
    expect(field('apiKey').value).toBe(''); expect(modal.element.textContent).not.toContain('private-api-sentinel');
    expect(modal.element.querySelector('.connection-pill')!.textContent).toBe(en['settings.testFailed']);
  });

  it('blocks Save and keyboard submission until the native credential test completes', () => {
    const { field, click, send, modal, store } = setup();
    field('apiKey').value = 'candidate-private-key'; click('test-connection');
    const request = send.mock.calls.at(-1)![0]; if (request.type !== 'testConnection') throw new Error();
    const save = modal.element.querySelector<HTMLButtonElement>('button[type="submit"]')!;
    expect(save.disabled).toBe(true);
    save.click(); modal.element.querySelector('form')!.dispatchEvent(new Event('submit', { cancelable: true }));
    expect(send.mock.calls.some(([row]) => row.type === 'saveSettings')).toBe(false);
    store.dispatch({ type: 'connectionTested', requestId: request.requestId,
      payload: { ok: true, latencyMs: 4, modelCount: 0, message: 'Connected', models: [] } });
    expect(save.disabled).toBe(false);
    modal.element.querySelector('form')!.dispatchEvent(new Event('submit', { cancelable: true }));
    const saved = send.mock.calls.at(-1)![0]; expect(saved.type).toBe('saveSettings'); expect(saved.payload).not.toHaveProperty('apiKey');
  });

  it('keeps a credential test pending across model edits and consumes its matching model result', () => {
    const { field, click, send, modal, store } = setup();
    field('apiKey').value = 'candidate-private-key'; click('test-connection');
    const request = send.mock.calls.at(-1)![0]; if (request.type !== 'testConnection') throw new Error();
    field('modelId').value = 'chosen-model'; field('modelId').dispatchEvent(new Event('input'));
    const save = modal.element.querySelector<HTMLButtonElement>('button[type="submit"]')!;
    expect(save.disabled).toBe(true);
    modal.element.querySelector('form')!.dispatchEvent(new Event('submit', { cancelable: true }));
    expect(send.mock.calls.some(([row]) => row.type === 'saveSettings')).toBe(false);
    store.dispatch({ type: 'connectionTested', requestId: request.requestId, payload: { ok: true, latencyMs: 4, modelCount: 1,
      message: 'Connected', models: [{ id: 'account-model', displayName: 'Account model', providerKind: 'OpenAiCompatible' }] } });
    expect(save.disabled).toBe(false); expect(field('modelId').value).toBe('chosen-model');
    expect(modal.element.querySelector('datalist option')?.getAttribute('value')).toBe('account-model');
    expect(send.mock.calls.some(([row]) => row.type === 'discardTestCredential')).toBe(false);
  });

  it.each([
    ['card', 'test'], ['card', 'save'], ['dropdown', 'test'], ['dropdown', 'save'],
    ['custom-url', 'test'], ['custom-url', 'save'],
  ] as const)('clears an unsubmitted key on %s changes before %s can send it to another provider', (change, action) => {
    const { field, click, send, modal } = setup();
    click('use-openai-key');
    field('apiKey').value = 'openai-private-key';
    if (change === 'card') modal.element.querySelector<HTMLButtonElement>('[data-preset="anthropic"]')!.click();
    else if (change === 'dropdown') {
      field('providerKind').value = 'Anthropic'; field('providerKind').dispatchEvent(new Event('input'));
    } else {
      field('baseUrl').value = 'https://api.other-provider.example/v1'; field('baseUrl').dispatchEvent(new Event('input'));
    }
    expect(field('apiKey').value).toBe('');
    if (action === 'test') click('test-connection');
    else modal.element.querySelector('form')!.dispatchEvent(new Event('submit', { cancelable: true }));
    const request = send.mock.calls.at(-1)![0];
    expect(request.type).toBe(action === 'test' ? 'testConnection' : 'saveSettings');
    expect(request.payload).not.toHaveProperty('apiKey');
    expect(JSON.stringify(send.mock.calls)).not.toContain('openai-private-key');
  });

  it('refreshes an unsaved endpoint through a candidate test without saving it', () => {
    const { field, click, send, store } = setup(); field('baseUrl').value = 'https://api.custom.example/v1'; field('apiKey').value = 'transient';
    click('refresh-models'); expect(send.mock.calls[0][0].type).toBe('testConnection'); expect(field('apiKey').value).toBe('');
    expect(store.getState().settings.baseUrl).toBe('https://api.openai.com/v1');
  });

  it.each(['cancel', 'escape', 'backdrop', 'dispose', 'providerKind', 'baseUrl', 'preset', 'follow'])('discards a tested native credential on %s', action => {
    const { field, click, send, modal } = setup(); field('apiKey').value = 'transient'; click('test-connection');
    if (action === 'cancel') click('cancel');
    else if (action === 'escape') field('modelId').dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }));
    else if (action === 'backdrop') modal.element.click();
    else if (action === 'dispose') modal.dispose();
    else if (action === 'follow') click('follow-magpie');
    else if (action === 'preset') modal.element.querySelector<HTMLButtonElement>('[data-preset="deepseek"]')!.click();
    else field(action).dispatchEvent(new Event('input'));
    expect(send.mock.calls.filter(([request]) => request.type === 'discardTestCredential')).toEqual([[{ type: 'discardTestCredential', payload: {} }]]);
    expect(field('apiKey').value).toBe('');
  });
});

describe('closed native settings contracts', () => {
  it('hydrates the full native OAuth endpoint/client bounds and exposes matching input limits', () => {
    const { store, modal, field } = setup(); modal.close();
    const endpoint = (prefix: string) => prefix + 'a'.repeat(4096 - prefix.length);
    const longProfile: OAuthProfile = { ...profile, clientId: 'c'.repeat(1024),
      authorizationEndpoint: endpoint('https://auth.example/authorize/'), tokenEndpoint: endpoint('https://auth.example/token/') };
    const event = decodeHostEvent({ kind: 'event', id: 'long-profile', type: 'hydrated', payload: {
      locale: 'en', settingsSummary: { ...store.getState().settings, oauthProfile: longProfile, oauthStatus: { configured: true, signedIn: false } },
      models: [], skills: [], yolo: false, documentName: '', units: '', documentId: '', canUndoLastTurn: false,
    } });
    expect(event).not.toBeNull(); store.dispatch(event!); modal.open();
    expect(store.getState().settings.oauthProfile).toEqual(longProfile);
    expect(field('authorizationEndpoint').value).toBe(longProfile.authorizationEndpoint);
    expect(field('tokenEndpoint').value).toBe(longProfile.tokenEndpoint);
    expect(field('clientId').value).toBe(longProfile.clientId);
    expect(field('authorizationEndpoint').maxLength).toBe(4096); expect(field('tokenEndpoint').maxLength).toBe(4096);
    expect(field('clientId').maxLength).toBe(1024); expect(field('providerId').maxLength).toBe(128);
  });

  it('allows only exact official HTTPS documentation links in component and native transports', () => {
    for (const preset of providerPresets.filter(row => row.docsUrl)) expect(isAllowedExternalUrl(preset.docsUrl)).toBe(true);
    const postMessage = vi.fn(); const target = { chrome: { webview: { postMessage, addEventListener: vi.fn(), removeEventListener: vi.fn() } },
      addEventListener: vi.fn(), removeEventListener: vi.fn() } as unknown as Window;
    const bridge = createHostBridge(vi.fn(), target); dispose.push(bridge.dispose);
    for (const url of ['http://platform.openai.com/api-keys', 'https://platform.openai.com.evil.test/api-keys', 'javascript:alert(1)',
      'file:///tmp/a', 'data:text/html,test', 'https://platform.openai.com/api-keys?token=x', 'https://platform.openai.com/api-keys#x',
      'https://user:pass@platform.openai.com/api-keys', 'https://platform.openai.com/api-keys/']) {
      expect(isAllowedExternalUrl(url)).toBe(false); const send = vi.fn(); expect(openProviderDocs(send, url)).toBe(false); expect(send).not.toHaveBeenCalled();
      expect(() => bridge.send({ type: 'openExternalUrl', payload: { url } })).toThrow();
    }
    expect(postMessage).not.toHaveBeenCalled(); bridge.send({ type: 'openExternalUrl', payload: { url: magpieGuideUrl } }); expect(postMessage).toHaveBeenCalledOnce();
  });

  it('rejects tokens and secrets in OAuth profiles, statuses, and tested model payloads before storing', () => {
    const initial = createInitialState(); const envelope = { kind: 'event', id: 'h', type: 'hydrated', payload: {
      locale: 'en', settingsSummary: { ...initial.settings, oauthProfile: profile, oauthStatus: { configured: true, signedIn: true, accountLabel: 'Architect' } },
      models: [], skills: [], yolo: false, documentName: '', units: '', documentId: '', canUndoLastTurn: false,
    } };
    expect(decodeHostEvent(envelope)).not.toBeNull();
    expect(decodeHostEvent({ ...envelope, payload: { ...envelope.payload, settingsSummary: {
      ...envelope.payload.settingsSummary, oauthStatus: { configured: true, signedIn: false, signingIn: true },
    } } })).not.toBeNull();
    expect(decodeHostEvent({ ...envelope, payload: { ...envelope.payload, settingsSummary: {
      ...envelope.payload.settingsSummary, oauthStatus: { configured: true, signedIn: false, signingIn: 'private-token' },
    } } })).toBeNull();
    for (const secret of ['accessToken', 'refreshToken', 'idToken', 'clientSecret', 'token']) {
      for (const key of ['oauthProfile', 'oauthStatus'] as const) {
        const settingsSummary = { ...envelope.payload.settingsSummary, [key]: { ...envelope.payload.settingsSummary[key], [secret]: 'private-token' } };
        expect(decodeHostEvent({ ...envelope, payload: { ...envelope.payload, settingsSummary } })).toBeNull();
        const next = reducer(initial, { type: 'hydrated', payload: { ...envelope.payload, settingsSummary } } as unknown as HostToUiEvent);
        expect(JSON.stringify(next)).not.toContain('private-token');
      }
    }
    const payload = { ok: true, latencyMs: 1, modelCount: 1, message: 'Connected', models: [{ id: 'm', displayName: 'M', providerKind: 'OpenAiCompatible', token: 'private-token' }] };
    expect(decodeHostEvent({ kind: 'event', id: 't', type: 'connectionTested', payload })).toBeNull();
    expect(reducer(initial, { type: 'connectionTested', payload } as unknown as HostToUiEvent)).toBe(initial);
  });
});
