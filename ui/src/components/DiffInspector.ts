import type { SendRequest } from '../bridge/protocol';
import { t } from '../i18n';
import type { AppState } from '../state/store';

export function createDiffInspector(send: SendRequest) {
  const element = document.createElement('section');
  element.className = 'diff-panel';
  const heading = document.createElement('h2');
  const previewLabel = document.createElement('label');
  previewLabel.className = 'preview-control';
  const preview = document.createElement('input');
  preview.type = 'checkbox';
  preview.name = 'preview-diff';
  const previewText = document.createElement('span');
  previewLabel.append(preview, previewText);
  const empty = document.createElement('p');
  empty.className = 'empty-hint';
  const groups = document.createElement('div');
  groups.className = 'diff-groups';
  element.append(heading, previewLabel, empty, groups);
  preview.addEventListener('change', () => send({ type: 'previewDiff', payload: { enabled: preview.checked } }));
  return {
    element,
    update(state: AppState) {
      heading.textContent = t('diff.title');
      previewText.textContent = t('diff.preview');
      empty.textContent = t('diff.empty');
      const count = state.diff.created.length + state.diff.modified.length + state.diff.deleted.length;
      empty.hidden = count > 0;
      preview.disabled = count === 0;
      if (!count) preview.checked = false;
      groups.replaceChildren(...(['created', 'modified', 'deleted'] as const).map(kind => {
        const group = document.createElement('section');
        group.className = `diff-group diff-${kind}`;
        group.hidden = state.diff[kind].length === 0;
        const title = document.createElement('h3');
        title.textContent = `${t(`diff.${kind}`)} (${state.diff[kind].length})`;
        const list = document.createElement('ul');
        list.className = 'diff-list';
        for (const item of state.diff[kind]) {
          const row = document.createElement('li');
          const button = document.createElement('button');
          button.type = 'button';
          button.className = 'diff-object';
          const label = document.createElement('span');
          label.textContent = item.label || item.objectId;
          const id = document.createElement('code');
          id.textContent = item.objectId;
          button.setAttribute('aria-label', t('diff.focus', { label: item.label || item.objectId }));
          button.append(label, id);
          button.addEventListener('click', () => send({ type: 'focusObject', payload: { objectId: item.objectId } }));
          row.append(button);
          list.append(row);
        }
        group.append(title, list);
        return group;
      }));
    },
  };
}
