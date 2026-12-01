import type { SendRequest, SkillMetadata } from '../bridge/protocol';
import { t } from '../i18n';
import type { AppState, StoreAction } from '../state/store';
import { modalFocus } from './modalFocus';

export function createSkillsDrawer(send: SendRequest, dispatch: (action: StoreAction) => void, insert: (skill: SkillMetadata) => void) {
  const element = document.createElement('div'); element.className = 'skills-overlay'; element.hidden = true;
  const drawer = document.createElement('section'); drawer.className = 'skills-drawer'; drawer.setAttribute('role', 'dialog'); drawer.setAttribute('aria-modal', 'true');
  const heading = document.createElement('h2'); const close = document.createElement('button'); const reload = document.createElement('button');
  close.type = reload.type = 'button'; close.dataset.action = 'close-skills'; reload.dataset.action = 'reload-skills';
  const controls = document.createElement('div'); controls.className = 'drawer-actions'; controls.append(reload, close);
  const hint = document.createElement('p'); hint.className = 'help-text';
  const list = document.createElement('div'); list.className = 'skills-list';
  drawer.append(heading, hint, controls, list); element.append(drawer);
  const dismiss = () => dispatch({ type: 'skillsDrawerChanged', payload: { open: false } });
  const focus = modalFocus(element, dismiss);
  let current: AppState | undefined; let previous: SkillMetadata[] | undefined; let locale = ''; let busy = false;
  close.addEventListener('click', dismiss);
  element.addEventListener('click', event => { if (event.target === element) dismiss(); });
  reload.addEventListener('click', () => { if (current && !current.busy) send({ type: 'reloadSkills', payload: {} }); });
  return {
    element,
    update(state: AppState) {
      current = state;
      heading.textContent = t('skills.title'); drawer.setAttribute('aria-label', t('skills.title')); hint.textContent = t('skills.hint');
      close.textContent = t('common.close'); reload.textContent = t('skills.reload'); reload.disabled = state.busy;
      if (previous !== state.skills || locale !== state.locale || busy !== state.busy) {
        previous = state.skills; locale = state.locale; busy = state.busy; list.replaceChildren();
        if (!state.skills.length) { const empty = document.createElement('p'); empty.textContent = t('skills.empty'); list.append(empty); }
        for (const skill of state.skills) {
          const button = document.createElement('button'); button.type = 'button'; button.className = 'skill-item'; button.disabled = state.busy;
          const command = document.createElement('strong'); command.textContent = skill.slashCommand;
          const scope = document.createElement('span'); scope.className = 'skill-scope'; scope.textContent = t(`skills.scope.${skill.scope}`);
          const name = document.createElement('span'); name.textContent = state.locale === 'zh-CN' ? skill.nameZh : skill.name;
          const description = document.createElement('small'); description.textContent = state.locale === 'zh-CN' ? skill.descriptionZh : skill.description;
          button.setAttribute('aria-label', t('skills.insert', { command: skill.slashCommand }));
          button.append(command, scope, name, description);
          button.addEventListener('click', () => { if (!current?.busy) { dismiss(); insert(skill); } }); list.append(button);
        }
      }
      focus.update(state.skillsDrawerOpen);
    },
    dispose: focus.dispose,
  };
}
