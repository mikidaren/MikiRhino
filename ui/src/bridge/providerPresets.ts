import data from '../../../src/MikiRhino.Core/Configuration/ProviderPresets.json';
import type { SendRequest } from './protocol';

export interface ProviderPreset {
  id: string; label: string; labelZh: string; providerKind: string; defaultBaseUrl: string; suggestedModelId: string;
  requiresApiKey: boolean; category?: 'recommended' | 'global' | 'china' | 'local'; docsUrl?: string;
  authMode?: 'apiKey' | 'magpie' | 'local' | 'oauthOrApiKey'; badge?: string; badgeZh?: string;
}
export const providerPresets = data as ProviderPreset[];
export const magpieGuideUrl = 'https://github.com/mikidaren/Magpie-Rhino';
const externalUrls = new Set([...providerPresets.flatMap(preset => preset.docsUrl ? [preset.docsUrl] : []), magpieGuideUrl]);

/** Match the native allowlist exactly; no scheme, query, fragment or origin substitutions. */
export function isAllowedExternalUrl(value: unknown): value is string {
  if (typeof value !== 'string' || !externalUrls.has(value)) return false;
  try { const url = new URL(value); return url.protocol === 'https:' && !url.username && !url.password && !url.search && !url.hash; }
  catch { return false; }
}
export function openProviderDocs(send: SendRequest, url: string): boolean {
  return isAllowedExternalUrl(url) && send({ type: 'openExternalUrl', payload: { url } }) !== false;
}
