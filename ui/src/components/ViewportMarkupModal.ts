import { isViewportImage } from '../bridge/viewportImage';

export type MarkupColor = '#ef4444' | '#f59e0b' | '#06b6d4';
export interface MarkupPoint { x: number; y: number }
export type MarkupStroke =
  | { tool: 'pen'; color: MarkupColor; points: MarkupPoint[] }
  | { tool: 'box'; color: MarkupColor; start: MarkupPoint; end: MarkupPoint }
  | { tool: 'arrow'; color: MarkupColor; start: MarkupPoint; end: MarkupPoint }
  | { tool: 'text'; color: MarkupColor; at: MarkupPoint; text: string };
export interface MarkupLabels {
  title: string; pen: string; box: string; arrow: string; text: string; color: string;
  red: string; amber: string; cyan: string; undo: string; clear: string; cancel: string; attach: string;
  textLabel: string; noteLabel: string; canvasLabel: string; loading: string; imageError: string; exportError: string;
}
export class MarkupStrokeStack {
  private items: MarkupStroke[] = [];
  get strokes(): readonly MarkupStroke[] { return this.items; }
  add(stroke: MarkupStroke) { this.items.push(stroke); }
  undo() { this.items.pop(); }
  clear() { this.items = []; }
}

export interface MarkupCapture { imageDataUrl: string; cameraSummary: string; viewportName: string }
export interface MarkupAttachment { annotatedViewportImage: string; cameraSummary: string; markupNote: string }
interface MarkupOptions {
  labels: () => MarkupLabels;
  onAttach: (attachment: MarkupAttachment) => void;
  onCancel?: () => void;
}

function drawStroke(ctx: CanvasRenderingContext2D, stroke: MarkupStroke) {
  ctx.save(); ctx.strokeStyle = stroke.color; ctx.fillStyle = stroke.color;
  ctx.lineWidth = 3; ctx.lineCap = 'round'; ctx.lineJoin = 'round';
  if (stroke.tool === 'text') {
    ctx.font = '20px sans-serif'; ctx.textBaseline = 'top'; ctx.fillText(stroke.text, stroke.at.x, stroke.at.y);
  } else if (stroke.tool === 'box') {
    ctx.strokeRect(Math.min(stroke.start.x, stroke.end.x), Math.min(stroke.start.y, stroke.end.y),
      Math.abs(stroke.end.x - stroke.start.x), Math.abs(stroke.end.y - stroke.start.y));
  } else if (stroke.tool === 'arrow') {
    const { start, end } = stroke; const angle = Math.atan2(end.y - start.y, end.x - start.x);
    const head = Math.min(14, Math.hypot(end.x - start.x, end.y - start.y) / 2);
    ctx.beginPath(); ctx.moveTo(start.x, start.y); ctx.lineTo(end.x, end.y);
    for (const turn of [-Math.PI / 6, Math.PI / 6]) {
      ctx.moveTo(end.x, end.y); ctx.lineTo(end.x - head * Math.cos(angle + turn), end.y - head * Math.sin(angle + turn));
    }
    ctx.stroke();
  } else if (stroke.points.length === 1) {
    ctx.beginPath(); ctx.arc(stroke.points[0]!.x, stroke.points[0]!.y, 1.5, 0, Math.PI * 2); ctx.fill();
  } else {
    ctx.beginPath(); ctx.moveTo(stroke.points[0]!.x, stroke.points[0]!.y);
    for (const point of stroke.points.slice(1)) ctx.lineTo(point.x, point.y);
    ctx.stroke();
  }
  ctx.restore();
}

