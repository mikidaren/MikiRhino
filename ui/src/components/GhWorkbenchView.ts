import type { GhSkillSaved, GhWorkbenchState, SendRequest, UiToHostRequest } from '../bridge/protocol';
import { isGhSkillSlug } from '../bridge/hostBridge';
import { t } from '../i18n';
import type { TranslationKey } from '../i18n';
import type { AppState, StoreAction } from '../state/store';
import { createInlineSliderCard } from './InlineSliderCard';
import { createGhWorkbenchGraph } from './GhWorkbenchGraph';

let nextViewId = 0;
function button(action: string, className = '') {
  const element = document.createElement('button'); element.type = 'button'; element.dataset.action = action; element.className = className;
  return element;
}
function field(name: string, maxLength: number, multiline = false) {
  const label = document.createElement('label'); const text = document.createElement('span');
  const input = document.createElement(multiline ? 'textarea' : 'input'); input.name = name; input.maxLength = maxLength;
  label.append(text, input); return { label, text, input };
}

export function createGhWorkbenchView(send: SendRequest, dispatch: (action: StoreAction) => void, focusPrompt: () => void) {
  const element = document.createElement('section'); element.className = 'gh-workbench gh-workbench-card';
  element.id = 'panel-workbench'; element.setAttribute('role', 'tabpanel'); element.setAttribute('aria-labelledby', 'tab-workbench');
  const summary = document.createElement('div'); summary.className = 'gh-summary';
  const title = document.createElement('h2'); const refresh = button('gh-refresh'); const stop = button('gh-stop', 'danger-button');
  const metrics = document.createElement('div'); metrics.className = 'gh-metrics'; metrics.setAttribute('role', 'group');
  const feedback = document.createElement('p'); feedback.className = 'gh-feedback'; feedback.setAttribute('role', 'status'); feedback.setAttribute('aria-live', 'polite'); feedback.hidden = true;
  summary.append(title, refresh, stop, metrics);
  const empty = document.createElement('div'); empty.className = 'gh-empty';
  const emptyTitle = document.createElement('h3'); const emptyHint = document.createElement('p');
  const emptyRefresh = button('gh-empty-refresh'); const start = button('gh-start-parametric', 'primary-button');
  const emptyActions = document.createElement('div'); emptyActions.className = 'gh-actions'; emptyActions.append(emptyRefresh, start);
  empty.append(emptyTitle, emptyHint, emptyActions);
  const content = document.createElement('div'); content.className = 'gh-content';
  const graphHeading = document.createElement('h3'); const graphHint = document.createElement('p'); graphHint.className = 'help-text';
  const graph = createGhWorkbenchGraph(selectNode);
  const drawer = document.createElement('section'); drawer.className = 'gh-diagnostic-drawer'; drawer.hidden = true;
  const drawerTitle = document.createElement('h3'); drawerTitle.tabIndex = -1; drawerTitle.id = `gh-node-title-${++nextViewId}`;
  drawer.setAttribute('aria-labelledby', drawerTitle.id);
  const drawerClose = button('gh-close-diagnostic', 'quiet-button');
  const drawerHealth = document.createElement('p'); drawerHealth.className = 'gh-diagnostic-health';
  const diagnostic = document.createElement('p'); diagnostic.className = 'gh-diagnostic-message';
  const upstreamHeading = document.createElement('h4'); const upstream = document.createElement('ul');
  const diagnose = button('gh-diagnose', 'primary-button');
  drawer.append(drawerTitle, drawerClose, drawerHealth, diagnostic, upstreamHeading, upstream, diagnose);
  const deck = document.createElement('section'); deck.className = 'gh-control-deck';
  const deckHeading = document.createElement('h3'); const deckHint = document.createElement('p'); deckHint.className = 'help-text';
  const cardHost = document.createElement('div'); const noControls = document.createElement('p'); noControls.className = 'empty-hint';
  deck.append(deckHeading, deckHint, cardHost, noControls);
  const actions = document.createElement('div'); actions.className = 'gh-output-actions';
  const outputGuard = document.createElement('p'); outputGuard.className = 'gh-preview-guard'; outputGuard.setAttribute('role', 'status'); outputGuard.hidden = true;
  const layer = field('gh-target-layer', 256); const bake = button('gh-bake'); const save = button('gh-open-save', 'primary-button');
  const tidy = button('gh-tidy'); const explanation = document.createElement('p');
  explanation.className = 'gh-explanation'; explanation.setAttribute('role', 'status'); explanation.hidden = true;
  actions.append(tidy, layer.label, bake, save);
  const saveForm = document.createElement('form'); saveForm.noValidate = true; saveForm.hidden = true; saveForm.className = 'gh-save-popover';
  saveForm.id = `gh-save-${nextViewId}`; save.setAttribute('aria-controls', saveForm.id); save.setAttribute('aria-expanded', 'false');
  const saveHeading = document.createElement('h3'); saveHeading.id = `${saveForm.id}-heading`; saveForm.setAttribute('aria-labelledby', saveHeading.id);
  const slug = field('gh-skill-slug', 49); slug.input.autocomplete = 'off'; slug.input.spellcheck = false;
  const name = field('gh-skill-name', 256); const nameZh = field('gh-skill-name-zh', 256); const description = field('gh-skill-description', 4096, true);
  const slugHint = document.createElement('small'); slugHint.id = `${saveForm.id}-slug-hint`; slug.input.setAttribute('aria-describedby', slugHint.id);
  const submit = button('gh-save-skill', 'primary-button'); submit.type = 'submit'; const closeSave = button('gh-close-save');
  const saveActions = document.createElement('div'); saveActions.className = 'gh-actions'; saveActions.append(submit, closeSave);
  const saveFeedback = document.createElement('p'); saveFeedback.className = 'gh-save-feedback'; saveFeedback.setAttribute('aria-live', 'polite'); saveFeedback.setAttribute('role', 'status');
  saveForm.append(saveHeading, slug.label, slugHint, name.label, nameZh.label, description.label, saveActions);
  content.append(graphHeading, graphHint, graph.element, drawer, deck, outputGuard, actions, saveForm);
  // A published-file receipt stays visible while the host refreshes its modeling context.
  element.append(summary, feedback, saveFeedback, explanation, empty, content);

  let current: AppState | null = null; let documentKey = ''; let rhinoDocumentId = ''; let selectedGuid: string | null = null;
  let card: ReturnType<typeof createInlineSliderCard> | null = null; let cardKey = '';
  let disposed = false; let pendingAction = false; let wasBusy = false;
  let controlsDirty = false;
  let feedbackKey: TranslationKey | null = null; let saveErrorKey: TranslationKey | null = null;
  let pendingSave: { key: string; slug: string } | null = null; let lastSave: GhSkillSaved | null = null; let savedResult: GhSkillSaved | null = null;
  let previousSnapshot: GhWorkbenchState | null = null;

  function liveSnapshot(): GhWorkbenchState | null {
    const snapshot = current?.ghWorkbench;
    return !disposed && current?.activeTab === 'workbench' && snapshot?.available && snapshot.ghDocumentId &&
      (!snapshot.documentId || snapshot.documentId === current.documentId) ? snapshot : null;
  }
  function request(value: UiToHostRequest): boolean {
    if (disposed) return false;
    try {
      if (send(value) === false) throw new Error();
      feedbackKey = null; return true;
    } catch { feedbackKey = 'workbench.sendFailed'; return false; }
    finally { renderFeedback(); }
  }
  function renderFeedback() {
    feedback.textContent = feedbackKey ? t(feedbackKey) : ''; feedback.hidden = !feedbackKey;
    feedback.setAttribute('role', feedbackKey === 'workbench.sendFailed' ? 'alert' : 'status');
    saveFeedback.replaceChildren();
    if (saveErrorKey) saveFeedback.textContent = t(saveErrorKey);
    else if (pendingSave) saveFeedback.textContent = t('workbench.saving');
    else if (savedResult) {
      const message = document.createElement('span'); message.textContent = savedResult.message || t(savedResult.ok ? 'workbench.saved' : 'workbench.saveFailed'); saveFeedback.append(message);
      if (savedResult.ok && savedResult.skillPath) { const path = document.createElement('code'); path.textContent = savedResult.skillPath; saveFeedback.append(path); }
    }
    saveFeedback.hidden = !saveFeedback.textContent;
    saveFeedback.setAttribute('role', saveErrorKey || savedResult && !savedResult.ok ? 'alert' : 'status');
  }
  function availability() {
    const snapshot = liveSnapshot(); const locked = !snapshot || !!current?.busy || pendingAction;
    const draftBlocked = controlsDirty || !!snapshot?.previewOnly;
    refresh.disabled = emptyRefresh.disabled = disposed || !!current?.busy;
    start.disabled = disposed || !!current?.busy;
    stop.hidden = !current?.busy; stop.disabled = disposed;
    bake.disabled = locked || draftBlocked || !snapshot?.bakeTargetGuids.length;
    tidy.disabled = locked || draftBlocked || current?.ghTidyState !== 'ready' || !snapshot?.nodes.length || snapshot.documentId !== current?.documentId;
    save.disabled = locked || draftBlocked; submit.disabled = locked || draftBlocked || !!pendingSave;
    outputGuard.textContent = t('workbench.previewGuard'); outputGuard.hidden = !draftBlocked;
    const node = snapshot?.nodes.find(node => node.guid === selectedGuid);
    diagnose.disabled = locked || !node || node.health === 'ok';
    const capability = current?.ghWorkbench?.controlsCard;
    card?.setStatus({ disabled: locked, stale: !capability || capability.documentId !== current?.documentId ||
      capability.targetId !== current?.ghWorkbench?.ghDocumentId || !current?.activeParameterCardIds.includes(capability.cardId) });
  }
  function inspect() {
    if (!current || current.busy || disposed) return;
    // Refresh discovers the active GH document; mutation requests retain their explicit target.
    request({ type: 'ghInspectWorkbench', payload: { ...(current.documentId ? { documentId: current.documentId } : {}) } });
  }
  function selectNode(guid: string) {
    if (!liveSnapshot()?.nodes.some(node => node.guid === guid)) return;
    selectedGuid = guid; graph.select(guid); renderDrawer(); drawerTitle.focus();
  }
  function renderDrawer() {
    const snapshot = current?.ghWorkbench; const node = snapshot?.nodes.find(node => node.guid === selectedGuid);
    drawer.hidden = !node;
    if (!node || !snapshot) return;
    drawer.dataset.health = node.health; drawerTitle.textContent = node.nickName || node.name;
    drawerHealth.textContent = `${node.name} · ${t(`workbench.health.${node.health}`)}`;
    diagnostic.textContent = node.diagnosticMessage || t(node.health === 'ok' ? 'workbench.noDiagnostic' : 'workbench.missingDiagnostic');
    upstream.replaceChildren();
    for (const guid of node.upstreamGuids) {
      const source = snapshot.nodes.find(candidate => candidate.guid.toLowerCase() === guid.toLowerCase());
      const item = document.createElement('li'); item.textContent = source ? [source.nickName || source.name, ...source.treeBadges].join(' · ') : guid;
      upstream.append(item);
    }
    if (!node.upstreamGuids.length) { const item = document.createElement('li'); item.textContent = t('workbench.noUpstream'); upstream.append(item); }
    diagnose.hidden = node.health === 'ok'; availability();
  }
  function closeDiagnostic() {
    const selected = selectedGuid; selectedGuid = null; drawer.hidden = true; graph.select(null); if (selected) graph.focus(selected);
  }
  function closePopover() { saveForm.hidden = true; save.setAttribute('aria-expanded', 'false'); save.focus(); }
  refresh.addEventListener('click', inspect); emptyRefresh.addEventListener('click', inspect);
  stop.addEventListener('click', () => request({ type: 'stopRun', payload: {} }));
  start.addEventListener('click', () => {
    if (current?.busy || disposed) return;
    dispatch({ type: 'parametricModeChanged', payload: { enabled: true } });
    dispatch({ type: 'activeTabChanged', payload: { tab: 'chat' } }); focusPrompt();
  });
  drawerClose.addEventListener('click', closeDiagnostic);
  drawer.addEventListener('keydown', event => { if (event.key === 'Escape') { event.preventDefault(); closeDiagnostic(); } });
  diagnose.addEventListener('click', () => {
    const snapshot = liveSnapshot(); const node = snapshot?.nodes.find(node => node.guid === selectedGuid);
    if (!snapshot?.ghDocumentId || !node || node.health === 'ok' || current?.busy || pendingAction) return;
    pendingAction = true;
    if (!request({ type: 'ghDiagnoseNode', payload: { ghDocumentId: snapshot.ghDocumentId, nodeGuid: node.guid } })) pendingAction = false;
    availability();
  });
  tidy.addEventListener('click', () => {
    const snapshot = liveSnapshot();
    if (!snapshot?.ghDocumentId || tidy.disabled || !snapshot.documentId || snapshot.documentId !== current?.documentId) return;
    pendingAction = true;
    if (!request({ type: 'ghTidyCanvas', payload: { ghDocumentId: snapshot.ghDocumentId, applyLayout: true, renameGenericSliders: true } })) pendingAction = false;
    else dispatch({ type: 'ghTidyRequested', payload: { ghDocumentId: snapshot.ghDocumentId } });
    availability();
  });
  bake.addEventListener('click', () => {
    const snapshot = liveSnapshot(); if (!snapshot?.ghDocumentId || !snapshot.bakeTargetGuids.length || current?.busy || pendingAction || controlsDirty || snapshot.previewOnly) return;
    const targetLayer = layer.input.value.trim(); pendingAction = true;
    if (!request({ type: 'ghBakeOutputs', payload: { ghDocumentId: snapshot.ghDocumentId, nodeGuids: [...snapshot.bakeTargetGuids],
      ...(targetLayer ? { targetLayer } : {}) } })) pendingAction = false;
    availability();
  });
  save.addEventListener('click', () => {
    const snapshot = liveSnapshot(); if (!snapshot || current?.busy || pendingAction || controlsDirty || snapshot.previewOnly) return;
    saveForm.hidden = !saveForm.hidden; save.setAttribute('aria-expanded', String(!saveForm.hidden));
    if (!saveForm.hidden) slug.input.focus();
  });
  closeSave.addEventListener('click', closePopover);
  saveForm.addEventListener('keydown', event => { if (event.key === 'Escape') { event.preventDefault(); closePopover(); } });
  saveForm.addEventListener('submit', event => {
    event.preventDefault(); const snapshot = liveSnapshot();
    if (!snapshot?.ghDocumentId || current?.busy || pendingAction || pendingSave || controlsDirty || snapshot.previewOnly) return;
    const proposedSlug = slug.input.value.trim(); const proposedName = name.input.value.trim(); const proposedDescription = description.input.value.trim();
    savedResult = null; saveErrorKey = null;
    const validSlug = isGhSkillSlug(proposedSlug); slug.input.setAttribute('aria-invalid', String(!validSlug));
    name.input.setAttribute('aria-invalid', String(!proposedName)); description.input.setAttribute('aria-invalid', String(!proposedDescription));
    if (!validSlug) { saveErrorKey = 'workbench.invalidSlug'; slug.input.focus(); }
    else if (!proposedName || !proposedDescription) { saveErrorKey = 'workbench.requiredMetadata'; (!proposedName ? name.input : description.input).focus(); }
    else {
      pendingSave = { key: current!.documentId, slug: proposedSlug };
      if (!request({ type: 'ghSaveAsSkill', payload: { ghDocumentId: snapshot.ghDocumentId, slug: proposedSlug, name: proposedName,
        ...(nameZh.input.value.trim() ? { nameZh: nameZh.input.value.trim() } : {}), description: proposedDescription } })) {
        pendingSave = null; saveErrorKey = 'workbench.saveFailed';
      }
    }
    renderFeedback(); availability();
  });

  return {
    element,
    refresh: inspect,
    update(state: AppState) {
      if (disposed) return;
      if (current?.ghTidyState === 'pending' && state.ghTidyState === 'stale') pendingAction = false;
      current = state; element.hidden = state.activeTab !== 'workbench';
      const snapshot = state.ghWorkbench; const nextDocument = `${state.documentId}/${snapshot?.ghDocumentId ?? ''}`;
      if (documentKey !== nextDocument) {
        const preserveReceipt = rhinoDocumentId === state.documentId && (!!pendingSave || !!savedResult);
        documentKey = nextDocument; rhinoDocumentId = state.documentId; selectedGuid = null; pendingAction = false; feedbackKey = null;
        layer.input.value = '';
        if (!preserveReceipt) {
          pendingSave = null; savedResult = null; saveErrorKey = null;
          slug.input.value = name.input.value = nameZh.input.value = description.input.value = '';
        }
        for (const input of [slug.input, name.input, description.input]) input.removeAttribute('aria-invalid');
        saveForm.hidden = true; save.setAttribute('aria-expanded', 'false');
      }
      if (wasBusy && !state.busy || previousSnapshot !== snapshot) pendingAction = false;
      wasBusy = state.busy; previousSnapshot = snapshot;
      if (lastSave !== state.ghSkillSaved) {
        lastSave = state.ghSkillSaved;
        if (pendingSave && pendingSave.key === state.documentId && lastSave && (!lastSave.slug || lastSave.slug === pendingSave.slug)) {
          pendingSave = null; savedResult = lastSave; saveErrorKey = null;
        }
      }
      tidy.textContent = t('workbench.tidy');
      explanation.textContent = state.ghExplanation ?? ''; explanation.hidden = !snapshot?.available || !state.ghExplanation;
      title.textContent = snapshot?.documentName || t('workbench.noDocument');
      refresh.textContent = emptyRefresh.textContent = t('workbench.refresh'); stop.textContent = t('composer.stop');
      metrics.setAttribute('aria-label', t('workbench.metrics')); metrics.replaceChildren();
      const values = snapshot?.metrics;
      if (values && snapshot?.available) {
        const number = (value: number) => new Intl.NumberFormat(state.locale, { maximumFractionDigits: 1 }).format(value);
        const entries: [TranslationKey, string | number, string?][] = [
          ['workbench.solveMetric', number(values.solveTotalMs)],
          ...(values.gfaM2 !== undefined ? [['workbench.gfaMetric', number(values.gfaM2)] as [TranslationKey, string]] : []),
          ...(values.wwrPct !== undefined ? [['workbench.wwrMetric', number(values.wwrPct)] as [TranslationKey, string]] : []),
          ['workbench.errorsMetric', values.errorCount, values.errorCount ? 'error' : 'ok'],
          ['workbench.warningsMetric', values.warningCount, values.warningCount ? 'warning' : 'ok'],
        ];
        for (const [label, value, health] of entries) { const pill = document.createElement('span'); pill.className = 'gh-metric'; pill.textContent = t(label, { value }); if (health) pill.dataset.health = health; metrics.append(pill); }
      }
      empty.hidden = !!snapshot?.available; content.hidden = !snapshot?.available;
      emptyTitle.textContent = t('workbench.emptyTitle'); emptyHint.textContent = t('workbench.emptyHint'); start.textContent = t('workbench.start');
      graphHeading.textContent = t('workbench.graph'); graphHint.textContent = t('workbench.graphHint');
      if (snapshot?.available) graph.update(snapshot, selectedGuid, state.locale);
      if (!snapshot?.nodes.some(node => node.guid === selectedGuid)) selectedGuid = null;
      drawerClose.textContent = t('common.close'); upstreamHeading.textContent = t('workbench.upstream'); diagnose.textContent = t('workbench.diagnose'); renderDrawer();
      deckHeading.textContent = t('workbench.controls'); deckHint.textContent = t('workbench.controlsHint');
      const capability = snapshot?.controlsCard;
      const groups = snapshot?.groupedControls.map(group => ({ id: group.stageId, title: group.stageTitle, names: group.controls.map(control => control.name) })) ?? [];
      // Preview telemetry can return older candidate values while the user is already editing again.
      // Only a new capability or changed schema replaces the local draft and its focused inputs.
      const nextCard = capability ? JSON.stringify([{ ...capability,
        controls: capability.controls.map(({ value: _value, ...schema }) => schema) }, groups]) : '';
      if (nextCard !== cardKey) {
        card?.dispose(); card = null; cardKey = nextCard; controlsDirty = false;
        if (capability) {
          card = createInlineSliderCard(capability, { groups, otherGroupTitle: () => t('workbench.otherStage'),
            onDraftChange: dirty => { controlsDirty = dirty; availability(); },
            labels: () => ({ apply: t('workbench.apply'), invalid: t('parameters.invalid'), stale: t('parameters.stale'), disabled: t('parameters.disabled'), error: t('parameters.error') }),
            onApply: payload => {
              const live = liveSnapshot(); const active = live?.controlsCard;
              if (!active || current?.busy || pendingAction || active.cardId !== payload.cardId || active.documentId !== current?.documentId ||
                active.targetId !== live.ghDocumentId || !current?.activeParameterCardIds.includes(active.cardId) ||
                send({ type: 'applyParameters', payload }) === false) throw new Error();
            },
          });
          cardHost.append(card.element);
        }
      }
      noControls.hidden = !!card; noControls.textContent = t(snapshot?.groupedControls.some(group => group.controls.length) ? 'workbench.controlsUnavailable' : 'workbench.noControls');
      layer.text.textContent = t('workbench.targetLayer'); layer.input.placeholder = t('workbench.defaultLayer');
      bake.textContent = t('workbench.bake'); save.textContent = saveHeading.textContent = t('workbench.save');
      slug.text.textContent = t('workbench.slug'); slugHint.textContent = t('workbench.slugHint'); name.text.textContent = t('workbench.skillName');
      nameZh.text.textContent = t('workbench.skillNameZh'); description.text.textContent = t('workbench.description');
      submit.textContent = t(pendingSave ? 'workbench.saving' : 'workbench.saveSubmit'); closeSave.textContent = t('common.close');
      renderFeedback(); availability();
    },
    dispose() { disposed = true; card?.dispose(); card = null; pendingSave = null; element.remove(); },
  };
}
