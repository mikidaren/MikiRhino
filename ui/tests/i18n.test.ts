import { afterEach, describe, expect, it } from 'vitest';
import { en, zhCN, getLocale, setLocale, t } from '../src/i18n';
import type { TranslationKey } from '../src/i18n';

afterEach(() => setLocale('en'));

describe('bilingual catalog', () => {
  it('defaults to English and has exactly matching, nonempty keys', () => {
    expect(getLocale()).toBe('en');
    expect(Object.keys(zhCN).sort()).toEqual(Object.keys(en).sort());
    for (const key of Object.keys(en) as TranslationKey[]) {
      expect(en[key].trim()).not.toBe('');
      expect(zhCN[key].trim()).not.toBe('');
      const placeholders = (text: string) => [...text.matchAll(/\{([a-zA-Z][a-zA-Z0-9]*)\}/g)].map(match => match[1]).sort();
      expect(placeholders(zhCN[key])).toEqual(placeholders(en[key]));
    }
  });

  it('switches dynamically and returns the original English catalog without loss', () => {
    const initial = Object.fromEntries((Object.keys(en) as TranslationKey[]).map(key => [key, t(key)]));
    setLocale('zh-CN');
    expect(getLocale()).toBe('zh-CN');
    expect(t('settings.save')).toBe(zhCN['settings.save']);
    setLocale('en');
    expect(Object.fromEntries((Object.keys(en) as TranslationKey[]).map(key => [key, t(key)]))).toEqual(initial);
  });

  it('interpolates values literally in both languages without interpreting replacement syntax', () => {
    expect(t('diff.focus', { label: '$& <wall>' })).toBe('Focus $& <wall>');
    setLocale('zh-CN');
    expect(t('diff.focus', { label: 'A-01' })).toBe('定位 A-01');
    expect(t('diff.focus')).toContain('{label}');
  });
});
