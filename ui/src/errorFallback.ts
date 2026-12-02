/** Display no exception text, URLs, stack traces or rejected values. */
export function installErrorFallback(root: HTMLElement, browser: Window = window): () => void {
  const show = () => {
    if (root.querySelector('[data-panel-error]')) return;
    const message = document.createElement('p');
    message.className = 'panel-load-error error-banner'; message.dataset.panelError = 'true'; message.setAttribute('role', 'alert');
    message.textContent = 'MikiRhino could not load. Reopen the panel. / 面板加载失败，请重新打开。';
    root.prepend(message);
  };
  const previous = browser.onerror;
  const onError: OnErrorEventHandler = () => { show(); return true; };
  const rejection = (event: PromiseRejectionEvent) => { event.preventDefault(); show(); };
  browser.onerror = onError;
  browser.addEventListener('unhandledrejection', rejection);
  return () => { if (browser.onerror === onError) browser.onerror = previous; browser.removeEventListener('unhandledrejection', rejection); };
}
