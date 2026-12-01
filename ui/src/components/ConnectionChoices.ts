import type { OAuthProfile, SendRequest, UiToHostRequest } from '../bridge/protocol';
import { magpieGuideUrl, openProviderDocs, providerPresets } from '../bridge/providerPresets';
import { isOAuthProfile } from '../bridge/settingsContracts';
import { t, type TranslationKey } from '../i18n';
import type { AppState } from '../state/store';

export function createConnectionChoices(send: SendRequest, select: (id: string) => void, focusKey: () => void, formId: string, changeAuth: () => void) {
  const element = document.createElement('section'); element.className = 'connection-choices';
  const strings: [HTMLElement, TranslationKey][] = [];
  function node<K extends keyof HTMLElementTagNameMap>(tag: K, key: TranslationKey) {
    const item = document.createElement(tag); strings.push([item, key]); return item;
  }
  function button(key: TranslationKey, action: string) { const item = node('button', key); item.type = 'button'; item.dataset.action = action; return item; }
  const title = node('h3', 'auth.title'); const intro = node('p', 'auth.intro');
  const magpie = document.createElement('article'); magpie.className = 'connection-choice connection-recommended';
  const follow = button('auth.followMagpie', 'follow-magpie');
  const guide = button('auth.magpieGuide', 'magpie-guide');
  const magpieStatus = document.createElement('p'); magpieStatus.dataset.role = 'magpie-follow-status'; magpieStatus.setAttribute('role', 'status');
  const magpieDetails = document.createElement('p'); magpieDetails.className = 'connection-details'; magpieDetails.dataset.role = 'magpie-follow-details';
  magpie.append(node('h4', 'auth.magpieTitle'), node('p', 'auth.magpieHelp'), follow, magpieStatus, magpieDetails, guide);
  const oauth = document.createElement('article'); oauth.className = 'connection-choice';
  const login = button('auth.login', 'oauth-login'); const logout = button('auth.logout', 'oauth-logout');
  const oauthStatus = document.createElement('p'); oauthStatus.dataset.role = 'oauth-status'; oauthStatus.setAttribute('role', 'status');
  const advanced = document.createElement('details'); advanced.className = 'oauth-advanced'; advanced.append(node('summary', 'auth.advanced'));
  const fields = {} as Record<keyof OAuthProfile, HTMLInputElement>;
  for (const name of ['providerId', 'authorizationEndpoint', 'tokenEndpoint', 'clientId', 'scope', 'apiBaseUrl'] as const) {
    const input = document.createElement('input'); input.name = name; input.autocomplete = 'off'; input.spellcheck = false;
    // OAuth fields are saved separately; incomplete configuration must not block provider settings.
    input.setAttribute('form', `${formId}-oauth`);
    input.type = name.endsWith('Endpoint') || name === 'apiBaseUrl' ? 'url' : 'text';
    input.maxLength = name === 'clientId' ? 1024 : name.endsWith('Endpoint') ? 4096 : name === 'providerId' ? 128 : 2048;
    const label = node('label', `auth.${name}`); label.append(input); fields[name] = input; advanced.append(label);
  }
  const saveProfile = button('auth.saveProfile', 'save-oauth-profile'); advanced.append(node('p', 'auth.profileHelp'), saveProfile);
  oauth.append(node('h4', 'auth.oauthTitle'), node('p', 'auth.oauthHelp'), login, logout, oauthStatus, advanced);
  const api = document.createElement('article'); api.className = 'connection-choice';
  const apiKey = button('auth.useKey', 'use-openai-key'); const getKey = button('providers.getKey', 'get-openai-key');
  api.append(node('h4', 'auth.apiTitle'), node('p', 'auth.apiHelp'), getKey, apiKey);
  const error = document.createElement('p'); error.className = 'error-banner'; error.setAttribute('role', 'status'); error.hidden = true;
  element.append(title, intro, magpie, oauth, api, error);
  let latest: AppState | undefined;
  let waiting: 'magpie' | 'oauth' | 'profile' | undefined;
  let oauthAction: 'login' | 'logout' | undefined;
  let timer: ReturnType<typeof setTimeout> | undefined;
  function render() {
    for (const [item, key] of strings) {
      // Labels contain controls; update their text node without replacing the input.
      if (item.tagName === 'LABEL') {
        if (item.firstChild?.nodeType === Node.TEXT_NODE) item.firstChild.textContent = t(key);
        else item.prepend(document.createTextNode(t(key)));
      } else item.textContent = t(key);
    }
    const status = latest?.settings.oauthStatus;
    login.disabled = !status?.configured || status.signingIn === true || waiting === 'oauth' || waiting === 'profile';
    logout.hidden = !status?.signedIn; logout.disabled = waiting === 'oauth'; saveProfile.disabled = waiting === 'profile';
    oauthStatus.textContent = waiting === 'profile' ? t('auth.savingProfile') : waiting === 'oauth' || status?.signingIn ? t('auth.waiting') :
      status?.signedIn ? t('auth.signedIn', { account: status.accountLabel ?? t('auth.account') }) : t(status?.configured ? 'auth.signedOut' : 'auth.clientNeeded');
    const gateway = latest?.magpieGateway;
    const following = latest?.settings.providerKind === 'MagpieGateway' && latest.settings.magpieFollowing === true;
    follow.disabled = waiting === 'magpie';
    magpieStatus.textContent = waiting === 'magpie' ? t('magpie.probing') : t(following && gateway?.reachable !== false ? 'auth.following' : gateway?.reachable ? 'magpie.reachable' : 'auth.magpieDisconnected');
    magpieDetails.textContent = gateway?.reachable ? [gateway.normalizedBaseUrl, gateway.modelId].filter(Boolean).join(' · ') :
      following && latest?.settings.providerKind === 'MagpieGateway' ? [latest.settings.baseUrl, latest.settings.modelId].join(' · ') : '';
    if (!error.hidden) error.textContent = t('auth.failed');
  }
  function cancelPending() { clearTimeout(timer); waiting = undefined; oauthAction = undefined; }
  function request(request: UiToHostRequest, pending?: typeof waiting) {
    error.hidden = true; cancelPending(); waiting = pending;
    oauthAction = request.type === 'oauthLogin' ? 'login' : request.type === 'oauthLogout' ? 'logout' : undefined;
    render();
    if (pending) timer = setTimeout(() => { cancelPending(); error.hidden = false; render(); }, pending === 'oauth' ? 190000 : 10000);
    try { if (send(request) === false) throw new Error(); }
    catch { cancelPending(); error.hidden = false; render(); }
  }
  function docs(url: string) { try { if (!openProviderDocs(send, url)) throw new Error(); } catch { error.hidden = false; render(); } }
  follow.onclick = () => { changeAuth(); request({ type: 'followMagpie', payload: {} }, 'magpie'); };
  guide.onclick = () => docs(magpieGuideUrl);
  login.onclick = () => { changeAuth(); request({ type: 'oauthLogin', payload: {} }, 'oauth'); };
  logout.onclick = () => { changeAuth(); request({ type: 'oauthLogout', payload: {} }, 'oauth'); };
  saveProfile.onclick = () => {
    const profile: OAuthProfile = { providerId: fields.providerId.value.trim(), authorizationEndpoint: fields.authorizationEndpoint.value.trim(),
      tokenEndpoint: fields.tokenEndpoint.value.trim(), clientId: fields.clientId.value.trim(), scope: fields.scope.value.trim(), apiBaseUrl: fields.apiBaseUrl.value.trim() };
    if (!isOAuthProfile(profile)) { error.hidden = false; render(); return; }
    changeAuth(); request({ type: 'saveOAuthProfile', payload: profile }, 'profile');
  };
  getKey.onclick = () => docs(providerPresets.find(item => item.id === 'openai')!.docsUrl!);
  apiKey.onclick = () => { select('openai'); focusKey(); };
  return {
    element,
    load(state: AppState) {
      const profile = state.settings.oauthProfile;
      for (const [name, input] of Object.entries(fields)) input.value = profile?.[name as keyof OAuthProfile] ??
        (name === 'providerId' ? 'openai' : name === 'apiBaseUrl' ? 'https://api.openai.com/v1' : '');
    },
    update(state: AppState) {
      if (waiting === 'magpie' && (latest?.magpieGateway !== state.magpieGateway || latest?.settings.magpieFollowing !== state.settings.magpieFollowing)) cancelPending();
      if ((waiting === 'profile' || waiting === 'oauth' && state.settings.oauthStatus?.signingIn !== true) &&
          (latest?.settings.oauthStatus !== state.settings.oauthStatus || latest?.settings.oauthProfile !== state.settings.oauthProfile)) {
        const loginFailed = oauthAction === 'login' && !state.settings.oauthStatus?.signedIn;
        cancelPending();
        if (loginFailed) error.hidden = false;
      }
      latest = state; render();
    },
    reset() { cancelPending(); error.hidden = true; render(); },
    dispose() { cancelPending(); element.remove(); },
  };
}
