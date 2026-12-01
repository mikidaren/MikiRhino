/** Shared keyboard containment for non-native modal overlays in Eto WebViews. */
export function modalFocus(element: HTMLElement, close: () => void) {
  let previous: HTMLElement | null = null;
  let opened = false;
  const controls = () => Array.from(element.querySelectorAll<HTMLElement>('button:not(:disabled), [tabindex="0"]'));
  const keydown = (event: KeyboardEvent) => {
    if (!opened) return;
    if (event.key === 'Escape') { event.preventDefault(); close(); }
    if (event.key === 'Tab') {
      const items = controls(); const index = items.indexOf(document.activeElement as HTMLElement);
      event.preventDefault(); items[(index + (event.shiftKey ? -1 : 1) + items.length) % items.length]?.focus();
    }
  };
  document.addEventListener('keydown', keydown);
  return {
    update(open: boolean) {
      element.hidden = !open;
      if (open && !opened) { previous = document.activeElement as HTMLElement; controls()[0]?.focus(); }
      if (!open && opened && previous?.isConnected) previous.focus();
      opened = open;
    },
    dispose() { document.removeEventListener('keydown', keydown); element.remove(); },
  };
}
