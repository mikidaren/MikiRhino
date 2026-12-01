import type {
  Approval, ChatMessage, HostToUiEvent, Locale, Metrics, ModelDescriptor, ObjectDiff,
  PlanStep, SelectionSummary, SettingsSummary, SkillMetadata, ToolActivity,
} from '../bridge/protocol';
import { isViewportImage } from '../bridge/viewportImage';

export interface AppState {
  locale: Locale;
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
  | { type: 'localeChanged'; payload: { locale: Locale } }
  | { type: 'approvalResolved'; payload: { approvalId: string } }
  | { type: 'executionModeChanged'; payload: { yolo: boolean } }
  | { type: 'skillsDrawerChanged'; payload: { open: boolean } }
  | { type: 'lightboxChanged'; payload: { image: string | null } }
  | { type: 'undoRequested'; payload: Record<string, never> }
  | { type: 'chatCleared'; payload: Record<string, never> };

export function createInitialState(): AppState {
  return {
    locale: 'en',
    settings: { hasApiKey: false, providerKind: 'OpenAiCompatible', baseUrl: 'https://api.openai.com/v1', modelId: '' },
    models: [], skills: [], yolo: false, documentName: '', units: '',
    messages: [], tools: [], approvals: [], plan: [],
    diff: { created: [], modified: [], deleted: [] },
    metrics: { inputTokens: null, outputTokens: null, cachedInputTokens: null, callsWithUsage: 0, callsWithoutUsage: 0, wallTimeMs: 0 },
    busy: false, documentId: '', canUndoLastTurn: false, sessionRestored: false, skillsDrawerOpen: false, lightboxImage: null,
    selection: emptySelection(), includeSelection: true,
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
  return result;
}

function upsert<T>(items: T[], value: T, matches: (item: T) => boolean): T[] {
  const index = items.findIndex(matches);
  return index < 0 ? [...items, value] : items.map((item, itemIndex) => itemIndex === index ? value : item);
}

/** Pure projection of events and local actions; credentials are never a state field. */
export function reducer(state: AppState, action: StoreAction): AppState {
  switch (action.type) {
    case 'hydrated': {
      const payload = action.payload;
      const reset = state.documentId !== payload.documentId || payload.sessionSummary !== undefined;
      const base = reset ? { ...state, ...createInitialState(), skillsDrawerOpen: state.skillsDrawerOpen, includeSelection: state.includeSelection } : state;
      const restored = payload.sessionSummary?.map((entry, index) => ({ id: `restored-${index}`, role: entry.role, text: entry.text }));
      return {
        ...base, ...(restored ? { messages: restored, sessionRestored: restored.length > 0 } : {}), locale: payload.locale, settings: copySettings(payload.settingsSummary),
        models: payload.models.map(model => ({ id: model.id, displayName: model.displayName, providerKind: model.providerKind })),
        skills: payload.skills.map(skill => ({
          id: skill.id, slashCommand: skill.slashCommand, name: skill.name, nameZh: skill.nameZh,
          description: skill.description, descriptionZh: skill.descriptionZh, scope: skill.scope,
        })),
        yolo: payload.yolo, documentName: payload.documentName, units: payload.units,
        documentId: payload.documentId, canUndoLastTurn: payload.canUndoLastTurn,
        selection: payload.selection ? copySelection(payload.selection) : emptySelection(),
      };
    }
    case 'selectionChanged':
      return { ...state, selection: copySelection(action.payload.selection) };
    case 'selectionInclusionChanged':
      return { ...state, includeSelection: action.payload.includeSelection };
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
      return {
        ...state, messages: upsert(state.messages, message, item => item.id === message.id),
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
      return action.payload.outcome === undefined
        ? { ...next, busy: action.payload.busy, canUndoLastTurn: !action.payload.busy && action.payload.canUndoLastTurn }
        : { ...next, busy: action.payload.busy, outcome: action.payload.outcome, canUndoLastTurn: !action.payload.busy && action.payload.canUndoLastTurn };
    }
    case 'skillsDrawerChanged':
      return { ...state, skillsDrawerOpen: action.payload.open, lightboxImage: null };
    case 'lightboxChanged':
      return { ...state, lightboxImage: isViewportImage(action.payload.image) ? action.payload.image : null, skillsDrawerOpen: false };
    case 'undoRequested':
      return { ...state, canUndoLastTurn: false };
    case 'localeChanged':
      return { ...state, locale: action.payload.locale };
    case 'executionModeChanged':
      return { ...state, yolo: action.payload.yolo };
    case 'chatCleared':
      return {
        ...createInitialState(), locale: state.locale, settings: state.settings, models: state.models,
        skills: state.skills, yolo: state.yolo, documentName: state.documentName, documentId: state.documentId, units: state.units,
        selection: state.selection, includeSelection: state.includeSelection,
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
