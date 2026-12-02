import type {
  Approval, ConnectionTested, DesignConstraint, ChatMessage, DesignOptionSetPayload, HostToUiEvent, Locale, Metrics, ModelDescriptor, ObjectDiff,
  GhSkillSaved, GhWorkbenchState, MarkupCaptured, ParameterControls, PlanStep, SelectionSummary, SettingsSummary, SkillMetadata, ToolActivity,
  MagpieGatewayProbe, McpBridgeStatus, ThemePreference,
} from '../bridge/protocol';
import { copyModel, isConnectionTested, isOAuthProfile, isOAuthStatus } from '../bridge/settingsContracts';
import { isViewportImage } from '../bridge/viewportImage';
import { isMarkupImage } from '../bridge/markupImage';
import { copyDesignOptions, isDesignOptions } from '../bridge/designOptions';
import { copyMagpieGatewayProbe, copyMcpBridgeStatus, isMagpieGatewayProbe, isMcpBridgeStatus } from '../bridge/magpieBridge';

export interface BoundMarkupCapture extends MarkupCaptured { captureId: string; documentId: string }
export interface MarkupDraft {
  annotatedViewportImage: string;
  cameraSummary: string;
  markupNote: string;
  markupCaptureId: string;
  documentId: string;
  viewportName: string;
}

export interface AppState {
  mcpBridge: McpBridgeStatus;
  magpieGateway: (MagpieGatewayProbe & { requestId?: string }) | null;
  constraints: DesignConstraint[];
  constraintsUnavailable: boolean;
  connectionTest: (ConnectionTested & { requestId?: string }) | null;
  locale: Locale;
  theme: ThemePreference;
  settings: SettingsSummary;
  models: ModelDescriptor[];
  skills: SkillMetadata[];
  yolo: boolean;
  documentName: string;
  documentId: string;
  canUndoLastTurn: boolean;
  sessionRestored: boolean;
  skillsDrawerOpen: boolean;
  lightboxImage: string | null;
  units: string;
  selection: SelectionSummary;
  includeSelection: boolean;
  parametricMode: boolean;
  activeTab: 'chat' | 'workbench';
  ghWorkbench: GhWorkbenchState | null;
  ghSkillSaved: GhSkillSaved | null;
  ghExplanation: string | null;
  ghTidyState: 'stale' | 'ready' | 'pending';
  markupCapturePendingDocumentId: string | null;
  markupCapture: BoundMarkupCapture | null;
  markupDraft: MarkupDraft | null;
  activeParameterCardIds: string[];
  designOptionSets: Record<string, DesignOptionSetPayload>;
  messages: ChatMessage[];
  tools: ToolActivity[];
  approvals: Approval[];
  diff: ObjectDiff;
  metrics: Metrics;
  busy: boolean;
  outcome?: string;
  plan: PlanStep[];
}

export type StoreAction = HostToUiEvent
  | { type: 'selectionInclusionChanged'; payload: { includeSelection: boolean } }
  | { type: 'parametricModeChanged'; payload: { enabled: boolean } }
  | { type: 'activeTabChanged'; payload: { tab: AppState['activeTab'] } }
  | { type: 'ghTidyRequested'; payload: { ghDocumentId: string } }
  | { type: 'markupCaptureRequested'; payload: { documentId: string } }
  | { type: 'markupCaptureCancelled'; payload: Record<string, never> }
  | { type: 'markupAttached'; payload: Omit<MarkupDraft, 'viewportName'> }
  | { type: 'markupRemoved'; payload: Record<string, never> }
  | { type: 'promptSubmitted'; payload: { markupCaptureId?: string } }
  | { type: 'localeChanged'; payload: { locale: Locale } }
  | { type: 'themeChanged'; payload: { theme: ThemePreference } }
  | { type: 'uiPreferencesChanged'; payload: { showDeveloperDetails: boolean; architecturalMode: boolean } }
  | { type: 'approvalResolved'; payload: { approvalId: string } }
  | { type: 'executionModeChanged'; payload: { yolo: boolean } }
  | { type: 'skillsDrawerChanged'; payload: { open: boolean } }
  | { type: 'lightboxChanged'; payload: { image: string | null } }
  | { type: 'undoRequested'; payload: Record<string, never> }
  | { type: 'chatCleared'; payload: Record<string, never> };

