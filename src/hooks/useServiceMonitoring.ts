import { useCallback, useEffect, useState } from 'react'
import { getMonitoredServices } from '../api/homeScopeApi'
import { appConfig } from '../config'
import type { ServiceMonitoringSnapshot } from '../types/serviceMonitoring'
import type { MetricsConnectionState } from './useSystemMetrics'

type ServiceMonitoringState = {
  connection: MetricsConnectionState
  current: ServiceMonitoringSnapshot | null
  error: string | null
  refresh: () => void
}

const initialState: Omit<ServiceMonitoringState, 'refresh'> = {
  connection: appConfig.mode === 'live' ? 'connecting' : 'demo',
  current: null,
  error: null,
}

export function useServiceMonitoring(): ServiceMonitoringState {
  const [state, setState] = useState<Omit<ServiceMonitoringState, 'refresh'>>(initialState)
  const [refreshVersion, setRefreshVersion] = useState(0)

  useEffect(() => {
    if (appConfig.mode !== 'live') return

    let disposed = false
    let activeRequest: AbortController | null = null

    const refresh = async () => {
      activeRequest?.abort()
      activeRequest = new AbortController()

      try {
        const snapshot = await getMonitoredServices(activeRequest.signal)
        if (disposed) return
        setState({ connection: 'online', current: snapshot, error: null })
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
    const timer = window.setInterval(refresh, 10_000)

    return () => {
      disposed = true
      window.clearInterval(timer)
      activeRequest?.abort()
    }
  }, [refreshVersion])

  const refresh = useCallback(() => setRefreshVersion(version => version + 1), [])
  return { ...state, refresh }
}
