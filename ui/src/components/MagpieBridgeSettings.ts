import type { MagpieGatewayProbe, SendRequest, UiToHostRequest } from '../bridge/protocol';
import { t } from '../i18n';
import type { AppState } from '../state/store';
import '../styles/magpieBridge.css';

export function createMagpieBridgeSettings(send: SendRequest, endpoint: () => { providerKind: string; baseUrl: string }) {
  const element = document.createElement('section');
  element.className = 'magpie-bridge-settings';
  const heading = document.createElement('h3');
  const help = document.createElement('p');
  const autoLabel = document.createElement('label'); autoLabel.className = 'settings-field mcp-autostart-field';
  const autoStart = document.createElement('input'); autoStart.type = 'checkbox'; autoStart.name = 'autoStartMcpBridge';
  const autoCaption = document.createElement('span'); autoLabel.append(autoStart, autoCaption);
  const status = document.createElement('p'); status.setAttribute('role', 'status'); status.dataset.role = 'mcp-status';
  const details = document.createElement('p'); details.dataset.role = 'mcp-details';
  const actions = document.createElement('div'); actions.className = 'settings-actions';
  const start = document.createElement('button'); start.type = 'button'; start.dataset.action = 'start-mcp-bridge';
  const stop = document.createElement('button'); stop.type = 'button'; stop.dataset.action = 'stop-mcp-bridge';
  actions.append(start, stop);
  const error = document.createElement('p'); error.setAttribute('role', 'status'); error.setAttribute('aria-live', 'assertive'); error.className = 'error-banner'; error.hidden = true;
  const gateway = document.createElement('div'); gateway.dataset.role = 'magpie-gateway';
  const discover = document.createElement('button'); discover.type = 'button'; discover.dataset.action = 'discover-magpie';
  const gatewayStatus = document.createElement('p'); gatewayStatus.setAttribute('role', 'status');
  const models = document.createElement('ul'); models.dataset.role = 'magpie-models';
  gateway.append(discover, gatewayStatus, models);
  element.append(heading, help, autoLabel, status, details, actions, error, gateway);
  let latest: AppState | undefined;
  let pending = '';
  let seenResult: AppState['magpieGateway'];
  let result: MagpieGatewayProbe | undefined;
  let probing = false;
  let changing = false;
  let timer: ReturnType<typeof setTimeout> | undefined;
  let bridgeTimer: ReturnType<typeof setTimeout> | undefined;

  function render() {
    heading.textContent = t('magpie.bridgeTitle'); help.textContent = t('magpie.bridgeHelp');
    autoCaption.textContent = t('magpie.autoStart');
    start.textContent = t('magpie.start'); stop.textContent = t('magpie.stop');
    autoStart.checked = latest?.mcpBridge.autoStart ?? false;
    autoStart.disabled = changing;
    status.textContent = t(latest?.mcpBridge.running ? 'magpie.running' : 'magpie.stopped');
    const bridge = latest?.mcpBridge;
    details.textContent = bridge?.running ? [bridge.endpointUrl, bridge.activeDocumentName,
      bridge.pid === undefined ? '' : `${t('magpie.process')} ${bridge.pid}`].filter(Boolean).join(' · ') : '';
    start.disabled = changing || bridge?.running === true; stop.disabled = changing || bridge?.running !== true;
    gateway.hidden = endpoint().providerKind !== 'MagpieGateway';
    discover.textContent = t('magpie.discover'); discover.disabled = probing;
    gatewayStatus.textContent = probing ? t('magpie.probing') : result ? result.reachable
      ? `${t('magpie.reachable')} · ${result.models.length} ${t('settings.models')}` : t(result.errorKey ?? 'magpie.unreachable') : t('magpie.gatewayHelp');
    models.replaceChildren(...(result?.models ?? []).map(model => {
      const row = document.createElement('li');
      row.textContent = [model.id, model.group ? `${t('magpie.group')}: ${model.group}` : '',
        model.strategy ? `${t('magpie.strategy')}: ${model.strategy}` : ''].filter(Boolean).join(' · ');
      return row;
    }));
    if (!error.hidden) error.textContent = t('magpie.changeFailed');
  }
  function change(request: UiToHostRequest) {
    error.hidden = true; changing = true; render(); clearTimeout(bridgeTimer);
    bridgeTimer = setTimeout(() => { changing = false; error.hidden = false; render(); }, 5000);
    try { if (send(request) === false) throw new Error(); }
    catch { clearTimeout(bridgeTimer); changing = false; error.hidden = false; render(); }
  }
  autoStart.onchange = () => change({ type: 'setMcpBridgeAutoStart', payload: { autoStart: autoStart.checked } });
  start.onclick = () => change({ type: 'startMcpBridge', payload: {} });
  stop.onclick = () => change({ type: 'stopMcpBridge', payload: {} });
  function probe() {
    if (endpoint().providerKind !== 'MagpieGateway') return;
    clearTimeout(timer); result = undefined; probing = true;
    pending = 'magpie-' + crypto.getRandomValues(new Uint32Array(4)).join('-'); render();
    timer = setTimeout(() => { pending = ''; probing = false; result = { reachable: false, normalizedBaseUrl: '', models: [], errorKey: 'magpie.timeout' }; render(); }, 3000);
    try { if (send({ type: 'probeMagpieGateway', requestId: pending, payload: { baseUrl: endpoint().baseUrl } }) === false) throw new Error(); }
    catch { clearTimeout(timer); pending = ''; probing = false; result = { reachable: false, normalizedBaseUrl: '', models: [], errorKey: 'magpie.unreachable' }; render(); }
  }
  discover.onclick = probe;
  return {
    element, probe,
    endpointChanged() { clearTimeout(timer); pending = ''; probing = false; result = undefined; render(); },
    update(state: AppState) {
      if (latest?.mcpBridge !== state.mcpBridge) { changing = false; error.hidden = true; clearTimeout(bridgeTimer); }
      latest = state;
      const response = state.magpieGateway;
      if (response && response !== seenResult) {
        seenResult = response;
        if (response.requestId === pending || !pending && response.normalizedBaseUrl === endpoint().baseUrl.replace(/\/$/u, '')) {
          clearTimeout(timer); pending = ''; probing = false; result = response;
        }
      }
      render();
    },
    models() { return result?.reachable ? result.models : []; },
    dispose() { clearTimeout(timer); clearTimeout(bridgeTimer); element.remove(); },
  };
}