export function createInitialState(): AppState {
  return {
    locale: typeof navigator !== 'undefined' && /^zh\b/i.test(navigator.language) ? 'zh-CN' : 'en',
    mcpBridge: { running: false, autoStart: true }, magpieGateway: null, theme: 'system',
    settings: { hasApiKey: false, providerKind: 'OpenAiCompatible', baseUrl: 'https://api.openai.com/v1', modelId: '', showDeveloperDetails: false, architecturalMode: true },
    models: [], skills: [], yolo: false, documentName: '', units: '',
    messages: [], tools: [], approvals: [], plan: [],
    diff: { created: [], modified: [], deleted: [] },
    metrics: { inputTokens: null, outputTokens: null, cachedInputTokens: null, callsWithUsage: 0, callsWithoutUsage: 0, wallTimeMs: 0 },
    constraints: [], constraintsUnavailable: false, connectionTest: null,
    busy: false, documentId: '', canUndoLastTurn: false, sessionRestored: false, skillsDrawerOpen: false, lightboxImage: null,
    selection: emptySelection(), includeSelection: true, parametricMode: false,
    activeTab: 'chat', ghWorkbench: null, ghSkillSaved: null, ghExplanation: null, ghTidyState: 'stale',
    markupCapturePendingDocumentId: null, markupCapture: null, markupDraft: null, activeParameterCardIds: [], designOptionSets: {},
  };
}

function emptySelection(): SelectionSummary {
  return { count: 0, objectIds: [], truncated: false, geometryCountsByType: {}, layerNames: [] };
}

function copySelection(value: SelectionSummary): SelectionSummary {
  return {
    count: value.count, objectIds: value.objectIds.slice(0, 64), truncated: value.truncated || value.count > 64,
    geometryCountsByType: Object.fromEntries(Object.entries(value.geometryCountsByType)), layerNames: value.layerNames.slice(0, 64),
    ...(value.boundingBoxMinMaxM ? { boundingBoxMinMaxM: [...value.boundingBoxMinMaxM] } : {}),
  };
}

function copySettings(value: SettingsSummary): SettingsSummary {
  // Explicit field projection prevents accidental credential propagation from a host.
  const result: SettingsSummary = {
    hasApiKey: value.hasApiKey, providerKind: value.providerKind, baseUrl: value.baseUrl, modelId: value.modelId,
  };
  if (value.maskedKeyHint !== undefined) result.maskedKeyHint = value.maskedKeyHint;
  if (typeof value.showDeveloperDetails === 'boolean') result.showDeveloperDetails = value.showDeveloperDetails;
  if (typeof value.architecturalMode === 'boolean') result.architecturalMode = value.architecturalMode;
  if (value.autoStartMcpBridge !== undefined) result.autoStartMcpBridge = value.autoStartMcpBridge;
  if (isOAuthProfile(value.oauthProfile)) result.oauthProfile = { ...value.oauthProfile };
  if (isOAuthStatus(value.oauthStatus)) result.oauthStatus = { ...value.oauthStatus };
  if (typeof value.magpieFollowing === 'boolean') result.magpieFollowing = value.magpieFollowing;
  return result;
}

function copyPlan(plan: PlanStep[]): PlanStep[] {
  return plan.map(step => ({ id: step.id, title: step.title, status: step.status }));
}

function copyMessage(message: ChatMessage): ChatMessage {
  const result: ChatMessage = { id: message.id, role: message.role, text: message.text };
  if (message.isError !== undefined) result.isError = message.isError;
  if (isViewportImage(message.viewportImage)) result.viewportImage = message.viewportImage;
  if (message.plan !== undefined) result.plan = copyPlan(message.plan);
  if (message.designOptions !== undefined && isDesignOptions(message.designOptions)) result.designOptions = copyDesignOptions(message.designOptions);
  if (message.parameterControls !== undefined) result.parameterControls = copyControls(message.parameterControls);
  return result;
}

