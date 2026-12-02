import { providerPresets } from '../bridge/providerPresets';
import type { Locale } from '../bridge/protocol';
import { t } from '../i18n';

const shortNames: Record<string, [string, string]> = {
  'magpie-gateway': ['Magpie', 'Magpie'], openai: ['OpenAI', 'OpenAI'], anthropic: ['Claude', 'Claude'],
};

export function createProviderCards(select: (id: string) => void) {
  const element = document.createElement('div'); element.className = 'provider-catalog'; element.setAttribute('role', 'group');
  const buttons = providerPresets.map(preset => {
    const button = document.createElement('button'); button.type = 'button'; button.className = 'provider-chip'; button.dataset.preset = preset.id;
    button.onclick = () => select(preset.id); element.append(button); return { preset, button };
  });
  const custom = document.createElement('button'); custom.type = 'button'; custom.className = 'provider-chip'; custom.dataset.preset = 'custom';
  custom.onclick = () => select('custom'); element.append(custom);
  return {
    element,
    update(locale: Locale, selected: string) {
      element.setAttribute('aria-label', t('settings.chooseProvider'));
      custom.textContent = t('settings.custom'); custom.setAttribute('aria-pressed', String(selected === 'custom'));
      for (const { preset, button } of buttons) {
        button.textContent = shortNames[preset.id]?.[locale === 'zh-CN' ? 1 : 0] ?? (locale === 'zh-CN' ? preset.labelZh : preset.label);
        button.setAttribute('aria-pressed', String(preset.id === selected));
      }
    },
  };
}
