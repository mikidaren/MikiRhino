import type { ChatMessage, SendRequest, ToolActivity } from '../bridge/protocol';
import { t } from '../i18n';
import type { TranslationKey } from '../i18n';
import { renderMarkdown } from '../rendering/safeMarkdown';
import { isViewportImage } from '../bridge/viewportImage';
export { renderMarkdown } from '../rendering/safeMarkdown';
import type { AppState } from '../state/store';
import { createInlineSliderCard } from './InlineSliderCard';
import { createOptionExplorerCard } from './OptionExplorerCard';
import { createMikiMark } from './icon';

const outcomeKeys = new Map<string, TranslationKey>([
  ['idle', 'outcome.idle'],
  ['completed', 'outcome.completed'],
  ['awaitingApproval', 'outcome.awaitingApproval'],
  ['cancelled', 'outcome.cancelled'],
  ['declined', 'outcome.declined'],
  ['failed', 'outcome.failed'],
  ['error', 'outcome.error'],
  ['limitReached', 'outcome.limitReached'],
]);

function thumbnail(openImage: (image: string) => void) {
  const button = document.createElement('button'); button.type = 'button'; button.className = 'viewport-thumbnail'; button.hidden = true;
  const image = document.createElement('img'); image.loading = 'lazy'; button.append(image);
  let source: string | undefined;
  button.addEventListener('click', () => { if (source) openImage(source); });
  return { element: button, update(value?: string) {
    button.setAttribute('aria-label', t('lightbox.open')); image.alt = t('lightbox.image');
    const next = isViewportImage(value) ? value : undefined;
    if (next !== source) { source = next; if (source) image.src = source; else image.removeAttribute('src'); }
    button.hidden = !source;
  } };
}

function messageView(openImage: (image: string) => void, send: SendRequest) {
  const element = document.createElement('article');
  const body = document.createElement('div');
  body.className = 'message-body';
  const capture = thumbnail(openImage);
  element.append(body, capture.element);
  let previous: string | undefined; let locale = '';
  let card: ReturnType<typeof createInlineSliderCard> | null = null; let cardKey = '';
  let options: ReturnType<typeof createOptionExplorerCard> | null = null; let optionKey = ''; let optionLocale = '';
  return {
    element,
    update(message: ChatMessage, state: AppState) {
      element.className = `chat-message message-${message.role}${message.isError ? ' error-banner' : ''}`;
      element.dataset.messageId = message.id;
      element.hidden = !message.text.trim() && !message.viewportImage && !message.parameterControls && !message.designOptions;
      if (message.isError) element.setAttribute('role', 'alert');
      else element.removeAttribute('role');
      element.setAttribute('aria-label', t(message.isError ? 'chat.error' : `chat.${message.role}`));
      capture.update(message.viewportImage);
      if (previous !== message.text || locale !== state.locale) {
        body.replaceChildren(renderMarkdown(message.text));
        previous = message.text; locale = state.locale;
      }
      const designOptions = message.designOptions;
      const nextOptions = designOptions ? JSON.stringify(designOptions) : '';
      if (nextOptions !== optionKey) {
        if (options && designOptions) options.update(designOptions);
        else { options?.dispose(); options = designOptions ? createOptionExplorerCard(designOptions, send, openImage) : null; if (options) element.append(options.element); }
        optionKey = nextOptions;
      }
      if (optionLocale !== state.locale) { options?.updateLabels(); optionLocale = state.locale; }
      options?.setStatus({ disabled: state.busy, stale: designOptions?.documentId !== state.documentId || !state.designOptionSets[designOptions?.setId ?? ''] });
      const controls = message.parameterControls;
      const nextKey = controls ? JSON.stringify(controls) : '';
      if (nextKey !== cardKey) {
        card?.dispose(); card = null; cardKey = nextKey;
        if (controls) {
          card = createInlineSliderCard(controls, {
            labels: () => ({ apply: t('parameters.apply'), invalid: t('parameters.invalid'), stale: t('parameters.stale'),
              disabled: t('parameters.disabled'), error: t('parameters.error') }),
            onApply: payload => { if (send({ type: 'applyParameters', payload }) === false) throw new Error(); },
          });
          element.append(card.element);
        }
      }
      card?.setStatus({ disabled: state.busy || state.activeTab !== 'chat',
        stale: !controls || controls.documentId !== state.documentId || !state.activeParameterCardIds.includes(controls.cardId) });
    },
    dispose() { card?.dispose(); card = null; options?.dispose(); options = null; element.remove(); },
  };
}

function toolView(openImage: (image: string) => void) {
  const element = document.createElement('details');
  element.className = 'tool-card';
  const summary = document.createElement('summary');
  const name = document.createElement('span');
  const status = document.createElement('span');
  status.className = 'status-badge';
  const content = document.createElement('div'); content.className = 'message-body';
  const capture = thumbnail(openImage); let previous = ''; let locale = '';
  summary.append(name, status);
  element.append(summary, content, capture.element);
  return {
    element,
    update(tool: ToolActivity, language: string) {
      element.dataset.toolCallId = tool.toolCallId;
      element.dataset.status = tool.status;
      name.textContent = tool.name;
      status.textContent = t(`status.${tool.status}`);
      if (previous !== tool.summary || locale !== language) { content.replaceChildren(renderMarkdown(tool.summary)); previous = tool.summary; locale = language; }
      capture.update(tool.viewportImage);
      if (tool.status === 'error') content.setAttribute('role', 'alert');
      else content.removeAttribute('role');
    },
  };
}