function copyControls(card: ParameterControls): ParameterControls {
  return { cardId: card.cardId, title: card.title, targetKind: card.targetKind, targetId: card.targetId,
    ...(card.documentId !== undefined ? { documentId: card.documentId } : {}),
    controls: card.controls.map(({ name, label, min, max, step, value, unit, kind }) => ({ name, label, min, max, step, value,
      ...(unit !== undefined ? { unit } : {}), ...(kind !== undefined ? { kind } : {}) })),
  };
}

function currentCard(state: AppState, card: ParameterControls): boolean {
  return !!state.documentId && card.documentId === state.documentId;
}

function withoutWorkbenchControls(workbench: GhWorkbenchState | null): GhWorkbenchState | null {
  if (!workbench) return null;
  const { controlsCard: _card, ...snapshot } = workbench;
  return snapshot;
}

function copyWorkbench(value: GhWorkbenchState): GhWorkbenchState {
  return {
    available: value.available, ...(value.documentId ? { documentId: value.documentId } : {}),
    ...(value.ghDocumentId ? { ghDocumentId: value.ghDocumentId } : {}),
    ...(value.documentName !== undefined ? { documentName: value.documentName } : {}),
    stages: value.stages.map(({ id, title, colorHex }) => ({ id, title, colorHex })),
    nodes: value.nodes.map(({ guid, name, nickName, stageId, x, y, health, solveTimeMs, treeBadges, diagnosticMessage, upstreamGuids }) => ({
      guid, name, nickName, stageId, x, y, health, treeBadges: [...treeBadges], upstreamGuids: [...upstreamGuids],
      ...(solveTimeMs !== undefined ? { solveTimeMs } : {}), ...(diagnosticMessage !== undefined ? { diagnosticMessage } : {}),
    })),
    wires: value.wires.map(({ fromGuid, toGuid, treeModifier }) => ({ fromGuid, toGuid, ...(treeModifier !== undefined ? { treeModifier } : {}) })),
    groupedControls: value.groupedControls.map(({ stageId, stageTitle, controls }) => ({ stageId, stageTitle,
      controls: controls.map(({ name, label, min, max, step, value: current, unit, kind }) => ({ name, label, min, max, step, value: current,
        ...(unit !== undefined ? { unit } : {}), ...(kind !== undefined ? { kind } : {}) })),
    })),
    ...(value.metrics ? { metrics: { solveTotalMs: value.metrics.solveTotalMs, errorCount: value.metrics.errorCount,
      warningCount: value.metrics.warningCount, ...(value.metrics.gfaM2 !== undefined ? { gfaM2: value.metrics.gfaM2 } : {}),
      ...(value.metrics.wwrPct !== undefined ? { wwrPct: value.metrics.wwrPct } : {}) } } : {}),
    bakeTargetGuids: [...value.bakeTargetGuids], ...(value.controlsCard ? { controlsCard: copyControls(value.controlsCard) } : {}),
    ...(value.previewOnly !== undefined ? { previewOnly: value.previewOnly } : {}),
  };
}

function withCard(state: AppState, message: ChatMessage): AppState {
  const card = message.parameterControls!;
  if (!currentCard(state, card)) return state;
  const previous = state.messages.find(item => item.parameterControls && item.parameterControls.documentId === card.documentId &&
    item.parameterControls.targetKind === card.targetKind && item.parameterControls.targetId === card.targetId);
  // A refreshed host capability replaces its target's old view, preserving the conversation position.
  const updated = previous ? { ...message, id: previous.id } : message;
  const previousId = previous?.parameterControls?.cardId;
  const active = [...state.activeParameterCardIds.filter(id => id !== previousId && id !== card.cardId), card.cardId].slice(-16);
  const workbench = state.ghWorkbench;
  return { ...state, messages: upsert(state.messages, updated, item => item.id === updated.id), activeParameterCardIds: active,
    ...(workbench?.available && card.targetKind === 'Grasshopper' && card.targetId === workbench.ghDocumentId
      ? { ghWorkbench: { ...workbench, controlsCard: card } } : {}),
  };
}

