import { afterEach, describe, expect, it, vi } from 'vitest';
import { createStore, createInitialState, reducer } from '../src/state/store';
import { createLightboxModal } from '../src/components/LightboxModal';
import { createSkillsDrawer } from '../src/components/SkillsDrawer';
import { createChatTimeline } from '../src/components/ChatTimeline';
import { createHeaderBar } from '../src/components/HeaderBar';
import { createComposer } from '../src/components/Composer';
import { decodeHostEvent } from '../src/bridge/hostBridge';
import type { HostToUiEvent, SkillMetadata } from '../src/bridge/protocol';
import { setLocale } from '../src/i18n';

const png = 'data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+a6SsAAAAASUVORK5CYII=';
const skills: SkillMetadata[] = ['BuiltIn', 'UserGlobal', 'ProjectLocal'].map((scope, index) => ({
  id: `skill-${index}`, slashCommand: `/skill${index}`, name: '<img onerror=evil()>', nameZh: '技能',
  description: '<script>evil()</script>', descriptionZh: '描述', scope: scope as SkillMetadata['scope'],
}));
const cleanup: (() => void)[] = [];
afterEach(() => { for (const dispose of cleanup.splice(0)) dispose(); document.body.replaceChildren(); vi.restoreAllMocks(); setLocale('en'); });
const event = (type: string, payload: unknown) => ({ kind: 'event', id: 'e', type, payload });

