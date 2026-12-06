import http from 'k6/http';
import crypto from 'k6/crypto';
import { check, sleep } from 'k6';
import { Trend, Counter } from 'k6/metrics';

const BASE_URL = __ENV.BASE_URL || 'http://localhost:8080';

// Custom latency & business telemetry metrics
const createOrderDuration = new Trend('create_order_duration', true);
const idempotentReplayDuration = new Trend('idempotent_replay_duration', true);
const cachedGetDuration = new Trend('cached_get_duration', true);
const cursorPageDuration = new Trend('cursor_page_duration', true);
const idempotentReplays = new Counter('idempotent_replays_total');

export const options = {
    scenarios: {
        // Mixed write/read/pay/idempotency workload
        order_lifecycle_flow: {
            executor: 'ramping-vus',
            exec: 'orderLifecycle',
            startVUs: 2,
            stages: [
                { duration: '10s', target: 10 }, // Warm-up
                { duration: '25s', target: 20 }, // Sustained concurrent load
                { duration: '10s', target: 0 },  // Ramp-down
            ],
        },
        // Concurrent Dapper Keyset Pagination readers
        cursor_pagination_flow: {
            executor: 'constant-vus',
            exec: 'cursorPagination',
            vus: 5,
            duration: '45s',
        },
    },
    thresholds: {
        http_req_failed: ['rate<0.01'],           // Less than 1% failed HTTP requests
        create_order_duration: ['p(95)<250'],     // p95 order creation + Outbox + Redis < 250ms
        idempotent_replay_duration: ['p(95)<30'], // p95 Redis idempotency replay < 30ms
        cached_get_duration: ['p(95)<15'],        // p95 HybridCache L1/L2 read < 15ms
        cursor_page_duration: ['p(95)<60'],       // p95 Dapper keyset pagination < 60ms
    },
};

function generateUuid() {
    const bytes = new Uint8Array(crypto.randomBytes(16));
    bytes[6] = (bytes[6] & 0x0f) | 0x40;
    bytes[8] = (bytes[8] & 0x3f) | 0x80;
    const hex = Array.from(bytes, (b) => b.toString(16).padStart(2, '0')).join('');
    return `${hex.slice(0, 8)}-${hex.slice(8, 12)}-${hex.slice(12, 16)}-${hex.slice(16, 20)}-${hex.slice(20)}`;
}

export function orderLifecycle() {
    const idempotencyKey = generateUuid();
    const payload = JSON.stringify({
        customerId: generateUuid(),
        street: 'Baker Street 221B',
        city: 'London',
        postalCode: 'NW1 6XE',
        country: 'United Kingdom',
        currency: 'USD',
        items: [
            { productId: generateUuid(), quantity: 2, unitPrice: 49.99 },
            { productId: generateUuid(), quantity: 1, unitPrice: 100.02 },
        ],
    });

    const postParams = {
        headers: {
            'Content-Type': 'application/json',
            'Idempotency-Key': idempotencyKey,
        },
        tags: { name: 'POST /api/v2/orders', endpoint: 'create_order' },
    };

    // 1. Create Order (PostgreSQL + Outbox + Redis Idempotency Lock)
    const createRes = http.post(`${BASE_URL}/api/v2/orders`, payload, postParams);
    createOrderDuration.add(createRes.timings.duration);

    const createdOk = check(createRes, {
        'POST /orders status is 201': (r) => r.status === 201,
        'POST /orders returns orderId': (r) => r.json('orderId') !== undefined,
    });

    if (!createdOk) {
        sleep(0.2);
        return;
    }

    const orderId = createRes.json('orderId');

    // 2. Simulate client network retry in 25% of iterations (Idempotency-Key Replay)
    if (Math.random() < 0.25) {
        const replayRes = http.post(`${BASE_URL}/api/v2/orders`, payload, {
            headers: postParams.headers,
            tags: { name: 'POST /api/v2/orders', endpoint: 'create_order_replay' },
        });
        idempotentReplayDuration.add(replayRes.timings.duration);
        idempotentReplays.add(1);

        check(replayRes, {
            'Replay returns 201': (r) => r.status === 201,
            'Replay returns same orderId': (r) => r.json('orderId') === orderId,
            'Replay has X-Idempotent-Replayed header': (r) =>
                r.headers['X-Idempotent-Replayed'] === 'true',
        });
    }

    // 3. Cold GET (populates HybridCache L1 + L2 Redis)
    const coldGetRes = http.get(`${BASE_URL}/api/v2/orders/${orderId}`, {
        tags: { name: 'GET /api/v2/orders/{id}', endpoint: 'get_order_cold' },
    });
    check(coldGetRes, {
        'Cold GET status is 200': (r) => r.status === 200,
        'Cold GET status is PendingPayment': (r) => r.json('status') === 'PendingPayment',
    });

    // 4. Three consecutive hot GETs (served from HybridCache L1 In-Memory)
    for (let i = 0; i < 3; i++) {
        const hotGetRes = http.get(`${BASE_URL}/api/v2/orders/${orderId}`, {
            tags: { name: 'GET /api/v2/orders/{id}', endpoint: 'get_order_cached' },
        });
        cachedGetDuration.add(hotGetRes.timings.duration);
        check(hotGetRes, {
            'Hot GET status is 200': (r) => r.status === 200,
        });
    }

    // 5. Pay Order (emits OrderPaidDomainEvent + invalidates HybridCache by tag)
    const payRes = http.post(`${BASE_URL}/api/v2/orders/${orderId}/pay`, null, {
        tags: { name: 'POST /api/v2/orders/{id}/pay', endpoint: 'pay_order' },
    });
    check(payRes, {
        'POST /pay status is 204': (r) => r.status === 204,
    });

    // 6. Verify fresh state after tag-based cache invalidation
    const afterPayRes = http.get(`${BASE_URL}/api/v2/orders/${orderId}`, {
        tags: { name: 'GET /api/v2/orders/{id}', endpoint: 'get_order_after_pay' },
    });
    check(afterPayRes, {
        'GET after pay status is 200': (r) => r.status === 200,
        'GET after pay reflects Paid status': (r) => r.json('status') === 'Paid',
    });

    sleep(0.1);
}

export function cursorPagination() {
    let cursor = null;

    // Walk through up to 3 pages using Keyset Pagination
    for (let page = 0; page < 3; page++) {
        const url = cursor
            ? `${BASE_URL}/api/v2/orders?pageSize=20&cursor=${encodeURIComponent(cursor)}`
            : `${BASE_URL}/api/v2/orders?pageSize=20`;

        const res = http.get(url, {
            tags: { name: 'GET /api/v2/orders?paged', endpoint: 'get_orders_paged' },
        });
        cursorPageDuration.add(res.timings.duration);

        const ok = check(res, {
            'GET /orders paged status is 200': (r) => r.status === 200,
            'GET /orders returns items array': (r) => Array.isArray(r.json('items')),
        });

        if (!ok || !res.json('hasNextPage')) {
            break;
        }

        cursor = res.json('nextCursor');
    }

    sleep(0.2);
}
