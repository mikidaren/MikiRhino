import type { Locale, SendRequest } from '../bridge/protocol';
import { t } from '../i18n';
import type { TranslationKey } from '../i18n/types';
import type { AppState, StoreAction } from '../state/store';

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
  const refresh = document.createElement('button');
  refresh.type = 'button';
  refresh.dataset.action = 'refresh-models';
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
  form.append(heading, field('settings.provider', provider), field('settings.baseUrl', baseUrl),
    field('settings.model', model), modelOptions, refresh, field('settings.apiKey', password),
    keyHelp, keyStatus, field('settings.locale', locale), error, actions);
  element.append(form);
  let latestState: AppState | undefined;
  let previousFocus: HTMLElement | null = null;

  function loadNonSecretFields(state: AppState) {
    provider.value = state.settings.providerKind;
    baseUrl.value = state.settings.baseUrl;
    model.value = state.settings.modelId;
    locale.value = state.locale;
  }
  function close() {
    password.value = '';
    element.hidden = true;
    previousFocus?.focus();
    previousFocus = null;
  }
  form.addEventListener('submit', (event) => {
    event.preventDefault();
    error.hidden = true;
    try {
      const selectedLocale: Locale = locale.value === 'zh-CN' ? 'zh-CN' : 'en';
      send({ type: 'saveSettings', payload: {
        providerKind: provider.value, baseUrl: baseUrl.value.trim(), modelId: model.value.trim(),
        ...(password.value ? { apiKey: password.value } : {}), locale: selectedLocale,
      } });
      password.value = '';
      dispatch({ type: 'localeChanged', payload: { locale: selectedLocale } });
      close();
    } catch {
      error.textContent = t('settings.saveFailed');
      error.hidden = false;
    } finally { password.value = ''; }
  });
  cancel.addEventListener('click', close);
  refresh.addEventListener('click', () => {
    try { send({ type: 'refreshModels', payload: {} }); }
    catch { error.textContent = t('settings.saveFailed'); error.hidden = false; }
  });
  element.addEventListener('click', (event) => { if (event.target === element) close(); });
  element.addEventListener('keydown', (event) => {
    if (event.key === 'Escape') { event.preventDefault(); close(); }
    if (event.key !== 'Tab') return;
    const controls = [...form.querySelectorAll<HTMLElement>('input,select,button')].filter((control) => !control.hasAttribute('disabled'));
    const first = controls[0];
    const last = controls.at(-1);
    if (event.shiftKey && document.activeElement === first) { event.preventDefault(); last?.focus(); }
    else if (!event.shiftKey && document.activeElement === last) { event.preventDefault(); first?.focus(); }
  });

  return {
    element,
    open() {
      if (latestState) loadNonSecretFields(latestState);
      password.value = '';
      error.hidden = true;
      previousFocus = document.activeElement instanceof HTMLElement ? document.activeElement : null;
      element.hidden = false;
      provider.focus();
    },
    close,
    update(state: AppState) {
      if (element.hidden) loadNonSecretFields(state);
      else if (locale.value === latestState?.locale) locale.value = state.locale;
      latestState = state;
      heading.textContent = t('settings.title');
      for (const [caption, key] of labels) caption.textContent = t(key);
      for (const [index, [, key]] of providers.entries()) provider.options[index]!.textContent = t(key);
      locale.options[0]!.textContent = t('settings.english');
      locale.options[1]!.textContent = t('settings.chinese');
      keyHelp.textContent = t('settings.apiKeyHelp');
      keyStatus.textContent = t(state.settings.hasApiKey ? 'settings.keySaved' : 'settings.keyMissing');
      refresh.textContent = t('settings.refreshModels');
      save.textContent = t('settings.save');
      cancel.textContent = t('settings.cancel');
      if (!error.hidden) error.textContent = t('settings.saveFailed');
      modelOptions.replaceChildren(...state.models.map((item) => new Option(item.displayName, item.id)));
    },
    dispose() { password.value = ''; element.remove(); },
  };
}
