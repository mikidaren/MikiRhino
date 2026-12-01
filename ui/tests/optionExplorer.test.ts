import { afterEach, describe, expect, it, vi } from 'vitest';
import type { DesignOptionSetPayload } from '../src/bridge/protocol';
import { decodeHostEvent } from '../src/bridge/hostBridge';
import { isDesignOptions, isOptionThumbnail } from '../src/bridge/designOptions';
import { createOptionExplorerCard } from '../src/components/OptionExplorerCard';
import { createChatTimeline } from '../src/components/ChatTimeline';
import { createInitialState, reducer } from '../src/state/store';
import { setLocale } from '../src/i18n';

const png = 'data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGP4z8DwHwAFAAH/iZk9HQAAAABJRU5ErkJggg==';
function comparison(): DesignOptionSetPayload {
  return { setId: 'set-1', title: 'Courtyard alternatives', documentId: '42', isResolved: false, resolution: 'Pending',
    options: (['A', 'B', 'C'] as const).map((code, index) => ({ optionId: `option-${code}`, code, title: `Courtyard ${code}`, summary: `Summary ${code}`,
      thumbnailDataUrl: png, metrics: { gfaM2: [1000, 1200, 1100][index], wwrPct: 40 + index, far: 2 + index / 10,
        openBimIssues: [3, 1, 2][index], envelopeCompliant: index !== 2 },
      sourceKind: 'GrasshopperParameters', targetId: '9', parameterValues: { height: 20 + index * 5 },
    })), comparison: { bestGfaOptionId: 'option-B', lowestIssuesOptionId: 'option-B', deltas: [
      { optionId: 'option-A', gfaM2: 0, wwrPct: 0, far: 0, openBimIssues: 0 },
      { optionId: 'option-B', gfaM2: 200, wwrPct: 1, far: .1, openBimIssues: -2 },
      { optionId: 'option-C', gfaM2: 100, wwrPct: 2, far: .2, openBimIssues: -1 },
    ] } };
}
const button = (element: HTMLElement, action: string, option = '') => element.querySelector<HTMLButtonElement>(`button[data-action="${action}"]${option ? `[data-option-id="${option}"]` : ''}`)!;
afterEach(() => { document.body.replaceChildren(); setLocale('en'); });

