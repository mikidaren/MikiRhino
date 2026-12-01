/** Only bounded PNG captures cross this boundary; SVG, HTML, remote and blob URLs are rejected. */
export function isViewportImage(value: unknown): value is string {
  if (typeof value !== 'string' || value.length > 11_184_834 || !value.startsWith('data:image/png;base64,iVBORw0KGgo')) return false;
  const data = value.slice(22);
  return data.length % 4 === 0 && /^[A-Za-z0-9+/]+={0,2}$/.test(data);
}
