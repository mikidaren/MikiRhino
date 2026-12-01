import type { en } from './en';

export type { Locale } from '../bridge/protocol';
export type TranslationKey = keyof typeof en;
export type TranslationDictionary = Record<TranslationKey, string>;
export type TranslationVariables = Readonly<Record<string, string | number>>;
