import { t } from '../i18n';
import type { AppState } from '../state/store';

export function createMeterFooter() {
  const element = document.createElement('footer');
  element.className = 'meter-footer';
  const heading = document.createElement('h2');
  const grid = document.createElement('dl');
  grid.className = 'meter-grid';
  element.append(heading, grid);
  return {
    element,
    update(state: AppState) {
      heading.textContent = t('meter.title');
      const number = new Intl.NumberFormat(state.locale);
      const time = new Intl.NumberFormat(state.locale, { style: 'unit', unit: 'millisecond', maximumFractionDigits: 0 });
      const observed = (value: number | null) => value === null ? t('meter.unknown') : number.format(value);
      const metrics = state.metrics;
      const values = [
        ['meter.input', observed(metrics.inputTokens)],
        ['meter.output', observed(metrics.outputTokens)],
        ['meter.cached', observed(metrics.cachedInputTokens)],
        ['meter.wallTime', time.format(metrics.wallTimeMs)],
        ['meter.calls', number.format(metrics.callsWithUsage + metrics.callsWithoutUsage)],
        ['meter.unmeasured', number.format(metrics.callsWithoutUsage)],
      ] as const;
      grid.replaceChildren(...values.map(([key, value]) => {
        const group = document.createElement('div');
        const term = document.createElement('dt');
        term.textContent = t(key);
        const detail = document.createElement('dd');
        detail.className = 'meter-value';
        detail.textContent = value;
        group.append(term, detail);
        return group;
      }));
    },
  };
}
