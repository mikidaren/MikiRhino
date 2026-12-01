import { t } from '../i18n';

/** Index the next whole backtick run of each length once, without suffix rescans. */
function codeClosers(text: string): Map<number, number> {
  const next = new Map<number, number>(); const previous = new Map<number, number>();
  for (let start = text.indexOf('`'); start >= 0;) {
    let end = start + 1; while (text[end] === '`') end++;
    const length = end - start; const prior = previous.get(length);
    if (prior !== undefined) next.set(prior, start);
    previous.set(length, start); start = text.indexOf('`', end);
  }
  return next;
}

/** Each scan cursor only advances; nested bold is capped at seven passes over any text. */
function inline(parent: HTMLElement, text: string, depth = 0): void {
  if (depth > 6) { parent.append(document.createTextNode(text)); return; }
  const closers = codeClosers(text); const plain: string[] = [];
  let index = 0; let offset = 0; let nextBold = -1; let nextBracket = -1; let urlStop = -1;
  function flush(end: number) {
    plain.push(text.slice(offset, end)); const value = plain.join('');
    if (value) parent.append(document.createTextNode(value)); plain.length = 0;
  }
  while (index < text.length) {
    const char = text[index];
    if (char === '\\' && index + 1 < text.length && '\\`*[]|'.includes(text[index + 1])) {
      plain.push(text.slice(offset, index), text[index + 1]); index += 2; offset = index; continue;
    }
    if (char === '`') {
      let end = index + 1; while (text[end] === '`') end++;
      const close = closers.get(index);
      if (close !== undefined) {
        flush(index); const code = document.createElement('code'); code.textContent = text.slice(end, close); parent.append(code);
        index = close + end - index; offset = index;
      } else index = end; // An unmatched maximal run stays literal, never split into smaller delimiters.
      continue;
    }
    if (text.startsWith('**', index)) {
      // Reuse a known closer for intervening openers; never retry a failed search from a shorter suffix.
      if (nextBold < index + 3) { nextBold = text.indexOf('**', index + 3); if (nextBold < 0) nextBold = text.length; }
      if (nextBold < text.length) {
        flush(index); const strong = document.createElement('strong'); inline(strong, text.slice(index + 2, nextBold), depth + 1); parent.append(strong);
        index = nextBold + 2; offset = index;
      } else index += 2;
      continue;
    }
    if (char === '[') {
      if (nextBracket < index + 1) { nextBracket = text.indexOf(']', index + 1); if (nextBracket < 0) nextBracket = text.length; }
      const urlStart = nextBracket + 2;
      if (nextBracket > index + 1 && text.startsWith('(https://', nextBracket + 1)) {
        if (urlStop < urlStart) {
          urlStop = urlStart;
          while (urlStop < text.length && text[urlStop] !== ')' && !/\s/.test(text[urlStop])) urlStop++;
        }
        if (urlStop > urlStart + 8 && text[urlStop] === ')') {
          flush(index); const link = document.createElement('a'); link.textContent = text.slice(index + 1, nextBracket);
          link.href = text.slice(urlStart, urlStop); link.target = '_blank'; link.rel = 'noopener noreferrer'; parent.append(link);
          index = urlStop + 1; offset = index; continue;
        }
      }
    }
    index++;
  }
  flush(text.length);
}

/** Trim an optional closing heading marker with one backward pass, even for long malformed suffixes. */
function headingLine(line: string): { level: number; title: string } | null {
  let start = 0; while (start < 3 && line[start] === ' ') start++;
  let end = start; while (line[end] === '#' && end - start < 6) end++;
  if (end === start || end === line.length || !/\s/.test(line[end])) return null;
  const level = end - start;
  while (end < line.length && /\s/.test(line[end])) end++;
  let title = line.slice(end).trimEnd(); if (!title) return null;
  let closing = title.length; while (title[closing - 1] === '#') closing--;
  if (closing > 0 && closing < title.length && /\s/.test(title[closing - 1])) title = title.slice(0, closing).trimEnd();
  return { level, title };
}

async function copyText(text: string): Promise<void> {
  if (navigator.clipboard?.writeText) {
    try { await navigator.clipboard.writeText(text); return; }
    catch { /* Eto may expose the API while denying its permission; try the selection path. */ }
  }
  const previous = document.activeElement;
  const input = document.createElement('textarea');
  input.className = 'visually-hidden'; input.value = text; input.readOnly = true;
  document.body.append(input); input.focus(); input.select();
  try { if (!document.execCommand('copy')) throw new Error(); }
  finally { input.remove(); if (previous instanceof HTMLElement) previous.focus(); }
}

