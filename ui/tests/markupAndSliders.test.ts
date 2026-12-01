import { afterEach, describe, expect, it, vi } from 'vitest';
import { MarkupStrokeStack, createViewportMarkupModal } from '../src/components/ViewportMarkupModal';
import type { MarkupLabels, MarkupStroke } from '../src/components/ViewportMarkupModal';
import { createInlineSliderCard } from '../src/components/InlineSliderCard';
import type { ParameterControlsData, SliderLabels } from '../src/components/InlineSliderCard';

const png = 'data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+a6SsAAAAASUVORK5CYII=';
const markupLabels: MarkupLabels = {
  title: 'Sketch viewport', pen: 'Pen', box: 'Box', arrow: 'Arrow', text: 'Text', color: 'Color',
  red: 'Red', amber: 'Amber', cyan: 'Cyan', undo: 'Undo', clear: 'Clear', cancel: 'Cancel', attach: 'Attach to prompt',
  textLabel: 'Text to place', noteLabel: 'Note for the prompt', canvasLabel: 'Viewport markup canvas',
  loading: 'Loading viewport', imageError: 'Viewport unavailable', exportError: 'Could not export the image',
};
const sliderLabels: SliderLabels = { apply: 'Apply', invalid: 'Invalid parameter controls', stale: 'These controls are stale', disabled: 'Controls unavailable', error: 'Could not send the parameters' };
const cleanup: (() => void)[] = [];
afterEach(() => {
  for (const dispose of cleanup.splice(0)) dispose();
  document.body.replaceChildren(); vi.useRealTimers(); vi.restoreAllMocks(); vi.unstubAllGlobals();
});

function drawingFixture() {
  const contexts = new Map<HTMLCanvasElement, CanvasRenderingContext2D>();
  const images: HTMLImageElement[] = [];
  vi.spyOn(globalThis, 'Image').mockImplementation(() => {
    const image = document.createElement('img'); images.push(image); return image;
  });
  vi.spyOn(HTMLCanvasElement.prototype, 'getContext').mockImplementation(function (this: HTMLCanvasElement) {
    if (!contexts.has(this)) contexts.set(this, {
      clearRect: vi.fn(), drawImage: vi.fn(), save: vi.fn(), restore: vi.fn(), beginPath: vi.fn(),
      moveTo: vi.fn(), lineTo: vi.fn(), stroke: vi.fn(), strokeRect: vi.fn(), arc: vi.fn(), fill: vi.fn(), fillText: vi.fn(),
    } as unknown as CanvasRenderingContext2D);
    return contexts.get(this)!;
  } as never);
  const exportImage = vi.spyOn(HTMLCanvasElement.prototype, 'toDataURL').mockReturnValue(png);
  const onAttach = vi.fn(); const onCancel = vi.fn();
  const modal = createViewportMarkupModal({ labels: () => markupLabels, onAttach, onCancel }); cleanup.push(modal.dispose);
  document.body.append(modal.element);
  const canvas = modal.element.querySelector('canvas')!;
  canvas.setPointerCapture = vi.fn(); canvas.releasePointerCapture = vi.fn(); canvas.hasPointerCapture = vi.fn(() => true);
  vi.spyOn(canvas, 'getBoundingClientRect').mockReturnValue({ x: 10, y: 20, left: 10, top: 20, width: 640, height: 360, right: 650, bottom: 380, toJSON: () => ({}) });
  const click = (selector: string) => modal.element.querySelector<HTMLButtonElement>(selector)!.click();
  const load = (width = 1920, height = 1080, index = images.length - 1) => {
    const image = images[index]!;
    Object.defineProperties(image, { naturalWidth: { value: width, configurable: true }, naturalHeight: { value: height, configurable: true } });
    image.dispatchEvent(new Event('load'));
  };
  const open = () => modal.open({ imageDataUrl: png, cameraSummary: 'eye=(1,2,3); target=(0,0,0)', viewportName: 'Perspective' });
  const pointer = (type: string, x: number, y: number, pointerId = 1, isPrimary = true) => {
    const event = new Event(type, { bubbles: true, cancelable: true });
    Object.defineProperties(event, { clientX: { value: x }, clientY: { value: y }, pointerId: { value: pointerId }, isPrimary: { value: isPrimary }, button: { value: 0 } });
    canvas.dispatchEvent(event);
  };
  return { modal, canvas, images, contexts, exportImage, onAttach, onCancel, click, load, open, pointer };
}

