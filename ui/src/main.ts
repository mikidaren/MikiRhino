import './styles/theme.css';
import { createHostBridge } from './bridge/hostBridge';
import type { SendRequest } from './bridge/protocol';
import { createStore } from './state/store';
import { setLocale, t } from './i18n';
import { createHeaderBar } from './components/HeaderBar';
import { createChatTimeline } from './components/ChatTimeline';
import { createPlanAndApprovalCard } from './components/PlanAndApprovalCard';
import { createDiffInspector } from './components/DiffInspector';
import { createMeterFooter } from './components/MeterFooter';
import { createComposer } from './components/Composer';
import { createLightboxModal } from './components/LightboxModal';
import { createSkillsDrawer } from './components/SkillsDrawer';
import { createSettingsModal } from './components/SettingsModal';

export function mountApp(root: HTMLElement): () => void {
  const store = createStore();
  const bridge = createHostBridge((event) => store.dispatch(event));
  let errorSequence = 0;
  const send: SendRequest = (request) => {
    try { bridge.send(request); }
    catch {
      store.dispatch({ type: 'messageCommitted', payload: { message: {
        id: `bridge-error-${++errorSequence}`, role: 'system', text: t('bridge.sendFailed'), isError: true,
      } } });
    }
  };
  const settings = createSettingsModal(send, store.dispatch);
  const header = createHeaderBar(send, store.dispatch, () => settings.open());
  const timeline = createChatTimeline(image => store.dispatch({ type: 'lightboxChanged', payload: { image } }));
  const lightbox = createLightboxModal(store.dispatch);
  const plan = createPlanAndApprovalCard(send, store.dispatch);
  const diff = createDiffInspector(send);
  const meter = createMeterFooter();
  const composer = createComposer(send, store.dispatch);
  const skills = createSkillsDrawer(send, store.dispatch, composer.insertSkill);
  const workspace = document.createElement('main');
  workspace.className = 'workspace';
  const conversation = document.createElement('section');
  conversation.className = 'conversation';
  conversation.append(timeline.element, composer.element);
  const inspector = document.createElement('aside');
  inspector.className = 'inspector';
  inspector.append(plan.element, diff.element);
  workspace.append(conversation, inspector);
  const connection = document.createElement('div');
  connection.className = 'connection-status';
  connection.dataset.mock = String(bridge.isMock);
  const app = document.createElement('div');
  app.className = 'app-shell';
  app.append(header.element, connection, workspace, meter.element, settings.element, skills.element, lightbox.element);
  root.replaceChildren(app);
  const views = [header, timeline, plan, diff, meter, composer, settings, skills, lightbox];
  const render = (): void => {
    const state = store.getState();
    setLocale(state.locale);
    document.documentElement.lang = state.locale;
    document.title = t('app.title');
    workspace.setAttribute('aria-label', t('app.mainLabel'));
    connection.textContent = t(bridge.isMock ? 'app.mockMode' : 'app.connectedMode');
    for (const view of views) view.update(state);
  };
  const unsubscribe = store.subscribe(render);
  render();
  send({ type: 'ready', payload: {} });
  return () => {
    unsubscribe();
    bridge.dispose();
    for (const view of views) if ('dispose' in view && typeof view.dispose === 'function') view.dispose();
    root.replaceChildren();
  };
}

const root = document.getElementById('app');
if (root) mountApp(root);
