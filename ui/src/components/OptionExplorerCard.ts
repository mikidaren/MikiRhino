import type { DesignOption, DesignOptionSetPayload, SendRequest } from '../bridge/protocol';
import { copyDesignOptions, isDesignOptions, isOptionThumbnail } from '../bridge/designOptions';
import { getLocale, t } from '../i18n';
import type { TranslationKey } from '../i18n';

export function createOptionExplorerCard(initial: DesignOptionSetPayload, send: SendRequest,
  openImage: (image: string) => void = () => {}) {
  const element = document.createElement('section'); element.className = 'option-explorer';
  const heading = document.createElement('h3');
  const notice = document.createElement('p'); notice.className = 'option-notice'; notice.setAttribute('role', 'status'); notice.setAttribute('aria-live', 'polite');
  const grid = document.createElement('div'); grid.className = 'option-grid';
  const discard = document.createElement('button'); discard.type = 'button'; discard.className = 'secondary-button'; discard.dataset.action = 'discard-options';
  element.append(heading, notice, grid, discard);
  let current = isDesignOptions(initial) ? copyDesignOptions(initial) : null;
  let disabled = false; let stale = false; let disposed = false; let pending = false; let failed = false;
  let generation = 0;
  const actions: { button: HTMLButtonElement; optionId: string; commit: boolean }[] = [];
  const available = () => !!current && !current.isResolved && !disabled && !stale && !disposed && !pending;
  const number = (n: number) => new Intl.NumberFormat(getLocale(), { maximumFractionDigits: 2 }).format(n);
  function updateStatus() {
    const active = current?.options.find(o => o.optionId === current?.activeOptionId);
    const key: TranslationKey | null = !current ? 'options.invalid' : current.resolution === 'Committed' ? 'options.committed'
      : current.resolution === 'Discarded' ? 'options.discarded' : stale || current.resolution === 'Stale' ? 'options.stale'
        : failed ? 'options.error' : pending || disabled ? 'options.waiting' : active ? 'options.active' : 'options.choose';
    notice.textContent = key ? t(key, { code: active?.code ?? '' }) : '';
    notice.setAttribute('role', failed || !current ? 'alert' : 'status');
    element.dataset.resolution = current?.resolution ?? 'Invalid';
    for (const action of actions) action.button.disabled = !available() || action.commit && current?.activeOptionId !== action.optionId;
    discard.disabled = !available(); discard.textContent = t('options.discard');
  }
  function invoke(type: 'previewDesignOption' | 'commitDesignOption' | 'discardDesignOptions', optionId?: string) {
    if (!available() || !current || optionId !== undefined && !current.options.some(o => o.optionId === optionId) ||
        type === 'commitDesignOption' && current.activeOptionId !== optionId) return;
    pending = true; failed = false; updateStatus();
    try {
      const accepted = type === 'discardDesignOptions' ? send({ type, payload: { setId: current.setId } })
        : send({ type, payload: { setId: current.setId, optionId: optionId! } });
      if (accepted === false) throw new Error();
    } catch { pending = false; failed = true; updateStatus(); }
  }
  discard.addEventListener('click', () => invoke('discardDesignOptions'));
  function optionCard(option: DesignOption) {
    const rendered = generation;
    const card = document.createElement('article'); card.className = 'design-option option-card'; card.dataset.optionId = option.optionId;
    card.classList.toggle('is-active', current?.activeOptionId === option.optionId);
    const title = document.createElement('h4'); const code = document.createElement('span'); code.className = 'option-code'; code.textContent = option.code;
    const name = document.createElement('span'); name.textContent = option.title; title.append(code, name); card.append(title);
    if (isOptionThumbnail(option.thumbnailDataUrl)) {
      const source = option.thumbnailDataUrl;
      const thumbnail = document.createElement('button'); thumbnail.type = 'button'; thumbnail.className = 'option-thumbnail'; thumbnail.setAttribute('aria-label', t('options.openImage', { code: option.code }));
      const image = document.createElement('img'); image.src = source; image.alt = t('options.image', { code: option.code }); image.loading = 'lazy'; thumbnail.append(image);
      thumbnail.addEventListener('click', () => { if (!disposed && rendered === generation) openImage(source); }); card.append(thumbnail);
    }
    const summary = document.createElement('p'); summary.className = 'option-summary'; summary.textContent = option.summary; card.append(summary);
    const metrics = document.createElement('dl'); metrics.className = 'option-metrics';
    const delta = current?.comparison.deltas.find(d => d.optionId === option.optionId);
    const rows: { label: TranslationKey; value?: number; delta?: number; best?: boolean; suffix?: string }[] = [
      { label: 'options.gfa', ...(option.metrics.gfaM2 !== undefined ? { value: option.metrics.gfaM2 } : {}), ...(delta?.gfaM2 !== undefined ? { delta: delta.gfaM2 } : {}), best: current?.comparison.bestGfaOptionId === option.optionId, suffix: ' m²' },
      { label: 'options.wwr', ...(option.metrics.wwrPct !== undefined ? { value: option.metrics.wwrPct } : {}), ...(delta?.wwrPct !== undefined ? { delta: delta.wwrPct } : {}), suffix: '%' },
      { label: 'options.far', ...(option.metrics.far !== undefined ? { value: option.metrics.far } : {}), ...(delta?.far !== undefined ? { delta: delta.far } : {}) },
      { label: 'options.issues', ...(option.metrics.openBimIssues !== undefined ? { value: option.metrics.openBimIssues } : {}), ...(delta?.openBimIssues !== undefined ? { delta: delta.openBimIssues } : {}), best: current?.comparison.lowestIssuesOptionId === option.optionId },
    ];
    for (const row of rows) {
      const label = document.createElement('dt'); label.textContent = t(row.label);
      const value = document.createElement('dd'); value.textContent = row.value === undefined ? t('options.unknown') : number(row.value) + (row.suffix ?? '');
      if (row.best) { const pill = document.createElement('span'); pill.className = 'option-best'; pill.textContent = t(row.label === 'options.gfa' ? 'options.highest' : 'options.lowest'); value.append(pill); }
      if (option.code !== 'A' && row.delta !== undefined) {
        const difference = document.createElement('small'); difference.className = 'option-delta';
        difference.textContent = t('options.delta', { value: (row.delta > 0 ? '+' : '') + number(row.delta) }); value.append(difference);
      }
      metrics.append(label, value);
    }
    const envelope = document.createElement('dt'); envelope.textContent = t('options.envelope');
    const compliant = document.createElement('dd'); compliant.textContent = t(option.metrics.envelopeCompliant === undefined ? 'options.unknown' : option.metrics.envelopeCompliant ? 'options.compliant' : 'options.noncompliant'); metrics.append(envelope, compliant);
    for (const [label, content] of Object.entries(option.metrics.customMetrics ?? {})) {
      const dt = document.createElement('dt'); dt.textContent = label; const dd = document.createElement('dd'); dd.textContent = content; metrics.append(dt, dd);
    }
    const buttons = document.createElement('div'); buttons.className = 'option-actions';
    for (const commit of [false, true]) {
      const button = document.createElement('button'); button.type = 'button'; button.className = commit ? 'primary-button' : 'secondary-button';
      button.dataset.action = commit ? 'commit-option' : 'preview-option'; button.dataset.optionId = option.optionId;
      button.textContent = t(commit ? 'options.commit' : 'options.preview'); button.setAttribute('aria-label', t(commit ? 'options.commitLabel' : 'options.previewLabel', { code: option.code }));
      if (!commit) button.setAttribute('aria-pressed', String(current?.activeOptionId === option.optionId));
      button.addEventListener('click', () => { if (rendered === generation) invoke(commit ? 'commitDesignOption' : 'previewDesignOption', option.optionId); });
      actions.push({ button, optionId: option.optionId, commit }); buttons.append(button);
    }
    card.append(metrics, buttons); return card;
  }
  function render() {
    generation++;
    heading.textContent = current?.title ?? t('options.title'); actions.length = 0;
    if (current) { element.dataset.setId = current.setId; grid.replaceChildren(...current.options.map(optionCard)); }
    else grid.replaceChildren();
    updateStatus();
  }
  render();
  return {
    element,
    update(data: DesignOptionSetPayload) { if (disposed) return; current = isDesignOptions(data) ? copyDesignOptions(data) : null; pending = false; failed = false; render(); },
    updateLabels: render,
    setStatus(status: { disabled: boolean; stale: boolean }) {
      disabled = status.disabled; stale = status.stale; if (!disabled) pending = false; updateStatus();
    },
    dispose() { if (disposed) return; disposed = true; updateStatus(); element.remove(); },
  };
}
