import { afterEach, describe, expect, it, vi } from 'vitest';
import { createComposer, filterSlashCommands } from '../src/components/Composer';
import type { SkillMetadata } from '../src/bridge/protocol';
import { createInitialState } from '../src/state/store';
import { setLocale } from '../src/i18n';

const skills: SkillMetadata[] = ['sync', 'drawing', 'grasshopper', 'audit'].map((name) => ({
  id: name,
  slashCommand: `/${name}`,
  name: `${name} skill`,
  scope: 'BuiltIn', nameZh: `${name} 中文`,
  description: `${name} description`,
  descriptionZh: `${name} 说明`,
}));

function setup() {
  const send = vi.fn();
  const view = createComposer(send, vi.fn());
  const state = { ...createInitialState(), skills };
  view.update(state);
  document.body.append(view.element);
  const input = view.element.querySelector<HTMLTextAreaElement>('textarea')!;
  const enterText = (text: string) => {
    input.value = text;
    input.dispatchEvent(new Event('input', { bubbles: true }));
  };
  const key = (value: string, options: KeyboardEventInit = {}) => {
    input.dispatchEvent(new KeyboardEvent('keydown', { key: value, bubbles: true, cancelable: true, ...options }));
  };
  return { view, state, send, input, enterText, key };
}

afterEach(() => {
  document.body.replaceChildren();
  setLocale('en');
});

describe('slash command autocomplete', () => {
  it('offers all four host-provided commands and filters case-insensitively', () => {
    expect(filterSlashCommands(skills, '/').map((skill) => skill.slashCommand)).toEqual([
      '/sync', '/drawing', '/grasshopper', '/audit',
    ]);
    expect(filterSlashCommands(skills, '/GR').map((skill) => skill.slashCommand)).toEqual(['/grasshopper']);
    expect(filterSlashCommands(skills, '/unknown')).toEqual([]);
    expect(filterSlashCommands(skills, '/sync mode=audit')).toEqual([]);
    expect(filterSlashCommands(skills, 'ordinary text')).toEqual([]);
  });

  it.each(['/sync', '/drawing', '/grasshopper', '/audit'])('selects %s with Enter before sending', (command) => {
    const { enterText, key, input, send } = setup();
    enterText(command.slice(0, 3));
    key('Enter');
    expect(input.value).toBe(`${command} `);
    expect(send).not.toHaveBeenCalled();
    key('Enter');
    expect(send).toHaveBeenCalledExactlyOnceWith({
      type: 'sendPrompt', payload: { text: command, slashCommand: command, architecturalMode: true, includeSelection: true },
    });
    expect(input.value).toBe('');
  });

  it('wraps ArrowUp/ArrowDown and exposes the active option accessibly', () => {
    const { enterText, key, input, view } = setup();
    enterText('/');
    key('ArrowUp');
    expect(view.element.querySelector('[aria-selected="true"]')?.textContent).toContain('/audit');
    expect(input.getAttribute('aria-activedescendant')).toBe(view.element.querySelector('[aria-selected="true"]')?.id);
    key('ArrowDown');
    expect(view.element.querySelector('[aria-selected="true"]')?.textContent).toContain('/sync');
    key('ArrowDown');
    key('Enter');
    expect(input.value).toBe('/drawing ');
  });

  it('closes with Escape without changing the draft or submitting it', () => {
    const { enterText, key, input, send, view, state } = setup();
    enterText('/gr');
    key('Escape');
    expect(input.getAttribute('aria-expanded')).toBe('false');
    expect(input.value).toBe('/gr');
    view.update({ ...state, busy: false });
    expect(input.getAttribute('aria-expanded')).toBe('false');
    expect(send).not.toHaveBeenCalled();
  });

  it('selects using a pointer and preserves draft content across locale updates', () => {
    const { enterText, input, view, state } = setup();
    enterText('/');
    const option = [...view.element.querySelectorAll<HTMLElement>('[role="option"]')]
      .find((element) => element.textContent?.includes('/drawing'))!;
    option.click();
    expect(input.value).toBe('/drawing ');
    enterText('/drawing detailed section');
    setLocale('zh-CN');
    view.update({ ...state, locale: 'zh-CN' });
    expect(input.value).toBe('/drawing detailed section');
  });

  it('does not send Shift+Enter, IME composition, or a blank prompt', () => {
    const { enterText, key, send } = setup();
    enterText('section');
    key('Enter', { shiftKey: true });
    key('Enter', { isComposing: true });
    enterText('   ');
    key('Enter');
    expect(send).not.toHaveBeenCalled();
  });

  it('sends stop while busy and preserves the draft for the next turn', () => {
    const { enterText, view, state, input, key, send } = setup();
    enterText('next draft');
    view.update({ ...state, busy: true });
    key('Enter');
    expect(send).not.toHaveBeenCalled();
    view.element.querySelector<HTMLButtonElement>('[data-action="stop"]')!.click();
    expect(send).toHaveBeenCalledExactlyOnceWith({ type: 'stopRun', payload: {} });
    expect(input.value).toBe('next draft');
  });

  it('keeps the draft and shows a localized failure when dispatch fails', () => {
    const { enterText, key, send, input, view } = setup();
    send.mockImplementation(() => { throw new Error('transport failure'); });
    enterText('keep this draft');
    key('Enter');
    expect(input.value).toBe('keep this draft');
    expect(view.element.querySelector<HTMLElement>('[role="alert"]')!.hidden).toBe(false);
    expect(view.element.textContent).not.toContain('transport failure');
  });
});
