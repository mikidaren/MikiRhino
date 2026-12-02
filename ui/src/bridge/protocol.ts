export type Locale = 'en' | 'zh-CN';
export type ThemePreference = 'system' | 'light' | 'dark';

export interface OAuthProfile {
  providerId: string; authorizationEndpoint: string; tokenEndpoint: string; clientId: string; scope: string; apiBaseUrl?: string;
}
export interface OAuthStatus { configured: boolean; signedIn: boolean; accountLabel?: string; signingIn?: boolean }

export interface SettingsSummary {
  hasApiKey: boolean;
  maskedKeyHint?: string;
  providerKind: string;
  baseUrl: string;
  modelId: string;
  autoStartMcpBridge?: boolean;
  showDeveloperDetails?: boolean;
  architecturalMode?: boolean;
  oauthProfile?: OAuthProfile;
  oauthStatus?: OAuthStatus;
  magpieFollowing?: boolean;
}

export interface ModelDescriptor {
  id: string;
  displayName: string;
  providerKind: string;
  group?: string;
  strategy?: string;
}

export interface McpBridgeStatus { running: boolean; autoStart: boolean; endpointUrl?: string; activeDocumentName?: string; pid?: number }
export interface MagpieGatewayModel { id: string; group?: string; strategy?: string }
export interface MagpieGatewayProbe {
  reachable: boolean; normalizedBaseUrl: string; models: MagpieGatewayModel[];
  modelId?: string; following?: boolean;
  errorKey?: 'magpie.unsafeEndpoint' | 'magpie.unreachable' | 'magpie.timeout' | 'magpie.responseTooLarge' | 'magpie.invalidResponse' |
    'magpie.connectionMissing' | 'magpie.connectionUnsafePath' | 'magpie.connectionTooLarge' | 'magpie.connectionInvalid' |
    'magpie.connectionReadFailed' | 'magpie.invalidApiKey';
}

export interface SkillMetadata {
  id: string;
  slashCommand: string;
  name: string;
  nameZh: string;
  description: string;
  descriptionZh: string;
  scope: 'BuiltIn' | 'UserGlobal' | 'ProjectLocal';
  category?: string;
  enabled?: boolean;
  alwaysOn?: boolean;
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
  parameterControls?: ParameterControls;
  designOptions?: DesignOptionSetPayload;
}

export interface DesignOptionMetrics {
  gfaM2?: number; wwrPct?: number; far?: number; openBimIssues?: number; envelopeCompliant?: boolean;
  customMetrics?: Record<string, string>;
}
export interface DesignOption {
  optionId: string; code: 'A' | 'B' | 'C' | 'D'; title: string; summary: string; thumbnailDataUrl?: string;
  metrics: DesignOptionMetrics; sourceKind: 'GrasshopperParameters' | 'RhinoPreviewGeometry'; targetId: string;
  parameterValues?: Record<string, number>; previewObjectIds?: string[];
}
export interface DesignOptionDelta { optionId: string; gfaM2?: number; wwrPct?: number; far?: number; openBimIssues?: number }
export interface DesignOptionSetPayload {
  setId: string; title: string; activeOptionId?: string; isResolved: boolean; options: DesignOption[]; documentId: string;
  resolution: 'Pending' | 'Committed' | 'Discarded' | 'Stale';
  comparison: { bestGfaOptionId?: string; lowestIssuesOptionId?: string; deltas: DesignOptionDelta[] };
}

export interface ParameterControlItem {
  name: string;
  label: string;
  min: number;
  max: number;
  step: number;
  value: number;
  unit?: string;
  kind?: 'slider' | 'toggle';
}

export interface ParameterControls {
  cardId: string;
  title: string;
  targetKind: 'Grasshopper' | 'PythonSkill';
  targetId: string;
  controls: ParameterControlItem[];
  documentId?: string;
}

export interface MarkupCaptured {
  viewportName: string;
  cameraSummary: string;
  imageDataUrl: string;
  captureId?: string;
  documentId?: string;
}

export interface ApplyParameters {
  cardId: string;
  targetKind: ParameterControls['targetKind'];
  targetId: string;
  values: Record<string, number>;
  commit: boolean;
}

export interface GhWorkbenchStage { id: string; title: string; colorHex: string }
export interface GhWorkbenchNode {
  guid: string; name: string; nickName: string; stageId: string; x: number; y: number;
  health: 'ok' | 'warning' | 'error'; solveTimeMs?: number; treeBadges: string[];
  diagnosticMessage?: string; upstreamGuids: string[];
}
export interface GhWorkbenchWire { fromGuid: string; toGuid: string; treeModifier?: string }
export interface GhStageControlGroup { stageId: string; stageTitle: string; controls: ParameterControlItem[] }
export interface GhWorkbenchMetrics {
  gfaM2?: number; wwrPct?: number; solveTotalMs: number; errorCount: number; warningCount: number;
}
export interface GhWorkbenchState {
  available: boolean; documentId?: string; ghDocumentId?: string; documentName?: string;
  stages: GhWorkbenchStage[]; nodes: GhWorkbenchNode[]; wires: GhWorkbenchWire[];
  groupedControls: GhStageControlGroup[]; metrics?: GhWorkbenchMetrics; bakeTargetGuids: string[];
  /** A host-issued capability; display metadata alone never authorizes parameter updates. */
  controlsCard?: ParameterControls;
  /** The displayed solve is a conduit preview; the native definition still has committed values. */
  previewOnly?: boolean;
}
export interface GhSkillSaved { ok: boolean; slug?: string; skillPath?: string; message: string }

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