describe('viewport markup', () => {
  it('retains typed strokes in order and redraws the same state after undo and clear', () => {
    const stack = new MarkupStrokeStack();
    const pen: MarkupStroke = { tool: 'pen', color: '#ef4444', points: [{ x: 1, y: 2 }, { x: 5, y: 8 }] };
    const box: MarkupStroke = { tool: 'box', color: '#06b6d4', start: { x: 2, y: 3 }, end: { x: 8, y: 9 } };
    stack.add(pen); stack.add(box);
    expect(stack.strokes).toEqual([pen, box]); stack.undo(); expect(stack.strokes).toEqual([pen]);
    stack.clear(); stack.undo(); expect(stack.strokes).toEqual([]);
  });

  it('renders pen, box, arrow and text commands over a proportionally bounded background', () => {
    const f = drawingFixture(); f.open(); f.load();
    const ctx = f.contexts.get(f.canvas)!;
    expect([f.canvas.width, f.canvas.height]).toEqual([1280, 720]);
    expect(ctx.drawImage).toHaveBeenLastCalledWith(f.images[0], 0, 0, 1280, 720);
    f.pointer('pointerdown', 20, 30); f.pointer('pointermove', 30, 40); f.pointer('pointerup', 40, 50);
    expect(ctx.moveTo).toHaveBeenCalledWith(20, 20); expect(ctx.lineTo).toHaveBeenCalledWith(60, 60);
    expect(f.canvas.setPointerCapture).toHaveBeenCalledWith(1); expect(f.canvas.releasePointerCapture).toHaveBeenCalledWith(1);
    f.click('[data-tool="box"]'); f.click('[data-color="#f59e0b"]');
    f.pointer('pointerdown', 60, 60); f.pointer('pointerup', 20, 30);
    expect(ctx.strokeRect).toHaveBeenLastCalledWith(20, 20, 80, 60); expect(ctx.strokeStyle).toBe('#f59e0b');
    f.click('[data-tool="arrow"]'); f.click('[data-color="#06b6d4"]');
    f.pointer('pointerdown', 20, 30); f.pointer('pointerup', 70, 30);
    expect(ctx.lineTo).toHaveBeenCalledWith(120, 20);
    const arrowLines = vi.mocked(ctx.lineTo).mock.calls.slice(-3);
    expect(arrowLines[1]![0]).toBeLessThan(120); expect(arrowLines[1]![1]).toBeGreaterThan(20);
    expect(arrowLines[2]![0]).toBeLessThan(120); expect(arrowLines[2]![1]).toBeLessThan(20);
    f.click('[data-tool="text"]');
    f.modal.element.querySelector<HTMLInputElement>('[name="markup-text"]')!.value = '<img onerror=evil()> Keep this bay';
    f.pointer('pointerdown', 25, 35);
    expect(ctx.fillText).toHaveBeenLastCalledWith('<img onerror=evil()> Keep this bay', 30, 30);
    expect(f.modal.element.querySelector('img,script')).toBeNull();
    f.click('[data-action="undo-markup"]'); vi.mocked(ctx.fillText).mockClear();
    f.click('[data-action="clear-markup"]');
    expect(ctx.fillText).not.toHaveBeenCalled();
    expect(ctx.drawImage).toHaveBeenLastCalledWith(f.images[0], 0, 0, 1280, 720);
    expect(f.modal.element.querySelector<HTMLButtonElement>('[data-action="undo-markup"]')!.disabled).toBe(true);
  });

  it('discards interrupted pointers and ignores other pointer streams', () => {
    const f = drawingFixture(); f.open(); f.load();
    f.pointer('pointerdown', 20, 30); f.pointer('pointerdown', 80, 90, 2, false);
    f.pointer('pointermove', 100, 100, 2, false); f.pointer('pointerup', 100, 100, 2, false);
    f.pointer('pointercancel', 30, 40);
    expect(f.modal.element.querySelector<HTMLButtonElement>('[data-action="undo-markup"]')!.disabled).toBe(true);
    expect(f.canvas.releasePointerCapture).toHaveBeenCalledWith(1);
    f.pointer('pointerdown', 20, 30, 3); f.pointer('lostpointercapture', 20, 30, 3);
    expect(f.modal.element.querySelector<HTMLButtonElement>('[data-action="undo-markup"]')!.disabled).toBe(true);
  });

  it('attaches one composited PNG with the camera and note, then restores focus', () => {
    const opener = document.createElement('button'); document.body.append(opener); opener.focus();
    const f = drawingFixture(); f.open();
    expect(f.modal.element.querySelector<HTMLButtonElement>('[data-action="attach-markup"]')!.disabled).toBe(true);
    f.load(2160, 3840); expect([f.canvas.width, f.canvas.height]).toEqual([720, 1280]);
    f.modal.element.querySelector<HTMLTextAreaElement>('[name="markup-note"]')!.value = '  Recess this bay  ';
    f.click('[data-action="attach-markup"]'); f.click('[data-action="attach-markup"]');
    expect(f.exportImage).toHaveBeenCalledWith('image/png');
    expect(f.onAttach).toHaveBeenCalledExactlyOnceWith({ annotatedViewportImage: png, cameraSummary: 'eye=(1,2,3); target=(0,0,0)', markupNote: 'Recess this bay' });
    expect(f.modal.element.hidden).toBe(true); expect(document.activeElement).toBe(opener); expect(f.onCancel).not.toHaveBeenCalled();
  });

  it('rejects exports over four MiB without attaching or closing the draft', () => {
    const f = drawingFixture(); f.open(); f.load(); f.exportImage.mockReturnValue(png + 'A'.repeat(4 * 1024 * 1024));
    f.click('[data-action="attach-markup"]');
    expect(f.onAttach).not.toHaveBeenCalled(); expect(f.modal.element.hidden).toBe(false);
    expect(f.modal.element.querySelector('[role="alert"]')?.textContent).toBe(markupLabels.exportError);
  });

  it('invalidates image callbacks after reopening and closing the dialog', () => {
    const f = drawingFixture(); f.open(); const oldLoad = f.images[0]!.onload;
    f.open(); f.load(800, 600); const currentLoad = f.images[1]!.onload;
    oldLoad?.call(f.images[0]!, new Event('load'));
    expect([f.canvas.width, f.canvas.height]).toEqual([800, 600]);
    expect(f.contexts.get(f.canvas)!.drawImage).toHaveBeenLastCalledWith(f.images[1], 0, 0, 800, 600);
    f.modal.close(); currentLoad?.call(f.images[1]!, new Event('load'));
    expect(f.modal.element.hidden).toBe(true);
    expect(f.modal.element.querySelector<HTMLButtonElement>('[data-action="attach-markup"]')!.disabled).toBe(true);
  });

  it('contains keyboard focus, cancels on Escape, and removes listeners on disposal', () => {
    const opener = document.createElement('button'); document.body.append(opener); opener.focus();
    const f = drawingFixture(); f.open(); f.load(); f.click('[data-tool="text"]');
    const input = f.modal.element.querySelector<HTMLInputElement>('[name="markup-text"]')!; input.focus();
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Tab', bubbles: true }));
    expect(f.modal.element.contains(document.activeElement)).toBe(true);
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }));
    expect(f.onCancel).toHaveBeenCalledOnce(); expect(document.activeElement).toBe(opener);
    f.modal.dispose(); document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }));
    expect(f.onCancel).toHaveBeenCalledOnce(); expect(f.modal.element.isConnected).toBe(false);
  });

  it('fails closed for unsafe image sources and decode errors', () => {
    const f = drawingFixture(); f.modal.open({ imageDataUrl: 'https://example.test/track.png', viewportName: '<script>evil()</script>', cameraSummary: '' });
    expect(f.images).toHaveLength(0); expect(f.modal.element.querySelector('script')).toBeNull();
    expect(f.modal.element.querySelector('[role="alert"]')?.textContent).toBe(markupLabels.imageError);
    f.open(); f.images[0]!.dispatchEvent(new Event('error'));
    expect(f.modal.element.querySelector('[role="alert"]')?.textContent).toBe(markupLabels.imageError);
    expect(f.modal.element.querySelector<HTMLButtonElement>('[data-action="attach-markup"]')!.disabled).toBe(true);
  });
});