describe('OptionExplorerCard', () => {
  it('renders A/B/C, all key metrics, normalized highlights and deltas', () => {
    const card = createOptionExplorerCard(comparison(), vi.fn()); document.body.append(card.element);
    expect([...card.element.querySelectorAll('.option-code')].map(x => x.textContent)).toEqual(['A', 'B', 'C']);
    expect(card.element.textContent).toContain('1,200 m²'); expect(card.element.textContent).toContain('OpenBIM issues');
    expect(card.element.textContent).toContain('Envelope'); expect(card.element.textContent).toContain('+200 vs. A');
    expect(card.element.querySelectorAll('[data-option-id="option-B"] .option-best')).toHaveLength(2);
    expect(card.element.textContent).toContain('Noncompliant'); expect(button(card.element, 'commit-option', 'option-B').disabled).toBe(true);
  });

  it('sends bound preview/commit/discard requests and waits for a host-selected preview', () => {
    const send = vi.fn(); const data = comparison(); const card = createOptionExplorerCard(data, send);
    button(card.element, 'preview-option', 'option-B').click();
    expect(send).toHaveBeenLastCalledWith({ type: 'previewDesignOption', payload: { setId: 'set-1', optionId: 'option-B' } });
    expect(button(card.element, 'preview-option', 'option-A').disabled).toBe(true);
    card.update({ ...data, activeOptionId: 'option-B' });
    expect(button(card.element, 'preview-option', 'option-B').getAttribute('aria-pressed')).toBe('true');
    expect(button(card.element, 'commit-option', 'option-A').disabled).toBe(true);
    button(card.element, 'commit-option', 'option-B').click();
    expect(send).toHaveBeenLastCalledWith({ type: 'commitDesignOption', payload: { setId: 'set-1', optionId: 'option-B' } });
    card.setStatus({ disabled: false, stale: false }); button(card.element, 'discard-options').click();
    expect(send).toHaveBeenLastCalledWith({ type: 'discardDesignOptions', payload: { setId: 'set-1' } });
  });

  it.each(['Committed', 'Discarded', 'Stale'] as const)('locks resolved %s comparisons', resolution => {
    const send = vi.fn(); const card = createOptionExplorerCard({ ...comparison(), resolution, isResolved: true,
      ...(resolution === 'Committed' ? { activeOptionId: 'option-B' } : {}) }, send);
    expect([...card.element.querySelectorAll<HTMLButtonElement>('.option-actions button, [data-action="discard-options"]')].every(x => x.disabled)).toBe(true);
    button(card.element, 'preview-option', 'option-A').click(); expect(send).not.toHaveBeenCalled();
    expect(card.element.textContent).toContain(resolution === 'Committed' ? 'Committed: Option B' : resolution === 'Discarded' ? 'Discarded' : 'out of date');
  });

  it('opens only valid thumbnails, renders untrusted text literally and updates localization', () => {
    const data = comparison(); data.options[0].title = '<img src=x onerror=alert(1)>';
    data.options[0].summary = '<script>steal()</script>'; data.options[0].metrics.customMetrics = { '<svg>': '<a href=javascript:evil()>label</a>' };
    const open = vi.fn(); const card = createOptionExplorerCard(data, vi.fn(), open); document.body.append(card.element);
    expect(card.element.querySelector('script')).toBeNull(); expect(card.element.querySelector('svg')).toBeNull(); expect(card.element.querySelector('a')).toBeNull();
    expect(card.element.textContent).toContain('<script>steal()</script>'); expect(card.element.querySelectorAll('img')).toHaveLength(3);
    card.element.querySelector<HTMLButtonElement>('.option-thumbnail')!.click(); expect(open).toHaveBeenCalledWith(png);
    setLocale('zh-CN'); card.updateLabels(); expect(button(card.element, 'preview-option', 'option-A').textContent).toBe('预览');
    expect(card.element.textContent).toContain('总建筑面积'); expect(card.element.textContent).toContain('较 A +200');
  });

  it('handles transport failure, stale/busy states, replacement and disposal without live old controls', () => {
    const send = vi.fn().mockReturnValue(false); const card = createOptionExplorerCard(comparison(), send);
    button(card.element, 'preview-option', 'option-A').click(); expect(card.element.textContent).toContain('could not be sent');
    expect(button(card.element, 'preview-option', 'option-A').disabled).toBe(false);
    card.setStatus({ disabled: true, stale: false }); expect(button(card.element, 'discard-options').disabled).toBe(true);
    card.setStatus({ disabled: false, stale: true }); expect(button(card.element, 'discard-options').disabled).toBe(true);
    card.setStatus({ disabled: false, stale: false }); const old = button(card.element, 'preview-option', 'option-A');
    card.update({ ...comparison(), activeOptionId: 'option-B' }); old.click(); expect(send).toHaveBeenCalledTimes(1);
    const detached = button(card.element, 'preview-option', 'option-C'); card.dispose(); detached.click(); expect(send).toHaveBeenCalledTimes(1);
  });
});

