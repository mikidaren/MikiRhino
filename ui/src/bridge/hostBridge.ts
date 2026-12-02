import type {
  BridgeEnvelope, DesignConstraint, GhWorkbenchState, HostToUiEvent, Locale, ParameterControls, SettingsSummary, SkillMetadata, ThemePreference, UiToHostRequest,
} from './protocol';
import { t } from '../i18n';
import { isViewportImage } from './viewportImage';
import { isMarkupImage } from './markupImage';
import { isDesignOptions } from './designOptions';
import { isMagpieGatewayProbe, isMcpBridgeStatus } from './magpieBridge';
import { isAllowedExternalUrl } from './providerPresets';
import { isConnectionTested, isOAuthProfile, isOAuthStatus } from './settingsContracts';

type Receiver = (event: HostToUiEvent) => void;
type MessageListener = (event: MessageEvent) => void;
interface BridgeWindow extends Window {
  chrome?: { webview?: {
    postMessage(message: unknown): void;
    addEventListener(type: 'message', listener: MessageListener): void;
    removeEventListener(type: 'message', listener: MessageListener): void;
  } };
  webkit?: { messageHandlers?: { mikiRhino?: { postMessage(message: unknown): void } } };
  mikiRhinoHost?: { postMessage(message: string): void };
  __mikiRhinoReceive?: (message: unknown) => void;
}

export interface HostBridge {
  readonly isMock: boolean;
  send(request: UiToHostRequest): void;
  dispose(): void;
}

function record(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value);
}
function strings(value: Record<string, unknown>, ...keys: string[]): boolean {
  return keys.every((key) => typeof value[key] === 'string');
}
function only(value: Record<string, unknown>, ...keys: string[]): boolean {
  return Object.keys(value).every((key) => keys.includes(key));
}
function rows(value: unknown, validate: (row: Record<string, unknown>) => boolean): boolean {
  return Array.isArray(value) && value.every((row: unknown) => record(row) && validate(row));
}
function skillMetadata(row: Record<string, unknown>): boolean {
  return only(row, 'id', 'slashCommand', 'name', 'nameZh', 'description', 'descriptionZh', 'scope', 'category', 'enabled', 'alwaysOn') &&
    strings(row, 'id', 'slashCommand', 'name', 'nameZh', 'description', 'descriptionZh') &&
    ['BuiltIn', 'UserGlobal', 'ProjectLocal'].includes(String(row.scope)) &&
    (row.category === undefined || boundedText(row.category, 64)) &&
    (row.enabled === undefined || typeof row.enabled === 'boolean') &&
    (row.alwaysOn === undefined || typeof row.alwaysOn === 'boolean');
}
function count(value: unknown): boolean {
  return typeof value === 'number' && Number.isFinite(value) && value >= 0;
}

function boundedText(value: unknown, max: number, allowEmpty = false): value is string {
  return typeof value === 'string' && value.length <= max && (allowEmpty || value.trim().length > 0);
}

/** Closed, finite schemas only: renderer inputs never come from model text or HTML. */
export function isParameterControls(value: unknown): value is ParameterControls {
  if (!record(value) || !only(value, 'cardId', 'title', 'targetKind', 'targetId', 'controls', 'documentId') ||
      !boundedText(value.cardId, 128) || !boundedText(value.title, 256) || !boundedText(value.targetId, 128) ||
      value.targetKind !== 'Grasshopper' && value.targetKind !== 'PythonSkill' ||
      value.documentId !== undefined && !boundedText(value.documentId, 128) ||
      !Array.isArray(value.controls) || value.controls.length < 1 || value.controls.length > 32) return false;
  const names = new Set<string>();
  return value.controls.every((control: unknown) => {
    if (!record(control) || !only(control, 'name', 'label', 'min', 'max', 'step', 'value', 'unit', 'kind') ||
        !boundedText(control.name, 128) || names.has(control.name) || !boundedText(control.label, 256) ||
        control.kind !== undefined && control.kind !== 'slider' && control.kind !== 'toggle' ||
        control.unit !== undefined && !boundedText(control.unit, 32, true) ||
        ![control.min, control.max, control.step, control.value].every(n => typeof n === 'number' && Number.isFinite(n))) return false;
    const min = control.min as number; const max = control.max as number; const step = control.step as number; const current = control.value as number;
    const ticks = (max - min) / step; const index = (current - min) / step;
    if (min >= max || step <= 0 || step > max - min || min + step === min || !Number.isFinite(ticks) ||
        ticks > Number.MAX_SAFE_INTEGER || current < min || current > max || Math.abs(index - Math.round(index)) > 1e-6) return false;
    if (control.kind === 'toggle' && (min !== 0 || max !== 1 || step !== 1 || current !== 0 && current !== 1)) return false;
    names.add(control.name); return true;
  });
}

