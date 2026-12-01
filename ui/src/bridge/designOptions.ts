import type { DesignOptionSetPayload } from './protocol';
import { isMarkupImage } from './markupImage';

const record = (v: unknown): v is Record<string, unknown> => !!v && typeof v === 'object' && !Array.isArray(v);
const only = (v: Record<string, unknown>, ...keys: string[]) => Object.keys(v).every(key => keys.includes(key));
const text = (v: unknown, limit: number, empty = false): v is string => typeof v === 'string' && v.length <= limit && (empty || v.trim().length > 0) && !/[\u0000-\u0008\u000b\u000c\u000e-\u001f\u007f]/u.test(v);
const id = (v: unknown): v is string => typeof v === 'string' && /^[a-zA-Z0-9][a-zA-Z0-9_-]{0,127}$/u.test(v) && !['__proto__', 'prototype', 'constructor'].includes(v);
const finite = (v: unknown) => typeof v === 'number' && Number.isFinite(v);
const nonnegative = (v: unknown) => finite(v) && (v as number) >= 0;
const safeKey = (v: string, max: number) => text(v, max) && !['__proto__', 'prototype', 'constructor'].includes(v);
const crcTable = Uint32Array.from({ length: 256 }, (_, index) => {
  let value = index;
  for (let bit = 0; bit < 8; bit++) value = (value >>> 1) ^ ((value & 1) ? 0xedb88320 : 0);
  return value;
});

/** Host validates decompression too. Check bounded dimensions, complete chunks and CRC before browser image loading. */
export function isOptionThumbnail(value: unknown): value is string {
  if (typeof value !== 'string' || value.length > 1024 * 1024 || !isMarkupImage(value)) return false;
  try {
    const bytes = atob(value.slice('data:image/png;base64,'.length));
    const uint = (offset: number) => (bytes.charCodeAt(offset) * 0x1000000 + (bytes.charCodeAt(offset + 1) << 16) +
      (bytes.charCodeAt(offset + 2) << 8) + bytes.charCodeAt(offset + 3)) >>> 0;
    let image = false; let header = false; let imageEnded = false;
    for (let offset = 8; offset <= bytes.length - 12;) {
      const length = uint(offset); if (length > bytes.length - offset - 12) return false;
      const type = bytes.slice(offset + 4, offset + 8);
      let crc = 0xffffffff;
      for (let i = offset + 4; i < offset + 8 + length; i++) {
        crc = (crc >>> 8) ^ crcTable[(crc ^ bytes.charCodeAt(i)) & 255];
      }
      if ((~crc >>> 0) !== uint(offset + 8 + length)) return false;
      if (!header && type !== 'IHDR') return false;
      if (type === 'IHDR') { if (header || length !== 13) return false; header = true; }
      else if (type === 'IDAT') { if (imageEnded) return false; image = true; }
      else if (type === 'IEND') return image && length === 0 && offset + 12 === bytes.length;
      else { if (type !== 'PLTE' && (type.charCodeAt(0) & 32) === 0) return false; if (image) imageEnded = true; }
      offset += length + 12;
    }
  } catch { return false; }
  return false;
}

