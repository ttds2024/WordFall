import http from 'k6/http';
import ws from 'k6/ws';
import { check, sleep } from 'k6';
import { Counter, Rate, Trend } from 'k6/metrics';

const BASE_URL = (__ENV.BASE_URL || 'http://localhost:8080').replace(/\/$/, '');
const WS_URL = __ENV.WS_URL || BASE_URL.replace(/^http/, 'ws') + '/ws';
const VUS = Number(__ENV.VUS || 20);
const SESSION_SECONDS = Number(__ENV.SESSION_SECONDS || 30);
const PICK_INTERVAL_MS = Number(__ENV.PICK_INTERVAL_MS || 1000);

const authSuccess = new Rate('guest_auth_success');
const authHttpStatus = new Counter('guest_auth_http_status');
const authFailures = new Counter('guest_auth_failures');
const authDuration = new Trend('guest_auth_duration', true);
const started = new Rate('matches_started');
const websocketProtocolErrors = new Counter('websocket_protocol_errors');
const websocketConnectionErrors = new Counter('websocket_connection_errors');
const unexpectedWebSocketCloses = new Counter('unexpected_websocket_closes');
const pickMessagesSent = new Counter('pick_messages_sent');
const pickMessagesReceived = new Counter('pick_messages_received');
const startLatency = new Trend('match_start_latency', true);
const pickRelayLatency = new Trend('pick_relay_latency', true);
const pickRelayDeliveryRatio = new Trend('pick_relay_delivery_ratio');
const rejectedClaimRoundTrip = new Trend('rejected_claim_round_trip', true);
const receivedMessages = new Counter('websocket_messages_received');
const rejectedClaims = new Counter('invalid_word_claims_rejected');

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
    guest_auth_success: ['rate==1'],
    guest_auth_failures: ['count==0'],
    websocket_protocol_errors: ['count==0'],
    websocket_connection_errors: ['count==0'],
    unexpected_websocket_closes: ['count==0'],
    pick_messages_sent: ['count>0'],
    pick_messages_received: ['count>0'],
    pick_relay_delivery_ratio: ['p(5)>0.95'],
    matches_started: ['rate>0.95'],
    match_start_latency: ['p(95)<15000'],
    pick_relay_latency: ['p(95)<500'],
    rejected_claim_round_trip: ['p(95)<500'],
    invalid_word_claims_rejected: ['count>0'],
    checks: ['rate>0.95'],
  },
};

