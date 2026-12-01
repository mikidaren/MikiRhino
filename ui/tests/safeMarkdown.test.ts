import { afterEach, describe, expect, it, vi } from 'vitest';
import { renderMarkdown } from '../src/rendering/safeMarkdown';
import { setLocale } from '../src/i18n';

function render(source: string) { const root = document.createElement('div'); root.append(renderMarkdown(source)); document.body.append(root); return root; }
afterEach(() => { document.body.replaceChildren(); Reflect.deleteProperty(navigator, 'clipboard'); Reflect.deleteProperty(document, 'execCommand'); vi.restoreAllMocks(); setLocale('en'); });

describe('safe DOM Markdown', () => {
  it('preserves an unmatched inline backtick run without rescanning the suffix', () => {
    const source = 'prefix ' + '`'.repeat(8000) + 'x'.repeat(16000);
    const start = performance.now(); const root = render(source);
    expect(root.textContent).toBe(source); expect(root.querySelector('code')).toBeNull();
    expect(performance.now() - start).toBeLessThan(1500);
  });

  it('matches only whole backtick runs and retains formatting, links and escaped punctuation', () => {
    const root = render('**bold with `code`**; ``a ` b``; `a``b`; [Guide](https://example.test/path?q=1); \\*literal\\*');
    expect(root.querySelector('strong code')?.textContent).toBe('code');
    expect(Array.from(root.querySelectorAll('code')).map(code => code.textContent)).toEqual(['code', 'a ` b', 'a``b']);
    expect(root.querySelector('a')?.href).toBe('https://example.test/path?q=1'); expect(root.textContent).toContain('*literal*');
    const unmatched = 'prefix ``a`'; expect(render(unmatched).textContent).toBe(unmatched);
  });

  it.each([
    'prefix ' + '['.repeat(24000) + 'x'.repeat(24000),
    'prefix ' + '[a](https://'.repeat(6000),
    'prefix **' + 'x'.repeat(60000),
    'prefix ' + Array.from({ length: 240 }, (_, index) => '`'.repeat(index + 1) + 'x').join(''),
  ])('keeps malformed inline delimiters literal with bounded work (case %#)', source => {
    const start = performance.now(); const root = render(source);
    expect(root.textContent).toBe(source); expect(root.querySelector('code,a,strong')).toBeNull();
    expect(performance.now() - start).toBeLessThan(1500);
  });

  it('handles long escaped punctuation and heading suffixes without repeated suffix scans', () => {
    const start = performance.now(); const escaped = render('\\*'.repeat(30000));
    const heading = 'Title' + ' '.repeat(30000) + 'end'; const root = render('# ' + heading);
    expect(escaped.textContent).toBe('*'.repeat(30000)); expect(root.querySelector('h1')?.textContent).toBe(heading);
    expect(performance.now() - start).toBeLessThan(1500);
  });

  it('renders heading levels, nested lists, ordered lists, bold and code', () => {
    const root = render('# Title\n## Section\n### Detail\n- **Wall**\n  - `Brep`\n- Door\n\n3. Inspect\n4. Verify');
    expect(root.querySelector('h1')?.textContent).toBe('Title'); expect(root.querySelector('h2')?.textContent).toBe('Section');
    expect(root.querySelector('ul > li > ul code')?.textContent).toBe('Brep');
    expect(root.querySelector('strong')?.textContent).toBe('Wall'); expect(root.querySelector('ol')?.start).toBe(3);
    expect(root.querySelectorAll('li')).toHaveLength(5);
  });

  it('renders GFM metric tables with alignment, escaped pipes, inline code pipes and empty cells', () => {
    const root = render('| Metric | Value | Note |\n| :--- | ---: | :---: |\n| **GFA** | 1250 | m² |\n| WWR | 0.42 | `a|b` |\n| A \\| B | | ok |');
    expect(root.querySelectorAll('th')).toHaveLength(3); expect(root.querySelectorAll('tbody tr')).toHaveLength(3);
    expect(root.querySelectorAll('td')[1]?.dataset.align).toBe('right');
    expect(root.querySelector('code')?.textContent).toBe('a|b'); expect(root.querySelectorAll('td')[6]?.textContent).toBe('A | B');
    expect(root.querySelectorAll('td')[7]?.textContent).toBe(''); expect(root.querySelector('th')?.scope).toBe('col');
  });

  it('preserves fenced code literally, supports long and tilde fences, and copies the exact code', async () => {
    const writeText = vi.fn().mockResolvedValue(undefined); Object.defineProperty(navigator, 'clipboard', { value: { writeText }, configurable: true });
    const root = render('````python\nprint("<img onerror=evil()>")\n```\n````\n~~~json\n{"a": 1}\n~~~');
    expect(root.querySelector('.code-toolbar span')?.textContent).toBe('python');
    const source = 'print("<img onerror=evil()>")\n```'; expect(root.querySelector('code')?.textContent).toBe(source);
    root.querySelector<HTMLButtonElement>('[data-action="copy-code"]')!.click();
    await vi.waitFor(() => expect(writeText).toHaveBeenCalledExactlyOnceWith(source));
    await vi.waitFor(() => expect(root.querySelector('[role="status"]')?.textContent).toBe('Copied')); expect(root.querySelector('img')).toBeNull();
  });

  it('reports clipboard failure without exposing exception contents', async () => {
    Object.defineProperty(navigator, 'clipboard', { value: { writeText: vi.fn().mockRejectedValue(new Error('secret-error')) }, configurable: true });
    const root = render('```\nx\n```'); root.querySelector('button')!.click();
    await vi.waitFor(() => expect(root.querySelector('[role="status"]')?.textContent).toContain('Copy failed'));
    expect(root.textContent).not.toContain('secret-error'); expect(root.querySelector('button')!.disabled).toBe(false);
  });

  it('falls back to selection copying when WebView clipboard permission is denied', async () => {
    Object.defineProperty(navigator, 'clipboard', { value: { writeText: vi.fn().mockRejectedValue(new Error()) }, configurable: true });
    const exec = vi.fn(() => { expect(document.querySelector('textarea')?.value).toBe('print(1)'); return true; });
    Object.defineProperty(document, 'execCommand', { value: exec, configurable: true });
    const root = render('```python\nprint(1)\n```'); const button = root.querySelector('button')!; button.focus(); button.click();
    await vi.waitFor(() => expect(root.querySelector('[role="status"]')?.textContent).toBe('Copied'));
    expect(exec).toHaveBeenCalledExactlyOnceWith('copy'); expect(document.querySelector('textarea')).toBeNull(); expect(document.activeElement).toBe(button);
  });

  it.each([
    '<script>window.pwned = 1</script>', '<img src=x onerror=alert(1)>', '<svg onload=alert(1)>',
    '[Run](javascript:alert(1))', '![Image](data:image/svg+xml,<svg/onload=alert(1)>)',
    '| <script>alert(1)</script> | **<img onerror=evil()>** |\n| --- | --- |\n| <iframe srcdoc=evil> | x |',
    '```html\n<img src=x onerror=evil()>\n```', '```<img/onerror=evil()>\nx\n```',
  ])('does not create executable content from %s', source => {
    const setter = vi.spyOn(Element.prototype, 'innerHTML', 'set').mockImplementation(() => { throw new Error('HTML must never be parsed'); });
    const root = render(source);
    expect(setter).not.toHaveBeenCalled(); expect(root.querySelector('script,img,svg,iframe,object,embed')).toBeNull();
    for (const element of root.querySelectorAll('*')) for (const attribute of element.attributes) expect(attribute.name).not.toMatch(/^on/);
    expect(root.querySelector('[href^="javascript:"]')).toBeNull();
  });

  it('renders malformed tables and unclosed code without discarding text', () => {
    const root = render('a | b\n--- | wrong\n\n```ts\nconst a = 1;');
    expect(root.querySelector('table')).toBeNull(); expect(root.textContent).toContain('wrong');
    expect(root.querySelector('code')?.textContent).toBe('const a = 1;');
  });

  it('localizes copy controls and handles a large streamed fragment', () => {
    setLocale('zh-CN'); const root = render('```\n' + 'x'.repeat(120000));
    expect(root.querySelector('button')?.textContent).toBe('复制'); expect(root.querySelector('code')?.textContent).toHaveLength(120000);
  });
});