export function isDesignOptions(value: unknown): value is DesignOptionSetPayload {
  if (!record(value) || !only(value, 'setId', 'title', 'activeOptionId', 'isResolved', 'options', 'documentId', 'resolution', 'comparison') ||
      !id(value.setId) || !text(value.title, 256) || typeof value.documentId !== 'string' || !/^[1-9]\d{0,9}$/u.test(value.documentId) ||
      Number(value.documentId) > 0xffffffff || typeof value.isResolved !== 'boolean' ||
      !['Pending', 'Committed', 'Discarded', 'Stale'].includes(String(value.resolution)) || value.isResolved !== (value.resolution !== 'Pending') ||
      !Array.isArray(value.options) || value.options.length < 2 || value.options.length > 4) return false;
  const ids = new Set<string>(); const codes = new Set<string>();
  for (const option of value.options) {
    if (!record(option) || !only(option, 'optionId', 'code', 'title', 'summary', 'thumbnailDataUrl', 'metrics', 'sourceKind', 'targetId', 'parameterValues', 'previewObjectIds') ||
        !id(option.optionId) || ids.has(option.optionId) || typeof option.code !== 'string' || !['A', 'B', 'C', 'D'].includes(option.code) || codes.has(option.code) ||
        !text(option.title, 256) || !text(option.summary, 2048, true) || !id(option.targetId) ||
        option.thumbnailDataUrl !== undefined && !isOptionThumbnail(option.thumbnailDataUrl) || !record(option.metrics)) return false;
    const m = option.metrics;
    if (!only(m, 'gfaM2', 'wwrPct', 'far', 'openBimIssues', 'envelopeCompliant', 'customMetrics') ||
        ['gfaM2', 'wwrPct', 'far'].some(key => m[key] !== undefined && !nonnegative(m[key])) || (m.wwrPct as number) > 100 ||
        m.openBimIssues !== undefined && (!Number.isInteger(m.openBimIssues) || !nonnegative(m.openBimIssues) || (m.openBimIssues as number) > 0x7fffffff) ||
        m.envelopeCompliant !== undefined && typeof m.envelopeCompliant !== 'boolean' || m.customMetrics !== undefined &&
        (!record(m.customMetrics) || Object.keys(m.customMetrics).length > 16 || !Object.entries(m.customMetrics).every(([k, v]) => safeKey(k, 64) && text(v, 256, true)))) return false;
    if (option.sourceKind === 'GrasshopperParameters') {
      if (option.previewObjectIds !== undefined || !record(option.parameterValues) || Object.keys(option.parameterValues).length < 1 ||
          Object.keys(option.parameterValues).length > 32 || !Object.entries(option.parameterValues).every(([k, v]) => safeKey(k, 128) && finite(v))) return false;
    } else if (option.sourceKind === 'RhinoPreviewGeometry') {
      const refs = option.previewObjectIds;
      if (option.parameterValues !== undefined || !Array.isArray(refs) || refs.length < 1 || refs.length > 256 ||
          !refs.every(v => typeof v === 'string' && /^[a-f0-9]{8}-[a-f0-9]{4}-[a-f0-9]{4}-[a-f0-9]{4}-[a-f0-9]{12}$/iu.test(v) && v !== '00000000-0000-0000-0000-000000000000') ||
          new Set(refs.map(v => String(v).toLowerCase())).size !== refs.length) return false;
    } else return false;
    ids.add(option.optionId); codes.add(option.code);
  }
  if ([...codes].sort().join('') !== 'ABCD'.slice(0, value.options.length) ||
      value.activeOptionId !== undefined && !ids.has(String(value.activeOptionId)) || value.resolution === 'Committed' && value.activeOptionId === undefined ||
      ['Discarded', 'Stale'].includes(String(value.resolution)) && value.activeOptionId !== undefined ||
      !record(value.comparison) || !only(value.comparison, 'bestGfaOptionId', 'lowestIssuesOptionId', 'deltas')) return false;
  const comparison = value.comparison;
  if (['bestGfaOptionId', 'lowestIssuesOptionId'].some(key => comparison[key] !== undefined && !ids.has(String(comparison[key]))) ||
      !Array.isArray(comparison.deltas) || comparison.deltas.length !== ids.size) return false;
  const seen = new Set<string>();
  return comparison.deltas.every(delta => {
    if (!record(delta) || !only(delta, 'optionId', 'gfaM2', 'wwrPct', 'far', 'openBimIssues') || !id(delta.optionId) ||
        !ids.has(delta.optionId) || seen.has(delta.optionId) || ['gfaM2', 'wwrPct', 'far'].some(key => delta[key] !== undefined && !finite(delta[key])) ||
        delta.openBimIssues !== undefined && (!Number.isInteger(delta.openBimIssues) || Math.abs(delta.openBimIssues as number) > 0x7fffffff)) return false;
    seen.add(delta.optionId); return true;
  });
}

/** Explicit projection prevents credential/extension fields from entering chat state. */
export function copyDesignOptions(value: DesignOptionSetPayload): DesignOptionSetPayload {
  const optional = <T>(key: string, v: T | undefined) => v === undefined ? {} : { [key]: v };
  return { setId: value.setId, title: value.title, ...optional('activeOptionId', value.activeOptionId), isResolved: value.isResolved,
    documentId: value.documentId, resolution: value.resolution, options: value.options.map(o => ({
      optionId: o.optionId, code: o.code, title: o.title, summary: o.summary, ...optional('thumbnailDataUrl', o.thumbnailDataUrl),
      sourceKind: o.sourceKind, targetId: o.targetId,
      ...optional('parameterValues', o.parameterValues ? Object.fromEntries(Object.entries(o.parameterValues)) : undefined),
      ...optional('previewObjectIds', o.previewObjectIds?.slice()), metrics: {
        ...optional('gfaM2', o.metrics.gfaM2), ...optional('wwrPct', o.metrics.wwrPct), ...optional('far', o.metrics.far),
        ...optional('openBimIssues', o.metrics.openBimIssues), ...optional('envelopeCompliant', o.metrics.envelopeCompliant),
        ...optional('customMetrics', o.metrics.customMetrics ? Object.fromEntries(Object.entries(o.metrics.customMetrics)) : undefined),
      },
    })), comparison: { ...optional('bestGfaOptionId', value.comparison.bestGfaOptionId), ...optional('lowestIssuesOptionId', value.comparison.lowestIssuesOptionId),
      deltas: value.comparison.deltas.map(d => ({ optionId: d.optionId, ...optional('gfaM2', d.gfaM2), ...optional('wwrPct', d.wwrPct),
        ...optional('far', d.far), ...optional('openBimIssues', d.openBimIssues) })),
    } };
}
