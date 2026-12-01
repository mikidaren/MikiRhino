export type Locale = 'en' | 'zh-CN';

export interface SettingsSummary {
  hasApiKey: boolean;
  maskedKeyHint?: string;
  providerKind: string;
  baseUrl: string;
  modelId: string;
}

export interface ModelDescriptor {
  id: string;
  displayName: string;
  providerKind: string;
}

export interface SkillMetadata {
  id: string;
  slashCommand: string;
  name: string;
  nameZh: string;
  description: string;
  descriptionZh: string;
  scope: 'BuiltIn' | 'UserGlobal' | 'ProjectLocal';
}

export interface PlanStep {
  id: string;
  title: string;
  status: 'pending' | 'running' | 'done' | 'error';
}

export interface ChatMessage {
  id: string;
  role: 'user' | 'assistant' | 'system';
  text: string;
  isError?: boolean;
  plan?: PlanStep[];
  viewportImage?: string;
}

export interface SessionSummary { role: 'user' | 'assistant'; text: string }

export interface SelectionSummary {
  count: number;
  objectIds: string[];
  truncated: boolean;
  geometryCountsByType: Record<string, number>;
  layerNames: string[];
  boundingBoxMinMaxM?: number[];
}

export interface Approval {
  approvalId: string;
  kind: 'ToolWrite' | 'DesignBasis' | 'DestructiveChange' | 'EndpointSwitch';
  title: string;
  description: string;
  nonBypassable: boolean;
}

export interface DiffItem {
  objectId: string;
  label: string;
}

export interface ToolActivity {
  toolCallId: string;
  name: string;
  status: 'running' | 'done' | 'error';
  summary: string;
  viewportImage?: string;
}

export interface Metrics {
  inputTokens: number | null;
  outputTokens: number | null;
  cachedInputTokens: number | null;
  callsWithUsage: number;
  callsWithoutUsage: number;
  wallTimeMs: number;
}

export interface ObjectDiff {
  created: DiffItem[];
  modified: DiffItem[];
  deleted: DiffItem[];
}

export type UiToHostRequest =
  | { type: 'ready'; payload: Record<string, never> }
  | { type: 'sendPrompt'; payload: { text: string; slashCommand?: string; architecturalMode: boolean; includeSelection?: boolean; documentId?: string } }
  | { type: 'stopRun'; payload: Record<string, never> }
  | { type: 'newChat'; payload: Record<string, never> }
  | { type: 'setExecutionMode'; payload: { yolo: boolean } }
  | { type: 'resolveApproval'; payload: { approvalId: string; approved: boolean; mode?: 'preview' | 'apply' } }
  | { type: 'focusObject'; payload: { objectId: string } }
  | { type: 'focusSelection'; payload: { documentId: string } }
  | { type: 'clearSelection'; payload: { documentId: string } }
  | { type: 'previewDiff'; payload: { enabled: boolean } }
  | { type: 'saveSettings'; payload: { providerKind: string; baseUrl: string; modelId: string; apiKey?: string; locale: Locale } }
  | { type: 'undoLastTurn'; payload: Record<string, never> }
  | { type: 'reloadSkills'; payload: Record<string, never> }
  | { type: 'refreshModels'; payload: Record<string, never> };

export type HostToUiEvent =
  | { type: 'hydrated'; payload: { locale: Locale; settingsSummary: SettingsSummary; models: ModelDescriptor[]; skills: SkillMetadata[]; yolo: boolean; documentName: string; units: string; canUndoLastTurn: boolean; documentId: string; sessionSummary?: SessionSummary[]; selection?: SelectionSummary } }
  | { type: 'selectionChanged'; payload: { selection: SelectionSummary } }
  | { type: 'streamDelta'; payload: { messageId: string; textDelta: string } }
  | { type: 'messageCommitted'; payload: { message: ChatMessage } }
  | { type: 'toolActivity'; payload: ToolActivity }
  | { type: 'approvalRequested'; payload: Approval }
  | { type: 'diffUpdated'; payload: ObjectDiff }
  | { type: 'metricsUpdated'; payload: Metrics }
  | { type: 'runStateChanged'; payload: { busy: boolean; outcome?: string; canUndoLastTurn: boolean } };

/** All messages crossing the WebView boundary use this envelope. */
export interface BridgeEnvelope {
  kind: 'request' | 'event' | 'response';
  id: string;
  type: string;
  payload: unknown;
}

export type SendRequest = (request: UiToHostRequest) => void;