const cardData = (): ParameterControlsData => ({
  cardId: 'card-1', title: 'Facade depth', targetKind: 'Grasshopper', targetId: 'definition-1',
  controls: [{ name: 'depth', label: 'Depth', min: 0, max: 10, step: 0.25, value: 2, unit: 'm' }],
});
function sliderFixture(data = cardData()) {
  vi.useFakeTimers(); const onApply = vi.fn(); const onError = vi.fn();
  const card = createInlineSliderCard(data, { labels: () => sliderLabels, onApply, onError }); cleanup.push(card.dispose); document.body.append(card.element);
  const number = card.element.querySelector<HTMLInputElement>('input[type="number"]');
  const range = card.element.querySelector<HTMLInputElement>('input[type="range"]');
  const apply = card.element.querySelector<HTMLButtonElement>('[data-action="apply-parameters"]')!;
  const edit = (value: string) => { number!.value = value; number!.dispatchEvent(new Event('input', { bubbles: true })); };
  return { card, onApply, onError, number, range, apply, edit };
}

describe('inline parameter controls', () => {
  it('renders clamped values, units and the exact range schema without sending on mount', () => {
    const data = cardData(); data.controls[0]!.value = 50;
    const f = sliderFixture(data);
    expect(f.range?.value).toBe('10'); expect(f.number?.value).toBe('10');
    expect([f.range?.min, f.range?.max, f.range?.step]).toEqual(['0', '10', '0.25']);
    expect(f.card.element.textContent).toContain('m'); vi.advanceTimersByTime(1000); expect(f.onApply).not.toHaveBeenCalled();
  });

  it('coalesces input changes for 250 ms and previews all current finite snapped values', () => {
    const data = cardData(); data.controls.push({ name: '__proto__', label: 'Height', min: 0.05, max: 1, step: 0.1, value: 0.26 });
    const f = sliderFixture(data); f.edit('-50'); vi.advanceTimersByTime(200); f.edit('0.62');
    expect(f.number?.value).toBe('0.5'); expect(f.range?.value).toBe('0.5');
    vi.advanceTimersByTime(249); expect(f.onApply).not.toHaveBeenCalled(); vi.advanceTimersByTime(1);
    expect(f.onApply).toHaveBeenCalledExactlyOnceWith({ cardId: 'card-1', targetKind: 'Grasshopper', targetId: 'definition-1', values: { depth: 0.5, ['__proto__']: 0.25 }, commit: false });
  });

  it('snaps against the minimum without emitting an unreachable maximum step', () => {
    const data = cardData(); data.controls[0] = { name: 'depth', label: 'Depth', min: 0.05, max: 1, step: 0.1, value: 0.26 };
    const f = sliderFixture(data); expect(f.number?.value).toBe('0.25'); f.edit('100');
    expect(f.number?.value).toBe('0.95'); expect(f.range?.value).toBe('0.95');
    vi.advanceTimersByTime(250); expect(f.onApply.mock.calls[0]![0].values.depth).toBe(0.95);
  });

  it('keeps a queued preview when repeated pointer ticks snap to the same value', () => {
    const f = sliderFixture(); f.edit('3.02'); vi.advanceTimersByTime(100); f.edit('3.09');
    vi.advanceTimersByTime(250); expect(f.onApply).toHaveBeenCalledOnce(); expect(f.onApply.mock.calls[0]![0].values.depth).toBe(3);
  });

  it('preserves distinct finite values when the minimum has many significant digits', () => {
    const data = cardData(); data.controls[0] = { name: 'depth', label: 'Depth', min: 1000000000000000, max: 1000000000000010, step: 1, value: 1000000000000001 };
    const f = sliderFixture(data); expect(f.number?.value).toBe('1000000000000001');
    f.edit('1000000000000002'); vi.advanceTimersByTime(250);
    expect(f.onApply.mock.calls[0]![0].values.depth).toBe(1000000000000002);
  });

  it('sends range interaction as a preview and makes Apply cancel the queued preview', () => {
    const f = sliderFixture(); f.range!.value = '3'; f.range!.dispatchEvent(new Event('input', { bubbles: true }));
    vi.advanceTimersByTime(250); expect(f.onApply.mock.calls[0]![0].commit).toBe(false);
    f.edit('4.12'); f.apply.click(); vi.advanceTimersByTime(1000);
    expect(f.onApply.mock.calls.map(([payload]) => [payload.values.depth, payload.commit])).toEqual([[3, false], [4, true]]);
    f.apply.click(); expect(f.onApply).toHaveBeenCalledTimes(2);
  });

  it('allows an explicit retry after the host returns to idle without reviving the canceled preview', () => {
    const f = sliderFixture(); f.edit('4'); f.apply.click();
    expect(f.apply.disabled).toBe(true);
    f.card.setStatus({ disabled: false }); expect(f.apply.disabled).toBe(true);
    f.card.setStatus({ disabled: true }); f.card.setStatus({ disabled: false });
    expect(f.apply.disabled).toBe(false); expect(f.number?.value).toBe('4');
    vi.advanceTimersByTime(1000); expect(f.onApply).toHaveBeenCalledOnce();
    f.apply.click(); expect(f.onApply).toHaveBeenCalledTimes(2);
    expect(f.onApply.mock.calls.map(([payload]) => [payload.values.depth, payload.commit])).toEqual([[4, true], [4, true]]);
    f.card.setStatus({ disabled: true, stale: true }); f.card.setStatus({ disabled: false });
    expect(f.apply.disabled).toBe(true); f.apply.click(); expect(f.onApply).toHaveBeenCalledTimes(2);
  });

  it('accepts 32 controls and rejects a 33rd control without rendering a partial card', () => {
    const data = cardData(); data.controls = Array.from({ length: 32 }, (_, index) => ({ ...data.controls[0]!, name: `p${index}` }));
    const accepted = sliderFixture(data);
    expect(accepted.card.element.querySelectorAll('input[type="range"]')).toHaveLength(32);
    expect(accepted.apply.disabled).toBe(false);
    const rejected = sliderFixture({ ...data, controls: [...data.controls, { ...data.controls[0]!, name: 'overflow' }] });
    expect(rejected.card.element.querySelectorAll('input')).toHaveLength(0);
    expect(rejected.apply.disabled).toBe(true); rejected.apply.click(); vi.advanceTimersByTime(1000);
    expect(rejected.onApply).not.toHaveBeenCalled();
  });

  it.each([
    { step: 0 }, { step: -1 }, { min: 10, max: 1 }, { value: Number.NaN }, { max: Number.POSITIVE_INFINITY },
  ])('rejects an invalid numeric schema %j', invalid => {
    const data = cardData(); Object.assign(data.controls[0]!, invalid); const f = sliderFixture(data);
    expect(f.apply.disabled).toBe(true); expect(f.card.element.textContent).toContain(sliderLabels.invalid);
    expect(f.range).toBeNull(); f.apply.click(); vi.advanceTimersByTime(1000); expect(f.onApply).not.toHaveBeenCalled();
  });

  it('rejects duplicate names and malformed targets without making a partial card', () => {
    const data = cardData(); data.controls.push({ ...data.controls[0]! }); const f = sliderFixture(data);
    expect(f.range).toBeNull(); expect(f.apply.disabled).toBe(true);
    const invalid = sliderFixture({ ...cardData(), targetKind: 'arbitrary' as 'Grasshopper' });
    expect(invalid.range).toBeNull(); expect(invalid.apply.disabled).toBe(true);
  });

  it('blocks nonnumeric edits and cancels pending previews until the field is corrected', () => {
    const f = sliderFixture(); f.edit('3'); f.edit(''); vi.advanceTimersByTime(1000); f.apply.click();
    expect(f.onApply).not.toHaveBeenCalled(); expect(f.apply.disabled).toBe(true); expect(f.number?.getAttribute('aria-invalid')).toBe('true');
    f.edit('4'); vi.advanceTimersByTime(250); expect(f.onApply.mock.calls[0]![0].values.depth).toBe(4);
  });

  it('cancels timers and disables stale, busy and disposed cards', () => {
    const f = sliderFixture(); f.edit('3'); f.card.setStatus({ disabled: true }); vi.advanceTimersByTime(1000);
    expect(f.onApply).not.toHaveBeenCalled(); expect(f.range?.disabled).toBe(true);
    f.card.setStatus({ disabled: false }); f.edit('4'); f.card.setStatus({ stale: true }); vi.advanceTimersByTime(1000);
    expect(f.onApply).not.toHaveBeenCalled(); expect(f.card.element.textContent).toContain(sliderLabels.stale);
    f.card.setStatus({ stale: false }); f.edit('5'); f.card.dispose(); vi.advanceTimersByTime(1000); f.apply.click();
    expect(f.onApply).not.toHaveBeenCalled(); expect(f.card.element.isConnected).toBe(false);
  });

  it('treats host titles, labels and units as text and surfaces callback failure safely', () => {
    const data = cardData(); data.title = '<script>evil()</script>'; data.controls[0]!.label = '<img onerror=evil()>'; data.controls[0]!.unit = '<svg/onload=evil()>';
    const f = sliderFixture(data); expect(f.card.element.querySelector('script,img,svg')).toBeNull();
    expect(f.card.element.textContent).toContain(data.title); expect(f.card.element.textContent).toContain(data.controls[0]!.label);
    f.onApply.mockImplementation(() => { throw new Error('private transport details'); }); f.apply.click();
    expect(f.card.element.textContent).toContain(sliderLabels.error); expect(f.card.element.textContent).not.toContain('private transport details');
    expect(f.onError).toHaveBeenCalledOnce();
  });
});
