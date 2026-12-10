import ws from 'k6/ws';
import { check, sleep } from 'k6';
import { Counter, Rate, Trend } from 'k6/metrics';

const BASE_URL = (__ENV.BASE_URL || 'http://localhost:8080').replace(/\/$/, '');
const WS_URL = (__ENV.WS_URL || BASE_URL.replace(/^http/, 'ws') + '/ws');
const VUS = Number(__ENV.VUS || 20);
const SESSION_SECONDS = Number(__ENV.SESSION_SECONDS || 30);
const PICK_INTERVAL_MS = Number(__ENV.PICK_INTERVAL_MS || 1000);

const started = new Rate('matches_started');
const connectionErrors = new Counter('websocket_connection_errors');
const startLatency = new Trend('match_start_latency', true);
const pickRoundTrip = new Trend('pick_round_trip', true);
const receivedMessages = new Counter('websocket_messages_received');

export const options = {
  scenarios: {
    pvp_load: {
      executor: 'per-vu-iterations',
      vus: Math.max(2, VUS + (VUS % 2)),
      iterations: 1,
      maxDuration: `${SESSION_SECONDS + 90}s`,
    },
  },
  thresholds: {
    websocket_connection_errors: ['count==0'],
    matches_started: ['rate>0.95'],
    match_start_latency: ['p(95)<15000'],
    pick_round_trip: ['p(95)<500'],
    checks: ['rate>0.95'],
  },
};

export default function () {
  const startedAt = Date.now();
  let matchStartedAt = 0;
  let lastPickSentAt = 0;
  let pickTimer;
  let matched = false;
  let receivedStart = false;

  const response = ws.connect(WS_URL, {
    headers: { Origin: __ENV.ORIGIN || 'https://ttds2024.github.io' },
    tags: { endpoint: 'pvp-websocket' },
  }, (socket) => {
    socket.on('open', () => {
      socket.send(JSON.stringify({
        type: 'quick',
        lang: __ENV.LANG || 'en',
        name: `load-${__VU}-${__ITER}`,
        playerId: `00000000-0000-4000-8000-${String(__VU).padStart(12, '0')}`,
      }));
    });

    socket.on('message', (raw) => {
      receivedMessages.add(1);
      let message;
      try {
        message = JSON.parse(raw);
      } catch (_) {
        connectionErrors.add(1);
        return;
      }

      if (message.type === 'start' && !receivedStart) {
        receivedStart = true;
        matched = true;
        matchStartedAt = Date.now();
        startLatency.add(matchStartedAt - startedAt);
        started.add(true);
        pickTimer = socket.setInterval(() => {
          lastPickSentAt = Date.now();
          socket.send(JSON.stringify({ type: 'pick', tiles: [1, 2, 3] }));
        }, PICK_INTERVAL_MS);
      } else if (message.type === 'pick' && lastPickSentAt > 0) {
        pickRoundTrip.add(Date.now() - lastPickSentAt);
        lastPickSentAt = 0;
      } else if (message.type === 'error') {
        connectionErrors.add(1);
      }
    });

    socket.on('error', () => connectionErrors.add(1));
    socket.setTimeout(() => {
      if (pickTimer) socket.clearInterval(pickTimer);
      socket.close();
    }, SESSION_SECONDS * 1000);
  });

  check(response, {
    'WebSocket upgrade returns 101': (r) => r && r.status === 101,
  });
  check(matched, {
    'player was paired into a match': () => matched,
  });
  if (!matched) started.add(false);
  sleep(0.1);
}

export function teardown() {
  // Disconnecting either player ends the match; allow the lobby cleanup callback to run.
  sleep(2);
  const response = httpGetHealth();
  if (response && response.status === 200) {
    const body = response.json();
    check(body, {
      'all load-test matches were cleaned up': (value) => value.matches === 0,
    });
  }
}

function httpGetHealth() {
  // Dynamic import is not available in k6; use the standard HTTP module below.
  return healthRequest();
}

import http from 'k6/http';
function healthRequest() {
  return http.get(`${BASE_URL}/healthz`, { tags: { endpoint: 'healthz-teardown' } });
}
