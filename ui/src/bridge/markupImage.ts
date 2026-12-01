import { isViewportImage } from './viewportImage';

export const MAX_MARKUP_DATA_URL_LENGTH = 4 * 1024 * 1024;

/** Bound image memory before loading it. The host also validates PNG chunks and decompression. */
export function isMarkupImage(value: unknown): value is string {
  if (typeof value !== 'string' || value.length > MAX_MARKUP_DATA_URL_LENGTH || !isViewportImage(value)) return false;
  try {
    const header = atob(value.slice('data:image/png;base64,'.length, 'data:image/png;base64,'.length + 44));
    if (header.length < 33 || header.slice(12, 16) !== 'IHDR') return false;
    const integer = (offset: number) => ((header.charCodeAt(offset) * 0x1000000) + (header.charCodeAt(offset + 1) << 16)
      + (header.charCodeAt(offset + 2) << 8) + header.charCodeAt(offset + 3));
    const width = integer(16); const height = integer(20);
    return integer(8) === 13 && width >= 1 && width <= 1280 && height >= 1 && height <= 1280;
  } catch { return false; }
}
