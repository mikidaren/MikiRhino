import { en } from './en';
import { zhCN } from './zh-CN';
import type { Locale, TranslationDictionary, TranslationKey, TranslationVariables } from './types';

export type { Locale, TranslationDictionary, TranslationKey, TranslationVariables } from './types';
export { en, zhCN };

export const dictionaries: Readonly<Record<Locale, TranslationDictionary>> = { en, 'zh-CN': zhCN };
let currentLocale: Locale = 'en';

export function getLocale(): Locale {
  return currentLocale;
}

export function setLocale(locale: Locale): void {
  currentLocale = locale === 'zh-CN' ? 'zh-CN' : 'en';
}

export function t(key: TranslationKey, variables: TranslationVariables = {}): string {
  const template = dictionaries[currentLocale][key];
  return template.replace(/\{([a-zA-Z][a-zA-Z0-9]*)\}/g, (marker: string, name: string) =>
    Object.hasOwn(variables, name) ? String(variables[name]) : marker);
}
