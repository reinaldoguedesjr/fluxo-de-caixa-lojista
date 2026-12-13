// Funções comuns aos cenários k6 (CA-14). Os endereços padrão são os da rede do Compose
// (docker-compose.load.yml); fora dela, informe MANAGEMENT_URL e CONSOLIDATION_URL com as portas do host.
import http from 'k6/http';

export const managementUrl = __ENV.MANAGEMENT_URL || 'http://localhost:5100';
export const consolidationUrl = __ENV.CONSOLIDATION_URL || 'http://localhost:5200';
export const rate = Number(__ENV.LOAD_RATE || 50);
export const duration = __ENV.LOAD_DURATION || '2m';
export const runName = __ENV.LOAD_RUN || 'load';
export const resultsDir = __ENV.RESULTS_DIR || '.';
export const summaryTrendStats = ['avg', 'min', 'med', 'p(90)', 'p(95)', 'p(99)', 'max'];

export function isoDaysAgo(days) {
  const date = new Date();
  date.setUTCDate(date.getUTCDate() - days);
  return date.toISOString().slice(0, 10);
}

// Data contábil da carga: ontem em UTC, porque a gestão recusa datas futuras no fuso de São Paulo.
export const loadDate = __ENV.LOAD_DATE || isoDaysAgo(1);
// Data exclusiva das sondas de lag: anteontem. Só as sondas escrevem nela, então o contador do dia avança
// exatamente uma unidade por sonda, e o tempo até avançar é o lag lançamento → saldo naquele instante.
export const probeDate = __ENV.PROBE_DATE || isoDaysAgo(2);

// Taxa constante de chegada: k6 mantém `rate` iterações por segundo, alocando VUs conforme a latência exigir.
export function constantRate(exec) {
  return { executor: 'constant-arrival-rate', rate, timeUnit: '1s', duration, preAllocatedVUs: 50, maxVUs: 200, exec };
}

export function postEntry(type, amount, date, tags = {}) {
  const body = JSON.stringify({ type, amount, date });
  return http.post(`${managementUrl}/api/entries`, body, {
    headers: { 'Content-Type': 'application/json' },
    tags: { name: 'POST /api/entries', ...tags },
  });
}

export function getDailyBalance(date, tags = {}) {
  return http.get(`${consolidationUrl}/api/daily-balances/${date}`, {
    tags: { name: 'GET /api/daily-balances/{date}', ...tags },
  });
}

// -1 quando a API não responde 200; quem chama decide o que fazer.
export function entriesCount(date) {
  const response = getDailyBalance(date, { probe: 'true' });
  return response.status === 200 ? response.json('entriesCount') : -1;
}

export function values(data, name) {
  return data.metrics[name] ? data.metrics[name].values : {};
}

export function fixed(value, digits = 1) {
  return value === undefined || value === null ? '-' : Number(value).toFixed(digits);
}

export function trendLine(label, trend, count) {
  return `${label}: p50 ${fixed(trend.med)} ms, p95 ${fixed(trend['p(95)'])} ms, p99 ${fixed(trend['p(99)'])} ms, máx ${fixed(trend.max)} ms (n=${count})`;
}

function thresholdLines(data) {
  const lines = [];
  for (const [metric, definition] of Object.entries(data.metrics)) {
    for (const [expression, result] of Object.entries(definition.thresholds || {})) {
      lines.push(`limiar ${metric} ${expression}: ${result.ok ? 'ok' : 'FALHOU'}`);
    }
  }
  return lines;
}

// Resumo em texto (vai para a evidência), o JSON completo do k6 e um chave=valor que o harness lê.
export function buildSummary(data, title, lines, kv) {
  const text = ['', `== ${title}`, ...lines, ...thresholdLines(data), ''].join('\n');
  const files = { stdout: text };
  files[`${resultsDir}/${runName}.summary.json`] = JSON.stringify(data, null, 2);
  files[`${resultsDir}/${runName}.kv`] = Object.entries(kv).map(([key, value]) => `${key}=${value}`).join('\n') + '\n';
  return files;
}
