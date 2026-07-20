export type HomeScopeMode = 'demo' | 'live'

const configuredMode = import.meta.env.VITE_HOMESCOPE_MODE?.trim().toLowerCase()
const configuredRefreshInterval = Number(import.meta.env.VITE_METRICS_REFRESH_MS)

export const appConfig = {
  mode: (configuredMode === 'live' ? 'live' : 'demo') as HomeScopeMode,
  apiBaseUrl: (import.meta.env.VITE_API_BASE_URL?.trim() || '/api/v1').replace(/\/$/, ''),
  metricsRefreshMs: Number.isFinite(configuredRefreshInterval) && configuredRefreshInterval >= 2_000
    ? configuredRefreshInterval
    : 5_000,
}
