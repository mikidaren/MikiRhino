import type { ConnectionTested, ModelDescriptor, OAuthProfile, OAuthStatus } from './protocol';

const object = (value: unknown): value is Record<string, unknown> => typeof value === 'object' && value !== null && !Array.isArray(value);
const only = (value: Record<string, unknown>, ...keys: string[]) => Object.keys(value).every(key => keys.includes(key));
const text = (value: unknown, max: number, empty = false): value is string => typeof value === 'string' && value.length <= max &&
  (empty || value.trim().length > 0) && !/[\u0000-\u001f\u007f]/u.test(value);
function https(value: unknown, max = 4096): value is string {
  if (!text(value, max) || value.trim() !== value || value.includes('\\')) return false;
  try { const url = new URL(value); return url.protocol === 'https:' && !url.username && !url.password && !url.search && !url.hash; }
  catch { return false; }
}
export function isOAuthProfile(value: unknown): value is OAuthProfile {
  return object(value) && only(value, 'providerId', 'authorizationEndpoint', 'tokenEndpoint', 'clientId', 'scope', 'apiBaseUrl') &&
    text(value.providerId, 128) && https(value.authorizationEndpoint) && https(value.tokenEndpoint) && text(value.clientId, 1024) &&
    text(value.scope, 2048, true) && (value.apiBaseUrl === undefined || https(value.apiBaseUrl, 2048));
}
export function isOAuthStatus(value: unknown): value is OAuthStatus {
  return object(value) && only(value, 'configured', 'signedIn', 'accountLabel', 'signingIn') && typeof value.configured === 'boolean' &&
    typeof value.signedIn === 'boolean' && (value.accountLabel === undefined || text(value.accountLabel, 256)) &&
    (value.signingIn === undefined || typeof value.signingIn === 'boolean') &&
    (!value.signedIn || value.configured) && (value.signingIn !== true || value.configured);
}
export function isModelDescriptor(value: unknown): value is ModelDescriptor {
  return object(value) && only(value, 'id', 'displayName', 'providerKind', 'group', 'strategy') &&
    text(value.id, 256) && text(value.displayName, 256) && text(value.providerKind, 64) &&
    (value.group === undefined || text(value.group, 256, true)) && (value.strategy === undefined || text(value.strategy, 256, true));
}
export function isConnectionTested(value: unknown): value is ConnectionTested {
  return object(value) && only(value, 'ok', 'latencyMs', 'modelCount', 'message', 'models') && typeof value.ok === 'boolean' &&
    Number.isSafeInteger(value.latencyMs) && Number(value.latencyMs) >= 0 && Number.isSafeInteger(value.modelCount) &&
    Number(value.modelCount) >= 0 && text(value.message, 256) && (value.models === undefined || Array.isArray(value.models) &&
      value.models.length <= 4096 && value.models.every(isModelDescriptor));
}
export function copyModel(value: ModelDescriptor): ModelDescriptor {
  return { id: value.id, displayName: value.displayName, providerKind: value.providerKind,
    ...(value.group !== undefined ? { group: value.group } : {}), ...(value.strategy !== undefined ? { strategy: value.strategy } : {}) };
}
