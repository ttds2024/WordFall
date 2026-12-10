import http from 'k6/http';
import { check } from 'k6';
import { Rate, Trend } from 'k6/metrics';

const BASE_URL = (__ENV.BASE_URL || 'http://localhost:8080').replace(/\/$/, '');
const success = new Rate('http_success');
const endpointLatency = new Trend('http_endpoint_latency', true);

export const options = {
  scenarios: {
    http_read_load: {
      executor: 'constant-vus',
      vus: Number(__ENV.VUS || 20),
      duration: __ENV.DURATION || '60s',
    },
  },
  thresholds: {
    http_success: ['rate>0.99'],
    http_req_duration: ['p(95)<300'],
    http_endpoint_latency: ['p(95)<300'],
  },
};

export default function () {
  const requests = [
    ['healthz', `${BASE_URL}/healthz`],
    ['leaderboard', `${BASE_URL}/leaderboard?language=en&limit=50&playerId=00000000000040008000000000000001`],
    ['daily-challenge', `${BASE_URL}/daily-challenge/today?language=en`],
  ];

  for (const [name, url] of requests) {
    const response = http.get(url, { tags: { endpoint: name } });
    const ok = check(response, {
      [`${name} returns HTTP 200`]: (r) => r.status === 200,
    });
    success.add(ok);
    endpointLatency.add(response.timings.duration, { endpoint: name });
  }
}
