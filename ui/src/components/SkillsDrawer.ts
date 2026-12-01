import type { SendRequest, SkillMetadata } from '../bridge/protocol';
import { t, type TranslationKey } from '../i18n';
import type { AppState, StoreAction } from '../state/store';
import { modalFocus } from './modalFocus';

const categories: Record<string, TranslationKey> = {
  general: 'skills.category.general', core: 'skills.category.core', architecture: 'skills.category.architecture',
  presentation: 'skills.category.presentation', documentation: 'skills.category.documentation',
  fabrication: 'skills.category.fabrication', analysis: 'skills.category.analysis', parametric: 'skills.category.parametric',
};

export function createSkillsDrawer(send: SendRequest, dispatch: (action: StoreAction) => void, insert: (skill: SkillMetadata) => void) {
  const element = document.createElement('div'); element.className = 'skills-overlay'; element.hidden = true;
  const drawer = document.createElement('section'); drawer.className = 'skills-drawer'; drawer.setAttribute('role', 'dialog'); drawer.setAttribute('aria-modal', 'true');
  const heading = document.createElement('h2'); const close = document.createElement('button'); const reload = document.createElement('button');
  close.type = reload.type = 'button'; close.dataset.action = 'close-skills'; reload.dataset.action = 'reload-skills';
  const controls = document.createElement('div'); controls.className = 'drawer-actions'; controls.append(reload, close);
  const hint = document.createElement('p'); hint.className = 'help-text';
  const filters = document.createElement('div'); filters.className = 'skill-categories'; filters.setAttribute('role', 'group');
  const list = document.createElement('div'); list.className = 'skills-list';
  drawer.append(heading, hint, controls, filters, list); element.append(drawer);
  const dismiss = () => dispatch({ type: 'skillsDrawerChanged', payload: { open: false } });
  const focus = modalFocus(element, dismiss);
  let current: AppState | undefined; let previous: SkillMetadata[] | undefined; let locale = ''; let busy = false; let category = '';
  close.addEventListener('click', dismiss);
  element.addEventListener('click', event => { if (event.target === element) dismiss(); });
  reload.addEventListener('click', () => { if (current && !current.busy) send({ type: 'reloadSkills', payload: {} }); });

  function render(state: AppState) {
    const available = [...new Set(state.skills.map(skill => skill.category ?? 'general'))].sort();
    if (category && !available.includes(category)) category = '';
    filters.replaceChildren(); list.replaceChildren();
    filters.setAttribute('aria-label', t('skills.categories'));
    for (const value of ['', ...available]) {
      const button = document.createElement('button'); button.type = 'button'; button.dataset.category = value;
      button.setAttribute('aria-pressed', String(category === value));
      button.textContent = value ? (categories[value] ? t(categories[value]) : value) : t('skills.allCategories');
      button.addEventListener('click', () => {
        category = value; if (current) { render(current); filters.querySelectorAll<HTMLButtonElement>('button').forEach(item => { if (item.dataset.category === value) item.focus(); }); }
      });
      filters.append(button);
    }
    const shown = state.skills.filter(skill => !category || (skill.category ?? 'general') === category);
    if (!shown.length) { const empty = document.createElement('p'); empty.textContent = t('skills.empty'); list.append(empty); }
    for (const skill of shown) {
      const row = document.createElement('div'); row.className = 'skill-row'; row.dataset.skillId = skill.id;
      const enabled = skill.enabled !== false;
      row.dataset.enabled = String(enabled);
      const button = document.createElement('button'); button.type = 'button'; button.className = 'skill-item'; button.disabled = state.busy || !enabled;
      const command = document.createElement('strong'); command.textContent = skill.slashCommand;
      const scope = document.createElement('span'); scope.className = 'skill-scope'; scope.textContent = t(`skills.scope.${skill.scope}`);
      const name = document.createElement('span'); name.textContent = state.locale === 'zh-CN' ? skill.nameZh : skill.name;
      const description = document.createElement('small'); description.textContent = state.locale === 'zh-CN' ? skill.descriptionZh : skill.description;
      button.setAttribute('aria-label', t('skills.insert', { command: skill.slashCommand }));
      button.append(command, scope, name, description);
      button.addEventListener('click', () => { if (!current?.busy && enabled) { dismiss(); insert(skill); } });
      const toggle = document.createElement('button'); toggle.type = 'button'; toggle.className = 'skill-switch'; toggle.dataset.action = 'toggle-skill';
      toggle.setAttribute('role', 'switch'); toggle.setAttribute('aria-checked', String(enabled));
      toggle.setAttribute('aria-label', t('skills.toggle', { name: name.textContent }));
      toggle.disabled = state.busy || skill.alwaysOn === true;
      toggle.textContent = t(skill.alwaysOn ? 'skills.alwaysOn' : enabled ? 'skills.enabled' : 'skills.disabled');
      toggle.addEventListener('click', () => { if (!current?.busy && !skill.alwaysOn) send({ type: 'setSkillEnabled', payload: { skillId: skill.id, enabled: !enabled } }); });
      row.append(button, toggle); list.append(row);
    }
  }
  return {
    element,
    update(state: AppState) {
      current = state;
      heading.textContent = t('skills.title'); drawer.setAttribute('aria-label', t('skills.title')); hint.textContent = t('skills.hint');
      close.textContent = t('common.close'); reload.textContent = t('skills.reload'); reload.disabled = state.busy;
      if (previous !== state.skills || locale !== state.locale || busy !== state.busy) {
        const focusedSkill = document.activeElement?.closest<HTMLElement>('.skill-row')?.dataset.skillId;
        const wasToggle = document.activeElement?.getAttribute('role') === 'switch';
        previous = state.skills; locale = state.locale; busy = state.busy; render(state);
        if (focusedSkill && wasToggle) list.querySelectorAll<HTMLElement>('.skill-row').forEach(row => {
          if (row.dataset.skillId === focusedSkill) row.querySelector<HTMLButtonElement>('[role="switch"]')?.focus();
        });
      }
      focus.update(state.skillsDrawerOpen);
    },
    dispose: focus.dispose,
  };
}
