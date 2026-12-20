# QueueLess

**Multi-tenant booking platform for appointment-based businesses: salons, clinics, studios.**
Customers book from a branded page in four taps; owners get a live calendar, analytics, deposits through Stripe
and automatic email reminders.

[![CI](https://github.com/suhail-zenic/Queueless/actions/workflows/ci.yml/badge.svg)](https://github.com/suhail-zenic/Queueless/actions/workflows/ci.yml)
![.NET 10](https://img.shields.io/badge/.NET-10-512BD4)
![React 19](https://img.shields.io/badge/React-19-61DAFB)
![PostgreSQL](https://img.shields.io/badge/PostgreSQL-17-336791)
[![Deploy to Render](https://render.com/images/deploy-to-render-button.svg)](https://render.com/deploy?repo=https://github.com/suhail-zenic/Queueless)

![Business dashboard](docs/screenshots/admin-dashboard.png)

> **Try the demo:** open the app and click **Demo owner** on the sign-in page (or `demo@queueless.app` / `Demo1234!`).
> Book as a customer at `/book/glow-studio`. Payments run in a built-in test mode unless a Stripe key is configured.

---

## Highlights

| | |
|---|---|
| **Double booking is impossible** | A PostgreSQL `EXCLUDE USING gist` constraint on `(staff, tstzrange(start, end + buffer))` rejects overlapping bookings inside the database. An integration test fires 10 simultaneous requests at one slot: exactly one succeeds and the other nine get `409 Conflict`. |
| **Time-zone-correct availability** | A pure, I/O-free `AvailabilityCalculator` builds slots from staff hours, service duration, clean-up buffers, minimum notice and booking horizon, in the *business's* time zone. It skips times that don't exist on daylight-saving days. |
| **Real multi-tenancy** | Every tenant-owned table is filtered by an EF Core global query filter, `TenantId` is stamped on save, and a guard blocks cross-tenant writes. Guessing another business's IDs returns `404`. |
| **Payments with holds** | Prepaid services create a `PendingPayment` hold and a Stripe Checkout session. A webhook confirms payment idempotently, and a background worker expires unpaid holds after 30 minutes to free the slot. |
| **Reliable email** | Confirmations and 24-hour reminders are written to a **transactional outbox** in the same transaction as the booking, then sent by a worker using `FOR UPDATE SKIP LOCKED` with exponential backoff. |
| **Secure sessions** | 15-minute JWT access tokens are kept in memory. Refresh tokens are rotated, stored hashed, sent in an `HttpOnly; Secure; SameSite=Strict` cookie, and come with **reuse detection**: replaying an old token revokes the whole session family. |
| **Signed customer links** | "Manage booking" links carry an HMAC signature, so customers can view, pay for or cancel a booking without an account, and links can't be forged. |
| **Clean Architecture + CQRS** | Domain → Application → Infrastructure → API. Commands and queries run through a small in-house mediator with validation and logging pipeline behaviours, using a `Result` pattern and RFC 7807 problem responses. |

## Screenshots

| Customer booking page | Pay to confirm (test checkout) |
|---|---|
| ![Pick a time](docs/screenshots/book-3-time.png) | ![Checkout](docs/screenshots/pay-1-checkout.png) |
| **Week calendar** (overlapping appointments laid out in lanes) | **Bookings** (search, filters, paging) |
| ![Calendar](docs/screenshots/admin-calendar.png) | ![Bookings](docs/screenshots/admin-bookings.png) |
| **Team hours editor** (split shifts) | **Email outbox** (delivery status and retries) |
| ![Staff editor](docs/screenshots/admin-staff-editor.png) | ![Emails](docs/screenshots/admin-emails.png) |

<p align="center"><img src="docs/screenshots/mobile-book.png" width="260" alt="Mobile booking page" /></p>

## Architecture

```
backend/
  src/
    QueueLess.Domain          Entities and rules: Booking state machine, AvailabilityCalculator, Outbox
    QueueLess.Application     Use cases (CQRS), validation, DTOs, mediator and pipeline behaviours
    QueueLess.Infrastructure  EF Core + Npgsql, JWT and refresh tokens, Stripe, SMTP, background workers
    QueueLess.Api             Minimal API endpoints, auth policies, rate limiting, OpenAPI + Scalar
  tests/
    QueueLess.UnitTests         Availability (DST, buffers, notice), booking state machine, outbox backoff
    QueueLess.IntegrationTests  Real Postgres via Testcontainers: race conditions, tenancy, auth flows
frontend/                     React 19 + TypeScript + TanStack Query + React Router (Vite)
```

```
 Customer ──▶ /book/:slug ──▶ GET availability ──▶ POST booking ──┬─▶ Confirmed ──▶ outbox: confirmation + reminder
                                                                  └─▶ PendingPayment ──▶ Stripe Checkout ──▶ webhook ──▶ Confirmed
                                                                                 └── 30 min, unpaid ──▶ Expired (slot freed)
```

**Booking lifecycle:** `PendingPayment → Confirmed → Completed | NoShow`, with `Cancelled` (subject to the
business's notice policy for customers) and `Expired` as exits. All transitions live in the `Booking` aggregate.

## Tech stack

- **Backend:** ASP.NET Core 10 Minimal APIs, EF Core 10, PostgreSQL 17 (Npgsql), FluentValidation, Stripe.net, `TimeProvider`, built-in rate limiter, OpenAPI with a Scalar UI at `/scalar`
- **Frontend:** React 19, TypeScript, TanStack Query, React Router, lucide icons, hand-rolled SVG charts (no chart library)
- **Testing:** xUnit, `WebApplicationFactory`, Testcontainers for PostgreSQL. 37 tests, including concurrency and security cases
- **Delivery:** multi-stage Dockerfile (one container serves the API and the SPA), Docker Compose, GitHub Actions CI, Render Blueprint with a managed Postgres

## Run it locally

**Option 1: Docker Compose** (just Docker needed)

```bash
docker compose up --build
# open http://localhost:8080
```

**Option 2: Dev servers** (.NET 10 SDK, Node 22, Docker for Postgres)

```bash
docker run -d --name queueless-db -p 5433:5432 \
  -e POSTGRES_USER=queueless -e POSTGRES_PASSWORD=queueless -e POSTGRES_DB=queueless postgres:17-alpine

cd backend/src/QueueLess.Api && dotnet run          # API on http://localhost:5090, migrates and seeds the demo
cd frontend && npm install && npm run dev            # UI on http://localhost:5173
```

**Tests** (Docker must be running for the integration tests):

```bash
cd backend && dotnet test
```

## Deploy to Render

Click **Deploy to Render** above. The blueprint ([`render.yaml`](render.yaml)) creates a free PostgreSQL database
and the web service, wires the connection string, and generates the JWT signing key. The app migrates its
schema and seeds the demo business on first start.

## Configuration

| Setting | Purpose |
|---|---|
| `ConnectionStrings__Postgres` | Postgres connection (key=value or `postgres://` URL) |
| `Jwt__SigningKey` | At least 32 characters; signs access tokens and booking links |
| `App__PublicUrl` | Base URL used in emails and payment redirects (on Render it is detected automatically) |
| `Stripe__SecretKey`, `Stripe__WebhookSecret` | Enables real Stripe Checkout (otherwise test mode) |
| `Smtp__Host`, `Smtp__Port`, `Smtp__Username`, `Smtp__Password`, `Smtp__From` | Enables real email (otherwise emails are written to the log instead of being delivered) |
| `Demo__Seed` | Seeds the Glow Studio demo tenant (default `true`) |
| `RateLimiting__PermitsPerMinute` | Per-IP limit for sign-in and public booking (default 10) |

## License

MIT
