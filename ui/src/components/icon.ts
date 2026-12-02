const paths = {
  settings: 'M9 3h6l1 3 3 1 2 5-2 5-3 1-1 3H9l-1-3-3-1-2-5 2-5 3-1 1-3Z M15 12a3 3 0 1 1-6 0 3 3 0 0 1 6 0Z',
  plus: 'M12 5v14M5 12h14',
  undo: 'M4 9h9a6 6 0 0 1 0 12M8 5 4 9l4 4',
  markup: 'm4 17 13-13 3 3L7 20H4v-3ZM14 7l3 3',
  parametric: 'M6 3v18M18 3v18M3 8h6M15 16h6',
  send: 'M12 19V5m-6 6 6-6 6 6',
  stop: 'M6 6h12v12H6Z',
} as const;

export function setIcon(button: HTMLButtonElement, name: keyof typeof paths): void {
  const svg = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
  svg.setAttribute('viewBox', '0 0 24 24'); svg.setAttribute('width', '18'); svg.setAttribute('height', '18');
  svg.setAttribute('aria-hidden', 'true'); svg.setAttribute('fill', 'none'); svg.setAttribute('stroke', 'currentColor');
  svg.setAttribute('stroke-width', '1.7'); svg.setAttribute('stroke-linecap', 'round'); svg.setAttribute('stroke-linejoin', 'round');
  const path = document.createElementNS(svg.namespaceURI, 'path'); path.setAttribute('d', paths[name]); svg.append(path); button.replaceChildren(svg);
}

/** The same geometric mark is used in the Rhino toolbar, header and welcome screen. */
export function createMikiMark(size: number): SVGSVGElement {
  const ns = 'http://www.w3.org/2000/svg';
  const svg = document.createElementNS(ns, 'svg');
  svg.classList.add('miki-mark'); svg.setAttribute('viewBox', '0 0 48 48');
  svg.setAttribute('width', String(size)); svg.setAttribute('height', String(size)); svg.setAttribute('aria-hidden', 'true');
  const rect = document.createElementNS(ns, 'rect');
  for (const [key, value] of Object.entries({ x: '3', y: '3', width: '42', height: '42', rx: '11', fill: 'var(--mark-bg)', stroke: 'var(--mark-border)' })) rect.setAttribute(key, value);
  const mark = document.createElementNS(ns, 'path');
  for (const [key, value] of Object.entries({ d: 'M13 33V16L24 26L35 16V33', fill: 'none', stroke: 'var(--accent)', 'stroke-width': '3.4', 'stroke-linecap': 'round', 'stroke-linejoin': 'round' })) mark.setAttribute(key, value);
  svg.append(rect, mark); return svg;
}
