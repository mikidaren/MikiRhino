import { providerPresets, openProviderDocs } from '../bridge/providerPresets';
import type { Locale, SendRequest } from '../bridge/protocol';
import { t } from '../i18n';

export function createProviderCards(send: SendRequest, select: (id: string) => void, failed: () => void) {
  const element = document.createElement('details'); element.className = 'provider-catalog';
  const summary = document.createElement('summary'); element.append(summary);
  const groups = (['recommended', 'global', 'china', 'local'] as const).map(category => {
    const group = document.createElement('fieldset'); group.className = 'provider-group'; group.dataset.category = category;
    const legend = document.createElement('legend'); group.append(legend); element.append(group);
    return { category, group, legend };
  });
  const cards = providerPresets.map(preset => {
    const card = document.createElement('article'); card.className = 'provider-card';
    const choose = document.createElement('button'); choose.type = 'button'; choose.dataset.preset = preset.id;
    const label = document.createElement('strong'); const badge = document.createElement('span'); badge.className = 'provider-badge';
    const model = document.createElement('code'); model.textContent = preset.suggestedModelId;
    choose.append(label, badge, model); choose.onclick = () => select(preset.id); card.append(choose);
    const docs = document.createElement('button'); docs.type = 'button'; docs.className = 'provider-docs'; docs.dataset.docs = preset.id;
    if (preset.docsUrl) {
      docs.onclick = () => { try { if (!openProviderDocs(send, preset.docsUrl!)) failed(); } catch { failed(); } };
      card.append(docs);
    }
    groups.find(group => group.category === (preset.category ?? 'global'))!.group.append(card);
    return { preset, choose, label, badge, docs };
  });
  const custom = document.createElement('button'); custom.type = 'button'; custom.dataset.preset = 'custom';
  custom.onclick = () => select('custom'); element.append(custom);
  return {
    element,
    update(locale: Locale, selected: string) {
      summary.textContent = t('providers.title'); custom.textContent = t('providers.custom'); custom.setAttribute('aria-pressed', String(selected === 'custom'));
      for (const { category, legend } of groups) legend.textContent = t(`providers.${category}`);
      for (const { preset, choose, label, badge, docs } of cards) {
        const name = locale === 'zh-CN' ? preset.labelZh : preset.label;
        label.textContent = name; badge.textContent = (locale === 'zh-CN' ? preset.badgeZh : preset.badge) ?? '';
        badge.hidden = !badge.textContent; choose.setAttribute('aria-pressed', String(preset.id === selected));
        docs.textContent = t('providers.getKey'); docs.setAttribute('aria-label', t('providers.getKeyFor', { name }));
      }
    },
  };
}
