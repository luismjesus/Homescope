/// <reference types="vite/client" />

interface ImportMetaEnv {
  readonly VITE_HOMESCOPE_MODE?: 'demo' | 'live'
  readonly VITE_API_BASE_URL?: string
  readonly VITE_METRICS_REFRESH_MS?: string
}

interface ImportMeta {
  readonly env: ImportMetaEnv
}
