import { afterEach, describe, expect, it, vi } from 'vitest';
import { createSkillsDrawer } from '../src/components/SkillsDrawer';
import { filterSlashCommands } from '../src/components/Composer';
import { createStore, createInitialState } from '../src/state/store';
import { decodeHostEvent } from '../src/bridge/hostBridge';
import { setLocale } from '../src/i18n';
import type { SkillMetadata } from '../src/bridge/protocol';

const skills: SkillMetadata[] = [
  { id: 'panelize', slashCommand: '/panelize', name: 'Facade panels', nameZh: '立面分格', description: 'Divide surfaces.', descriptionZh: '划分曲面。', scope: 'BuiltIn', category: 'architecture', enabled: false },
  { id: 'audit', slashCommand: '/audit', name: 'Audit', nameZh: '审查', description: 'Inspect geometry.', descriptionZh: '检查几何。', scope: 'BuiltIn', category: 'core', alwaysOn: true },
];
const cleanup: Array<() => void> = [];
afterEach(() => { cleanup.splice(0).forEach(fn => fn()); document.body.replaceChildren(); setLocale('en'); });

describe('pluggable skills', () => {
  it('uses separate accessible switches, waits for host state, and retains category and focus', () => {
    const store = createStore({ ...createInitialState(), skills, skillsDrawerOpen: true }); const send = vi.fn(); const insert = vi.fn();
    const drawer = createSkillsDrawer(send, store.dispatch, insert); cleanup.push(drawer.dispose);
    cleanup.push(store.subscribe(drawer.update)); document.body.append(drawer.element); drawer.update(store.getState());
    const disabled = drawer.element.querySelector<HTMLButtonElement>('[data-skill-id="panelize"] .skill-item')!;
    expect(disabled.disabled).toBe(true); disabled.click(); expect(insert).not.toHaveBeenCalled();
    const pinned = drawer.element.querySelector<HTMLButtonElement>('[data-skill-id="audit"] [role="switch"]')!;
    expect(pinned.disabled).toBe(true); pinned.click(); expect(send).not.toHaveBeenCalled();
    drawer.element.querySelector<HTMLButtonElement>('[data-category="architecture"]')!.click();
    expect(drawer.element.querySelectorAll('.skill-row')).toHaveLength(1);
    const toggle = drawer.element.querySelector<HTMLButtonElement>('[role="switch"]')!; toggle.focus(); toggle.click();
    expect(send).toHaveBeenCalledExactlyOnceWith({ type: 'setSkillEnabled', payload: { skillId: 'panelize', enabled: true } });
    expect(toggle.getAttribute('aria-checked')).toBe('false');
    store.dispatch({ type: 'skillsUpdated', payload: { skills: skills.map(skill => ({ ...skill, enabled: true })) } });
    expect(drawer.element.querySelectorAll('.skill-row')).toHaveLength(1);
    expect(document.activeElement?.getAttribute('role')).toBe('switch');
    expect(document.activeElement?.getAttribute('aria-checked')).toBe('true');
    drawer.element.querySelector<HTMLButtonElement>('.skill-item')!.click(); expect(insert).toHaveBeenCalledOnce();
  });

  it('prevents toggling during runs, omits disabled commands, and uses safe localized text', () => {
    setLocale('zh-CN');
    const send = vi.fn(); const drawer = createSkillsDrawer(send, vi.fn(), vi.fn()); cleanup.push(drawer.dispose);
    document.body.append(drawer.element);
    drawer.update({ ...createInitialState(), locale: 'zh-CN', skills, skillsDrawerOpen: true, busy: true });
    expect(drawer.element.textContent).toContain('始终启用');
    drawer.element.querySelectorAll<HTMLButtonElement>('[role="switch"]').forEach(button => { expect(button.disabled).toBe(true); button.click(); });
    expect(send).not.toHaveBeenCalled();
    expect(filterSlashCommands(skills, '/').map(skill => skill.id)).toEqual(['audit']);
    drawer.update({ ...createInitialState(), skillsDrawerOpen: true, skills: [{ ...skills[0], category: '<script>bad()</script>', name: '<img src=x>' }] });
    expect(drawer.element.querySelector('script,img')).toBeNull();
  });

  it('accepts optional legacy metadata and rejects malformed or credential-bearing events', () => {
    const event = (rows: unknown[]) => ({ kind: 'event', id: 'update', type: 'skillsUpdated', payload: { skills: rows } });
    expect(decodeHostEvent(event(skills))).not.toBeNull();
    const legacy = { ...skills[0] }; delete legacy.category; delete legacy.enabled;
    const received = decodeHostEvent(event([legacy]))!; const store = createStore(); store.dispatch(received);
    expect(store.getState().skills[0]).toMatchObject({ category: 'general', enabled: true, alwaysOn: false });
    for (const invalid of [{ ...legacy, enabled: 'false' }, { ...legacy, category: '' }, { ...legacy, token: 'private' }, { ...legacy, alwaysOn: 1 }])
      expect(decodeHostEvent(event([invalid]))).toBeNull();
  });
});
