import type { Locale, SendRequest } from '../bridge/protocol';
import { setLocale, t } from '../i18n';
import type { AppState, StoreAction } from '../state/store';

const providers = ['OpenAiCompatible', 'Anthropic', 'Gemini', 'MagpieGateway'] as const;

export function createHeaderBar(
  send: SendRequest,
  dispatch: (action: StoreAction) => void,
  openSettings: () => void,
) {
  const element = document.createElement('header');
  element.className = 'header-bar';
  const brand = document.createElement('div');
  brand.className = 'header-brand';
  const title = document.createElement('h1');
  const subtitle = document.createElement('p');
  const actions = document.createElement('div');
  actions.className = 'header-actions';
  const localeButton = document.createElement('button');
  const themeButton = document.createElement('button');
  themeButton.className = 'quiet-button theme-switch'; themeButton.dataset.action = 'cycle-theme';
  const settingsButton = document.createElement('button');
  const newChatButton = document.createElement('button');
  const skillsButton = document.createElement('button'); skillsButton.dataset.action = 'open-skills';
  const undoButton = document.createElement('button'); undoButton.dataset.action = 'undo-last-turn';
  for (const button of [themeButton, localeButton, settingsButton, newChatButton, skillsButton, undoButton]) button.type = 'button';
  localeButton.className = 'quiet-button locale-button';
  settingsButton.className = 'quiet-button';
  newChatButton.className = 'quiet-button';
  const selectors = document.createElement('div');
  selectors.className = 'header-selectors';
  const providerLabel = document.createElement('label');
  const providerCaption = document.createElement('span');
  const provider = document.createElement('select');
  provider.name = 'header-provider';
  const modelLabel = document.createElement('label');
  const modelCaption = document.createElement('span');
  const model = document.createElement('select');
  model.name = 'header-model';
  const context = document.createElement('p');
  context.className = 'document-context';
  const tabs = document.createElement('div'); tabs.className = 'workspace-tabs'; tabs.setAttribute('role', 'tablist');
  const chatTab = document.createElement('button'); const workbenchTab = document.createElement('button');
  const workbenchLabel = document.createElement('span'); const healthBadge = document.createElement('span');
  healthBadge.className = 'gh-health-badge'; healthBadge.hidden = true; workbenchTab.append(workbenchLabel, healthBadge);
  for (const [button, tab] of [[chatTab, 'chat'], [workbenchTab, 'workbench']] as const) {
    button.type = 'button'; button.id = `tab-${tab}`; button.dataset.tab = tab;
    button.setAttribute('role', 'tab'); button.setAttribute('aria-controls', `panel-${tab}`);
    button.addEventListener('click', () => dispatch({ type: 'activeTabChanged', payload: { tab } }));
    button.addEventListener('keydown', event => {
      if (!['ArrowLeft', 'ArrowRight', 'Home', 'End'].includes(event.key)) return;
      event.preventDefault();
      const target = event.key === 'Home' ? chatTab : event.key === 'End' ? workbenchTab : button === chatTab ? workbenchTab : chatTab;
      target.click(); target.focus();
    });
    tabs.append(button);
  }
  brand.append(title, subtitle);
  actions.append(themeButton, skillsButton, undoButton, localeButton, settingsButton, newChatButton);
  providerLabel.append(providerCaption, provider);
  modelLabel.append(modelCaption, model);
  selectors.append(providerLabel, modelLabel);
  element.append(brand, actions, selectors, context, tabs);
  let current: AppState | undefined;

  function save(providerKind: string, modelId: string, locale: Locale) {
    if (!current) return;
    send({ type: 'saveSettings', payload: {
      providerKind, baseUrl: current.settings.baseUrl, modelId, locale,
    } });
  }

  settingsButton.addEventListener('click', openSettings);
  const themes = ['system', 'light', 'dark'] as const;
  themeButton.addEventListener('click', () => {
    if (!current) return;
    const previous = current.theme;
    const theme = themes[(themes.indexOf(previous) + 1) % themes.length]!;
    dispatch({ type: 'themeChanged', payload: { theme } });
    try {
      if (send({ type: 'setThemePreference', payload: { theme } }) === false)
        dispatch({ type: 'themeChanged', payload: { theme: previous } });
    } catch { dispatch({ type: 'themeChanged', payload: { theme: previous } }); }
  });
  skillsButton.addEventListener('click', () => dispatch({ type: 'skillsDrawerChanged', payload: { open: !current?.skillsDrawerOpen } }));
  undoButton.addEventListener('click', () => {
    if (!current || current.busy || !current.canUndoLastTurn) return;
    send({ type: 'undoLastTurn', payload: {} });
    dispatch({ type: 'undoRequested', payload: {} });
  });
  localeButton.addEventListener('click', () => {
    if (!current) return;
    const locale = current.locale === 'en' ? 'zh-CN' : 'en';
    setLocale(locale);
    dispatch({ type: 'localeChanged', payload: { locale } });
    save(current.settings.providerKind, current.settings.modelId, locale);
  });
  newChatButton.addEventListener('click', () => {
    if (!current || current.busy) return;
    send({ type: 'newChat', payload: {} });
    dispatch({ type: 'chatCleared', payload: {} });
  });
  provider.addEventListener('change', () => {
    if (!current || current.busy) return;
    const providerKind = provider.value;
    const modelId = current.models.find(item => item.providerKind === providerKind)?.id ?? '';
    save(providerKind, modelId, current.locale);
  });
  model.addEventListener('change', () => {
    if (current && !current.busy) save(current.settings.providerKind, model.value, current.locale);
  });

  return {
    element,
    update(state: AppState) {
      current = state;
      themeButton.textContent = t(`theme.${state.theme}`);
      themeButton.dataset.theme = state.theme;
      themeButton.title = t('theme.switch', { current: t(`theme.${state.theme}`), next: t(`theme.${themes[(themes.indexOf(state.theme) + 1) % themes.length]!}`) });
      themeButton.setAttribute('aria-label', themeButton.title);
      tabs.setAttribute('aria-label', t('workbench.tabs'));
      chatTab.textContent = t('workbench.chatTab'); workbenchLabel.textContent = t('workbench.tab');
      for (const [button, tab] of [[chatTab, 'chat'], [workbenchTab, 'workbench']] as const) {
        button.setAttribute('aria-selected', String(state.activeTab === tab)); button.tabIndex = state.activeTab === tab ? 0 : -1;
      }
      const metrics = state.ghWorkbench?.metrics;
      const count = (metrics?.errorCount ?? 0) + (metrics?.warningCount ?? 0);
      healthBadge.textContent = String(count); healthBadge.hidden = count === 0;
      healthBadge.dataset.health = metrics?.errorCount ? 'error' : 'warning';
      healthBadge.setAttribute('aria-label', t('workbench.issueCount', { count }));
      title.textContent = t('header.title');
      subtitle.textContent = t('header.subtitle');
      localeButton.textContent = t(state.locale === 'en' ? 'header.switchToChinese' : 'header.switchToEnglish');
      localeButton.setAttribute('aria-label', t('header.switchLanguage'));
      localeButton.lang = state.locale === 'en' ? 'zh-CN' : 'en';
      settingsButton.textContent = t('header.settings');
      skillsButton.textContent = t('skills.title'); skillsButton.setAttribute('aria-expanded', String(state.skillsDrawerOpen));
      undoButton.textContent = t('header.undoLastTurn'); undoButton.title = t('header.undoHint');
      undoButton.hidden = !state.canUndoLastTurn; undoButton.disabled = state.busy;
      newChatButton.textContent = t('header.newChat');
      newChatButton.disabled = state.busy;
      providerCaption.textContent = t('header.provider');
      modelCaption.textContent = t('header.model');
      provider.replaceChildren(...providers.map(kind => new Option(t(`provider.${kind}`), kind)));
      if (!providers.some(kind => kind === state.settings.providerKind)) {
        provider.add(new Option(state.settings.providerKind, state.settings.providerKind));
      }
      provider.value = state.settings.providerKind;
      provider.disabled = state.busy;
      const available = state.models.filter(item => item.providerKind === state.settings.providerKind);
      model.replaceChildren(new Option(t('header.chooseModel'), ''),
        ...available.map(item => new Option(item.displayName, item.id)));
      if (state.settings.modelId && !available.some(item => item.id === state.settings.modelId)) {
        model.add(new Option(state.settings.modelId, state.settings.modelId));
      }
      model.value = state.settings.modelId;
      model.disabled = state.busy;
      context.textContent = t('header.document', {
        name: state.documentName || t('header.noDocument'), units: state.units,
      });
    },
  };
}
