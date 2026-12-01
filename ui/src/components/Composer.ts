import type { SendRequest, SkillMetadata } from '../bridge/protocol';
import { t } from '../i18n';
import type { AppState, StoreAction } from '../state/store';

let nextComposerId = 0;

export function filterSlashCommands(skills: readonly SkillMetadata[], text: string): SkillMetadata[] {
  if (!/^\/\S*$/.test(text)) return [];
  const prefix = text.toLowerCase();
  return skills.filter((skill) => skill.slashCommand.toLowerCase().startsWith(prefix));
}

export function createComposer(send: SendRequest, _dispatch: (action: StoreAction) => void) {
  const element = document.createElement('form');
  element.className = 'composer';
  const input = document.createElement('textarea');
  input.name = 'prompt';
  input.rows = 3;
  input.setAttribute('role', 'combobox');
  input.setAttribute('aria-autocomplete', 'list');
  input.setAttribute('aria-haspopup', 'listbox');
  const palette = document.createElement('ul');
  palette.className = 'slash-menu';
  palette.id = `skills-${++nextComposerId}`;
  palette.setAttribute('role', 'listbox');
  palette.hidden = true;
  input.setAttribute('aria-controls', palette.id);
  const controls = document.createElement('div');
  controls.className = 'composer-controls';
  const architectureLabel = document.createElement('label');
  architectureLabel.className = 'checkbox-label';
  const architecture = document.createElement('input');
  architecture.type = 'checkbox';
  architecture.name = 'architecturalMode';
  architecture.checked = true;
  const architectureText = document.createElement('span');
  architectureLabel.append(architecture, architectureText);
  const submit = document.createElement('button');
  submit.type = 'submit';
  submit.className = 'button-primary';
  const stop = document.createElement('button');
  stop.type = 'button';
  stop.dataset.action = 'stop';
  stop.className = 'button-danger';
  stop.hidden = true;
  const hint = document.createElement('small');
  hint.className = 'composer-hint';
  const error = document.createElement('p');
  error.className = 'error-banner';
  error.setAttribute('role', 'alert');
  error.hidden = true;
  controls.append(architectureLabel, submit, stop);
  element.append(palette, input, controls, hint, error);

  let skills: readonly SkillMetadata[] = [];
  let locale = 'en';
  let busy = false;
  let selectedIndex = 0;
  let dismissed = false;
  let matches: SkillMetadata[] = [];

  function choose(skill: SkillMetadata) {
    input.value = `${skill.slashCommand} `;
    dismissed = true;
    renderPalette();
    input.focus();
    input.setSelectionRange(input.value.length, input.value.length);
  }

  function renderPalette() {
    matches = filterSlashCommands(skills, input.value);
    selectedIndex = Math.max(0, Math.min(selectedIndex, matches.length - 1));
    palette.hidden = dismissed || matches.length === 0;
    palette.replaceChildren();
    input.setAttribute('aria-expanded', String(!palette.hidden));
    input.removeAttribute('aria-activedescendant');
    for (const [index, skill] of matches.entries()) {
      const option = document.createElement('li');
      option.id = `${palette.id}-${index}`;
      option.setAttribute('role', 'option');
      option.setAttribute('aria-selected', String(index === selectedIndex));
      const command = document.createElement('strong');
      command.textContent = skill.slashCommand;
      const name = document.createElement('span');
      name.textContent = locale === 'zh-CN' ? skill.nameZh : skill.name;
      const description = document.createElement('small');
      description.textContent = locale === 'zh-CN' ? skill.descriptionZh : skill.description;
      option.append(command, name, description);
      option.addEventListener('mousedown', (event) => event.preventDefault());
      option.addEventListener('click', () => choose(skill));
      palette.append(option);
      if (!palette.hidden && index === selectedIndex) input.setAttribute('aria-activedescendant', option.id);
    }
  }

  function submitPrompt() {
    const text = input.value.trim();
    if (!text || busy) return;
    const command = text.split(/\s/, 1)[0]?.toLowerCase();
    const skill = skills.find((candidate) => candidate.slashCommand.toLowerCase() === command);
    error.hidden = true;
    try {
      send({ type: 'sendPrompt', payload: {
        text,
        ...(skill ? { slashCommand: skill.slashCommand } : {}),
        architecturalMode: architecture.checked,
      } });
      input.value = '';
      dismissed = false;
      renderPalette();
    } catch {
      error.textContent = t('composer.sendFailed');
      error.hidden = false;
    }
  }

  element.addEventListener('submit', (event) => { event.preventDefault(); submitPrompt(); });
  input.addEventListener('input', () => { selectedIndex = 0; dismissed = false; renderPalette(); });
  input.addEventListener('keydown', (event) => {
    if (event.isComposing) return;
    if (event.key === 'Escape') {
      dismissed = true;
      renderPalette();
      event.preventDefault();
    } else if ((event.key === 'ArrowDown' || event.key === 'ArrowUp') && matches.length) {
      event.preventDefault();
      dismissed = false;
      selectedIndex = (selectedIndex + (event.key === 'ArrowDown' ? 1 : -1) + matches.length) % matches.length;
      renderPalette();
    } else if (event.key === 'Enter' && !event.shiftKey) {
      event.preventDefault();
      const selected = matches[selectedIndex];
      if (!palette.hidden && selected) choose(selected);
      else submitPrompt();
    }
  });
  stop.addEventListener('click', () => {
    try { send({ type: 'stopRun', payload: {} }); }
    catch { error.textContent = t('composer.sendFailed'); error.hidden = false; }
  });

  return {
    element,
    insertSkill(skill: SkillMetadata) {
      if (busy) return;
      const remainder = input.value.replace(/^\/\S*\s*/, '').trimStart();
      input.value = `${skill.slashCommand} ${remainder}`;
      dismissed = true; renderPalette(); input.focus(); input.setSelectionRange(input.value.length, input.value.length);
    },
    update(state: AppState) {
      skills = state.skills;
      locale = state.locale;
      busy = state.busy;
      input.placeholder = t('composer.prompt');
      input.setAttribute('aria-label', t('composer.prompt'));
      palette.setAttribute('aria-label', t('composer.slashCommands'));
      architectureText.textContent = t('composer.architecturalMode');
      submit.textContent = t('composer.send');
      submit.disabled = busy;
      submit.hidden = busy;
      stop.textContent = t('composer.stop');
      stop.hidden = !busy;
      hint.textContent = t('composer.hint');
      if (!error.hidden) error.textContent = t('composer.sendFailed');
      renderPalette();
    },
    dispose() { element.remove(); },
  };
}
