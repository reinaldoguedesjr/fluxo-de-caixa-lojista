// CA-14, leitura: `rate` consultas por segundo do saldo diário durante `duration` (padrão 50/s por 2 min).
// Critério: erro abaixo de 5%; p95 reportado.
import { check } from 'k6';
import { Counter, Trend } from 'k6/metrics';
import { buildSummary, constantRate, duration, fixed, getDailyBalance, loadDate, rate, summaryTrendStats, trendLine, values } from './lib.js';

const getDuration = new Trend('balance_get_duration_ms', true);
const failures = new Counter('balance_get_failures');

export const options = {
  scenarios: { read: constantRate('read') },
  thresholds: { http_req_failed: ['rate<0.05'] },
  summaryTrendStats,
};

export function read() {
  const response = getDailyBalance(loadDate);
  getDuration.add(response.timings.duration);
  if (!check(response, { 'saldo diário 200': (r) => r.status === 200 })) {
    failures.add(1);
  }
}

export function handleSummary(data) {
  const requests = values(data, 'http_reqs');
  const failed = values(data, 'http_req_failed');
  const trend = values(data, 'balance_get_duration_ms');
  const dropped = values(data, 'dropped_iterations');
  const lines = [
    `alvo: ${rate} consultas/s por ${duration} em ${loadDate}`,
    `requisições: ${requests.count} (${fixed(requests.rate, 1)}/s efetivos); iterações descartadas por falta de VU: ${dropped.count || 0}`,
    // Em uma métrica Rate do k6, `passes` conta as amostras verdadeiras: aqui, as requisições que falharam.
    `falhas: ${failed.passes || 0} (${fixed((failed.rate || 0) * 100, 2)}%)`,
    trendLine('latência do GET', trend, requests.count || 0),
  ];
  return buildSummary(data, 'Leitura: GET /api/daily-balances/{date}', lines, {
    requests: requests.count || 0,
    failed: failed.passes || 0,
    failed_rate: fixed(failed.rate || 0, 4),
    p50_ms: fixed(trend.med),
    p95_ms: fixed(trend['p(95)']),
    p99_ms: fixed(trend['p(99)']),
  });
}