describe('commercial panel interactions', () => {
  it('opens a capture from a real tool card, zooms, closes with Escape, and restores focus', () => {
    const store = createStore(); const modal = createLightboxModal(store.dispatch); cleanup.push(modal.dispose);
    const timeline = createChatTimeline(image => store.dispatch({ type: 'lightboxChanged', payload: { image } }));
    const update = () => { modal.update(store.getState()); timeline.update(store.getState()); };
    cleanup.push(store.subscribe(update)); document.body.append(timeline.element, modal.element);
    store.dispatch({ type: 'toolActivity', payload: { toolCallId: 't', name: 'get_viewport_image', status: 'done', summary: 'Captured', viewportImage: png } });
    const group = timeline.element.querySelector<HTMLDetailsElement>('.tool-list')!;
    group.open = true; group.querySelector<HTMLDetailsElement>('.tool-card')!.open = true;
    const insert = vi.spyOn(group.parentElement!, 'insertBefore');
    const remove = vi.spyOn(group, 'remove');
    const thumbnail = timeline.element.querySelector<HTMLButtonElement>('.viewport-thumbnail')!; thumbnail.focus(); thumbnail.click();
    expect(modal.element.hidden).toBe(false); expect(modal.element.querySelector('img')?.src).toBe(png);
    modal.element.querySelector<HTMLButtonElement>('[data-action="zoom-in"]')!.click(); expect(modal.element.querySelector('img')?.style.width).toBe('150%');
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }));
    expect(modal.element.hidden).toBe(true); expect(document.activeElement).toBe(thumbnail); expect(modal.element.querySelector('img')?.hasAttribute('src')).toBe(false);
    expect(remove).not.toHaveBeenCalled();
    expect(insert).not.toHaveBeenCalled();
    expect(timeline.element.querySelector('.viewport-thumbnail')).toBe(thumbnail);
  });

  it('contains keyboard focus, ignores image clicks, and closes on the backdrop', () => {
    const store = createStore(); const modal = createLightboxModal(store.dispatch); cleanup.push(modal.dispose);
    cleanup.push(store.subscribe(state => modal.update(state))); document.body.append(modal.element);
    store.dispatch({ type: 'lightboxChanged', payload: { image: png } });
    modal.element.querySelector('img')!.click(); expect(modal.element.hidden).toBe(false);
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Tab', shiftKey: true, bubbles: true }));
    expect(modal.element.contains(document.activeElement)).toBe(true);
    modal.element.click(); expect(store.getState().lightboxImage).toBeNull();
  });

  it('shows all scopes safely, dispatches reload, and inserts a slash command while preserving the draft', () => {
    const store = createStore({ ...createInitialState(), skills, skillsDrawerOpen: true }); const send = vi.fn();
    const composer = createComposer(send, store.dispatch); const drawer = createSkillsDrawer(send, store.dispatch, composer.insertSkill); cleanup.push(drawer.dispose);
    const update = () => { composer.update(store.getState()); drawer.update(store.getState()); }; cleanup.push(store.subscribe(update));
    document.body.append(composer.element, drawer.element); update();
    expect(Array.from(drawer.element.querySelectorAll('.skill-scope')).map(item => item.textContent)).toEqual(['Built-in', 'User global', 'Project local']);
    expect(drawer.element.querySelector('img,script')).toBeNull();
    drawer.element.querySelector<HTMLButtonElement>('[data-action="reload-skills"]')!.click(); expect(send).toHaveBeenCalledWith({ type: 'reloadSkills', payload: {} });
    const input = composer.element.querySelector('textarea')!; input.value = 'inspect my walls';
    drawer.element.querySelector<HTMLButtonElement>('.skill-item')!.click(); expect(input.value).toBe('/skill0 inspect my walls');
    expect(drawer.element.hidden).toBe(true); expect(document.activeElement).toBe(input);
    expect(send).toHaveBeenCalledTimes(1);
  });

  it('hides undo until the host certifies it, dispatches once, and disables reload during a run', () => {
    const store = createStore(); const send = vi.fn(); const header = createHeaderBar(send, store.dispatch, () => {});
    const drawer = createSkillsDrawer(send, store.dispatch, vi.fn()); cleanup.push(drawer.dispose);
    cleanup.push(store.subscribe(state => { header.update(state); drawer.update(state); }));
    document.body.append(header.element, drawer.element); header.update(store.getState()); drawer.update(store.getState());
    const undo = header.element.querySelector<HTMLButtonElement>('[data-action="undo-last-turn"]')!; expect(undo.hidden).toBe(true);
    store.dispatch({ type: 'runStateChanged', payload: { busy: false, canUndoLastTurn: true } }); undo.click(); undo.click();
    expect(send).toHaveBeenCalledExactlyOnceWith({ type: 'undoLastTurn', payload: {} }); expect(undo.hidden).toBe(true);
    store.dispatch({ type: 'runStateChanged', payload: { busy: true, canUndoLastTurn: false } });
    expect(drawer.element.querySelector<HTMLButtonElement>('[data-action="reload-skills"]')!.disabled).toBe(true);
  });

  it('restores only display summaries, resets state across documents, and preserves current chat on skill rehydration', () => {
    let state = createInitialState();
    const hydrated: HostToUiEvent = { type: 'hydrated', payload: { locale: 'en', settingsSummary: state.settings, models: [], skills,
      yolo: false, documentName: 'same.3dm', documentId: 'a', units: 'mm', canUndoLastTurn: false, sessionSummary: [{ role: 'user', text: 'Earlier request' }] } };
    state = reducer(state, hydrated); expect(state.sessionRestored).toBe(true); expect(state.messages[0]?.text).toBe('Earlier request');
    state = reducer(state, { type: 'messageCommitted', payload: { message: { id: 'new', role: 'assistant', text: 'Current' } } });
    const { sessionSummary: _, ...same } = hydrated.payload;
    state = reducer(state, { type: 'hydrated', payload: same }); expect(state.messages).toHaveLength(2);
    state = reducer(state, { type: 'hydrated', payload: { ...same, documentId: 'b' } }); expect(state.messages).toEqual([]); expect(state.sessionRestored).toBe(false);
    expect(state.approvals).toEqual([]); expect(state.canUndoLastTurn).toBe(false);
  });

  it.each(['javascript:alert(1)', 'data:image/svg+xml,<svg onload=evil()>', 'https://example.test/track.png', 'blob:opaque', png + '<img onerror=evil()>'])('rejects unsafe capture %s', viewportImage => {
    expect(decodeHostEvent(event('toolActivity', { toolCallId: 't', name: 'capture', status: 'done', summary: '', viewportImage }))).toBeNull();
    const state = reducer(createInitialState(), { type: 'lightboxChanged', payload: { image: viewportImage } }); expect(state.lightboxImage).toBeNull();
  });

  it('validates typed images, scope badges, summaries, and undo capability as a closed schema', () => {
    expect(decodeHostEvent(event('toolActivity', { toolCallId: 't', name: 'capture', status: 'done', summary: '', viewportImage: png }))).not.toBeNull();
    expect(decodeHostEvent(event('runStateChanged', { busy: true, canUndoLastTurn: true }))).toBeNull();
    expect(decodeHostEvent(event('runStateChanged', { busy: false, canUndoLastTurn: 'true' }))).toBeNull();
    const payload = { locale: 'en', settingsSummary: createInitialState().settings, models: [], skills, yolo: false,
      documentName: 'A', units: 'mm', documentId: '1', canUndoLastTurn: false, sessionSummary: [{ role: 'assistant', text: 'Safe' }] };
    expect(decodeHostEvent(event('hydrated', payload))).not.toBeNull();
    for (const extra of [{ apiKey: 'secret' }, { tools: [] }, { viewportImage: png }])
      expect(decodeHostEvent(event('hydrated', { ...payload, sessionSummary: [{ ...payload.sessionSummary[0], ...extra }] }))).toBeNull();
    expect(decodeHostEvent(event('hydrated', { ...payload, skills: [{ ...skills[0], scope: 'Untrusted' }] }))).toBeNull();
    expect(decodeHostEvent(event('hydrated', { ...payload, sessionSummary: [{ role: 'tool', text: 'raw arguments' }] }))).toBeNull();
  });
});