export default function () {
  const guestName = `load-${__VU}-${__ITER}`;
  const authResponse = http.post(
    `${BASE_URL}/auth/v2/guest`,
    JSON.stringify({ name: guestName }),
    { headers: { 'Content-Type': 'application/json' }, tags: { endpoint: 'guest-auth' } },
  );
  const authStatus = String(authResponse.status || 0);
  authHttpStatus.add(1, { status: authStatus });
  authDuration.add(authResponse.timings.duration);

  const authenticated = check(authResponse, {
    'guest authentication returns HTTP 200': (r) => r.status === 200,
    'guest authentication returns an access token': (r) => {
      try {
        return Boolean(r.json('accessToken'));
      } catch {
        return false;
      }
    },
  });
  authSuccess.add(authenticated);
  if (!authenticated) {
    const errorCode = String(authResponse.error_code || 0);
    authFailures.add(1, { status: authStatus, error_code: errorCode });
    console.error(
      `Guest auth failed: VU=${__VU} status=${authStatus} error_code=${errorCode} error=${authResponse.error || 'none'}`,
    );
    started.add(false);
    return;
  }

  const accessToken = authResponse.json('accessToken');
  const connectedAt = Date.now();
  let lastClaimSentAt = 0;
  let pickTimer;
  let claimTimer;
  let matched = false;
  let matchEnded = false;
  let receivedStart = false;
  let claimId = 0;
  let sentPickCount = 0;
  let receivedPickCount = 0;
  let intentionalClose = false;
  let unexpectedCloseRecorded = false;

  const recordUnexpectedClose = () => {
    if (intentionalClose || unexpectedCloseRecorded) return;
    unexpectedCloseRecorded = true;
    unexpectedWebSocketCloses.add(1);
  };

  const response = ws.connect(WS_URL, {
    headers: { Origin: __ENV.ORIGIN || 'https://ttds2024.github.io' },
    tags: { endpoint: 'pvp-websocket' },
  }, (socket) => {
    socket.on('open', () => {
      // PlayerSession requires a valid provider-scoped JWT as the first frame.
      socket.send(JSON.stringify({ type: 'auth', accessToken }));
      socket.send(JSON.stringify({
        type: 'quick',
        lang: __ENV.LANG || 'en',
      }));
    });

    socket.on('message', (raw) => {
      receivedMessages.add(1);
      let message;
      try {
        message = JSON.parse(raw);
      } catch {
        websocketProtocolErrors.add(1);
        return;
      }

      if (message.type === 'start' && !receivedStart) {
        receivedStart = true;
        matched = true;
        started.add(true);
        startLatency.add(Date.now() - connectedAt);
        pickTimer = socket.setInterval(() => {
          if (matchEnded) return;
          const sentAtToken = Date.now() % 2000000000;
          socket.send(JSON.stringify({ type: 'pick', tiles: [sentAtToken] }));
          sentPickCount += 1;
          pickMessagesSent.add(1);
        }, PICK_INTERVAL_MS);
        // Deliberately invalid tile IDs exercise authoritative rejection without
        // changing scores, consuming tiles, or touching persistent ratings.
        claimTimer = socket.setInterval(() => {
          if (matchEnded) return;
          lastClaimSentAt = Date.now();
          claimId += 1;
          socket.send(JSON.stringify({
            type: 'word',
            id: claimId,
            tiles: [999999, 999998, 999997],
            word: 'zzz',
          }));
        }, 5000);

        // The server marks the match over when durationMs elapses, before the
        // asynchronous rating write completes and the "end" message is sent.
        // Stop generating gameplay traffic slightly before that deadline so
        // persistence latency cannot inflate the delivery-ratio denominator.
        const durationMs = Number(message.durationMs);
        if (Number.isFinite(durationMs) && durationMs > 0) {
          socket.setTimeout(() => {
            matchEnded = true;
            if (pickTimer) socket.clearInterval(pickTimer);
            if (claimTimer) socket.clearInterval(claimTimer);
          }, Math.max(0, durationMs - 250));
        }
      } else if (message.type === 'pick' && message.tiles && message.tiles.length > 0) {
        receivedPickCount += 1;
        pickMessagesReceived.add(1);
        const elapsed = (Date.now() % 2000000000 - message.tiles[0] + 2000000000) % 2000000000;
        pickRelayLatency.add(elapsed);
      } else if (message.type === 'end') {
        // Stop immediately when the server confirms the match has ended. The
        // duration timer above normally stops traffic earlier, before rating persistence.
        matchEnded = true;
        if (pickTimer) socket.clearInterval(pickTimer);
        if (claimTimer) socket.clearInterval(claimTimer);
        intentionalClose = true;
        socket.close();
      } else if (message.type === 'rejected' && lastClaimSentAt > 0) {
        rejectedClaims.add(1);
        rejectedClaimRoundTrip.add(Date.now() - lastClaimSentAt);
        lastClaimSentAt = 0;
      } else if (message.type === 'error') {
        websocketProtocolErrors.add(1);
      }
    });

    // A server-side abort can surface as an error instead of a normal close event.
    // Count each unexpectedly terminated session once, even if both events fire.
    socket.on('close', recordUnexpectedClose);
    socket.on('error', (error) => {
      const reason = error && typeof error.error === 'function' ? error.error() : '';
      if (reason === 'websocket: close sent') return;
      websocketConnectionErrors.add(1);
      recordUnexpectedClose();
    });
    socket.setTimeout(() => {
      intentionalClose = true;
      if (pickTimer) socket.clearInterval(pickTimer);
      if (claimTimer) socket.clearInterval(claimTimer);
      socket.close();
    }, SESSION_SECONDS * 1000);
  });

  // Each VU receives the other player's relayed picks. The per-session ratio
  // makes missing relays visible even when the remaining messages are fast.
  pickRelayDeliveryRatio.add(sentPickCount > 0 ? receivedPickCount / sentPickCount : 0);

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
  const response = http.get(`${BASE_URL}/healthz`, { tags: { endpoint: 'healthz-teardown' } });
  if (response.status === 200) {
    check(response.json(), {
      'all load-test matches were cleaned up': (value) => value.matches === 0,
    });
  }
}