export interface DesignConstraint { id: string; label: string; ruleText: string; enabled: boolean; status: 'Unknown' | 'Pass' | 'Fail' }
export interface ConnectionTested { ok: boolean; latencyMs: number; modelCount: number; message: string; models?: ModelDescriptor[] }

export type UiToHostRequest =
  | { type: 'openExternalUrl'; payload: { url: string } }
  | { type: 'saveOAuthProfile'; payload: OAuthProfile }
  | { type: 'oauthLogin' | 'oauthLogout' | 'followMagpie' | 'discardTestCredential'; payload: Record<string, never> }
  | { type: 'setMcpBridgeAutoStart' | 'setMcpBridge'; payload: { autoStart: boolean } }
  | { type: 'startMcpBridge' | 'stopMcpBridge'; payload: Record<string, never> }
  | { type: 'probeMagpieGateway'; requestId?: string; payload: { baseUrl?: string } }
  | { type: 'testConnection'; requestId?: string; payload: { providerKind: string; baseUrl: string; modelId: string; apiKey?: string } }
  | { type: 'updateConstraints'; payload: { documentId: string; constraints: DesignConstraint[]; replaceUnreadable?: boolean } }
  | { type: 'ready'; payload: Record<string, never> }
  | { type: 'sendPrompt'; payload: { text: string; slashCommand?: string; architecturalMode: boolean; includeSelection?: boolean; documentId?: string; annotatedViewportImage?: string; markupNote?: string; cameraSummary?: string; markupCaptureId?: string; parametricMode?: boolean } }
  | { type: 'captureForMarkup'; payload: { width?: number; height?: number; documentId?: string } }
  | { type: 'applyParameters'; payload: ApplyParameters }
  | { type: 'previewDesignOption' | 'commitDesignOption'; payload: { setId: string; optionId: string } }
  | { type: 'discardDesignOptions'; payload: { setId: string } }
  | { type: 'ghInspectWorkbench'; payload: { documentId?: string; ghDocumentId?: string } }
  | { type: 'ghDiagnoseNode'; payload: { ghDocumentId: string; nodeGuid: string } }
  | { type: 'ghTidyCanvas'; payload: { ghDocumentId: string; applyLayout: boolean; renameGenericSliders: boolean } }
  | { type: 'ghBakeOutputs'; payload: { ghDocumentId: string; targetLayer?: string; nodeGuids?: string[] } }
  | { type: 'ghSaveAsSkill'; payload: { ghDocumentId: string; slug: string; name: string; nameZh?: string; description: string } }
  | { type: 'stopRun'; payload: Record<string, never> }
  | { type: 'newChat'; payload: Record<string, never> }
  | { type: 'setExecutionMode'; payload: { yolo: boolean } }
  | { type: 'setThemePreference'; payload: { theme: ThemePreference } }
  | { type: 'resolveApproval'; payload: { approvalId: string; approved: boolean; mode?: 'preview' | 'apply' } }
  | { type: 'focusObject'; payload: { objectId: string } }
  | { type: 'focusSelection'; payload: { documentId: string } }
  | { type: 'clearSelection'; payload: { documentId: string } }
  | { type: 'previewDiff'; payload: { enabled: boolean } }
  | { type: 'saveSettings'; payload: { providerKind: string; baseUrl: string; modelId: string; apiKey?: string; locale: Locale; autoStartMcpBridge?: boolean; theme?: ThemePreference; showDeveloperDetails?: boolean; architecturalMode?: boolean } }
  | { type: 'undoLastTurn'; payload: Record<string, never> }
  | { type: 'reloadSkills'; payload: Record<string, never> }
  | { type: 'setSkillEnabled'; payload: { skillId: string; enabled: boolean } }
  | { type: 'refreshModels'; payload: Record<string, never> };

export type HostToUiEvent =
  | { type: 'skillsUpdated'; payload: { skills: SkillMetadata[] } }
  | { type: 'mcpBridgeStatusUpdated' | 'mcpBridgeStatus'; payload: McpBridgeStatus }
  | { type: 'magpieGatewayProbed'; requestId?: string; payload: MagpieGatewayProbe }
  | { type: 'connectionTested'; requestId?: string; payload: ConnectionTested }
  | { type: 'constraintsUpdated'; payload: { documentId: string; constraints: DesignConstraint[]; constraintsUnavailable?: boolean } }
  | { type: 'hydrated'; payload: { locale: Locale; settingsSummary: SettingsSummary; models: ModelDescriptor[]; skills: SkillMetadata[]; yolo: boolean; documentName: string; units: string; canUndoLastTurn: boolean; documentId: string; sessionSummary?: SessionSummary[]; selection?: SelectionSummary; constraints?: DesignConstraint[]; constraintsUnavailable?: boolean; mcpBridge?: McpBridgeStatus; theme?: ThemePreference } }
  | { type: 'selectionChanged'; payload: { selection: SelectionSummary } }
  | { type: 'markupCaptured'; payload: MarkupCaptured }
  | { type: 'parameterControls'; payload: ParameterControls }
  | { type: 'designOptionsUpdated'; payload: DesignOptionSetPayload }
  | { type: 'ghWorkbenchUpdated'; payload: { state: GhWorkbenchState } }
  | { type: 'ghTidyRejected'; payload: { ghDocumentId: string; message?: string } }
  | { type: 'ghCanvasExplained'; payload: { ghDocumentId: string; applied: boolean; markdownSummary: string; movedCount: number; renamedCount: number; groupCount: number } }
  | { type: 'ghSkillSaved'; payload: GhSkillSaved }
  | { type: 'spatialInteractionsCleared'; payload: { documentId: string } }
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

/** Explicit false means a transport failure; legacy void senders still mean success. */
export type SendRequest = (request: UiToHostRequest) => void | boolean;
