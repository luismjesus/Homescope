import { useEffect, useState } from 'react'
import { getSystemMetrics } from '../api/homeScopeApi'
import { appConfig } from '../config'
import type { SystemMetricsSnapshot } from '../types/systemMetrics'

export type MetricsConnectionState = 'demo' | 'connecting' | 'online' | 'offline'

type SystemMetricsState = {
  connection: MetricsConnectionState
  current: SystemMetricsSnapshot | null
  history: SystemMetricsSnapshot[]
  error: string | null
}

const initialState: SystemMetricsState = {
  connection: appConfig.mode === 'live' ? 'connecting' : 'demo',
  current: null,
  history: [],
  error: null,
}

export function useSystemMetrics(): SystemMetricsState {
  const [state, setState] = useState<SystemMetricsState>(initialState)

  useEffect(() => {
    if (appConfig.mode !== 'live') return

    let disposed = false
    let activeRequest: AbortController | null = null

    const refresh = async () => {
      activeRequest?.abort()
      activeRequest = new AbortController()

      try {
        const snapshot = await getSystemMetrics(activeRequest.signal)
        if (disposed) return

        setState(previous => ({
          connection: 'online',
          current: snapshot,
          history: [...previous.history, snapshot].slice(-120),
          error: null,
        }))
      } catch (error) {
        if (disposed || (error instanceof DOMException && error.name === 'AbortError')) return

        setState(previous => ({
          ...previous,
          connection: 'offline',
          error: error instanceof Error ? error.message : 'Erro desconhecido ao contactar a API.',
        }))
      }
    }

    void refresh()
    const timer = window.setInterval(refresh, appConfig.metricsRefreshMs)

    return () => {
      disposed = true
      window.clearInterval(timer)
      activeRequest?.abort()
    }
  }, [])

  return state
}
