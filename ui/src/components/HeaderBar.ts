import type { SendRequest } from '../bridge/protocol';
import { providerPresets } from '../bridge/providerPresets';
import { t } from '../i18n';
import type { AppState, StoreAction } from '../state/store';
import { setIcon } from './icon';

export function createHeaderBar(send: SendRequest, dispatch: (action: StoreAction) => void, openSettings: () => void) {
  const element = document.createElement('header'); element.className = 'header-bar';
  const brand = document.createElement('div'); brand.className = 'header-brand';
  const title = document.createElement('h1'); title.textContent = 'MikiRhino';
  const tabs = document.createElement('div'); tabs.className = 'workspace-tabs'; tabs.setAttribute('role', 'tablist');
  const chatTab = document.createElement('button'); const workbenchTab = document.createElement('button');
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
  const actions = document.createElement('div'); actions.className = 'header-actions';
  const model = document.createElement('button'); model.type = 'button'; model.className = 'model-capsule'; model.dataset.action = 'choose-model';
  model.addEventListener('click', openSettings);
  const newChat = document.createElement('button'); newChat.type = 'button'; newChat.className = 'icon-button'; newChat.dataset.action = 'new-chat'; setIcon(newChat, 'plus');
  const settings = document.createElement('button'); settings.type = 'button'; settings.className = 'icon-button'; settings.dataset.action = 'open-settings'; setIcon(settings, 'settings');
  settings.addEventListener('click', openSettings);
  const undo = document.createElement('button'); undo.type = 'button'; undo.className = 'icon-button'; undo.dataset.action = 'undo-last-turn'; setIcon(undo, 'undo');
  let current: AppState | undefined;
  newChat.addEventListener('click', () => {
    if (!current || current.busy) return;
    if (send({ type: 'newChat', payload: {} }) !== false) dispatch({ type: 'chatCleared', payload: {} });
  });
  undo.addEventListener('click', () => {
    if (!current || current.busy || !current.canUndoLastTurn) return;
    if (send({ type: 'undoLastTurn', payload: {} }) !== false) dispatch({ type: 'undoRequested', payload: {} });
  });
  brand.append(title, tabs); actions.append(model, undo, newChat, settings); element.append(brand, actions);
  return {
    element,
    update(state: AppState) {
      current = state;
      tabs.setAttribute('aria-label', t('workbench.tabs'));
      chatTab.textContent = t('workbench.chatTab'); workbenchTab.textContent = 'GH';
      workbenchTab.setAttribute('aria-label', t('workbench.tab'));
      for (const [button, tab] of [[chatTab, 'chat'], [workbenchTab, 'workbench']] as const) {
        button.setAttribute('aria-selected', String(state.activeTab === tab)); button.tabIndex = state.activeTab === tab ? 0 : -1;
      }
      const preset = providerPresets.find(item => item.providerKind === state.settings.providerKind && item.defaultBaseUrl === state.settings.baseUrl);
      const name = state.settings.providerKind === 'Anthropic' ? 'Claude' : state.settings.providerKind === 'Gemini' ? 'Gemini' : 'OpenAI';
      const provider = state.settings.providerKind === 'MagpieGateway' ? 'Magpie' : preset ? state.locale === 'zh-CN' ? preset.labelZh : preset.label : name;
      const configured = state.settings.hasApiKey || state.settings.oauthStatus?.signedIn || state.settings.magpieFollowing || preset?.requiresApiKey === false ||
        state.models.some(item => item.providerKind === state.settings.providerKind && item.id === state.settings.modelId);
      model.textContent = configured && state.settings.modelId ? `${provider} · ${state.settings.modelId}` : t('header.connectModel');
      model.title = model.textContent; model.setAttribute('aria-label', model.textContent);
      for (const [button, label] of [[newChat, t('header.newChat')], [settings, t('header.settings')], [undo, t('header.undoLastTurn')]] as const) {
        button.title = label; button.setAttribute('aria-label', label);
      }
      undo.hidden = !state.canUndoLastTurn; undo.disabled = state.busy; newChat.disabled = state.busy;
    },
  };
}