export function isGhSkillSlug(value: unknown): value is string {
  return typeof value === 'string' && /^[a-z0-9][a-z0-9-]{1,48}$/.test(value) &&
    !/^(?:builtin|examples|system|con|prn|aux|nul|com[1-9]|lpt[1-9])$/.test(value);
}

const guid = (value: unknown): value is string => typeof value === 'string' &&
  /^[\da-f]{8}-[\da-f]{4}-[\da-f]{4}-[\da-f]{4}-[\da-f]{12}$/i.test(value) && value !== '00000000-0000-0000-0000-000000000000';
const ghDocumentId = (value: unknown): boolean => typeof value === 'string' && /^[1-9]\d{0,19}$/.test(value) && BigInt(value) <= 18446744073709551615n;
const finite = (value: unknown): value is number => typeof value === 'number' && Number.isFinite(value);
const boundedRows = (value: unknown, max: number, validate: (row: Record<string, unknown>) => boolean): boolean =>
  Array.isArray(value) && value.length <= max && rows(value, validate);
const guidList = (value: unknown, max: number): boolean => Array.isArray(value) && value.length <= max && value.every(guid) &&
  new Set(value.map(id => id.toLowerCase())).size === value.length;

/** Workbench snapshots are data, never markup, executable styles, or implicit capabilities. */
export function isGhWorkbenchState(value: unknown): value is GhWorkbenchState {
  if (!record(value) || !only(value, 'available', 'documentId', 'ghDocumentId', 'documentName', 'stages', 'nodes', 'wires',
    'groupedControls', 'metrics', 'bakeTargetGuids', 'controlsCard', 'previewOnly') || typeof value.available !== 'boolean' ||
    value.previewOnly !== undefined && typeof value.previewOnly !== 'boolean' ||
    value.documentId !== undefined && !boundedText(value.documentId, 128) ||
    value.ghDocumentId !== undefined && !ghDocumentId(value.ghDocumentId) || value.available && !ghDocumentId(value.ghDocumentId) ||
    value.documentName !== undefined && !boundedText(value.documentName, 4096, true)) return false;
  const stageIds = new Set<string>(); const nodeIds = new Set<string>(); const controlNames = new Set<string>();
  if (!boundedRows(value.stages, 200, stage => {
    if (!only(stage, 'id', 'title', 'colorHex') || !boundedText(stage.id, 128) || stageIds.has(stage.id) ||
      !boundedText(stage.title, 256, true) || typeof stage.colorHex !== 'string' || !/^#[\da-f]{6}$/i.test(stage.colorHex)) return false;
    stageIds.add(stage.id); return true;
  }) || !boundedRows(value.nodes, 2000, node => {
    if (!only(node, 'guid', 'name', 'nickName', 'stageId', 'x', 'y', 'health', 'solveTimeMs', 'treeBadges', 'diagnosticMessage', 'upstreamGuids') ||
      !guid(node.guid) || nodeIds.has(node.guid.toLowerCase()) || !boundedText(node.name, 256, true) || !boundedText(node.nickName, 256, true) ||
      !boundedText(node.stageId, 128) || !stageIds.has(node.stageId) || !finite(node.x) || !finite(node.y) ||
      !['ok', 'warning', 'error'].includes(String(node.health)) || node.solveTimeMs !== undefined && !count(node.solveTimeMs) ||
      !Array.isArray(node.treeBadges) || node.treeBadges.length > 64 || !node.treeBadges.every(badge => boundedText(badge, 256, true)) ||
      node.diagnosticMessage !== undefined && !boundedText(node.diagnosticMessage, 8192, true) || !guidList(node.upstreamGuids, 2000)) return false;
    nodeIds.add(node.guid.toLowerCase()); return true;
  }) || !boundedRows(value.wires, 10000, wire => only(wire, 'fromGuid', 'toGuid', 'treeModifier') && guid(wire.fromGuid) && guid(wire.toGuid) &&
    nodeIds.has(wire.fromGuid.toLowerCase()) && nodeIds.has(wire.toGuid.toLowerCase()) &&
    (wire.treeModifier === undefined || ['None', 'Flatten', 'Graft', 'Simplify'].includes(String(wire.treeModifier)))) ||
    !guidList(value.bakeTargetGuids, 200)) return false;
  const validatedNodes = value.nodes as GhWorkbenchState['nodes'];
  if (validatedNodes.some(node => node.upstreamGuids.some(id => !nodeIds.has(id.toLowerCase()))) ||
    (value.bakeTargetGuids as string[]).some(id => !nodeIds.has(id.toLowerCase()))) return false;
  const groupIds = new Set<string>();
  if (!boundedRows(value.groupedControls, 200, group => {
    if (!only(group, 'stageId', 'stageTitle', 'controls') || !boundedText(group.stageId, 128) || !stageIds.has(group.stageId) || groupIds.has(group.stageId) ||
      !boundedText(group.stageTitle, 256, true) || !Array.isArray(group.controls)) return false;
    groupIds.add(group.stageId);
    if (group.controls.length === 0) return true;
    if (!isParameterControls({ cardId: 'group', title: 'group', targetKind: 'Grasshopper', targetId: 'group', controls: group.controls })) return false;
    return group.controls.every(control => {
      const name = (control as { name: string }).name;
      if (controlNames.has(name)) return false;
      controlNames.add(name); return true;
    });
  }) || controlNames.size > 32) return false;
  if (value.metrics !== undefined) {
    const metrics = value.metrics;
    if (!record(metrics) || !only(metrics, 'gfaM2', 'wwrPct', 'solveTotalMs', 'errorCount', 'warningCount') ||
      metrics.gfaM2 !== undefined && !count(metrics.gfaM2) || metrics.wwrPct !== undefined && (!count(metrics.wwrPct) || (metrics.wwrPct as number) > 100) ||
      !count(metrics.solveTotalMs) || !count(metrics.errorCount) || !Number.isSafeInteger(metrics.errorCount) ||
      !count(metrics.warningCount) || !Number.isSafeInteger(metrics.warningCount)) return false;
  }
  const card = value.controlsCard;
  if (card !== undefined && (!isParameterControls(card) ||
    card.targetKind !== 'Grasshopper' || card.targetId !== value.ghDocumentId ||
    value.documentId === undefined || card.documentId !== value.documentId || card.controls.length !== controlNames.size)) return false;
  if (card !== undefined) {
    const issued = card as ParameterControls;
    const groups = value.groupedControls as GhWorkbenchState['groupedControls'];
    if (groups.some(group => group.controls.some(control => {
      const original = issued.controls.find(item => item.name === control.name);
      return !original || (['name', 'label', 'min', 'max', 'step', 'value', 'unit', 'kind'] as const).some(field => original[field] !== control[field]);
    }))) return false;
  } else if (controlNames.size) return false;
  return value.available || validatedNodes.length === 0 && !controlNames.size && card === undefined;
}

function constraints(value: unknown): boolean {
  const ids = new Set<string>();
  return boundedRows(value, 16, row => {
    if (!only(row, 'id', 'label', 'ruleText', 'enabled', 'status') || typeof row.id !== 'string' ||
      !/^[a-zA-Z0-9_-]{1,64}$/.test(row.id) || ids.has(row.id) || !boundedText(row.label, 256) || !boundedText(row.ruleText, 256) ||
      /[\p{Cc}\p{Cf}]/u.test(row.label + row.ruleText) || typeof row.enabled !== 'boolean' || !['Unknown', 'Pass', 'Fail'].includes(String(row.status))) return false;
    ids.add(row.id); return true;
  });
}

function selection(value: unknown): boolean {
  const integer = (n: unknown): n is number => typeof n === 'number' && Number.isInteger(n) && n >= 0 && n <= 2147483647;
  const label = (s: unknown): s is string => typeof s === 'string' && s.length > 0 && s.length <= 120 && s.trim() === s && !/[\p{Cc}\p{Cf}]/u.test(s);
  if (!record(value) || !only(value, 'count', 'objectIds', 'truncated', 'geometryCountsByType', 'layerNames', 'boundingBoxMinMaxM') ||
      !integer(value.count) || typeof value.truncated !== 'boolean' || !Array.isArray(value.objectIds) || value.objectIds.length > 64 ||
      value.objectIds.length > value.count || value.objectIds.length < value.count && !value.truncated ||
      !value.objectIds.every(id => typeof id === 'string' && /^[\da-f]{8}-[\da-f]{4}-[\da-f]{4}-[\da-f]{4}-[\da-f]{12}$/iu.test(id) && id !== '00000000-0000-0000-0000-000000000000') ||
      new Set(value.objectIds.map(id => String(id).toLowerCase())).size !== value.objectIds.length ||
      !record(value.geometryCountsByType) || Object.keys(value.geometryCountsByType).length > 64 ||
      !Object.entries(value.geometryCountsByType).every(([key, n]) => label(key) && integer(n) && n > 0) ||
      Object.values(value.geometryCountsByType).reduce<number>((sum, n) => sum + Number(n), 0) !== value.count ||
      !Array.isArray(value.layerNames) || value.layerNames.length > 64 || !value.layerNames.every(label)) return false;
  const bounds = value.boundingBoxMinMaxM;
  if (value.count === 0 && (value.layerNames.length > 0 || bounds !== undefined)) return false;
  return bounds === undefined || Array.isArray(bounds) && bounds.length === 6 && bounds.every(n => typeof n === 'number' && Number.isFinite(n)) &&
    bounds[0] <= bounds[3] && bounds[1] <= bounds[4] && bounds[2] <= bounds[5];
}

/** Invalid bridge traffic is discarded without logging its potentially sensitive payload. */
export function decodeHostEvent(input: unknown): HostToUiEvent | null {
  let value: unknown = input;
  if (typeof value === 'string') {
    if (value.length > 12 * 1024 * 1024) return null;
    try { value = JSON.parse(value) as unknown; } catch { return null; }
  }
  if (!record(value) || !only(value, 'kind', 'id', 'type', 'payload') || value.kind !== 'event' ||
      !strings(value, 'id', 'type') || !record(value.payload)) return null;
  const payload = value.payload;
  let valid = false;
  switch (value.type) {
    case 'skillsUpdated': valid = only(payload, 'skills') && rows(payload.skills, skillMetadata); break;
    case 'mcpBridgeStatusUpdated': case 'mcpBridgeStatus': valid = isMcpBridgeStatus(payload); break;
    case 'magpieGatewayProbed': valid = isMagpieGatewayProbe(payload); break;
    case 'constraintsUpdated':
      valid = only(payload, 'documentId', 'constraints', 'constraintsUnavailable') && (payload.constraintsUnavailable === undefined || typeof payload.constraintsUnavailable === 'boolean') && boundedText(payload.documentId, 128) && constraints(payload.constraints); break;
    case 'connectionTested':
      valid = isConnectionTested(payload); break;
    case 'hydrated': {
      const summary = payload.settingsSummary;
      valid = only(payload, 'locale', 'settingsSummary', 'models', 'skills', 'yolo', 'documentName', 'units', 'documentId', 'canUndoLastTurn', 'sessionSummary', 'selection', 'constraints', 'constraintsUnavailable', 'mcpBridge', 'theme') &&
        (payload.mcpBridge === undefined || isMcpBridgeStatus(payload.mcpBridge)) &&
        (payload.theme === undefined || payload.theme === 'system' || payload.theme === 'light' || payload.theme === 'dark') &&
        (payload.constraintsUnavailable === undefined || typeof payload.constraintsUnavailable === 'boolean') &&
        (payload.constraints === undefined || constraints(payload.constraints)) &&
        (payload.selection === undefined || selection(payload.selection)) &&
        (payload.locale === 'en' || payload.locale === 'zh-CN') &&
        typeof payload.yolo === 'boolean' && typeof payload.canUndoLastTurn === 'boolean' && strings(payload, 'documentName', 'units', 'documentId') &&
        (payload.sessionSummary === undefined || (Array.isArray(payload.sessionSummary) && payload.sessionSummary.length <= 40 && rows(payload.sessionSummary, row => only(row, 'role', 'text') && (row.role === 'user' || row.role === 'assistant') && typeof row.text === 'string' && row.text.length <= 1200))) &&
        record(summary) && strings(summary, 'providerKind', 'baseUrl', 'modelId') &&
        typeof summary.hasApiKey === 'boolean' &&
        (summary.maskedKeyHint === undefined || typeof summary.maskedKeyHint === 'string') &&
        (summary.autoStartMcpBridge === undefined || typeof summary.autoStartMcpBridge === 'boolean') &&
        (summary.showDeveloperDetails === undefined || typeof summary.showDeveloperDetails === 'boolean') &&
        (summary.architecturalMode === undefined || typeof summary.architecturalMode === 'boolean') &&
        (summary.oauthProfile === undefined || isOAuthProfile(summary.oauthProfile)) &&
        (summary.oauthStatus === undefined || isOAuthStatus(summary.oauthStatus)) &&
        (summary.magpieFollowing === undefined || typeof summary.magpieFollowing === 'boolean') &&
        only(summary, 'providerKind', 'baseUrl', 'modelId', 'hasApiKey', 'maskedKeyHint', 'autoStartMcpBridge', 'showDeveloperDetails', 'architecturalMode', 'oauthProfile', 'oauthStatus', 'magpieFollowing') &&
        rows(payload.models, (row) => only(row, 'id', 'displayName', 'providerKind', 'group', 'strategy') && strings(row, 'id', 'displayName', 'providerKind') &&
          (row.group === undefined || boundedText(row.group, 256, true)) && (row.strategy === undefined || boundedText(row.strategy, 256, true))) &&
        rows(payload.skills, skillMetadata);
      break;
    }
    case 'selectionChanged': valid = only(payload, 'selection') && selection(payload.selection); break;
    case 'markupCaptured':
      valid = only(payload, 'viewportName', 'cameraSummary', 'imageDataUrl', 'captureId', 'documentId') &&
        boundedText(payload.viewportName, 256, true) && boundedText(payload.cameraSummary, 2048) && isMarkupImage(payload.imageDataUrl) &&
        (payload.captureId === undefined || boundedText(payload.captureId, 128)) &&
        (payload.documentId === undefined || boundedText(payload.documentId, 128)); break;
    case 'parameterControls': valid = isParameterControls(payload); break;
    case 'designOptionsUpdated': valid = isDesignOptions(payload); break;
    case 'ghTidyRejected': valid = only(payload, 'ghDocumentId', 'message') && ghDocumentId(payload.ghDocumentId) &&
      (payload.message === undefined || boundedText(payload.message, 256)); break;
    case 'ghCanvasExplained': {
      const integer = (v: unknown, max: number): v is number => finite(v) && Number.isInteger(v) && v >= 0 && v <= max;
      valid = only(payload, 'ghDocumentId', 'applied', 'markdownSummary', 'movedCount', 'renamedCount', 'groupCount') &&
        ghDocumentId(payload.ghDocumentId) && typeof payload.applied === 'boolean' && boundedText(payload.markdownSummary, 16384) &&
        new TextEncoder().encode(payload.markdownSummary).length <= 16384 && integer(payload.movedCount, 10000) &&
        integer(payload.renamedCount, payload.movedCount) && integer(payload.groupCount, 5);
      break;
    }
    case 'ghWorkbenchUpdated': valid = only(payload, 'state') && isGhWorkbenchState(payload.state); break;
    case 'ghSkillSaved': valid = only(payload, 'ok', 'slug', 'skillPath', 'message') && typeof payload.ok === 'boolean' &&
      (payload.slug === undefined || isGhSkillSlug(payload.slug)) && (payload.skillPath === undefined || boundedText(payload.skillPath, 4096, true)) &&
      boundedText(payload.message, 4096, true); break;
    case 'spatialInteractionsCleared': valid = only(payload, 'documentId') && boundedText(payload.documentId, 128); break;
    case 'streamDelta': valid = only(payload, 'messageId', 'textDelta') && strings(payload, 'messageId', 'textDelta'); break;
    case 'messageCommitted': {
      const message = payload.message;
      valid = only(payload, 'message') && record(message) && only(message, 'id', 'role', 'text', 'isError', 'plan', 'viewportImage', 'parameterControls', 'designOptions') && strings(message, 'id', 'text') &&
        ['user', 'assistant', 'system'].includes(String(message.role)) &&
        (message.viewportImage === undefined || isViewportImage(message.viewportImage)) &&
        (message.designOptions === undefined || message.role === 'assistant' && isDesignOptions(message.designOptions)) &&
        (message.parameterControls === undefined || message.role === 'assistant' && isParameterControls(message.parameterControls)) &&
        (message.isError === undefined || typeof message.isError === 'boolean') &&
        (message.plan === undefined || rows(message.plan, (step) => only(step, 'id', 'title', 'status') && strings(step, 'id', 'title') &&
          ['pending', 'running', 'done', 'error'].includes(String(step.status))));
      break;
    }
    case 'toolActivity':
      valid = only(payload, 'toolCallId', 'name', 'summary', 'status', 'viewportImage') && (payload.viewportImage === undefined || isViewportImage(payload.viewportImage)) && strings(payload, 'toolCallId', 'name', 'summary') && ['running', 'done', 'error'].includes(String(payload.status)); break;
    case 'approvalRequested':
      valid = only(payload, 'approvalId', 'kind', 'title', 'description', 'nonBypassable') && strings(payload, 'approvalId', 'title', 'description') && typeof payload.nonBypassable === 'boolean' &&
        ['ToolWrite', 'DesignBasis', 'DestructiveChange', 'EndpointSwitch'].includes(String(payload.kind)); break;
    case 'diffUpdated':
      valid = only(payload, 'created', 'modified', 'deleted') && ['created', 'modified', 'deleted'].every((key) => rows(payload[key], (row) => only(row, 'objectId', 'label') && strings(row, 'objectId', 'label'))); break;
    case 'metricsUpdated':
      valid = only(payload, 'inputTokens', 'outputTokens', 'cachedInputTokens', 'callsWithUsage', 'callsWithoutUsage', 'wallTimeMs') &&
        ['inputTokens', 'outputTokens', 'cachedInputTokens'].every((key) => payload[key] === null || count(payload[key])) &&
        ['callsWithUsage', 'callsWithoutUsage', 'wallTimeMs'].every((key) => count(payload[key])); break;
    case 'runStateChanged':
      valid = only(payload, 'busy', 'outcome', 'canUndoLastTurn') && typeof payload.busy === 'boolean' && typeof payload.canUndoLastTurn === 'boolean' && (!payload.busy || !payload.canUndoLastTurn) && (payload.outcome === undefined || typeof payload.outcome === 'string'); break;
  }
  return valid ? { type: value.type, payload, ...(value.type === 'connectionTested' || value.type === 'magpieGatewayProbed' ? { requestId: value.id } : {}) } as HostToUiEvent : null;
}

export function createHostBridge(receive: Receiver, browser: Window = window): HostBridge {
  const target = browser as BridgeWindow;
  const webview = target.chrome?.webview;
  const webkit = target.webkit?.messageHandlers?.mikiRhino;
  const eto = target.mikiRhinoHost;
  if (!webview && !webkit && !eto) {
    if (import.meta.env.DEV) return createMockBridge(receive);
    throw new Error('MikiRhino native connection unavailable');
  }
  let sequence = 0;
  let disposed = false;
  const accept = (input: unknown): void => {
    if (disposed) return;
    const event = decodeHostEvent(input);
    if (event) receive(event);
  };
  const chromeListener: MessageListener = (event) => accept(event.data);
  const windowListener: MessageListener = (event) => {
    if (event.source === target) accept(event.data);
  };
  const previousReceiver = target.__mikiRhinoReceive;
  target.__mikiRhinoReceive = accept;
  webview?.addEventListener('message', chromeListener);
  target.addEventListener('message', windowListener);
  return {
    isMock: false,
    send(request) {
      if (disposed || request.type === 'openExternalUrl' && !isAllowedExternalUrl(request.payload.url)) throw new Error(t('bridge.sendFailed'));
      const envelope: BridgeEnvelope = {
        kind: 'request', id: (request.type === 'testConnection' || request.type === 'probeMagpieGateway') && request.requestId ? request.requestId : `ui-${Date.now().toString(36)}-${++sequence}`, type: request.type, payload: request.payload,
      };
      try {
        if (webview) webview.postMessage(envelope);
        else if (webkit) webkit.postMessage(envelope);
        else eto?.postMessage(JSON.stringify(envelope));
      } catch { throw new Error(t('bridge.sendFailed')); }
    },
    dispose() {
      disposed = true;
      webview?.removeEventListener('message', chromeListener);
      target.removeEventListener('message', windowListener);
      if (target.__mikiRhinoReceive === accept) {
        if (previousReceiver) target.__mikiRhinoReceive = previousReceiver;
        else delete target.__mikiRhinoReceive;
      }
    },
  };
}

const mockSkills: SkillMetadata[] = [
  { id: 'cad-sync', slashCommand: '/sync', name: 'Layer & block sync', nameZh: '图层与图块治理', description: 'Review layers, blocks, and building metrics.', scope: 'BuiltIn', descriptionZh: '检查图层、图块与建筑指标。' },
  { id: 'drawing', slashCommand: '/drawing', name: 'Drawing preparation', nameZh: '图纸准备', description: 'Plan sections, layouts, and drawing exports.', scope: 'BuiltIn', descriptionZh: '规划剖面、布局与图纸导出。' },
  { id: 'grasshopper', slashCommand: '/grasshopper', name: 'Grasshopper guidance', nameZh: 'Grasshopper 指导', description: 'Review a parametric workflow.', scope: 'BuiltIn', descriptionZh: '检查参数化工作流程。' },
  { id: 'geometry-audit', slashCommand: '/audit', name: 'Geometry audit', nameZh: '几何审查', description: 'Inspect geometry validity and tolerance.', scope: 'BuiltIn', descriptionZh: '检查几何有效性与公差。' },
];

/** A deterministic demonstration host. Credentials are only reduced to a presence flag. */
export function createMockBridge(receive: Receiver): HostBridge {
  let locale: Locale = /^zh\b/i.test(navigator.language) ? 'zh-CN' : 'en';
  let theme: ThemePreference = 'system';
  let mockConstraints: DesignConstraint[] = [];
  const disabledSkills = new Set<string>();
  let yolo = false;
  let settings: SettingsSummary = {
    providerKind: 'OpenAiCompatible', baseUrl: 'https://api.openai.com/v1', modelId: 'preview-model', hasApiKey: false,
  };
  let sequence = 0;
  let busy = false;
  let disposed = false;
  let calls = 0;
  let started = 0;
  const timers = new Set<ReturnType<typeof setTimeout>>();
  const nextId = (): string => `mock-${++sequence}`;
  const emit: Receiver = (event) => { if (!disposed) receive(event); };
  const message = (text: string, role: 'user' | 'assistant' | 'system' = 'assistant'): void =>
    emit({ type: 'messageCommitted', payload: { message: { id: nextId(), role, text } } });
  const hydrate = (): void => emit({
    type: 'hydrated', payload: {
      locale, theme, settingsSummary: { ...settings }, constraints: mockConstraints, yolo, documentName: t('mock.document'), units: 'mm', documentId: 'mock-doc', canUndoLastTurn: false,
      models: [{ id: 'preview-model', displayName: t('mock.model'), providerKind: settings.providerKind }],
      skills: mockSkills.map((skill) => ({ ...skill, enabled: !disabledSkills.has(skill.id) })),
    },
  });
  const cancelTimers = (): void => { for (const timer of timers) clearTimeout(timer); timers.clear(); };
  const later = (callback: () => void, delay: number): void => {
    const timer = setTimeout(() => { timers.delete(timer); if (!disposed) callback(); }, delay);
    timers.add(timer);
  };
  const finish = (outcome: string): void => {
    busy = false;
    emit({ type: 'metricsUpdated', payload: { inputTokens: null, outputTokens: null, cachedInputTokens: null,
      callsWithUsage: 0, callsWithoutUsage: calls, wallTimeMs: Math.max(0, Date.now() - started) } });
    emit({ type: 'runStateChanged', payload: { busy: false, outcome, canUndoLastTurn: false } });
  };
  return {
    isMock: true,
    send(request) {
      if (disposed) return;
      switch (request.type) {
        case 'openExternalUrl':
          if (!isAllowedExternalUrl(request.payload.url)) throw new Error(t('bridge.sendFailed'));
          message(t('auth.nativeRequired'), 'system'); break;
        case 'saveOAuthProfile': case 'oauthLogin': case 'oauthLogout': case 'followMagpie':
          message(t('auth.nativeRequired'), 'system'); break;
        case 'discardTestCredential': break;
        case 'startMcpBridge': case 'stopMcpBridge': case 'setMcpBridge': case 'setMcpBridgeAutoStart':
          message(t('magpie.nativeRequired'), 'system');
          emit({ type: 'mcpBridgeStatusUpdated', payload: { running: false, autoStart: false } }); break;
        case 'probeMagpieGateway':
          emit({ type: 'magpieGatewayProbed', requestId: request.requestId,
            payload: { reachable: false, normalizedBaseUrl: '', models: [], errorKey: 'magpie.unreachable' } }); break;
        case 'ready': hydrate(); message(t('mock.welcome'), 'system'); break;
        case 'testConnection':
          emit({ type: 'connectionTested', requestId: request.requestId, payload: { ok: false, latencyMs: 0, modelCount: 0, message: t('settings.mockTest') } }); break;
        case 'updateConstraints':
          if (request.payload.documentId !== 'mock-doc' || !constraints(request.payload.constraints)) throw new Error(t('bridge.sendFailed'));
          // The browser demo keeps the rules in memory; reject credential-like text before echoing it.
          if (request.payload.constraints.some(row => /(?:sk[-_]|gh[pousr]_|github_pat_|AIza|AKIA|Bearer |secret|password|api.?key|https?:\/\/|[a-zA-Z0-9_-]{64})/i.test(row.id + ' ' + row.label + ' ' + row.ruleText)))
            throw new Error(t('bridge.sendFailed'));
          mockConstraints = request.payload.constraints.map(row => ({ ...row, status: 'Unknown' }));
          emit({ type: 'constraintsUpdated', payload: { documentId: 'mock-doc', constraints: mockConstraints } }); break;
        case 'saveSettings':
          settings = { providerKind: request.payload.providerKind, baseUrl: request.payload.baseUrl,
            modelId: request.payload.modelId, hasApiKey: Boolean(request.payload.apiKey) || settings.hasApiKey,
            showDeveloperDetails: request.payload.showDeveloperDetails ?? settings.showDeveloperDetails ?? false,
            architecturalMode: request.payload.architecturalMode ?? settings.architecturalMode ?? true };
          locale = request.payload.locale;
          theme = request.payload.theme ?? theme;
          hydrate();
          break;
        case 'refreshModels': case 'reloadSkills': hydrate(); break;
        case 'setSkillEnabled': {
          const skill = mockSkills.find(row => row.id === request.payload.skillId);
          if (busy || !skill || skill.alwaysOn && !request.payload.enabled) throw new Error(t('bridge.sendFailed'));
          if (request.payload.enabled) disabledSkills.delete(skill.id); else disabledSkills.add(skill.id);
          emit({ type: 'skillsUpdated', payload: { skills: mockSkills.map(row => ({ ...row, enabled: !disabledSkills.has(row.id) })) } });
          break;
        }
        case 'undoLastTurn': break; // The demo never changes native geometry.
        case 'previewDesignOption': case 'commitDesignOption': case 'discardDesignOptions':
        case 'captureForMarkup': case 'applyParameters': throw new Error(t('bridge.sendFailed'));
        case 'ghInspectWorkbench': emit({ type: 'ghWorkbenchUpdated', payload: { state: {
          available: false, documentId: 'mock-doc', stages: [], nodes: [], wires: [], groupedControls: [], bakeTargetGuids: [],
        } } }); break;
        case 'ghTidyCanvas': case 'ghDiagnoseNode': case 'ghBakeOutputs': case 'ghSaveAsSkill': throw new Error(t('bridge.sendFailed'));
        case 'setExecutionMode': yolo = request.payload.yolo; hydrate(); break;
        case 'setThemePreference': theme = request.payload.theme; hydrate(); break;
        case 'newChat': cancelTimers(); busy = false; calls = 0; started = Date.now(); finish('idle'); hydrate(); break;
        case 'stopRun': cancelTimers(); message(t('mock.stopped'), 'system'); finish('cancelled'); break;
        case 'focusObject': case 'focusSelection': message(t('mock.focused'), 'system'); break;
        case 'clearSelection': emit({ type: 'selectionChanged', payload: { selection: { count: 0, objectIds: [], truncated: false, geometryCountsByType: {}, layerNames: [] } } }); break;
        case 'previewDiff': if (request.payload.enabled) message(t('mock.previewSummary'), 'system'); break;
        case 'resolveApproval':
          if (request.payload.mode === 'preview' && request.payload.approved) message(t('mock.previewSummary'), 'system');
          else { message(t(request.payload.approved ? 'mock.applied' : 'mock.rejected')); finish(request.payload.approved ? 'completed' : 'declined'); }
          break;
        case 'sendPrompt': {
          if (busy || !request.payload.text.trim()) return;
          busy = true;
          started = Date.now();
          calls++;
          message(request.payload.text, 'user');
          emit({ type: 'runStateChanged', payload: { busy: true, canUndoLastTurn: false } });
          const toolCallId = nextId();
          emit({ type: 'toolActivity', payload: { toolCallId, name: 'get_scene_summary', status: 'running', summary: '' } });
          const reply = t('mock.reply');
          const chunks = reply.match(/.{1,24}/gu) ?? [reply];
          const messageId = nextId();
          const needsApproval = request.payload.slashCommand === '/sync';
          chunks.forEach((chunk, index) => later(() => emit({ type: 'streamDelta', payload: { messageId, textDelta: chunk } }), 65 * (index + 1)));
          later(() => {
            emit({ type: 'toolActivity', payload: { toolCallId, name: 'get_scene_summary', status: 'done', summary: t('mock.toolSummary') } });
            emit({ type: 'messageCommitted', payload: { message: { id: messageId, role: 'assistant', text: reply, plan: [
              { id: 'inspect', title: t('mock.planInspect'), status: 'done' },
              { id: 'review', title: t('mock.planReview'), status: needsApproval ? 'pending' : 'done' },
              { id: 'verify', title: t('mock.planVerify'), status: 'pending' },
            ] } } });
            if (needsApproval) {
              emit({ type: 'diffUpdated', payload: { created: [], modified: [{ objectId: 'c484f8ab-016f-44ca-8307-e66035e17a24', label: t('mock.diffObject') }], deleted: [] } });
              emit({ type: 'approvalRequested', payload: { approvalId: nextId(), kind: 'ToolWrite', title: t('mock.approvalTitle'), description: t('mock.approvalDescription'), nonBypassable: false } });
            }
            finish(needsApproval ? 'awaitingApproval' : 'completed');
          }, 65 * (chunks.length + 1));
          break;
        }
      }
    },
    dispose() { disposed = true; cancelTimers(); },
  };
}
