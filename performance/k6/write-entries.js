// CA-14, escrita: `rate` lançamentos por segundo durante `duration` (padrão 50/s por 2 min), todos aceitos
// (201). Em paralelo, uma única VU mede o lag lançamento → saldo: registra um lançamento em uma data só dela
// e cronometra até o contador daquele dia avançar na API de consolidação. O harness confere depois que tudo o
// que foi aceito chegou ao saldo (100% consolidados) e mede a drenagem.
import { sleep } from 'k6';
import { Counter, Trend } from 'k6/metrics';
import { buildSummary, constantRate, duration, entriesCount, fixed, loadDate, postEntry, probeDate, rate, summaryTrendStats, trendLine, values } from './lib.js';

const postDuration = new Trend('entry_post_duration_ms', true);
const accepted = new Counter('entries_accepted');
const rejected = new Counter('entries_rejected');
const lag = new Trend('consolidation_lag_ms', true);
const probesCompleted = new Counter('probes_completed');
const probesTimedOut = new Counter('probes_timed_out');

const probeTimeoutMs = 120000;
let probesSent = 0;

export const options = {
  scenarios: {
    write: constantRate('write'),
    lag_probe: { executor: 'constant-vus', vus: 1, duration, exec: 'probe', gracefulStop: '130s' },
  },
  thresholds: { entries_rejected: ['count<1'] },
  summaryTrendStats,
};

export function setup() {
  const initial = entriesCount(probeDate);
  if (initial < 0) {
    throw new Error(`API de consolidação não respondeu o saldo de ${probeDate}`);
  }
  return { probeInitial: initial };
}

export function write() {
  const type = Math.random() < 0.5 ? 'Credit' : 'Debit';
  const amount = Math.round((1 + Math.random() * 99) * 100) / 100;
  const response = postEntry(type, amount, loadDate);
  postDuration.add(response.timings.duration);
  if (response.status === 201) {
    accepted.add(1);
  } else {
    rejected.add(1);
  }
}

export function probe(data) {
  const started = Date.now();
  const response = postEntry('Credit', 1.0, probeDate, { probe: 'true' });
  if (response.status !== 201) {
    rejected.add(1);
    sleep(1);
    return;
  }

  probesSent += 1;
  const expected = data.probeInitial + probesSent;
  while (Date.now() - started < probeTimeoutMs) {
    if (entriesCount(probeDate) >= expected) {
      lag.add(Date.now() - started);
      probesCompleted.add(1);
      sleep(1);
      return;
    }
    sleep(0.1);
  }
  probesTimedOut.add(1);
}

export function handleSummary(data) {
  const ok = values(data, 'entries_accepted');
  const bad = values(data, 'entries_rejected');
  const post = values(data, 'entry_post_duration_ms');
  const lagTrend = values(data, 'consolidation_lag_ms');
  const dropped = values(data, 'dropped_iterations');
  const timedOut = values(data, 'probes_timed_out');
  const lines = [
    `alvo: ${rate} lançamentos/s por ${duration} em ${loadDate}; sondas de lag em ${probeDate}`,
    `aceitos (201): ${ok.count || 0} (${fixed(ok.rate, 1)}/s efetivos); recusados: ${bad.count || 0}; iterações descartadas por falta de VU: ${dropped.count || 0}`,
    trendLine('latência do POST', post, (ok.count || 0) + (bad.count || 0)),
    trendLine('lag lançamento → saldo', lagTrend, values(data, 'probes_completed').count || 0),
    `sondas de lag sem resposta em ${probeTimeoutMs / 1000} s: ${timedOut.count || 0}`,
  ];
  return buildSummary(data, 'Escrita: POST /api/entries', lines, {
    accepted: ok.count || 0,
    rejected: bad.count || 0,
    post_p95_ms: fixed(post['p(95)']),
    lag_p50_ms: fixed(lagTrend.med),
    lag_p95_ms: fixed(lagTrend['p(95)']),
    lag_p99_ms: fixed(lagTrend['p(99)']),
    probes: values(data, 'probes_completed').count || 0,
    probes_timed_out: timedOut.count || 0,
  });
}
