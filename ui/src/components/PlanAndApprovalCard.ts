import type { Approval, SendRequest } from '../bridge/protocol';
import { t } from '../i18n';
import type { AppState, StoreAction } from '../state/store';

export function createPlanAndApprovalCard(send: SendRequest, dispatch: (action: StoreAction) => void) {
  const element = document.createElement('section');
  element.className = 'plan-panel';
  const heading = document.createElement('h2');
  const yoloLabel = document.createElement('label');
  yoloLabel.className = 'yolo-control';
  const yolo = document.createElement('input');
  yolo.type = 'checkbox';
  yolo.name = 'execution-mode';
  const yoloText = document.createElement('span');
  const yoloHint = document.createElement('p');
  yoloHint.className = 'help-text';
  yoloLabel.append(yolo, yoloText);
  const steps = document.createElement('ol');
  steps.className = 'plan-steps';
  const empty = document.createElement('p');
  empty.className = 'empty-hint';
  const approvals = document.createElement('div');
  approvals.className = 'approval-list';
  element.append(heading, yoloLabel, yoloHint, empty, steps, approvals);
  let current: AppState | undefined;
  const views = new Map<string, ReturnType<typeof approvalView>>();

  yolo.addEventListener('change', () => {
    send({ type: 'setExecutionMode', payload: { yolo: yolo.checked } });
    dispatch({ type: 'executionModeChanged', payload: { yolo: yolo.checked } });
  });

  function resolve(approvalId: string, approved: boolean, mode?: 'preview' | 'apply') {
    if (!current?.approvals.some(item => item.approvalId === approvalId)) return;
    send({ type: 'resolveApproval', payload: { approvalId, approved, ...(mode ? { mode } : {}) } });
    if (mode !== 'preview') dispatch({ type: 'approvalResolved', payload: { approvalId } });
  }

  function approvalView(approvalId: string) {
    const card = document.createElement('article');
    card.className = 'approval-card';
    const title = document.createElement('h3');
    const badge = document.createElement('strong');
    badge.className = 'approval-guard';
    const description = document.createElement('p');
    const actions = document.createElement('div');
    actions.className = 'approval-actions';
    const preview = document.createElement('button');
    const apply = document.createElement('button');
    const reject = document.createElement('button');
    for (const button of [preview, apply, reject]) button.type = 'button';
    apply.className = 'primary-button';
    reject.className = 'danger-button';
    preview.addEventListener('click', () => resolve(approvalId, true, 'preview'));
    apply.addEventListener('click', () => resolve(approvalId, true, 'apply'));
    reject.addEventListener('click', () => resolve(approvalId, false));
    actions.append(preview, apply, reject);
    card.append(title, badge, description, actions);
    return {
      element: card,
      update(approval: Approval) {
        card.dataset.approvalId = approval.approvalId;
        card.dataset.kind = approval.kind;
        card.setAttribute('aria-label', t('approval.title'));
        title.textContent = approval.title;
        badge.textContent = t('approval.nonBypassable');
        badge.hidden = !approval.nonBypassable;
        description.textContent = approval.description;
        preview.textContent = t('approval.preview');
        apply.textContent = t('approval.apply');
        reject.textContent = t('approval.reject');
      },
    };
  }

  return {
    element,
    update(state: AppState) {
      current = state;
      const developer = state.settings.showDeveloperDetails === true;
      element.hidden = !developer && state.approvals.length === 0;
      heading.hidden = yoloLabel.hidden = yoloHint.hidden = !developer;
      heading.textContent = t('plan.title');
      yolo.checked = state.yolo;
      yoloText.textContent = t('plan.yolo');
      yoloHint.textContent = t('plan.yoloHint');
      empty.textContent = t('plan.empty');
      empty.hidden = !developer || state.plan.length > 0;
      steps.hidden = !developer || state.plan.length === 0;
      steps.replaceChildren(...state.plan.map(step => {
        const item = document.createElement('li');
        item.className = 'plan-step';
        item.dataset.status = step.status;
        const title = document.createElement('span');
        title.textContent = step.title;
        const status = document.createElement('span');
        status.className = 'status-badge';
        status.textContent = t(`status.${step.status}`);
        item.append(title, status);
        return item;
      }));
      const ids = new Set(state.approvals.map(approval => approval.approvalId));
      for (const [id, view] of views) {
        if (!ids.has(id)) { view.element.remove(); views.delete(id); }
      }
      for (const [index, approval] of state.approvals.entries()) {
        const view = views.get(approval.approvalId) ?? approvalView(approval.approvalId);
        view.update(approval);
        views.set(approval.approvalId, view);
        if (approvals.children[index] !== view.element) {
          approvals.insertBefore(view.element, approvals.children[index] ?? null);
        }
      }
    },
  };
}