describe('option bridge and store lifecycle', () => {
  it('requires complete CRC-valid PNGs within 1 MB and rejects unsafe or malformed fields', () => {
    expect(isOptionThumbnail(png)).toBe(true); expect(isOptionThumbnail('https://example.test/track.png')).toBe(false);
    expect(isOptionThumbnail('data:image/svg+xml;base64,PHN2Zz4=')).toBe(false); expect(isOptionThumbnail(png + 'A'.repeat(1024 * 1024))).toBe(false);
    const bytes = atob(png.split(',')[1]); expect(isOptionThumbnail(`data:image/png;base64,${btoa(bytes.slice(0, -12))}`)).toBe(false);
    expect(isDesignOptions(comparison())).toBe(true);
    for (const mutate of [
      (value: DesignOptionSetPayload) => { value.options[0].metrics.wwrPct = 101; },
      (value: DesignOptionSetPayload) => { value.options[0].metrics.gfaM2 = Number.POSITIVE_INFINITY; },
      (value: DesignOptionSetPayload) => { value.options[1].code = 'A'; },
      (value: DesignOptionSetPayload) => { value.options[1].thumbnailDataUrl = 'data:image/png;base64,iVBORw0KGgo='; },
      (value: DesignOptionSetPayload) => { value.isResolved = true; },
    ]) { const value = comparison(); mutate(value); expect(decodeHostEvent({ kind: 'event', id: 'e', type: 'designOptionsUpdated', payload: value })).toBeNull(); }
    expect(decodeHostEvent({ kind: 'event', id: 'e', type: 'designOptionsUpdated', payload: { ...comparison(), apiKey: 'untrusted' } })).toBeNull();
  });

  it('deep copies, upserts one card, ignores other documents and cannot resurrect stale capabilities', () => {
    const value = comparison(); let state = { ...createInitialState(), documentId: '42' };
    state = reducer(state, { type: 'designOptionsUpdated', payload: value });
    value.options[0].metrics.gfaM2 = 999; value.options[0].parameterValues!.height = 999;
    expect(state.messages[0].designOptions!.options[0].metrics.gfaM2).toBe(1000);
    expect(state.designOptionSets['set-1'].options[0].parameterValues!.height).toBe(20);
    state = reducer(state, { type: 'designOptionsUpdated', payload: { ...comparison(), activeOptionId: 'option-B' } });
    expect(state.messages).toHaveLength(1); expect(state.messages[0].designOptions?.activeOptionId).toBe('option-B');
    expect(reducer(state, { type: 'designOptionsUpdated', payload: { ...comparison(), documentId: '43' } })).toBe(state);
    state = reducer(state, { type: 'spatialInteractionsCleared', payload: { documentId: '42' } });
    expect(state.messages[0].designOptions?.resolution).toBe('Stale');
    expect(reducer(state, { type: 'designOptionsUpdated', payload: comparison() })).toBe(state);
    expect(reducer(state, { type: 'chatCleared', payload: {} }).designOptionSets).toEqual({});
  });

  it('integrates decoded events into chat timeline and retains committed state during lifecycle clearing', () => {
    const send = vi.fn(); const timeline = createChatTimeline(vi.fn(), send); document.body.append(timeline.element);
    let state = { ...createInitialState(), documentId: '42' };
    const incoming = decodeHostEvent(JSON.stringify({ kind: 'event', id: 'e', type: 'designOptionsUpdated', payload: comparison() }))!;
    state = reducer(state, incoming); timeline.update(state);
    button(timeline.element, 'preview-option', 'option-B').click(); expect(send).toHaveBeenCalledWith({ type: 'previewDesignOption', payload: { setId: 'set-1', optionId: 'option-B' } });
    const committed = { ...comparison(), activeOptionId: 'option-B', isResolved: true, resolution: 'Committed' as const };
    const message = decodeHostEvent({ kind: 'event', id: 'e2', type: 'messageCommitted', payload: { message: { id: 'host-1', role: 'assistant', text: '', designOptions: committed } } })!;
    state = reducer(state, message); state = reducer(state, { type: 'spatialInteractionsCleared', payload: { documentId: '42' } }); timeline.update(state);
    expect(reducer(state, { type: 'designOptionsUpdated', payload: { ...committed, activeOptionId: 'option-C' } })).toBe(state);
    expect(timeline.element.querySelectorAll('.option-explorer')).toHaveLength(1); expect(timeline.element.textContent).toContain('Committed: Option B');
    expect(button(timeline.element, 'commit-option', 'option-B').disabled).toBe(true); timeline.dispose(); expect(document.body.children).toHaveLength(0);
  });
});
