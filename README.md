# HomeScope

![HomeScope — Home server, under control](docs/assets/banner.svg)

![React](docs/assets/stack-react.svg) ![TypeScript](docs/assets/stack-typescript.svg) ![ASP.NET Core](docs/assets/stack-asp-net-core.svg) ![PostgreSQL](docs/assets/stack-postgresql.svg) ![Docker Compose](docs/assets/stack-docker-compose.svg) ![Caddy](docs/assets/stack-caddy.svg)

**English** · [Português (Portugal)](README.pt-PT.md) · [Portfolio case study](https://luismjesus.com/en/projects/homescope)

A self-hosted dashboard for monitoring a home server, its services and the devices on its local network. HomeScope brings system metrics, availability and incident history into a single responsive interface.

The application has a standalone **demo mode with synthetic data** and a **live mode** backed by a real ASP.NET Core API. It is designed for a private homelab, not as an Internet-facing monitoring service.

![HomeScope dashboard overview with synthetic demo data](docs/assets/dashboard-demo.webp)

*Dashboard in demonstration mode. All metrics, device names and network identifiers in these screenshots are fictional examples.*

## Contents

[Features](#01--features) · [Architecture](#02--architecture) · [Quick start](#03--quick-start) · [Private deployment](#04--private-deployment) · [API](#05--api-reference) · [Configuration](#06--configuration) · [Security](#07--security-and-privacy) · [Testing](#08--development-and-testing) · [Roadmap](#09--roadmap)

## 01 — Features

| Module | Capabilities |
| --- | --- |
| System metrics | CPU, memory, storage, temperature, uptime and network throughput; unavailable sensors return null |
| Service monitoring | HTTP/TCP checks, local service discovery, latency, state changes and persistent custom names |
| Network discovery | IPv4 LAN presence, IP/MAC when available, mDNS/Bonjour, UPnP/SSDP, reverse DNS and NetBIOS |
| Incident history | Service failures, warnings and recoveries; device arrivals and departures |
| Storage | In-memory history by default; optional PostgreSQL persistence |
| Interface | Responsive React dashboard, device and service search, synthetic demonstration mode |

The native host API can monitor Docker containers and systemd units when supported. Direct Docker and systemd integration is intentionally disabled in the containerized installation; HTTP/TCP discovery remains available.

<details>
<summary>Explore more dashboard views</summary>

### Service monitoring

![HomeScope service monitoring in demo mode](docs/assets/services-demo.webp)

### Incident history

![HomeScope incident timeline in demo mode](docs/assets/history-demo.webp)

These are demonstration screenshots from the public portfolio case study, not captures of a private installation.

</details>

## 02 — Architecture

```mermaid
flowchart LR
    Browser[React dashboard] -->|HTTP polling| Proxy[Caddy / Vite proxy]
    Proxy --> API[ASP.NET Core API]
    API --> Cache[In-memory snapshots and events]
    Jobs[Background collectors] --> Cache
    Jobs --> Host[Host metrics and services]
    Jobs --> LAN[Local network discovery]
    API --> Aliases[Local JSON aliases]
    Cache -. Optional persistence .-> DB[(PostgreSQL)]
```

**Implemented stack:** React 18, TypeScript, Vite 6, Lucide icons and responsive CSS; ASP.NET Core on .NET 8; optional PostgreSQL; Docker Compose and Caddy for Linux deployment.

- The frontend polls versioned HTTP endpoints; SignalR is not implemented.
- Background collectors update snapshots for system metrics, devices and services.
- The API keeps recent events in memory and can persist history to PostgreSQL. Database outages do not stop collection; reconnect attempts run in the background.
- Custom service and device names are stored in local JSON files.
- Demo mode uses synthetic frontend data and does not require the API. In live mode the frontend reads the configured API.

## 03 — Quick start

> [!IMPORTANT]
> HomeScope does not yet include authentication. Use demo mode on public deployments. Run live mode only on a trusted local network or private VPN. Never forward the dashboard or API ports from your router.

### Try the demo without a server

The web container builds with Node.js 22; use Node.js 22 for local development to match that environment. The repository includes a pnpm lockfile.

```bash
git clone https://github.com/luismjesus/Homescope.git
cd Homescope
cp .env.example .env.local
corepack enable
pnpm install --frozen-lockfile
pnpm dev
```

Open `http://127.0.0.1:4173`. Keep `VITE_HOMESCOPE_MODE=demo` in `.env.local`. On Windows PowerShell, use `Copy-Item .env.example .env.local` instead of `cp`. The existing npm workflow (`npm install`, `npm run dev`) is also supported.

### Run locally with real metrics

Install the **.NET SDK 8** (see `global.json`) in addition to the frontend requirements. Start the API:

```bash
dotnet run --project backend/HomeScope.Api
```

Verify `http://127.0.0.1:5080/health`. Change `.env.local` to `VITE_HOMESCOPE_MODE=live` and restart the frontend. Vite proxies `/api` to the local API on port 5080.

Some Windows hardware sensors may require elevated privileges; Linux collectors read native system interfaces. Missing sensors are reported as null rather than fabricated values.

## 04 — Private deployment

Docker Engine with the Compose plugin on Debian or Ubuntu is the recommended deployment for a private Linux server. The Compose stack builds the web frontend in live mode, runs the API, starts PostgreSQL and serves the dashboard through Caddy.

From the repository root:

```bash
cp deploy/.env.example deploy/.env
openssl rand -hex 32
nano deploy/.env
```

Replace `HOMESCOPE_DB_PASSWORD` with the generated password **before the first start**. Do not commit the environment file or share its contents. Set `HOMESCOPE_BIND_ADDRESS` to an appropriate private interface address if needed; the example binds to all interfaces, so restrict access using the host firewall.

```bash
docker compose --env-file deploy/.env up -d --build
docker compose --env-file deploy/.env ps
```

Open `http://SERVER-PRIVATE-IP:8080` (or your configured port). For troubleshooting:

```bash
docker compose --env-file deploy/.env logs --tail=100 api
```

- The API uses the host network and PID namespace; `/proc` and `/sys` are mounted read-only. A dedicated empty directory on the host filesystem is mounted to measure disk capacity without mounting personal files.
- The API listens on loopback; PostgreSQL is published on loopback, with host port 55432 by default.
- Docker volumes preserve history and aliases. `docker compose down` retains them; `down -v` deletes them.
- No Docker socket is mounted and direct systemd integration is disabled in this deployment.
- Caddy serves HTTP in the supplied configuration. It is not an authentication layer.

[Full Debian / Ubuntu installation, updates and troubleshooting guide (Portuguese)](docs/INSTALACAO_DEBIAN_UBUNTU.md).

## 05 — API reference

| Method | Endpoint | Purpose |
| --- | --- | --- |
| GET | `/health` | API health |
| GET | `/api/v1/system/metrics` | Latest system metrics |
| GET | `/api/v1/services` | Discovered and configured services |
| GET | `/api/v1/network/devices` | LAN device snapshot |
| GET | `/api/v1/history?limit=100` | Recent events (1–500) |
| PUT | `/api/v1/services/{id}/alias` | Set a service alias |
| DELETE | `/api/v1/services/{id}/alias` | Remove a service alias |
| PUT | `/api/v1/network/devices/{id}/alias` | Set a device alias |

Metrics, service and device endpoints can return HTTP 503 before the first snapshot is available. The read endpoints for metrics, services, devices and history use `Cache-Control: no-store`. Alias PUT requests accept a JSON body such as `{"name":"My server"}`.

These endpoints are not authenticated; keep the API within a private trusted environment.

## 06 — Configuration

### Frontend

| Variable | Default | Description |
| --- | --- | --- |
| `VITE_HOMESCOPE_MODE` | `demo` | Synthetic demo or private live mode |
| `VITE_API_BASE_URL` | `/api/v1` | API base path |
| `VITE_METRICS_REFRESH_MS` | `5000` | Polling interval in milliseconds |

### Backend

Use `backend/HomeScope.Api/appsettings.Local.json` (copy from `appsettings.Local.example.json`) or environment variables. Keep installation-specific values out of Git.

```dotenv
HomeScope__Metrics__CollectionIntervalSeconds=5
HomeScope__Metrics__ExposeHostName=false
HomeScope__Cors__AllowedOrigins__0=http://127.0.0.1:4173
```

The history stores up to 500 recent events in memory by default. To enable PostgreSQL outside Compose, set `HomeScope__History__DatabaseEnabled=true` and configure `ConnectionStrings__HomeScope` privately. Default database retention is 30 days.

LAN discovery is bounded to directly connected private IPv4 networks, limits larger segments to /24 and probes configurable common ports. Use the local settings to disable discovery methods or adjust targets, exclusions and intervals. Monitor only networks you own or are authorised to administer.

Service and device aliases persist locally in the configured data directory. For complete configuration examples, platform-specific metric details, discovery behaviour and manual checks, see the [Portuguese technical documentation](README.pt-PT.md).

## 07 — Security and privacy

- Live metrics, addresses, identifiers and history belong in the private instance. Do not publish live screenshots, logs or database exports.
- Demo deployments must use synthetic data. The hostname is hidden by default in live mode.
- The supplied Compose deployment uses read-only mounts for host data, but its host network/PID namespace grants visibility into the host. Review this trust boundary before deployment.
- Keep the dashboard behind a private network boundary, restrict access to trusted devices, and do not expose the API or database publicly.
- Authentication and notifications remain on the roadmap. See [SECURITY.md](SECURITY.md) for limitations and reporting.

## 08 — Development and testing

```bash
pnpm typecheck
pnpm build
pnpm preview
dotnet test HomeScope.sln
```

The existing automated .NET tests cover discovery parsers for UPnP/SSDP and NetBIOS, including rejection of descriptions that point to another IP. A test command is provided here; this does not assert that the current build has passed a new CI run.

```text
src/                         React frontend
  api/                       HTTP client
  hooks/                     Polling and connection state
  types/                     TypeScript contracts
  utils/                     Metric and chart helpers
backend/
  HomeScope.Api/             ASP.NET Core API and collectors
  HomeScope.Api.Tests/       Discovery tests
deploy/                      Caddy and container configuration
docs/                        Installation guide and demo images
compose.yaml                 Private Linux deployment
```

## 09 — Roadmap

- [x] Responsive dashboard with demo and live modes
- [x] System metrics, service monitoring and LAN device discovery
- [x] Persistent aliases and optional PostgreSQL history
- [x] Debian / Ubuntu Docker Compose deployment
- [ ] Real-time updates via SignalR
- [ ] Authentication and access control
- [ ] Notifications

## 10 — Author

Developed by **[Luís Jesus](https://github.com/luismjesus)**.

[Portfolio](https://luismjesus.com) · [HomeScope case study](https://luismjesus.com/en/projects/homescope)

No open-source licence has been declared in this repository. Public visibility alone does not grant permission to reuse or redistribute the code.
