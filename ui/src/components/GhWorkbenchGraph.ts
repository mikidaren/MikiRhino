import type { GhWorkbenchNode, GhWorkbenchState } from '../bridge/protocol';
import { t } from '../i18n';

const ns = 'http://www.w3.org/2000/svg';
const width = 204; const height = 144;
const key = (guid: string) => guid.toLowerCase();
function svg<K extends keyof SVGElementTagNameMap>(tag: K, attributes: Record<string, string | number> = {}, text?: string) {
  const element = document.createElementNS(ns, tag);
  for (const [name, value] of Object.entries(attributes)) element.setAttribute(name, String(value));
  if (text !== undefined) element.textContent = text;
  return element;
}
function caption(text: string, limit: number) { return text.length > limit ? `${text.slice(0, limit - 1)}…` : text; }
function pill(parent: SVGElement, x: number, y: number, text: string, className: string, fullText = text) {
  const group = svg('g', { class: className });
  const size = Math.min(width - 20, Math.max(40, text.length * 6.2 + 14));
  group.append(svg('title', {}, fullText), svg('rect', { x, y, width: size, height: 19, rx: 7 }), svg('text', { x: x + 7, y: y + 13 }, text));
  parent.append(group);
}

/** Native SVG only. Every host-provided label enters through textContent. */
export function createGhWorkbenchGraph(select: (guid: string) => void) {
  const element = document.createElement('div'); element.className = 'gh-graph-scroll'; element.tabIndex = 0;
  element.setAttribute('role', 'region');
  const nodes = new Map<string, SVGGElement>(); let signature = '';
  function selected(guid: string | null) {
    for (const [id, node] of nodes) { const active = id === key(guid ?? ''); node.classList.toggle('is-selected', active); node.setAttribute('aria-pressed', String(active)); }
  }
  return {
    element,
    select: selected,
    focus(guid: string) { nodes.get(key(guid))?.focus(); },
    update(state: GhWorkbenchState, selectedGuid: string | null, locale: string) {
      element.setAttribute('aria-label', t('workbench.graphHint'));
      const next = JSON.stringify([state.stages, state.nodes, state.wires, locale]);
      if (next === signature) { selected(selectedGuid); return; }
      signature = next;
      const focused = [...nodes].find(([, node]) => document.activeElement === node)?.[0];
      nodes.clear();
      const stages = state.stages.map(stage => ({ ...stage }));
      for (const node of state.nodes) if (!stages.some(stage => stage.id === node.stageId)) {
        stages.push({ id: node.stageId, title: t('workbench.otherStage'), colorHex: '#a2aaa0' });
      }
      const ordered = [...state.nodes].sort((a, b) => a.x - b.x);
      const minX = state.nodes.length ? Math.min(...state.nodes.map(node => node.x)) : 0;
      const minY = state.nodes.length ? Math.min(...state.nodes.map(node => node.y)) : 0;
      const overlaps = state.nodes.some(node => node.x - minX > 20000 || node.y - minY > 20000) ||
        ordered.some((node, index) => ordered.slice(index + 1).some(other => other.x - node.x < width + 12 && Math.abs(other.y - node.y) < height + 12));
      const positions = new Map<string, { x: number; y: number; node: GhWorkbenchNode }>();
      for (const [stageIndex, stage] of stages.entries()) {
        for (const [index, node] of state.nodes.filter(node => node.stageId === stage.id).entries()) {
          positions.set(key(node.guid), { node, x: overlaps ? 20 + stageIndex * 264 : node.x - minX + 20,
            y: overlaps ? 62 + index * 164 : node.y - minY + 62 });
        }
      }
      const extentX = Math.max(280, stages.length * 264, ...[...positions.values()].map(point => point.x + width + 24));
      const extentY = Math.max(240, ...[...positions.values()].map(point => point.y + height + 24));
      const canvas = svg('svg', { viewBox: `0 0 ${extentX} ${extentY}`, width: extentX, height: extentY, role: 'group', 'aria-label': t('workbench.graph') });
      canvas.append(svg('title', {}, t('workbench.graphHint')));
      const backgrounds = svg('g', { class: 'gh-stages' }); const wires = svg('g', { class: 'gh-wires', 'aria-hidden': 'true' });
      const foreground = svg('g', { class: 'gh-nodes' }); canvas.append(backgrounds, wires, foreground);
      for (const [index, stage] of stages.entries()) {
        const points = [...positions.values()].filter(point => point.node.stageId === stage.id);
        const x = points.length ? Math.min(...points.map(point => point.x)) : 20 + index * 264;
        const stageWidth = Math.max(width, ...points.map(point => point.x - x + width));
        const group = svg('g', { class: 'gh-stage', 'data-stage-id': stage.id });
        const color = /^#[\da-f]{6}$/i.test(stage.colorHex) ? stage.colorHex : '#a2aaa0';
        group.append(svg('title', {}, stage.title), svg('rect', { x: x - 8, y: 10, width: stageWidth + 16, height: extentY - 20, rx: 12, class: 'gh-stage-column' }),
          svg('rect', { x, y: 20, width: stageWidth, height: 28, rx: 14, class: 'gh-stage-pill', stroke: color }),
          svg('text', { x: x + 11, y: 39, fill: color }, caption(stage.title, Math.floor(stageWidth / 7))));
        backgrounds.append(group);
      }
      for (const wire of state.wires) {
        const from = positions.get(key(wire.fromGuid)); const to = positions.get(key(wire.toGuid)); if (!from || !to) continue;
        const x1 = from.x + width; const y1 = from.y + 42; const x2 = to.x; const y2 = to.y + 42;
        const bend = Math.max(36, Math.abs(x2 - x1) / 2);
        const modifier = wire.treeModifier === 'None' ? undefined : wire.treeModifier?.trim();
        const group = svg('g', { class: `gh-wire${modifier ? ' gh-wire-modified' : ''}` });
        group.append(svg('path', { d: `M ${x1} ${y1} C ${x1 + bend} ${y1}, ${x2 - bend} ${y2}, ${x2} ${y2}` }));
        if (modifier) pill(group, (x1 + x2) / 2 - 24, (y1 + y2) / 2 - 11, caption(modifier, 18), 'gh-wire-badge', modifier);
        wires.append(group);
      }
      for (const { node, x, y } of positions.values()) {
        const name = node.nickName || node.name;
        const group = svg('g', { class: `gh-node health-${node.health}`, transform: `translate(${x} ${y})`, tabindex: 0, role: 'button',
          'data-node-guid': node.guid, 'data-health': node.health, 'aria-label': t('workbench.nodeLabel', { name, health: t(`workbench.health.${node.health}`) }) });
        group.append(svg('title', {}, `${name}\n${node.name}${node.diagnosticMessage ? `\n${node.diagnosticMessage}` : ''}`),
          svg('rect', { width, height, rx: 10, class: 'gh-node-body' }), svg('text', { x: 12, y: 23, class: 'gh-node-name' }, caption(name, 26)),
          svg('circle', { cx: 16, cy: 43, r: 4, class: 'gh-health-dot' }),
          svg('text', { x: 27, y: 47, class: 'gh-node-health' }, t(`workbench.health.${node.health}`)));
        if (node.solveTimeMs !== undefined && node.solveTimeMs >= 50) {
          pill(group, 104, 33, t('workbench.solveValue', { ms: Math.round(node.solveTimeMs) }), 'gh-slow-pill', t('workbench.slowNode', { ms: node.solveTimeMs }));
        }
        for (const [index, badge] of node.treeBadges.slice(0, 2).entries()) pill(group, 10, 66 + index * 23, caption(badge, 27), 'gh-tree-badge', badge);
        if (node.treeBadges.length > 2) group.append(svg('text', { x: 12, y: 130, class: 'gh-more-trees' }, t('workbench.moreTrees', { count: node.treeBadges.length - 2 })));
        group.addEventListener('click', () => select(node.guid));
        group.addEventListener('keydown', event => {
          if (event.key === 'Enter' || event.key === ' ') { event.preventDefault(); select(node.guid); }
          else if (['ArrowRight', 'ArrowDown', 'ArrowLeft', 'ArrowUp', 'Home', 'End'].includes(event.key)) {
            event.preventDefault(); const items = [...nodes.values()]; const index = items.indexOf(group);
            const nextIndex = event.key === 'Home' ? 0 : event.key === 'End' ? items.length - 1 : (index + (event.key === 'ArrowLeft' || event.key === 'ArrowUp' ? -1 : 1) + items.length) % items.length;
            items[nextIndex]?.focus();
          }
        });
        nodes.set(key(node.guid), group); foreground.append(group);
      }
      element.replaceChildren(canvas); selected(selectedGuid); if (focused) nodes.get(focused)?.focus();
    },
  };
}
