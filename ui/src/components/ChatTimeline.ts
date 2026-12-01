import type { ChatMessage, ToolActivity } from '../bridge/protocol';
import { t } from '../i18n';
import type { TranslationKey } from '../i18n';
import type { AppState } from '../state/store';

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

/** A small Markdown subset rendered entirely with DOM text nodes. */
function inlineMarkdown(parent: HTMLElement, text: string) {
  const tokens = /\*\*([^*\n]+)\*\*|`([^`\n]+)`|\[([^\]\n]+)\]\((https:\/\/[^\s)]+)\)/g;
  let offset = 0;
  for (const match of text.matchAll(tokens)) {
    const index = match.index;
    parent.append(document.createTextNode(text.slice(offset, index)));
    if (match[1] !== undefined) {
      const strong = document.createElement('strong');
      strong.textContent = match[1];
      parent.append(strong);
    } else if (match[2] !== undefined) {
      const code = document.createElement('code');
      code.textContent = match[2];
      parent.append(code);
    } else {
      const link = document.createElement('a');
      link.textContent = match[3] ?? '';
      link.href = match[4] ?? '';
      link.target = '_blank';
      link.rel = 'noopener noreferrer';
      parent.append(link);
    }
    offset = index + match[0].length;
  }
  parent.append(document.createTextNode(text.slice(offset)));
}

export function renderMarkdown(text: string): DocumentFragment {
  const fragment = document.createDocumentFragment();
  let code: HTMLPreElement | undefined;
  let list: HTMLUListElement | undefined;
  for (const line of text.replaceAll('\r\n', '\n').split('\n')) {
    if (/^\s*```/.test(line)) {
      if (code) code = undefined;
      else {
        code = document.createElement('pre');
        code.append(document.createElement('code'));
        fragment.append(code);
      }
      list = undefined;
      continue;
    }
    if (code) {
      code.firstElementChild?.append(document.createTextNode(`${line}\n`));
      continue;
    }
    const bullet = /^\s*[-*]\s+(.+)$/.exec(line);
    if (bullet) {
      if (!list) {
        list = document.createElement('ul');
        fragment.append(list);
      }
      const item = document.createElement('li');
      inlineMarkdown(item, bullet[1] ?? '');
      list.append(item);
      continue;
    }
    list = undefined;
    if (!line.trim()) continue;
    const heading = /^(#{1,6})\s+(.+)$/.exec(line);
    const paragraph = document.createElement(heading ? 'h3' : 'p');
    inlineMarkdown(paragraph, heading ? heading[2] ?? '' : line);
    fragment.append(paragraph);
  }
  return fragment;
}

function messageView() {
  const element = document.createElement('article');
  const role = document.createElement('div');
  role.className = 'message-role';
  const body = document.createElement('div');
  body.className = 'message-body';
  element.append(role, body);
  let previous: string | undefined;
  return {
    element,
    update(message: ChatMessage) {
      element.className = `chat-message message-${message.role}${message.isError ? ' error-banner' : ''}`;
      element.dataset.messageId = message.id;
      if (message.isError) element.setAttribute('role', 'alert');
      else element.removeAttribute('role');
      role.textContent = t(message.isError ? 'chat.error' : `chat.${message.role}`);
      if (previous !== message.text) {
        body.replaceChildren(renderMarkdown(message.text));
        previous = message.text;
      }
    },
  };
}

function toolView() {
  const element = document.createElement('details');
  element.className = 'tool-card';
  const summary = document.createElement('summary');
  const name = document.createElement('span');
  const status = document.createElement('span');
  status.className = 'status-badge';
  const content = document.createElement('pre');
  summary.append(name, status);
  element.append(summary, content);
  return {
    element,
    update(tool: ToolActivity) {
      element.dataset.toolCallId = tool.toolCallId;
      element.dataset.status = tool.status;
      name.textContent = tool.name;
      status.textContent = t(`status.${tool.status}`);
      content.textContent = tool.summary;
      if (tool.status === 'error') content.setAttribute('role', 'alert');
      else content.removeAttribute('role');
    },
  };
}

export function createChatTimeline() {
  const element = document.createElement('section');
  element.className = 'chat-timeline';
  const heading = document.createElement('h2');
  const messages = document.createElement('div');
  messages.className = 'chat-messages';
  messages.setAttribute('role', 'log');
  messages.setAttribute('aria-live', 'polite');
  messages.setAttribute('aria-relevant', 'additions text');
  const empty = document.createElement('div');
  empty.className = 'chat-empty';
  const emptyTitle = document.createElement('h3');
  const emptyHint = document.createElement('p');
  empty.append(emptyTitle, emptyHint);
  const tools = document.createElement('section');
  tools.className = 'tool-list';
  const toolHeading = document.createElement('h3');
  tools.append(toolHeading);
  const runStatus = document.createElement('p');
  runStatus.className = 'run-status';
  runStatus.setAttribute('role', 'status');
  element.append(heading, empty, messages, tools, runStatus);
  const messageViews = new Map<string, ReturnType<typeof messageView>>();
  const toolViews = new Map<string, ReturnType<typeof toolView>>();
  return {
    element,
    update(state: AppState) {
      heading.textContent = t('chat.title');
      messages.setAttribute('aria-label', t('chat.title'));
      emptyTitle.textContent = t('chat.emptyTitle');
      emptyHint.textContent = t('chat.emptyHint');
      empty.hidden = state.messages.length > 0;
      const messageIds = new Set(state.messages.map(message => message.id));
      for (const [id, view] of messageViews) {
        if (!messageIds.has(id)) { view.element.remove(); messageViews.delete(id); }
      }
      for (const [index, message] of state.messages.entries()) {
        const view = messageViews.get(message.id) ?? messageView();
        view.update(message);
        messageViews.set(message.id, view);
        if (messages.children[index] !== view.element) {
          messages.insertBefore(view.element, messages.children[index] ?? null);
        }
      }
      toolHeading.textContent = t('chat.tools');
      tools.hidden = state.tools.length === 0;
      const toolIds = new Set(state.tools.map(tool => tool.toolCallId));
      for (const [id, view] of toolViews) {
        if (!toolIds.has(id)) { view.element.remove(); toolViews.delete(id); }
      }
      for (const [index, tool] of state.tools.entries()) {
        const view = toolViews.get(tool.toolCallId) ?? toolView();
        view.update(tool);
        toolViews.set(tool.toolCallId, view);
        if (tools.children[index + 1] !== view.element) {
          tools.insertBefore(view.element, tools.children[index + 1] ?? null);
        }
      }
      runStatus.textContent = state.busy ? t('chat.working')
        : state.outcome ? t('chat.outcome', {
          outcome: t(outcomeKeys.get(state.outcome) ?? 'outcome.finished'),
        }) : '';
      runStatus.hidden = !runStatus.textContent;
    },
  };
}