function codeBlock(source: string, language: string): HTMLElement {
  const block = document.createElement('div'); block.className = 'markdown-code';
  const toolbar = document.createElement('div'); toolbar.className = 'code-toolbar';
  const label = document.createElement('span'); label.textContent = language || t('markdown.plainText');
  const copy = document.createElement('button'); copy.type = 'button'; copy.textContent = t('markdown.copy');
  copy.setAttribute('aria-label', t('markdown.copyCode')); copy.dataset.action = 'copy-code';
  const status = document.createElement('span'); status.setAttribute('role', 'status'); status.className = 'copy-status';
  copy.addEventListener('click', async () => {
    const previous = document.activeElement;
    copy.disabled = true;
    try { await copyText(source); status.textContent = t('markdown.copied'); }
    catch { status.textContent = t('markdown.copyFailed'); }
    finally {
      copy.disabled = false;
      if (previous instanceof HTMLElement && document.activeElement === document.body) previous.focus();
    }
  });
  const pre = document.createElement('pre'); const code = document.createElement('code'); code.textContent = source;
  pre.append(code); toolbar.append(label, status, copy); block.append(toolbar, pre); return block;
}

/** Pipe separators inside escaped text or inline code are not column boundaries. */
function cells(line: string): string[] {
  let text = line.trim();
  if (text.startsWith('|')) text = text.slice(1);
  if (text.endsWith('|') && !text.endsWith('\\|')) text = text.slice(0, -1);
  const result: string[] = []; let value = ''; let fence = 0;
  for (let index = 0; index < text.length; index++) {
    const char = text[index];
    if (char === '\\' && index + 1 < text.length) { value += char + text[++index]; continue; }
    if (char === '`') {
      let length = 1; while (text[index + length] === '`') length++;
      if (!fence) fence = length; else if (fence === length) fence = 0;
      value += '`'.repeat(length); index += length - 1; continue;
    }
    if (char === '|' && !fence) { result.push(value.trim()); value = ''; } else value += char;
  }
  result.push(value.trim()); return result;
}

function delimiter(line: string): string[] | null {
  const columns = cells(line);
  return line.includes('|') && columns.every(cell => /^:?-{3,}:?$/.test(cell)) ? columns : null;
}

export function renderMarkdown(text: string): DocumentFragment {
  const fragment = document.createDocumentFragment();
  const lines = text.replaceAll('\r\n', '\n').replaceAll('\r', '\n').split('\n');
  const lists: { indent: number; list: HTMLUListElement | HTMLOListElement; item: HTMLLIElement }[] = [];
  for (let index = 0; index < lines.length; index++) {
    const line = lines[index];
    const fence = /^ {0,3}(`{3,}|~{3,})([^\n]*)$/.exec(line);
    if (fence) {
      lists.length = 0;
      const source: string[] = []; const marker = fence[1][0]; const length = fence[1].length;
      const closing = new RegExp(`^ {0,3}${marker}{${length},}\\s*$`);
      while (++index < lines.length && !closing.test(lines[index])) source.push(lines[index]);
      const language = fence[2].trim().split(/\s/, 1)[0].slice(0, 40);
      fragment.append(codeBlock(source.join('\n'), language)); continue;
    }
    const alignment = index + 1 < lines.length ? delimiter(lines[index + 1]) : null;
    if (line.includes('|') && alignment && cells(line).length === alignment.length) {
      lists.length = 0;
      const wrapper = document.createElement('div'); wrapper.className = 'markdown-table'; wrapper.tabIndex = 0;
      wrapper.setAttribute('role', 'region'); wrapper.setAttribute('aria-label', t('markdown.table'));
      const table = document.createElement('table'); const head = table.createTHead(); const body = table.createTBody();
      const row = (values: string[], header: boolean) => {
        const tr = document.createElement('tr');
        for (let column = 0; column < alignment.length; column++) {
          const cell = document.createElement(header ? 'th' : 'td');
          if (header) cell.setAttribute('scope', 'col');
          cell.dataset.align = alignment[column].endsWith(':') ? (alignment[column].startsWith(':') ? 'center' : 'right') : 'left';
          inline(cell, values[column] ?? ''); tr.append(cell);
        }
        (header ? head : body).append(tr);
      };
      row(cells(line), true); index++;
      while (index + 1 < lines.length && lines[index + 1].trim() && lines[index + 1].includes('|')) row(cells(lines[++index]), false);
      wrapper.append(table); fragment.append(wrapper); continue;
    }
    const bullet = /^(\s*)([-+*]|\d+[.)])\s+(.+)$/.exec(line);
    if (bullet) {
      const indent = bullet[1].replaceAll('\t', '    ').length; const ordered = /^\d/.test(bullet[2]);
      while (lists.length && lists[lists.length - 1].indent > indent) lists.pop();
      let current = lists[lists.length - 1];
      if (!current || current.indent < indent || (current.list.tagName === 'OL') !== ordered) {
        const list = document.createElement(ordered ? 'ol' : 'ul');
        if (list instanceof HTMLOListElement) list.start = Math.min(1000000, parseInt(bullet[2], 10));
        if (current && current.indent < indent) current.item.append(list); else fragment.append(list);
        if (current?.indent === indent) lists.pop();
        current = { indent, list, item: document.createElement('li') }; lists.push(current);
      }
      const item = document.createElement('li'); inline(item, bullet[3]); current.list.append(item); current.item = item; continue;
    }
    lists.length = 0;
    if (!line.trim()) continue;
    const heading = headingLine(line);
    const paragraph = document.createElement(heading ? `h${heading.level}` : 'p');
    inline(paragraph, heading ? heading.title : line); fragment.append(paragraph);
  }
  return fragment;
}
