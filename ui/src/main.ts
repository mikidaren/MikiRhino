import './styles/theme.css';
import { installErrorFallback } from './errorFallback';
import { createThemeEngine } from './styles/themeEngine';
import { createHostBridge } from './bridge/hostBridge';
import type { SendRequest } from './bridge/protocol';
import { createStore } from './state/store';
import type { BoundMarkupCapture } from './state/store';
import { setLocale, t } from './i18n';
import { createHeaderBar } from './components/HeaderBar';
import { createChatTimeline } from './components/ChatTimeline';
import { createPlanAndApprovalCard } from './components/PlanAndApprovalCard';
import { createDiffInspector } from './components/DiffInspector';
import { createMeterFooter } from './components/MeterFooter';
import { createComposer } from './components/Composer';
import { createLightboxModal } from './components/LightboxModal';
import { createSkillsDrawer } from './components/SkillsDrawer';
import { createConstraintsPinboard } from './components/ConstraintsPinboard';
import { createSettingsModal } from './components/SettingsModal';
import { createViewportMarkupModal } from './components/ViewportMarkupModal';
import { createGhWorkbenchView } from './components/GhWorkbenchView';

export function mountApp(root: HTMLElement): () => void {
  const restoreErrorHandlers = installErrorFallback(root);
  const store = createStore();
  const theme = createThemeEngine();
  const bridge = createHostBridge((event) => store.dispatch(event));
  let errorSequence = 0;
  const send: SendRequest = (request) => {
    try { bridge.send(request); return true; }
    catch {
      store.dispatch({ type: 'messageCommitted', payload: { message: {
        id: `bridge-error-${++errorSequence}`, role: 'system', text: t('bridge.sendFailed'), isError: true,
      } } });
      return false;
    }
  };
  const settings = createSettingsModal(send, store.dispatch);
  const header = createHeaderBar(send, store.dispatch, () => settings.open());
  const timeline = createChatTimeline(image => store.dispatch({ type: 'lightboxChanged', payload: { image } }), send, text => composer.fillPrompt(text));
  const lightbox = createLightboxModal(store.dispatch);
  const plan = createPlanAndApprovalCard(send, store.dispatch);
  const diff = createDiffInspector(send);
  const meter = createMeterFooter();
  const pinboard = createConstraintsPinboard(send);
  const composer = createComposer(send, store.dispatch, () => settings.open());
  const workbench = createGhWorkbenchView(send, store.dispatch, composer.focusPrompt);
  let activeCapture: BoundMarkupCapture | null = null;
  const markup = createViewportMarkupModal({
    labels: () => ({ title: t('markup.title'), pen: t('markup.pen'), box: t('markup.box'), arrow: t('markup.arrow'),
      text: t('markup.text'), color: t('markup.color'), red: t('markup.red'), amber: t('markup.amber'), cyan: t('markup.cyan'),
      undo: t('markup.undo'), clear: t('markup.clear'), cancel: t('markup.cancel'), attach: t('markup.attach'),
      textLabel: t('markup.textLabel'), noteLabel: t('markup.noteLabel'), canvasLabel: t('markup.canvasLabel'),
      loading: t('markup.loading'), imageError: t('markup.imageError'), exportError: t('markup.exportError') }),
    onAttach: attachment => {
      const capture = activeCapture;
      if (capture) store.dispatch({ type: 'markupAttached', payload: { ...attachment, documentId: capture.documentId, markupCaptureId: capture.captureId } });
    },
    onCancel: () => store.dispatch({ type: 'markupCaptureCancelled', payload: {} }),
  });
  const skills = createSkillsDrawer(send, store.dispatch, composer.insertSkill);
  const workspace = document.createElement('main');
  workspace.className = 'workspace';
  const conversation = document.createElement('section');
  conversation.className = 'conversation';
  conversation.id = 'panel-chat'; conversation.setAttribute('role', 'tabpanel'); conversation.setAttribute('aria-labelledby', 'tab-chat');
  const constraintWarning = document.createElement('div'); constraintWarning.className = 'constraint-warning'; constraintWarning.setAttribute('role', 'alert');
  const constraintMessage = document.createElement('span');
  const reviewConstraints = document.createElement('button'); reviewConstraints.type = 'button'; reviewConstraints.addEventListener('click', () => settings.open(true));
  constraintWarning.append(constraintMessage, reviewConstraints);
  conversation.append(timeline.element, constraintWarning, pinboard.element, composer.element);
  const inspector = document.createElement('aside');
  inspector.className = 'inspector';
  inspector.append(plan.element, diff.element);
  workspace.append(conversation, workbench.element, inspector);
  const app = document.createElement('div');
  app.className = 'app-shell';
  app.append(header.element, workspace, meter.element, settings.element, skills.element, lightbox.element, markup.element);
  root.replaceChildren(app);
  const views = [header, timeline, plan, diff, meter, composer, pinboard, settings, skills, lightbox, workbench];
  let inspectedDocument = ''; let wasWorkbench = false; let needsInspection = false;
  const render = (): void => {
    const state = store.getState();
    theme.update(state.theme);
    setLocale(state.locale);
    document.documentElement.lang = state.locale;
    document.title = t('app.title');
    workspace.setAttribute('aria-label', t('app.mainLabel'));
    const showingWorkbench = state.activeTab === 'workbench';
    if (showingWorkbench && (!wasWorkbench || inspectedDocument !== state.documentId)) needsInspection = true;
    if (!showingWorkbench) needsInspection = false;
    wasWorkbench = showingWorkbench;
    workspace.dataset.tab = state.activeTab; workspace.classList.toggle('has-approvals', state.approvals.length > 0);
    conversation.hidden = showingWorkbench;
    for (const view of views) view.update(state);
    const developer = state.settings.showDeveloperDetails === true;
    workspace.classList.toggle('show-developer-details', developer);
    inspector.hidden = !developer && state.approvals.length === 0;
    diff.element.hidden = !developer;
    meter.element.hidden = !developer;
    pinboard.element.hidden = !developer;
    constraintWarning.hidden = !state.constraintsUnavailable || developer;
    constraintMessage.textContent = t('constraints.shortUnavailable'); reviewConstraints.textContent = t('header.settings');
    const capture = state.markupCapture;
    if (capture?.captureId !== activeCapture?.captureId || capture?.documentId !== activeCapture?.documentId) {
      activeCapture = capture;
      if (capture) markup.open(capture);
      else markup.close();
    }
    markup.updateLabels();
    if (needsInspection && !state.busy) {
      needsInspection = false; inspectedDocument = state.documentId; workbench.refresh();
    }
  };
  const unsubscribe = store.subscribe(render);
  render();
  send({ type: 'ready', payload: {} });
  return () => {
    unsubscribe();
    restoreErrorHandlers();
    theme.dispose();
    bridge.dispose();
    markup.dispose(); activeCapture = null;
    for (const view of views) if ('dispose' in view && typeof view.dispose === 'function') view.dispose();
    root.replaceChildren();
  };
}

const root = document.getElementById('app');
if (root) mountApp(root);
