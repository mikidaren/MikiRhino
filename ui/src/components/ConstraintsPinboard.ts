import type { DesignConstraint, SendRequest } from '../bridge/protocol';
import type { AppState } from '../state/store';
import { t } from '../i18n';

const kinds = ['height', 'gfa', 'setback', 'wwr', 'custom'] as const;

export function createConstraintsPinboard(send: SendRequest) {
  const element = document.createElement('details');
  element.className = 'constraints-pinboard';
  const summary = document.createElement('summary');
  const list = document.createElement('div');
  list.className = 'constraint-list';
  const form = document.createElement('form');
  const kind = document.createElement('select');
  kind.name = 'constraintKind';
  const label = document.createElement('input');
  const rule = document.createElement('input');
  label.name = 'constraintLabel'; rule.name = 'constraintRule';
  label.maxLength = rule.maxLength = 256; rule.required = true;
  for (const id of kinds) kind.add(new Option('', id));
  const add = document.createElement('button');
  add.type = 'submit';
  const status = document.createElement('span');
  status.setAttribute('role', 'status');
  const recovery = document.createElement('p');
  recovery.setAttribute('role', 'alert');
  const replace = document.createElement('button'); replace.type = 'button';
  replace.onclick = () => submit([], true);
  form.append(kind, label, rule, add);
  element.append(summary, recovery, replace, list, form, status);
  let state: AppState;
  let pending: DesignConstraint[] | null = null;
  let optimistic: DesignConstraint[] | null = null;
  let expected: { id: string; enabled: boolean }[] = [];
  let timer: ReturnType<typeof setTimeout> | undefined;
  function reset() {
    clearTimeout(timer); pending = optimistic = null; expected = []; status.textContent = '';
  }
  function kindChanged() {
    label.hidden = kind.value !== 'custom'; label.required = !label.hidden;
  }
  kind.addEventListener('change', kindChanged);
  function submit(next: DesignConstraint[], replaceUnreadable = false) {
    if (replaceUnreadable !== state.constraintsUnavailable || pending || state.busy || !state.documentId || state.documentId === '0') return;
    pending = state.constraints;
    // Only previously sanitized rows are safe to render before an acknowledgement.
    optimistic = next.length <= pending.length ? next : null;
    expected = next.map(({ id, enabled }) => ({ id, enabled }));
    status.textContent = t('constraints.saving');
    render();
    try {
      // The host redacts new text before authoritative rows enter application state.
      timer = setTimeout(() => { reset(); status.textContent = t('constraints.failed'); render(); }, 10000);
      if (send({ type: 'updateConstraints', payload: { documentId: state.documentId, constraints: next, ...(replaceUnreadable ? { replaceUnreadable: true } : {}) } }) === false) throw new Error();
    } catch { reset(); status.textContent = t('constraints.failed'); render(); }
  }
  form.addEventListener('submit', event => {
    event.preventDefault();
    const name = label.hidden ? kind.selectedOptions[0].textContent! : label.value.trim();
    const text = rule.value.trim();
    if (!text || !name || state.constraints.length >= 16) return;
    submit([...state.constraints, { id: 'c-' + crypto.getRandomValues(new Uint32Array(4)).join('-'), label: name, ruleText: text, enabled: true, status: 'Unknown' }]);
  });
  function render() {
    const locked = state.busy || !!pending || !state.documentId || state.documentId === '0';
    recovery.hidden = replace.hidden = !state.constraintsUnavailable;
    replace.disabled = locked; form.hidden = state.constraintsUnavailable;
    recovery.textContent = state.constraintsUnavailable ? t('constraints.unavailable') : '';
    replace.textContent = t('constraints.replace');
    const visible = optimistic ?? state.constraints;
    summary.textContent = t('constraints.title') + ' (' + visible.filter(row => row.enabled).length + ')';
    list.replaceChildren(...visible.map(row => {
      const pill = document.createElement('span'); pill.className = 'constraint-pill';
      const toggle = document.createElement('button'); toggle.type = 'button'; toggle.disabled = locked;
      toggle.setAttribute('aria-pressed', String(row.enabled)); toggle.title = row.ruleText;
      toggle.textContent = row.label + ' · ' + row.ruleText;
      toggle.onclick = () => submit(state.constraints.map(item => item.id === row.id ? { ...item, enabled: !item.enabled } : item));
      const dot = document.createElement('span'); dot.className = 'constraint-dot'; dot.dataset.status = row.status;
      dot.title = t(`constraints.${row.status}`); dot.setAttribute('aria-label', dot.title); dot.setAttribute('role', 'img');
      const remove = document.createElement('button'); remove.type = 'button'; remove.textContent = '×';
      remove.setAttribute('aria-label', t('constraints.remove') + ' ' + row.label); remove.disabled = locked;
      remove.onclick = () => submit(state.constraints.filter(item => item.id !== row.id));
      pill.append(dot, toggle, remove); return pill;
    }));
    for (const [index, id] of kinds.entries()) kind.options[index].textContent = t(`constraints.${id}`);
    kind.setAttribute('aria-label', t('constraints.kind'));
    label.placeholder = t('constraints.label'); rule.placeholder = t('constraints.rule');
    label.setAttribute('aria-label', label.placeholder); rule.setAttribute('aria-label', rule.placeholder);
    add.textContent = t('constraints.add'); kindChanged();
    add.disabled = kind.disabled = label.disabled = rule.disabled = locked || state.constraints.length >= 16;
  }
  return { element, update(next: AppState) {
    if (state?.documentId !== next.documentId) { reset(); label.value = rule.value = ''; }
    else if (pending && next.constraints !== pending) {
      const saved = !next.constraintsUnavailable && next.constraints.length === expected.length &&
        expected.every((row, i) => row.id === next.constraints[i].id && row.enabled === next.constraints[i].enabled);
      if (saved && next.constraints.length > pending.length) label.value = rule.value = '';
      reset(); if (!saved) status.textContent = t('constraints.failed');
    }
    if (next.constraintsUnavailable && (!state?.constraintsUnavailable || state.documentId !== next.documentId)) element.open = true;
    state = next; render();
  }, dispose() { reset(); label.value = rule.value = ''; element.remove(); } };
}