function withOptions(state: AppState, payload: DesignOptionSetPayload, message?: ChatMessage): AppState {
  if (!isDesignOptions(payload) || !state.documentId || payload.documentId !== state.documentId) return state;
  const previous = state.designOptionSets[payload.setId];
  if (previous?.resolution === 'Committed' || previous?.resolution === 'Discarded') return state;
  if (previous?.isResolved && !payload.isResolved) return state;
  const card = copyDesignOptions(payload);
  const old = state.messages.find(item => item.designOptions?.setId === card.setId);
  const next: ChatMessage = { ...(message ?? { id: `options-${card.setId}`, role: 'assistant', text: '' }),
    id: old?.id ?? message?.id ?? `options-${card.setId}`, designOptions: card };
  return { ...state, designOptionSets: { ...state.designOptionSets, [card.setId]: card }, messages: upsert(state.messages, next, item => item.id === next.id) };
}

function staleOptions(state: AppState): Pick<AppState, 'messages' | 'designOptionSets'> {
  const stale = (card: DesignOptionSetPayload): DesignOptionSetPayload => {
    if (card.isResolved) return card;
    const { activeOptionId: _active, ...rest } = card;
    return { ...rest, isResolved: true, resolution: 'Stale' };
  };
  return { designOptionSets: Object.fromEntries(Object.entries(state.designOptionSets).map(([id, card]) => [id, stale(card)])),
    messages: state.messages.map(message => message.designOptions ? { ...message, designOptions: stale(message.designOptions) } : message) };
}

function upsert<T>(items: T[], value: T, matches: (item: T) => boolean): T[] {
  const index = items.findIndex(matches);
  return index < 0 ? [...items, value] : items.map((item, itemIndex) => itemIndex === index ? value : item);
}

