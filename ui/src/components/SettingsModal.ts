import { providerPresets as presets, openProviderDocs } from '../bridge/providerPresets';
import type { Locale, ModelDescriptor, SendRequest, ThemePreference } from '../bridge/protocol';
import { t } from '../i18n';
import type { TranslationKey } from '../i18n/types';
import type { AppState, StoreAction } from '../state/store';
import { createMagpieBridgeSettings } from './MagpieBridgeSettings';
import { createConnectionChoices } from './ConnectionChoices';
import { createProviderCards } from './ProviderCards';
import '../styles/providerSettings.css';

const providers: [string, TranslationKey][] = [
  ['OpenAiCompatible', 'provider.openAi'], ['Anthropic', 'provider.anthropic'],
  ['Gemini', 'provider.gemini'], ['MagpieGateway', 'provider.magpie'],
];
let nextSettingsId = 0;

export function createSettingsModal(send: SendRequest, dispatch: (action: StoreAction) => void) {
  const element = document.createElement('div');
  element.className = 'settings-modal';
  element.hidden = true;
  const form = document.createElement('form');
  form.className = 'settings-dialog';
  form.setAttribute('role', 'dialog');
  form.setAttribute('aria-modal', 'true');
  const heading = document.createElement('h2');
  heading.id = `settings-${++nextSettingsId}`;
  form.setAttribute('aria-labelledby', heading.id);
  const labels: [HTMLElement, TranslationKey][] = [];
  function field<T extends HTMLInputElement | HTMLSelectElement>(key: TranslationKey, control: T) {
    const label = document.createElement('label');
    label.className = 'settings-field';
    const caption = document.createElement('span');
    labels.push([caption, key]);
    label.append(caption, control);
    return label;
  }
  const preset = document.createElement('select');
  preset.name = 'preset';
  preset.add(new Option('', 'custom'));
  for (const item of presets) preset.add(new Option(item.label, item.id));
  const provider = document.createElement('select');
  provider.name = 'providerKind';
  for (const [value] of providers) provider.add(new Option('', value));
  const baseUrl = document.createElement('input');
  baseUrl.type = 'url';
  baseUrl.name = 'baseUrl';
  baseUrl.required = true;
  baseUrl.autocomplete = 'off';
  const model = document.createElement('input');
  model.name = 'modelId';
  model.autocomplete = 'off';
  const modelOptions = document.createElement('datalist');
  const magpie = createMagpieBridgeSettings(send, () => ({ providerKind: provider.value, baseUrl: baseUrl.value.trim() }));
  modelOptions.id = `${heading.id}-models`;
  model.setAttribute('list', modelOptions.id);
  const password = document.createElement('input');
  password.type = 'password';
  password.name = 'apiKey';
  password.autocomplete = 'new-password';
  password.spellcheck = false;
  const keyHelp = document.createElement('small');
  keyHelp.id = `${heading.id}-key-help`;
  password.setAttribute('aria-describedby', keyHelp.id);
  const keyStatus = document.createElement('p');
  keyStatus.className = 'key-status';
  const locale = document.createElement('select');
  locale.name = 'locale';
  locale.add(new Option('', 'en'));
  locale.add(new Option('', 'zh-CN'));
  const theme = document.createElement('select');
  theme.name = 'theme';
  for (const value of ['system', 'light', 'dark']) theme.add(new Option('', value));
  const refresh = document.createElement('button');
  refresh.type = 'button';
  refresh.dataset.action = 'refresh-models';
  const test = document.createElement('button');
  test.type = 'button'; test.dataset.action = 'test-connection';
  const testStatus = document.createElement('span');
  testStatus.setAttribute('role', 'status'); testStatus.className = 'connection-pill';
  let pending = '';
  let testedModels: ModelDescriptor[] = [];
  let credentialTestStarted = false;
  let credentialPending = '';
  let timeout: ReturnType<typeof setTimeout> | undefined;
  let credentialTimeout: ReturnType<typeof setTimeout> | undefined;
  function clearTest() {
    clearTimeout(timeout); pending = ''; testStatus.textContent = ''; test.disabled = false;
  }
  function clearCredentialWait() {
    clearTimeout(credentialTimeout); credentialPending = ''; save.disabled = false;
  }
  function discardTestCredential() {
    clearCredentialWait();
    if (!credentialTestStarted) return;
    credentialTestStarted = false;
    try { send({ type: 'discardTestCredential', payload: {} }); } catch { /* The native stage also expires. */ }
  }
  function selectPreset(id: string) {
    password.value = '';
    discardTestCredential();
    preset.value = id;
    clearTest();
    testedModels = [];
    const item = presets.find(p => p.id === preset.value);
    if (item) { provider.value = item.providerKind; baseUrl.value = item.defaultBaseUrl; model.value = item.suggestedModelId; }
    else provider.value = 'OpenAiCompatible';
    magpie.endpointChanged();
    if (item?.providerKind === 'MagpieGateway') magpie.probe();
    updateProviderUi();
  }
  preset.onchange = () => selectPreset(preset.value);
  for (const control of [provider, baseUrl, model, password]) control.oninput = () => {
    if (control !== model || !credentialPending) clearTest();
    if (control === provider || control === baseUrl) { password.value = ''; preset.value = 'custom'; discardTestCredential(); magpie.endpointChanged(); testedModels = []; }
    if (control === password) discardTestCredential();
    updateProviderUi();
  };
  test.onclick = () => {
    if (credentialPending) return;
    clearTest();
    if (!baseUrl.reportValidity()) return;
    pending = 'probe-' + crypto.getRandomValues(new Uint32Array(4)).join('-'); test.disabled = true; testStatus.textContent = t('settings.testing');
    credentialTestStarted ||= password.value.length > 0;
    const expire = () => { clearCredentialWait(); clearTest(); testStatus.textContent = t('settings.testFailed'); };
    if (credentialTestStarted) {
      credentialPending = pending; save.disabled = true;
      credentialTimeout = setTimeout(expire, 10000);
    } else timeout = setTimeout(expire, 10000);
    try {
      if (send({ type: 'testConnection', requestId: pending, payload: { providerKind: provider.value,
        baseUrl: baseUrl.value.trim(), modelId: model.value.trim(), ...(password.value ? { apiKey: password.value } : {}) } }) === false) throw new Error();
    } catch { clearCredentialWait(); clearTest(); testStatus.textContent = t('settings.testFailed'); }
    finally { password.value = ''; }
  };
  const save = document.createElement('button');
  save.type = 'submit';
  save.className = 'button-primary';
  const cancel = document.createElement('button');
  cancel.type = 'button';
  cancel.dataset.action = 'cancel';
  const actions = document.createElement('div');
  actions.className = 'settings-actions';
  actions.append(cancel, save);
  const error = document.createElement('p');
  error.setAttribute('role', 'alert');
  error.className = 'error-banner';
  error.hidden = true;
  const failed = () => { error.textContent = t('settings.saveFailed'); error.hidden = false; };
  const cards = createProviderCards(send, selectPreset, failed);
  const choices = createConnectionChoices(send, selectPreset, () => password.focus(), heading.id, () => { clearTest(); discardTestCredential(); password.value = ''; });
  const selectedDocs = document.createElement('button'); selectedDocs.type = 'button'; selectedDocs.dataset.action = 'get-provider-key';
  selectedDocs.onclick = () => {
    const url = presets.find(item => item.id === preset.value)?.docsUrl;
    try { if (url && !openProviderDocs(send, url)) failed(); } catch { failed(); }
  };
  const presetField = field('settings.preset', preset); presetField.hidden = true;
  const connectionActions = document.createElement('div'); connectionActions.className = 'settings-connection-actions'; connectionActions.append(test, testStatus);
  form.append(heading, choices.element, cards.element, presetField, field('settings.provider', provider), field('settings.baseUrl', baseUrl),
    field('settings.model', model), modelOptions, refresh, field('settings.apiKey', password),
    keyHelp, keyStatus, selectedDocs, connectionActions, magpie.element, field('settings.locale', locale), field('theme.label', theme), error, actions);
  element.append(form);
  let latestState: AppState | undefined;
  let previousFocus: HTMLElement | null = null;

  function updateProviderUi() {
    cards.update(latestState?.locale ?? 'en', preset.value);
    const item = presets.find(row => row.id === preset.value);
    selectedDocs.hidden = !item?.docsUrl;
    selectedDocs.textContent = t('providers.getKey');
    password.disabled = item?.requiresApiKey === false;
    keyHelp.textContent = t(password.disabled ? 'providers.noKey' : 'settings.apiKeyHelp');
    if (password.disabled) password.value = '';
    const discovered = magpie.models();
    modelOptions.replaceChildren(...(testedModels.length ? testedModels : discovered.length ? discovered.map(row => ({ ...row, displayName: row.id })) : latestState?.models ?? [])
      .map(item => new Option([item.displayName, item.group, item.strategy].filter(Boolean).join(' · '), item.id)));
  }

  function loadNonSecretFields(state: AppState) {
    clearTest();
    preset.value = presets.find(p => p.defaultBaseUrl === state.settings.baseUrl && p.providerKind === state.settings.providerKind)?.id ?? 'custom';
    provider.value = state.settings.providerKind;
    baseUrl.value = state.settings.baseUrl;
    model.value = state.settings.modelId;
    locale.value = state.locale;
    theme.value = state.theme;
    testedModels = [];
    choices.load(state);
  }
  function close(clearStaged = true) {
    if (clearStaged) discardTestCredential(); else credentialTestStarted = false;
    clearCredentialWait();
    clearTest();
    magpie.endpointChanged();
    password.value = '';
    choices.reset();
    element.hidden = true;
    previousFocus?.focus();
    previousFocus = null;
  }
  form.addEventListener('submit', (event) => {
    event.preventDefault();
    if (credentialPending) return;
    error.hidden = true;
    try {
      const selectedLocale: Locale = locale.value === 'zh-CN' ? 'zh-CN' : 'en';
      const selectedTheme: ThemePreference = theme.value === 'light' || theme.value === 'dark' ? theme.value : 'system';
      const themeChanged = selectedTheme !== latestState?.theme;
      if (send({ type: 'saveSettings', payload: {
        providerKind: provider.value, baseUrl: baseUrl.value.trim(), modelId: model.value.trim(),
        ...(password.value ? { apiKey: password.value } : {}), locale: selectedLocale,
        ...(themeChanged ? { theme: selectedTheme } : {}),
      } }) === false) throw new Error();
      password.value = '';
      dispatch({ type: 'localeChanged', payload: { locale: selectedLocale } });
      if (themeChanged) dispatch({ type: 'themeChanged', payload: { theme: selectedTheme } });
      close(false);
    } catch {
      error.textContent = t('settings.saveFailed');
      error.hidden = false;
    } finally { password.value = ''; }
  });
  cancel.addEventListener('click', () => close());
  refresh.addEventListener('click', () => {
    magpie.endpointChanged();
    if (provider.value !== latestState?.settings.providerKind || baseUrl.value.trim() !== latestState?.settings.baseUrl) { test.click(); return; }
    try { send({ type: 'refreshModels', payload: {} }); }
    catch { error.textContent = t('settings.saveFailed'); error.hidden = false; }
  });
  element.addEventListener('click', (event) => { if (event.target === element) close(); });
  element.addEventListener('keydown', (event) => {
    if (event.key === 'Escape') { event.preventDefault(); close(); }
    if (event.key !== 'Tab') return;
    const controls = [...form.querySelectorAll<HTMLElement>('input,select,button,summary')].filter(control => {
      const closed = control.closest('details:not([open])');
      return !control.hasAttribute('disabled') && !control.closest('[hidden]') && (!closed || control === closed.querySelector('summary'));
    });
    const first = controls[0];
    const last = controls.at(-1);
    if (event.shiftKey && document.activeElement === first) { event.preventDefault(); last?.focus(); }
    else if (!event.shiftKey && document.activeElement === last) { event.preventDefault(); first?.focus(); }
  });

  return {
    element,
    open() {
      if (latestState) loadNonSecretFields(latestState);
      updateProviderUi();
      password.value = '';
      error.hidden = true;
      previousFocus = document.activeElement instanceof HTMLElement ? document.activeElement : null;
      element.hidden = false;
      form.querySelector<HTMLButtonElement>('[data-action="follow-magpie"]')!.focus();
    },
    close,
    update(state: AppState) {
      if (element.hidden) loadNonSecretFields(state);
      else if (state.settings.magpieFollowing && !latestState?.settings.magpieFollowing ||
          state.settings.oauthStatus?.signedIn && !latestState?.settings.oauthStatus?.signedIn) {
        loadNonSecretFields(state);
        password.value = '';
      }
      else if (locale.value === latestState?.locale) locale.value = state.locale;
      if (!element.hidden && theme.value === latestState?.theme) theme.value = state.theme;
      if (latestState && latestState.documentId !== state.documentId && !element.hidden) close();
      if (latestState && (latestState.settings.providerKind !== state.settings.providerKind || latestState.settings.baseUrl !== state.settings.baseUrl)) clearTest();
      if (state.connectionTest && (pending && state.connectionTest.requestId === pending ||
          credentialPending && state.connectionTest.requestId === credentialPending)) {
        clearCredentialWait();
        const result = state.connectionTest; clearTest();
        testedModels = result.ok ? result.models ?? [] : [];
        testStatus.textContent = result.ok ? result.message + ' · ' + result.latencyMs + ' ms · ' + result.modelCount + ' ' + t('settings.models') : result.message;
      }
      latestState = state;
      magpie.update(state);
      choices.update(state);
      preset.options[0].textContent = t('settings.custom');
      for (const [i, item] of presets.entries()) preset.options[i + 1].textContent = state.locale === 'zh-CN' ? item.labelZh : item.label;
      test.textContent = t('settings.test');
      heading.textContent = t('settings.title');
      for (const [caption, key] of labels) caption.textContent = t(key);
      for (const [index, [, key]] of providers.entries()) provider.options[index]!.textContent = t(key);
      locale.options[0]!.textContent = t('settings.english');
      locale.options[1]!.textContent = t('settings.chinese');
      for (const option of theme.options) option.textContent = t(`theme.${option.value as ThemePreference}`);
      keyStatus.textContent = t(state.settings.hasApiKey ? 'settings.keySaved' : 'settings.keyMissing');
      refresh.textContent = t('settings.refreshModels');
      save.textContent = t('settings.save');
      cancel.textContent = t('settings.cancel');
      if (!error.hidden) error.textContent = t('settings.saveFailed');
      updateProviderUi();
    },
    dispose() { discardTestCredential(); clearTest(); choices.dispose(); magpie.dispose(); password.value = ''; element.remove(); },
  };
}
