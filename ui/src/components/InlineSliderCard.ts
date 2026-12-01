export interface ParameterControlItem { name: string; label: string; min: number; max: number; step: number; value: number; unit?: string }
export interface ParameterControlsData {
  cardId: string; title: string; targetKind: 'Grasshopper' | 'PythonSkill'; targetId: string; controls: ParameterControlItem[];
}
export interface SliderLabels { apply: string; invalid: string; stale: string; disabled: string; error: string }
export interface ApplyParametersPayload {
  cardId: string; targetKind: ParameterControlsData['targetKind']; targetId: string; values: Record<string, number>; commit: boolean;
}
interface SliderOptions {
  labels: () => SliderLabels;
  onApply: (payload: ApplyParametersPayload) => void;
  onError?: () => void;
}

function validSchema(data: ParameterControlsData) {
  if (!data || typeof data.cardId !== 'string' || !data.cardId.trim() || typeof data.title !== 'string'
    || typeof data.targetId !== 'string' || !data.targetId.trim() || !['Grasshopper', 'PythonSkill'].includes(data.targetKind)
    || !Array.isArray(data.controls) || data.controls.length === 0 || data.controls.length > 32) return false;
  const names = new Set<string>();
  return data.controls.every(control => {
    if (!control || typeof control.name !== 'string' || !control.name.trim() || names.has(control.name)
      || typeof control.label !== 'string' || (control.unit !== undefined && typeof control.unit !== 'string')
      || ![control.min, control.max, control.step, control.value].every(Number.isFinite)
      || control.min >= control.max || control.step <= 0 || control.step > control.max - control.min
      || !Number.isFinite((control.max - control.min) / control.step)
      || (control.max - control.min) / control.step > Number.MAX_SAFE_INTEGER || control.min + control.step === control.min) return false;
    names.add(control.name); return true;
  });
}

function normalize(control: ParameterControlItem, value: number) {
  const count = (control.max - control.min) / control.step;
  const last = Math.floor(count + 8 * Number.EPSILON * Math.abs(count));
  const index = Math.max(0, Math.min(last, Math.round((Math.max(control.min, Math.min(control.max, value)) - control.min) / control.step)));
  const snapped = control.min + index * control.step;
  const rounded = Number(snapped.toPrecision(15));
  return Math.max(control.min, Math.min(control.max, Math.abs(rounded - snapped) < control.step * 1e-8 ? rounded : snapped));
}

export function createInlineSliderCard(data: ParameterControlsData, options: SliderOptions) {
  const element = document.createElement('section'); element.className = 'inline-slider-card';
  const title = document.createElement('h3'); title.textContent = typeof data?.title === 'string' ? data.title : '';
  const fields = document.createElement('div'); fields.className = 'parameter-controls';
  const status = document.createElement('p'); status.className = 'parameter-status'; status.setAttribute('role', 'status'); status.setAttribute('aria-live', 'polite');
  const apply = document.createElement('button'); apply.type = 'button'; apply.className = 'primary-button'; apply.dataset.action = 'apply-parameters';
  element.append(title, fields, status, apply);
  const valid = validSchema(data);
  if (valid) { element.dataset.cardId = data.cardId; element.dataset.targetKind = data.targetKind; element.dataset.targetId = data.targetId; }
  const identity = valid ? { cardId: data.cardId, targetKind: data.targetKind, targetId: data.targetId } : null;
  const controls = valid ? data.controls.map(control => ({ ...control })) : [];
  const values = new Map(controls.map(control => [control.name, normalize(control, control.value)]));
  const inputs: { range: HTMLInputElement; number: HTMLInputElement }[] = []; const invalidInputs = new Set<HTMLInputElement>();
  let timer: ReturnType<typeof setTimeout> | undefined; let disposed = false; let disabled = false; let stale = false; let submitted = false; let failed = false; let needsPreview = false;
  const available = () => valid && !disabled && !stale && !disposed;
  const cancelPreview = () => { if (timer !== undefined) clearTimeout(timer); timer = undefined; };
  function updateLabels() {
    const labels = options.labels(); apply.textContent = labels.apply;
    for (const input of inputs) input.range.disabled = input.number.disabled = !available();
    apply.disabled = !available() || invalidInputs.size > 0 || submitted;
    const key = !valid ? 'invalid' : stale ? 'stale' : disabled ? 'disabled' : failed ? 'error' : null;
    status.textContent = key ? labels[key] : ''; status.hidden = !key; status.setAttribute('role', key === 'error' || key === 'invalid' ? 'alert' : 'status');
  }
  function emit(commit: boolean) {
    if (!available() || !identity || invalidInputs.size > 0) return;
    try { options.onApply({ ...identity, values: Object.fromEntries(values), commit }); failed = false; needsPreview = false; }
    catch { failed = true; submitted = false; options.onError?.(); }
    updateLabels();
  }
  for (const control of controls) {
    const row = document.createElement('label'); row.className = 'parameter-control'; row.dataset.parameter = control.name;
    const label = document.createElement('span'); label.className = 'parameter-label'; label.textContent = control.label;
    const range = document.createElement('input'); range.type = 'range'; range.name = control.name;
    const number = document.createElement('input'); number.type = 'number'; number.className = 'parameter-number';
    const readout = document.createElement('span'); readout.className = 'parameter-readout';
    const unit = document.createElement('span'); unit.textContent = control.unit ?? ''; readout.append(number, unit);
    for (const input of [range, number]) {
      input.min = String(control.min); input.max = String(control.max); input.step = String(control.step);
      input.value = String(values.get(control.name)); input.setAttribute('aria-label', `${control.label}${control.unit ? ` (${control.unit})` : ''}`);
      input.addEventListener('input', () => {
        if (!available()) return;
        cancelPreview(); const value = input.valueAsNumber;
        if (!Number.isFinite(value)) { invalidInputs.add(input); input.setAttribute('aria-invalid', 'true'); updateLabels(); return; }
        invalidInputs.delete(number); invalidInputs.delete(range); number.removeAttribute('aria-invalid'); range.removeAttribute('aria-invalid');
        const next = normalize(control, value); const previous = values.get(control.name); values.set(control.name, next);
        range.value = number.value = String(next); submitted = false; failed = false; updateLabels();
        needsPreview ||= next !== previous;
        if (needsPreview) timer = setTimeout(() => { timer = undefined; emit(false); }, 250);
      });
    }
    inputs.push({ range, number }); row.append(label, readout, range); fields.append(row);
  }
  apply.addEventListener('click', () => {
    if (!available() || invalidInputs.size > 0 || submitted) return;
    cancelPreview(); submitted = true; emit(true);
  });
  updateLabels();
  return {
    element, updateLabels,
    setStatus(next: { disabled?: boolean; stale?: boolean }) {
      if (disposed) return;
      // A declined or failed Apply may retain this capability. Returning idle permits an explicit retry.
      if (disabled && next.disabled === false) submitted = false;
      if (next.disabled !== undefined) disabled = next.disabled;
      if (next.stale !== undefined) stale = next.stale;
      if (!available()) cancelPreview(); updateLabels();
    },
    dispose() { if (disposed) return; disposed = true; cancelPreview(); updateLabels(); element.remove(); },
  };
}