/** Pure projection of events and local actions; credentials are never a state field. */
export function reducer(state: AppState, action: StoreAction): AppState {
  switch (action.type) {
    case 'mcpBridgeStatus': case 'mcpBridgeStatusUpdated':
      return isMcpBridgeStatus(action.payload) ? { ...state, mcpBridge: copyMcpBridgeStatus(action.payload),
        settings: { ...state.settings, autoStartMcpBridge: action.payload.autoStart } } : state;
    case 'magpieGatewayProbed':
      return isMagpieGatewayProbe(action.payload) ? { ...state, magpieGateway: { ...copyMagpieGatewayProbe(action.payload), requestId: action.requestId } } : state;
    case 'hydrated': {
      const payload = action.payload;
      const reset = state.documentId !== payload.documentId || payload.sessionSummary !== undefined;
      const base = reset ? { ...state, ...createInitialState(), skillsDrawerOpen: state.skillsDrawerOpen, includeSelection: state.includeSelection,
        parametricMode: state.parametricMode, activeTab: state.activeTab } : state;
      const restored = payload.sessionSummary?.map((entry, index) => ({ id: `restored-${index}`, role: entry.role, text: entry.text }));
      return {
        ...base, ...(restored ? { messages: restored, sessionRestored: restored.length > 0 } : {}), locale: payload.locale, settings: copySettings(payload.settingsSummary),
        mcpBridge: payload.mcpBridge ? copyMcpBridgeStatus(payload.mcpBridge) : { ...state.mcpBridge, autoStart: payload.settingsSummary.autoStartMcpBridge ?? true },
        magpieGateway: state.magpieGateway,
        theme: payload.theme ?? 'system',
        models: payload.models.map(model => ({ id: model.id, displayName: model.displayName, providerKind: model.providerKind,
          ...(model.group !== undefined ? { group: model.group } : {}), ...(model.strategy !== undefined ? { strategy: model.strategy } : {}) })),
        skills: payload.skills.map(skill => ({
          id: skill.id, slashCommand: skill.slashCommand, name: skill.name, nameZh: skill.nameZh,
          description: skill.description, descriptionZh: skill.descriptionZh, scope: skill.scope,
          category: skill.category ?? 'general', enabled: skill.enabled !== false, alwaysOn: skill.alwaysOn === true,
        })),
        yolo: payload.yolo, documentName: payload.documentName, units: payload.units,
        documentId: payload.documentId, canUndoLastTurn: payload.canUndoLastTurn,
        constraintsUnavailable: payload.constraintsUnavailable === true,
        constraints: payload.constraintsUnavailable ? [] : payload.constraints?.map(row => ({ ...row })) ?? base.constraints,
        selection: payload.selection ? copySelection(payload.selection) : emptySelection(),
      };
    }
    case 'skillsUpdated':
      return { ...state, canUndoLastTurn: false, skills: action.payload.skills.map(skill => ({
        id: skill.id, slashCommand: skill.slashCommand, name: skill.name, nameZh: skill.nameZh,
        description: skill.description, descriptionZh: skill.descriptionZh, scope: skill.scope,
        category: skill.category ?? 'general', enabled: skill.enabled !== false, alwaysOn: skill.alwaysOn === true,
      })) };
    case 'constraintsUpdated':
      return state.documentId === action.payload.documentId ? { ...state, constraintsUnavailable: action.payload.constraintsUnavailable === true, constraints: action.payload.constraintsUnavailable ? [] : action.payload.constraints.map(row => ({ ...row })) } : state;
    case 'connectionTested':
      return isConnectionTested(action.payload) ? { ...state, connectionTest: { ...action.payload,
        ...(action.payload.models ? { models: action.payload.models.map(copyModel) } : {}), requestId: action.requestId } } : state;
    case 'selectionChanged':
      return { ...state, selection: copySelection(action.payload.selection) };
    case 'selectionInclusionChanged':
      return { ...state, includeSelection: action.payload.includeSelection };
    case 'parametricModeChanged':
      return { ...state, parametricMode: action.payload.enabled };
    case 'activeTabChanged':
      return { ...state, activeTab: action.payload.tab };
    case 'markupCaptureRequested':
      return !state.busy && !!state.documentId && action.payload.documentId === state.documentId
        ? { ...state, markupCapturePendingDocumentId: state.documentId, markupCapture: null, lightboxImage: null, skillsDrawerOpen: false } : state;
    case 'markupCaptured': {
      const capture = action.payload;
      if (state.busy || !state.documentId || capture.documentId !== state.documentId || !capture.captureId ||
          state.markupCapturePendingDocumentId !== state.documentId || !isMarkupImage(capture.imageDataUrl)) return state;
      return { ...state, markupCapturePendingDocumentId: null, markupDraft: null, markupCapture: {
        captureId: capture.captureId, documentId: state.documentId, cameraSummary: capture.cameraSummary,
        viewportName: capture.viewportName, imageDataUrl: capture.imageDataUrl,
      } };
    }
    case 'markupCaptureCancelled':
      return { ...state, markupCapturePendingDocumentId: null, markupCapture: null };
    case 'markupAttached': {
      const draft = action.payload; const capture = state.markupCapture;
      if (!capture || draft.documentId !== state.documentId || draft.markupCaptureId !== capture.captureId ||
          draft.cameraSummary !== capture.cameraSummary || draft.markupNote.length > 2048 || !isMarkupImage(draft.annotatedViewportImage)) return state;
      return { ...state, markupCapture: null, markupCapturePendingDocumentId: null,
        markupDraft: { annotatedViewportImage: draft.annotatedViewportImage, cameraSummary: capture.cameraSummary,
          markupNote: draft.markupNote, markupCaptureId: capture.captureId, documentId: capture.documentId, viewportName: capture.viewportName } };
    }
    case 'markupRemoved':
      return { ...state, markupDraft: null };
    case 'promptSubmitted':
      return { ...state, ...staleOptions(state), activeParameterCardIds: [], ghExplanation: null, ghTidyState: 'stale', ghWorkbench: withoutWorkbenchControls(state.ghWorkbench), markupCapture: null, markupCapturePendingDocumentId: null,
        markupDraft: action.payload.markupCaptureId === state.markupDraft?.markupCaptureId ? null : state.markupDraft };
    case 'spatialInteractionsCleared':
      return action.payload.documentId === state.documentId
        ? { ...state, ...staleOptions(state), markupCapturePendingDocumentId: null, markupCapture: null, markupDraft: null, activeParameterCardIds: [], ghExplanation: null, ghTidyState: 'stale', ghWorkbench: withoutWorkbenchControls(state.ghWorkbench) } : state;
    case 'designOptionsUpdated':
      return withOptions(state, action.payload);
    case 'parameterControls':
      return withCard(state, { id: `parameters-${action.payload.cardId}`, role: 'assistant', text: '', parameterControls: copyControls(action.payload) });
    case 'ghWorkbenchUpdated': {
      const incoming = action.payload.state;
      if (incoming.documentId !== undefined && incoming.documentId !== state.documentId) return state;
      const snapshot = copyWorkbench(incoming);
      const card = snapshot.controlsCard;
      const validCard = snapshot.available && card && currentCard(state, card) && card.targetKind === 'Grasshopper' && card.targetId === snapshot.ghDocumentId;
      const previousCard = state.ghWorkbench?.controlsCard;
      const active = state.activeParameterCardIds.filter(id => id !== previousCard?.cardId && id !== card?.cardId);
      return { ...state, ghExplanation: null, ghTidyState: !snapshot.available || snapshot.previewOnly || snapshot.documentId !== state.documentId || card && !validCard ? 'stale' :
          state.ghTidyState === 'pending' && state.ghWorkbench?.ghDocumentId === snapshot.ghDocumentId ? 'pending' : 'ready', ghWorkbench: validCard ? snapshot : withoutWorkbenchControls(snapshot),
        activeParameterCardIds: validCard ? [...active, card.cardId].slice(-16) : active,
        ghSkillSaved: state.ghWorkbench?.ghDocumentId === snapshot.ghDocumentId ? state.ghSkillSaved : null,
      };
    }
    case 'ghTidyRequested':
      return state.ghTidyState === 'ready' && !state.busy && state.ghWorkbench?.available && state.ghWorkbench.documentId === state.documentId &&
        state.ghWorkbench.ghDocumentId === action.payload.ghDocumentId ? { ...state, ghTidyState: 'pending', ghExplanation: null } : state;
    case 'ghTidyRejected':
      return state.ghTidyState === 'pending' && state.ghWorkbench?.ghDocumentId === action.payload.ghDocumentId
        ? { ...state, ghTidyState: 'stale', ghExplanation: action.payload.message ?? null } : state;
    case 'ghCanvasExplained':
      return state.ghTidyState === 'pending' && state.ghWorkbench?.available && state.ghWorkbench.documentId === state.documentId &&
        state.ghWorkbench.ghDocumentId === action.payload.ghDocumentId ? { ...state, ghTidyState: 'ready', ghExplanation: action.payload.markdownSummary } : state;
    case 'ghSkillSaved': {
      const { ok, slug, skillPath, message } = action.payload;
      return { ...state, ghSkillSaved: { ok, message, ...(slug !== undefined ? { slug } : {}), ...(skillPath !== undefined ? { skillPath } : {}) } };
    }
    case 'streamDelta': {
      const { messageId, textDelta } = action.payload;
      const existing = state.messages.find(message => message.id === messageId);
      const message: ChatMessage = existing
        ? { ...existing, text: existing.text + textDelta }
        : { id: messageId, role: 'assistant', text: textDelta };
      return { ...state, messages: upsert(state.messages, message, item => item.id === messageId) };
    }
    case 'messageCommitted': {
      const message = copyMessage(action.payload.message);
      if (message.designOptions) return withOptions(state, message.designOptions, message);
      if (message.parameterControls && !currentCard(state, message.parameterControls)) return state;
      const base = message.parameterControls ? withCard(state, message) : { ...state, messages: upsert(state.messages, message, item => item.id === message.id) };
      return {
        ...base,
        plan: message.plan === undefined ? state.plan : copyPlan(message.plan),
      };
    }
    case 'toolActivity': {
      const { toolCallId, name, status, summary, viewportImage } = action.payload;
      const image = isViewportImage(viewportImage) ? { viewportImage } : {};
      return { ...state, tools: upsert(state.tools, { toolCallId, name, status, summary, ...image }, item => item.toolCallId === toolCallId) };
    }
    case 'approvalRequested': {
      const { approvalId, kind, title, description, nonBypassable } = action.payload;
      return { ...state, approvals: upsert(state.approvals, { approvalId, kind, title, description, nonBypassable }, item => item.approvalId === approvalId) };
    }
    case 'approvalResolved':
      return { ...state, approvals: state.approvals.filter(approval => approval.approvalId !== action.payload.approvalId) };
    case 'diffUpdated':
      return {
        ...state, diff: {
          created: action.payload.created.map(({ objectId, label }) => ({ objectId, label })),
          modified: action.payload.modified.map(({ objectId, label }) => ({ objectId, label })),
          deleted: action.payload.deleted.map(({ objectId, label }) => ({ objectId, label })),
        },
      };
    case 'metricsUpdated': {
      const { inputTokens, outputTokens, cachedInputTokens, callsWithUsage, callsWithoutUsage, wallTimeMs } = action.payload;
      return { ...state, metrics: { inputTokens, outputTokens, cachedInputTokens, callsWithUsage, callsWithoutUsage, wallTimeMs } };
    }
    case 'runStateChanged': {
      const { outcome: _previousOutcome, ...next } = state;
      if (!action.payload.busy && next.ghTidyState === 'pending') next.ghTidyState = 'ready';
      return action.payload.outcome === undefined
        ? { ...next, busy: action.payload.busy, canUndoLastTurn: !action.payload.busy && action.payload.canUndoLastTurn }
        : { ...next, busy: action.payload.busy, outcome: action.payload.outcome, canUndoLastTurn: !action.payload.busy && action.payload.canUndoLastTurn };
    }
    case 'skillsDrawerChanged':
      return { ...state, skillsDrawerOpen: action.payload.open, lightboxImage: null };
    case 'lightboxChanged':
      return { ...state, lightboxImage: isViewportImage(action.payload.image) ? action.payload.image : null, skillsDrawerOpen: false };
    case 'undoRequested':
      return { ...state, ...staleOptions(state), canUndoLastTurn: false, activeParameterCardIds: [], ghExplanation: null, ghTidyState: 'stale', ghWorkbench: withoutWorkbenchControls(state.ghWorkbench), markupCapture: null, markupDraft: null, markupCapturePendingDocumentId: null };
    case 'localeChanged':
      return { ...state, locale: action.payload.locale };
    case 'themeChanged':
      return { ...state, theme: action.payload.theme };
    case 'uiPreferencesChanged':
      return { ...state, settings: { ...state.settings, ...action.payload } };
    case 'executionModeChanged':
      return { ...state, yolo: action.payload.yolo };
    case 'chatCleared':
      return {
        ...createInitialState(), locale: state.locale, theme: state.theme, settings: state.settings, models: state.models,
        mcpBridge: state.mcpBridge, magpieGateway: state.magpieGateway,
        skills: state.skills, yolo: state.yolo, documentName: state.documentName, documentId: state.documentId, units: state.units,
        constraints: state.constraints, constraintsUnavailable: state.constraintsUnavailable, selection: state.selection, includeSelection: state.includeSelection, parametricMode: state.parametricMode,
      };
  }
}

export function createStore(initialState: AppState = createInitialState()) {
  let state = initialState;
  const listeners = new Set<(state: AppState) => void>();
  return {
    getState: (): AppState => state,
    dispatch(action: StoreAction): void {
      state = reducer(state, action);
      for (const listener of listeners) listener(state);
    },
    subscribe(listener: (state: AppState) => void): () => void {
      listeners.add(listener);
      return () => { listeners.delete(listener); };
    },
  };
}