export function createViewportMarkupModal(options: MarkupOptions) {
  const element = document.createElement('div'); element.className = 'markup-overlay'; element.hidden = true;
  const dialog = document.createElement('section'); dialog.className = 'markup-dialog'; dialog.setAttribute('role', 'dialog'); dialog.setAttribute('aria-modal', 'true');
  const title = document.createElement('h2'); const viewportName = document.createElement('p'); viewportName.className = 'help-text';
  const tools = document.createElement('div'); tools.className = 'markup-tools';
  const colors = document.createElement('div'); colors.className = 'markup-colors'; colors.setAttribute('role', 'group');
  const canvas = document.createElement('canvas'); canvas.className = 'markup-canvas'; canvas.width = 1; canvas.height = 1;
  canvas.style.touchAction = 'none'; canvas.setAttribute('role', 'img');
  const textField = document.createElement('label'); textField.className = 'markup-text-field';
  const textLabel = document.createElement('span'); const textInput = document.createElement('input'); textInput.name = 'markup-text'; textInput.maxLength = 160;
  textField.append(textLabel, textInput);
  const noteField = document.createElement('label'); noteField.className = 'markup-note-field';
  const noteLabel = document.createElement('span'); const note = document.createElement('textarea'); note.name = 'markup-note'; note.maxLength = 2000; note.rows = 2;
  noteField.append(noteLabel, note);
  const status = document.createElement('p'); status.className = 'markup-status'; status.setAttribute('aria-live', 'polite');
  const actions = document.createElement('div'); actions.className = 'markup-actions';
  function button(action: string) {
    const result = document.createElement('button'); result.type = 'button'; result.dataset.action = action; return result;
  }
  const undo = button('undo-markup'); const clear = button('clear-markup'); const cancel = button('cancel-markup'); const attach = button('attach-markup');
  attach.className = 'primary-button'; tools.append(undo, clear); actions.append(cancel, attach);
  dialog.append(title, viewportName, tools, colors, textField, canvas, noteField, status, actions); element.append(dialog);
  const stack = new MarkupStrokeStack(); const ctx = canvas.getContext('2d');
  let opened = false; let disposed = false; let generation = 0; let loaded = false;
  let previousFocus: HTMLElement | null = null; let capture: MarkupCapture | null = null; let image: HTMLImageElement | null = null;
  let tool: MarkupStroke['tool'] = 'pen'; let color: MarkupColor = '#ef4444'; let draft: MarkupStroke | null = null;
  let pointerId: number | null = null; let statusKey: 'loading' | 'imageError' | 'exportError' | null = null;
  const toolButtons = (['pen', 'box', 'arrow', 'text'] as const).map(value => {
    const control = button(`markup-${value}`); control.dataset.tool = value;
    control.addEventListener('click', () => { if (!active()) return; cancelStroke(); tool = value; updateLabels(); if (tool === 'text') textInput.focus(); });
    tools.insertBefore(control, undo); return { value, control };
  });
  const colorButtons = ([['#ef4444', 'red'], ['#f59e0b', 'amber'], ['#06b6d4', 'cyan']] as const).map(([value, name]) => {
    const control = button(`markup-${name}`); control.dataset.color = value; control.style.setProperty('--markup-color', value);
    control.addEventListener('click', () => { if (!active()) return; cancelStroke(); color = value; updateLabels(); });
    colors.append(control); return { value, name, control };
  });
  function active() { return opened && loaded && !disposed && element.isConnected; }
  function redraw() {
    if (!ctx) return;
    ctx.clearRect(0, 0, canvas.width, canvas.height);
    if (loaded && image) {
      ctx.drawImage(image, 0, 0, canvas.width, canvas.height);
      for (const stroke of stack.strokes) drawStroke(ctx, stroke);
      if (draft) drawStroke(ctx, draft);
    }
  }
  function cancelStroke() {
    const current = pointerId; pointerId = null; draft = null;
    if (current !== null && canvas.hasPointerCapture?.(current)) canvas.releasePointerCapture(current);
    redraw();
  }
  function updateLabels() {
    const labels = options.labels(); title.textContent = labels.title; dialog.setAttribute('aria-label', labels.title);
    canvas.setAttribute('aria-label', labels.canvasLabel); colors.setAttribute('aria-label', labels.color);
    textLabel.textContent = labels.textLabel; noteLabel.textContent = labels.noteLabel; textField.hidden = tool !== 'text';
    textInput.disabled = !active(); note.disabled = !active();
    for (const { value, control } of toolButtons) { control.textContent = labels[value]; control.setAttribute('aria-pressed', String(tool === value)); control.disabled = !active(); }
    for (const { value, name, control } of colorButtons) { control.textContent = labels[name]; control.setAttribute('aria-pressed', String(color === value)); control.disabled = !active(); }
    undo.textContent = labels.undo; clear.textContent = labels.clear; cancel.textContent = labels.cancel; attach.textContent = labels.attach;
    undo.disabled = clear.disabled = !active() || stack.strokes.length === 0; attach.disabled = !active();
    status.hidden = statusKey === null; status.textContent = statusKey ? labels[statusKey] : '';
    status.setAttribute('role', statusKey && statusKey !== 'loading' ? 'alert' : 'status');
  }
  function close() {
    generation++; const wasOpened = opened; opened = false; loaded = false; capture = null;
    if (image) { image.onload = null; image.onerror = null; image.removeAttribute('src'); image = null; }
    cancelStroke(); stack.clear(); textInput.value = ''; note.value = ''; statusKey = null;
    element.hidden = true; updateLabels();
    if (wasOpened && previousFocus?.isConnected) previousFocus.focus(); previousFocus = null;
  }
  function dismiss() { if (!opened || disposed) return; close(); options.onCancel?.(); }
  function point(event: PointerEvent): MarkupPoint {
    const bounds = canvas.getBoundingClientRect();
    return {
      x: Math.max(0, Math.min(canvas.width, (event.clientX - bounds.left) * canvas.width / (bounds.width || 1))),
      y: Math.max(0, Math.min(canvas.height, (event.clientY - bounds.top) * canvas.height / (bounds.height || 1))),
    };
  }
  function extend(event: PointerEvent) {
    if (!draft || draft.tool === 'text') return;
    const next = point(event);
    if (draft.tool === 'pen') {
      const previous = draft.points[draft.points.length - 1]!;
      if (previous.x !== next.x || previous.y !== next.y) draft.points.push(next);
    } else draft.end = next;
  }
  canvas.addEventListener('pointerdown', event => {
    if (!active() || pointerId !== null || !event.isPrimary || event.button !== 0) return;
    event.preventDefault(); const start = point(event);
    if (tool === 'text') {
      const text = textInput.value.trim().slice(0, 160); if (!text) { textInput.focus(); return; }
      stack.add({ tool, color, at: start, text }); redraw(); updateLabels(); return;
    }
    pointerId = event.pointerId; draft = tool === 'pen' ? { tool, color, points: [start] } : { tool, color, start, end: start };
    try { canvas.setPointerCapture(event.pointerId); }
    catch { cancelStroke(); } // A pointer may have ended before the WebView delivers its down event.
    redraw();
  });
  canvas.addEventListener('pointermove', event => { if (event.pointerId === pointerId && active()) { extend(event); redraw(); } });
  canvas.addEventListener('pointerup', event => {
    if (event.pointerId !== pointerId || !active()) return;
    extend(event);
    if (draft && (draft.tool === 'pen' || draft.tool === 'text' || draft.start.x !== draft.end.x || draft.start.y !== draft.end.y)) stack.add(draft);
    cancelStroke(); updateLabels();
  });
  for (const type of ['pointercancel', 'lostpointercapture']) canvas.addEventListener(type, event => {
    if ((event as PointerEvent).pointerId === pointerId) { cancelStroke(); updateLabels(); }
  });
  undo.addEventListener('click', () => { if (!active()) return; cancelStroke(); stack.undo(); redraw(); updateLabels(); });
  clear.addEventListener('click', () => { if (!active()) return; cancelStroke(); stack.clear(); redraw(); updateLabels(); });
  cancel.addEventListener('click', dismiss); element.addEventListener('click', event => { if (event.target === element) dismiss(); });
  attach.addEventListener('click', () => {
    if (!active() || !capture) return;
    cancelStroke(); let annotatedViewportImage: string;
    try {
      annotatedViewportImage = canvas.toDataURL('image/png');
      if (annotatedViewportImage.length > 4 * 1024 * 1024 || !isViewportImage(annotatedViewportImage)) throw new Error();
    } catch { statusKey = 'exportError'; updateLabels(); return; }
    const attachment = { annotatedViewportImage, cameraSummary: capture.cameraSummary, markupNote: note.value.trim().slice(0, 2000) };
    close(); options.onAttach(attachment);
  });
  const keydown = (event: KeyboardEvent) => {
    if (!opened || disposed) return;
    if (event.key === 'Escape') { event.preventDefault(); dismiss(); }
    if (event.key === 'Tab') {
      const controls = Array.from(dialog.querySelectorAll<HTMLElement>('button:not(:disabled), input:not(:disabled), textarea:not(:disabled)')).filter(item => !item.closest('[hidden]'));
      const index = controls.indexOf(document.activeElement as HTMLElement); event.preventDefault();
      controls[(index + (event.shiftKey ? -1 : 1) + controls.length) % controls.length]?.focus();
    }
  };
  document.addEventListener('keydown', keydown);
  return {
    element, close, updateLabels,
    open(value: MarkupCapture) {
      if (disposed) return;
      const restore = opened ? previousFocus : document.activeElement as HTMLElement;
      close(); previousFocus = restore; opened = true; capture = { ...value }; element.hidden = false;
      tool = 'pen'; color = '#ef4444'; viewportName.textContent = value.viewportName; statusKey = 'loading'; updateLabels(); cancel.focus();
      const token = generation;
      if (!ctx || !isViewportImage(value.imageDataUrl)) { statusKey = 'imageError'; updateLabels(); return; }
      const pending = new Image(); image = pending;
      pending.onload = () => {
        if (disposed || !opened || token !== generation || !element.isConnected) return;
        const width = pending.naturalWidth; const height = pending.naturalHeight;
        if (!Number.isFinite(width) || !Number.isFinite(height) || width <= 0 || height <= 0) { statusKey = 'imageError'; updateLabels(); return; }
        const scale = Math.min(1, 1280 / width, 1280 / height);
        canvas.width = Math.max(1, Math.round(width * scale)); canvas.height = Math.max(1, Math.round(height * scale));
        loaded = true; statusKey = null; redraw(); updateLabels();
      };
      pending.onerror = () => { if (!disposed && opened && token === generation) { loaded = false; statusKey = 'imageError'; updateLabels(); } };
      pending.src = value.imageDataUrl;
    },
    dispose() { if (disposed) return; close(); disposed = true; document.removeEventListener('keydown', keydown); element.remove(); },
  };
}
