import { isViewportImage } from '../bridge/viewportImage';
import { t } from '../i18n';
import type { AppState, StoreAction } from '../state/store';
import { modalFocus } from './modalFocus';

export function createLightboxModal(dispatch: (action: StoreAction) => void) {
  const element = document.createElement('div'); element.className = 'lightbox-overlay'; element.hidden = true;
  const dialog = document.createElement('section'); dialog.className = 'lightbox-dialog'; dialog.setAttribute('role', 'dialog'); dialog.setAttribute('aria-modal', 'true');
  const toolbar = document.createElement('div'); toolbar.className = 'lightbox-toolbar';
  const title = document.createElement('strong'); const close = document.createElement('button');
  const zoomIn = document.createElement('button'); const zoomOut = document.createElement('button'); const reset = document.createElement('button');
  for (const button of [close, zoomIn, zoomOut, reset]) button.type = 'button';
  close.dataset.action = 'close-lightbox'; zoomIn.dataset.action = 'zoom-in'; zoomOut.dataset.action = 'zoom-out'; reset.dataset.action = 'zoom-reset';
  const viewport = document.createElement('div'); viewport.className = 'lightbox-viewport'; viewport.tabIndex = 0;
  const image = document.createElement('img'); image.draggable = false; viewport.append(image);
  toolbar.append(title, zoomOut, reset, zoomIn, close); dialog.append(toolbar, viewport); element.append(dialog);
  const dismiss = () => dispatch({ type: 'lightboxChanged', payload: { image: null } });
  const focus = modalFocus(element, dismiss);
  let source: string | null = null; let zoom = 1;
  function setZoom(value: number) {
    zoom = Math.max(1, Math.min(4, value)); image.style.width = `${100 * zoom}%`;
    reset.textContent = `${Math.round(zoom * 100)}%`; zoomOut.disabled = zoom === 1; zoomIn.disabled = zoom === 4;
  }
  close.addEventListener('click', dismiss);
  element.addEventListener('click', event => { if (event.target === element) dismiss(); });
  zoomIn.addEventListener('click', () => setZoom(zoom + 0.5)); zoomOut.addEventListener('click', () => setZoom(zoom - 0.5));
  reset.addEventListener('click', () => { setZoom(1); viewport.scrollTop = 0; viewport.scrollLeft = 0; });
  return {
    element,
    update(state: AppState) {
      title.textContent = t('lightbox.title'); dialog.setAttribute('aria-label', t('lightbox.title'));
      close.textContent = t('common.close'); zoomIn.textContent = t('lightbox.zoomIn'); zoomOut.textContent = t('lightbox.zoomOut');
      reset.setAttribute('aria-label', t('lightbox.reset')); viewport.setAttribute('aria-label', t('lightbox.panHint')); image.alt = t('lightbox.image');
      const next = isViewportImage(state.lightboxImage) ? state.lightboxImage : null;
      if (source !== next) { source = next; if (source) image.src = source; else image.removeAttribute('src'); setZoom(1); }
      focus.update(Boolean(source));
    },
    dispose: focus.dispose,
  };
}
