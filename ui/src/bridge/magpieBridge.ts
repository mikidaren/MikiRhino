import type { MagpieGatewayProbe, McpBridgeStatus } from './protocol';

function object(value: unknown): value is Record<string, unknown> { return typeof value === 'object' && value !== null && !Array.isArray(value); }
function only(value: Record<string, unknown>, ...keys: string[]): boolean { return Object.keys(value).every(key => keys.includes(key)); }
function text(value: unknown, max: number): value is string { return typeof value === 'string' && value.length <= max && !/[\u0000-\u001f\u007f]/u.test(value); }
export function isLocalBridgeUrl(value: unknown): value is string {
  if (!text(value, 2048) || !/^https?:\/\/(?:127\.0\.0\.1|localhost|\[::1\])(?::[0-9]{1,5})?(?:\/[^?#]*)?$/iu.test(value)) return false;
  try { const url = new URL(value); return !url.username && !url.password && !url.search && !url.hash && !value.includes('\\'); } catch { return false; }
}
export function isMcpBridgeStatus(value: unknown): value is McpBridgeStatus {
  return object(value) && only(value, 'running', 'autoStart', 'endpointUrl', 'activeDocumentName', 'pid') &&
    typeof value.running === 'boolean' && typeof value.autoStart === 'boolean' &&
    (value.endpointUrl === undefined || isLocalBridgeUrl(value.endpointUrl)) &&
    (value.activeDocumentName === undefined || text(value.activeDocumentName, 4096)) &&
    (value.pid === undefined || Number.isSafeInteger(value.pid) && Number(value.pid) > 0 && Number(value.pid) <= 2147483647) &&
    (!value.running || value.endpointUrl !== undefined && value.pid !== undefined);
}
export function isMagpieGatewayProbe(value: unknown): value is MagpieGatewayProbe {
  return object(value) && only(value, 'reachable', 'normalizedBaseUrl', 'models', 'errorKey', 'modelId', 'following') && typeof value.reachable === 'boolean' &&
    (value.normalizedBaseUrl === '' || isLocalBridgeUrl(value.normalizedBaseUrl)) && Array.isArray(value.models) && value.models.length <= 4096 &&
    value.models.every(model => object(model) && only(model, 'id', 'group', 'strategy') && text(model.id, 256) && model.id.trim().length > 0 &&
      (model.group === undefined || text(model.group, 256)) && (model.strategy === undefined || text(model.strategy, 256))) &&
    (value.modelId === undefined || text(value.modelId, 256)) && (value.following === undefined || typeof value.following === 'boolean') &&
    (value.errorKey === undefined || ['magpie.unsafeEndpoint', 'magpie.unreachable', 'magpie.timeout', 'magpie.responseTooLarge', 'magpie.invalidResponse',
      'magpie.connectionMissing', 'magpie.connectionUnsafePath', 'magpie.connectionTooLarge', 'magpie.connectionInvalid',
      'magpie.connectionReadFailed', 'magpie.invalidApiKey'].includes(String(value.errorKey)));
}
export function copyMcpBridgeStatus(value: McpBridgeStatus): McpBridgeStatus {
  return { running: value.running, autoStart: value.autoStart, ...(value.endpointUrl !== undefined ? { endpointUrl: value.endpointUrl } : {}),
    ...(value.activeDocumentName !== undefined ? { activeDocumentName: value.activeDocumentName } : {}), ...(value.pid !== undefined ? { pid: value.pid } : {}) };
}
export function copyMagpieGatewayProbe(value: MagpieGatewayProbe): MagpieGatewayProbe {
  return { reachable: value.reachable, normalizedBaseUrl: value.normalizedBaseUrl, models: value.models.map(({ id, group, strategy }) => ({ id,
    ...(group !== undefined ? { group } : {}), ...(strategy !== undefined ? { strategy } : {}) })), ...(value.errorKey ? { errorKey: value.errorKey } : {}),
    ...(value.modelId !== undefined ? { modelId: value.modelId } : {}), ...(value.following !== undefined ? { following: value.following } : {}) };
}
