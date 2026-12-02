import type { SelectionSummary, SendRequest, SkillMetadata } from '../bridge/protocol';
import { t } from '../i18n';
import { providerPresets } from '../bridge/providerPresets';
import { setIcon } from './icon';
import type { TranslationKey } from '../i18n';
import type { AppState, MarkupDraft, StoreAction } from '../state/store';

let nextComposerId = 0;

export function filterSlashCommands(skills: readonly SkillMetadata[], text: string): SkillMetadata[] {
  if (!/^\/\S*$/.test(text)) return [];
  const prefix = text.toLowerCase();
  return skills.filter((skill) => skill.enabled !== false && skill.slashCommand.toLowerCase().startsWith(prefix));
}

export function createComposer(send: SendRequest, dispatch: (action: StoreAction) => void, openSettings: () => void = () => {}) {
  const element = document.createElement('form');
  element.className = 'composer';
  const chip = document.createElement('div');
  chip.className = 'selection-chip';
  chip.setAttribute('role', 'group');
  chip.hidden = true;
  const selectionToggle = document.createElement('button');
  selectionToggle.type = 'button';
  selectionToggle.className = 'selection-toggle';
  selectionToggle.dataset.action = 'toggle-selection';
  const selectionLabel = document.createElement('span');
  selectionLabel.setAttribute('aria-live', 'polite');
  const selectionStatus = document.createElement('small');
  selectionToggle.append(selectionLabel, selectionStatus);
  const selectionFocus = document.createElement('button');
  selectionFocus.type = 'button';
  selectionFocus.dataset.action = 'focus-selection';
  const selectionClear = document.createElement('button');
  selectionClear.type = 'button';
  selectionClear.dataset.action = 'clear-selection';
  chip.append(selectionToggle, selectionFocus, selectionClear);
  const attachment = document.createElement('div');
  attachment.className = 'markup-attachment'; attachment.hidden = true; attachment.setAttribute('role', 'group');
  const attachmentImage = document.createElement('img');
  const attachmentLabel = document.createElement('span'); attachmentLabel.setAttribute('aria-live', 'polite');
  const removeAttachment = document.createElement('button'); removeAttachment.type = 'button'; removeAttachment.dataset.action = 'remove-markup';
  attachment.append(attachmentImage, attachmentLabel, removeAttachment);
  const input = document.createElement('textarea');
  input.name = 'prompt';
  input.rows = 2;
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
  const model = document.createElement('button'); model.type = 'button'; model.className = 'model-capsule'; model.dataset.action = 'choose-model';
  const modelLabel = document.createElement('span'); model.append(modelLabel); model.addEventListener('click', openSettings);
  const skillsButton = document.createElement('button'); skillsButton.type = 'button'; skillsButton.dataset.action = 'open-skills'; skillsButton.textContent = '/';
  skillsButton.className = 'icon-button';
  const parametric = document.createElement('button');
  parametric.type = 'button'; parametric.className = 'parametric-toggle'; parametric.dataset.action = 'toggle-parametric';
  parametric.setAttribute('aria-pressed', 'false');
  const capture = document.createElement('button'); capture.type = 'button'; capture.dataset.action = 'capture-for-markup';
  const cancelCapture = document.createElement('button'); cancelCapture.type = 'button'; cancelCapture.dataset.action = 'cancel-markup-capture'; cancelCapture.hidden = true;
  const submit = document.createElement('button');
  submit.type = 'submit';
  submit.className = 'button-primary';
  const stop = document.createElement('button');
  stop.type = 'button';
  stop.dataset.action = 'stop';
  stop.className = 'button-danger';
  stop.hidden = true;
  const error = document.createElement('p');
  error.className = 'error-banner';
  error.setAttribute('role', 'alert');
  error.hidden = true;
  for (const button of [parametric, capture, cancelCapture, submit, stop]) button.classList.add('icon-button');
  setIcon(parametric, 'parametric'); setIcon(capture, 'markup'); setIcon(submit, 'send'); setIcon(stop, 'stop');
  cancelCapture.textContent = '×';
  controls.append(model, skillsButton, capture, cancelCapture, parametric, submit, stop);
  element.append(chip, attachment, palette, input, controls, error);

  let skills: readonly SkillMetadata[] = [];
  let locale = 'en';
  let busy = false;
  let selectedIndex = 0;
  let dismissed = false;
  let matches: SkillMetadata[] = [];
  let selection: SelectionSummary | null = null;
  let includeSelection = true;
  let documentId = '';
  let errorKey: TranslationKey = 'composer.sendFailed';
  let markupDraft: MarkupDraft | null = null;
  let capturePending = false;
  let parametricMode = false;
  let architecturalMode = true;
  let skillsOpen = false;
  skillsButton.addEventListener('click', () => dispatch({ type: 'skillsDrawerChanged', payload: { open: !skillsOpen } }));

  parametric.addEventListener('click', () => {
    if (!busy) dispatch({ type: 'parametricModeChanged', payload: { enabled: !parametricMode } });
  });

  function showError(key: TranslationKey) { errorKey = key; error.textContent = t(key); error.hidden = false; }

  capture.addEventListener('click', () => {
    if (busy || capturePending || !documentId) return;
    error.hidden = true;
    dispatch({ type: 'markupCaptureRequested', payload: { documentId } });
    try {
      if (send({ type: 'captureForMarkup', payload: { documentId } }) === false) throw new Error();
    } catch {
      dispatch({ type: 'markupCaptureCancelled', payload: {} }); showError('markup.captureFailed');
    }
  });
  cancelCapture.addEventListener('click', () => dispatch({ type: 'markupCaptureCancelled', payload: {} }));
  removeAttachment.addEventListener('click', () => dispatch({ type: 'markupRemoved', payload: {} }));

  function renderSelection() {
    chip.hidden = !selection || selection.count === 0;
    chip.classList.toggle('selection-excluded', !includeSelection);
    chip.setAttribute('aria-label', t('selection.title'));
    selectionToggle.setAttribute('aria-pressed', String(includeSelection));
    selectionToggle.title = t(includeSelection ? 'selection.exclude' : 'selection.include');
    selectionStatus.textContent = t(includeSelection ? 'selection.included' : 'selection.excluded');
    selectionFocus.textContent = t('selection.focus');
    selectionClear.textContent = t('selection.clear');
    selectionFocus.disabled = selectionClear.disabled = !documentId;
    if (!selection) return;
    const types = Object.entries(selection.geometryCountsByType).sort(([a], [b]) => a.localeCompare(b)).map(([type, count]) => `${count} ${type}`);
    const layers = selection.layerNames.slice(0, 2).join(', ');
    selectionLabel.textContent = [t('selection.count', { count: selection.count }), ...types.slice(0, 3), layers,
      selection.layerNames.length > 2 ? t('selection.moreLayers', { count: selection.layerNames.length - 2 }) : '',
      selection.truncated ? t('selection.truncated', { count: selection.objectIds.length }) : ''].filter(Boolean).join(' · ');
  }

  selectionToggle.addEventListener('click', () => {
    includeSelection = !includeSelection;
    renderSelection();
    dispatch({ type: 'selectionInclusionChanged', payload: { includeSelection } });
  });
  const selectionAction = (type: 'focusSelection' | 'clearSelection') => {
    try { if (send({ type, payload: { documentId } }) === false) throw new Error(); error.hidden = true; }
    catch { showError('selection.actionFailed'); }
  };
  selectionFocus.addEventListener('click', () => selectionAction('focusSelection'));
  selectionClear.addEventListener('click', () => selectionAction('clearSelection'));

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
    if (!text || submit.disabled || busy) return;
    const command = text.split(/\s/, 1)[0]?.toLowerCase();
    const skill = skills.find((candidate) => candidate.slashCommand.toLowerCase() === command);
    error.hidden = true;
    errorKey = 'composer.sendFailed';
    const draft = markupDraft?.documentId === documentId ? markupDraft : null;
    try {
      if (send({ type: 'sendPrompt', payload: {
        text,
        ...(skill ? { slashCommand: skill.slashCommand } : {}),
        architecturalMode,
        ...(parametricMode ? { parametricMode: true } : {}),
        includeSelection, ...(documentId ? { documentId } : {}),
        ...(draft ? { annotatedViewportImage: draft.annotatedViewportImage, cameraSummary: draft.cameraSummary,
          markupNote: draft.markupNote, markupCaptureId: draft.markupCaptureId } : {}),
      } }) === false) throw new Error();
      input.value = '';
      dismissed = false;
      renderPalette();
      dispatch({ type: 'promptSubmitted', payload: draft ? { markupCaptureId: draft.markupCaptureId } : {} });
    } catch {
      showError('composer.sendFailed');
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
    try { if (send({ type: 'stopRun', payload: {} }) === false) throw new Error(); }
    catch { showError('composer.sendFailed'); }
  });

  return {
    element,
    focusPrompt() { input.focus(); },
    fillPrompt(text: string) { if (busy) return; input.value = text; dismissed = false; renderPalette(); input.focus(); },
    insertSkill(skill: SkillMetadata) {
      if (busy || skill.enabled === false) return;
      const remainder = input.value.replace(/^\/\S*\s*/, '').trimStart();
      input.value = `${skill.slashCommand} ${remainder}`;
      dismissed = true; renderPalette(); input.focus(); input.setSelectionRange(input.value.length, input.value.length);
    },
    update(state: AppState) {
      const preset = providerPresets.find(item => item.providerKind === state.settings.providerKind && item.defaultBaseUrl === state.settings.baseUrl);
      const name = state.settings.providerKind === 'Anthropic' ? 'Claude' : state.settings.providerKind === 'Gemini' ? 'Gemini' : 'OpenAI';
      const provider = state.settings.providerKind === 'MagpieGateway' ? 'Magpie' : preset ? state.locale === 'zh-CN' ? preset.labelZh : preset.label : name;
      const listed = state.models.some(item => item.providerKind === state.settings.providerKind && item.id === state.settings.modelId);
      const probe = state.magpieGateway;
      const activeProbe = probe && probe.normalizedBaseUrl.replace(/\/$/u, '') === state.settings.baseUrl.replace(/\/$/u, '') ? probe : undefined;
      const magpie = state.settings.providerKind === 'MagpieGateway';
      const connected = magpie ? activeProbe?.reachable !== false && (listed || activeProbe?.reachable === true && activeProbe.models.length > 0) : listed || state.settings.oauthStatus?.signedIn === true;
      const configured = magpie ? connected : connected || state.settings.hasApiKey || preset?.requiresApiKey === false;
      model.dataset.connected = String(connected);
      modelLabel.textContent = configured && state.settings.modelId ? `${provider} · ${state.settings.modelId}` : t('header.connectModel');
      model.title = modelLabel.textContent; model.setAttribute('aria-label', modelLabel.textContent);
      skills = state.skills.filter(skill => skill.enabled !== false);
      locale = state.locale;
      busy = state.busy;
      parametricMode = state.parametricMode;
      architecturalMode = state.settings.architecturalMode !== false;
      skillsOpen = state.skillsDrawerOpen;
      skillsButton.title = t('skills.title'); skillsButton.setAttribute('aria-label', t('skills.title'));
      skillsButton.setAttribute('aria-expanded', String(skillsOpen));
      parametric.setAttribute('aria-label', t('composer.parametricMode'));
      parametric.title = t('composer.parametricModeHint');
      parametric.setAttribute('aria-pressed', String(parametricMode)); parametric.disabled = busy;
      selection = state.selection;
      includeSelection = state.includeSelection;
      documentId = state.documentId;
      markupDraft = state.markupDraft?.documentId === documentId ? state.markupDraft : null;
      capturePending = state.markupCapturePendingDocumentId === documentId;
      renderSelection();
      capture.title = t(capturePending ? 'markup.capturing' : 'markup.capture'); capture.setAttribute('aria-label', capture.title);
      capture.disabled = busy || capturePending || !documentId; capture.hidden = capturePending;
      cancelCapture.title = t('markup.cancelCapture'); cancelCapture.setAttribute('aria-label', cancelCapture.title); cancelCapture.hidden = !capturePending;
      attachment.hidden = !markupDraft;
      attachment.setAttribute('aria-label', t('markup.attachment'));
      attachmentImage.alt = t('markup.attachment');
      attachmentLabel.textContent = t('markup.attached', { viewport: markupDraft?.viewportName ?? '' });
      removeAttachment.textContent = t('markup.remove'); removeAttachment.disabled = busy;
      if (markupDraft && attachmentImage.getAttribute('src') !== markupDraft.annotatedViewportImage) attachmentImage.src = markupDraft.annotatedViewportImage;
      else if (!markupDraft) attachmentImage.removeAttribute('src');
      input.placeholder = t('composer.prompt');
      input.setAttribute('aria-label', t('composer.prompt'));
      palette.setAttribute('aria-label', t('composer.slashCommands'));
      submit.title = t('composer.send'); submit.setAttribute('aria-label', submit.title);
      submit.disabled = busy || state.constraintsUnavailable;
      submit.hidden = busy;
      stop.title = t('composer.stop'); stop.setAttribute('aria-label', stop.title);
      stop.hidden = !busy;
      if (!error.hidden) error.textContent = t(errorKey);
      renderPalette();
    },
    dispose() { element.remove(); },
  };
}