export function createChatTimeline(openImage: (image: string) => void = () => {}, send: SendRequest = () => false, fillPrompt: (text: string) => void = () => {}) {
  const element = document.createElement('section');
  element.className = 'chat-timeline';
  const heading = document.createElement('h2'); heading.className = 'visually-hidden';
  const messages = document.createElement('div');
  messages.className = 'chat-messages';
  messages.setAttribute('role', 'log');
  messages.setAttribute('aria-live', 'polite');
  messages.setAttribute('aria-relevant', 'additions text');
  const empty = document.createElement('div');
  empty.className = 'chat-empty';
  const emptyTitle = document.createElement('h3');
  const prompts = document.createElement('div'); prompts.className = 'starter-prompts';
  const promptButtons = (['chat.starterCourtyard', 'chat.starterSite', 'chat.starterGh'] as const).map(key => {
    const button = document.createElement('button'); button.type = 'button'; button.className = 'starter-prompt';
    button.addEventListener('click', () => fillPrompt(t(key))); prompts.append(button); return { button, key };
  });
  empty.append(createMikiMark(48), emptyTitle, prompts);
  const tools = document.createElement('details');
  tools.className = 'tool-list';
  const toolHeading = document.createElement('summary');
  tools.append(toolHeading);
  const runStatus = document.createElement('p');
  runStatus.className = 'run-status';
  runStatus.setAttribute('role', 'status');
  const restored = document.createElement('p'); restored.className = 'session-notice'; restored.setAttribute('role', 'status');
  element.append(heading, restored, empty, messages, runStatus);
  const messageViews = new Map<string, ReturnType<typeof messageView>>();
  const toolViews = new Map<string, ReturnType<typeof toolView>>();
  return {
    element,
    update(state: AppState) {
      heading.textContent = t('chat.title');
      restored.textContent = t('session.restored'); restored.hidden = !state.sessionRestored || !state.settings.showDeveloperDetails;
      messages.setAttribute('aria-label', t('chat.title'));
      emptyTitle.textContent = t('chat.emptyTitle');
      for (const { button, key } of promptButtons) { button.textContent = t(key); button.disabled = state.busy; }
      empty.hidden = state.messages.length > 0;
      const messageIds = new Set(state.messages.map(message => message.id));
      for (const [id, view] of messageViews) {
        if (!messageIds.has(id)) { view.dispose(); messageViews.delete(id); }
      }
      // Align only message nodes; moving the tool group on an unrelated
      // update would discard focus inside it (including the lightbox opener).
      let cursor = messages.firstElementChild;
      for (const message of state.messages) {
        if (cursor === tools) cursor = cursor.nextElementSibling;
        const view = messageViews.get(message.id) ?? messageView(openImage, send);
        view.update(message, state);
        messageViews.set(message.id, view);
        if (cursor !== view.element) messages.insertBefore(view.element, cursor);
        cursor = view.element.nextElementSibling;
      }
      const errors = state.tools.filter(tool => tool.status === 'error').length;
      toolHeading.textContent = t(state.tools.some(tool => tool.status === 'running') ? 'chat.stepsRunning' : errors ? 'chat.stepsNeedAttention' : 'chat.stepsCompleted', { count: errors || state.tools.length });
      tools.dataset.hasErrors = String(errors > 0); tools.dataset.running = String(state.tools.some(tool => tool.status === 'running'));
      tools.hidden = state.tools.length === 0;
      const latest = state.messages.at(-1);
      const anchor = (latest?.role === 'assistant' ? messageViews.get(latest.id)?.element : undefined) ?? null;
      if (tools.parentElement !== messages || tools.nextSibling !== anchor) {
        messages.insertBefore(tools, anchor);
      }
      const toolIds = new Set(state.tools.map(tool => tool.toolCallId));
      for (const [id, view] of toolViews) {
        if (!toolIds.has(id)) { view.element.remove(); toolViews.delete(id); }
      }
      for (const [index, tool] of state.tools.entries()) {
        const view = toolViews.get(tool.toolCallId) ?? toolView(openImage);
        view.update(tool, state.locale);
        toolViews.set(tool.toolCallId, view);
        if (tools.children[index + 1] !== view.element) {
          tools.insertBefore(view.element, tools.children[index + 1] ?? null);
        }
      }
      runStatus.textContent = state.busy ? t('chat.working')
        : state.outcome ? t('chat.outcome', {
          outcome: t(outcomeKeys.get(state.outcome) ?? 'outcome.finished'),
        }) : '';
      runStatus.hidden = !state.busy && !state.settings.showDeveloperDetails || !runStatus.textContent;
    },
    dispose() {
      for (const view of messageViews.values()) view.dispose();
      messageViews.clear(); toolViews.clear(); element.remove();
    },
  };
}
