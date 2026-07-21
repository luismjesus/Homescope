import { useCallback, useEffect, useState } from 'react'
import { getNetworkDevices } from '../api/homeScopeApi'
import { appConfig } from '../config'
import type { NetworkDeviceMonitoringSnapshot } from '../types/networkDevices'
import type { MetricsConnectionState } from './useSystemMetrics'

type NetworkDevicesState = {
  connection: MetricsConnectionState
  current: NetworkDeviceMonitoringSnapshot | null
  error: string | null
  refresh: () => void
}

const initialState: Omit<NetworkDevicesState, 'refresh'> = {
  connection: appConfig.mode === 'live' ? 'connecting' : 'demo',
  current: null,
  error: null,
}

export function useNetworkDevices(): NetworkDevicesState {
  const [state, setState] = useState<Omit<NetworkDevicesState, 'refresh'>>(initialState)
  const [refreshVersion, setRefreshVersion] = useState(0)

  useEffect(() => {
    if (appConfig.mode !== 'live') return

    let disposed = false
    let activeRequest: AbortController | null = null

    const refresh = async () => {
      activeRequest?.abort()
      activeRequest = new AbortController()

      try {
        const snapshot = await getNetworkDevices(activeRequest.signal)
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
    const timer = window.setInterval(refresh, 5_000)

    return () => {
      disposed = true
      window.clearInterval(timer)
      activeRequest?.abort()
    }
  }, [refreshVersion])

  const refresh = useCallback(() => setRefreshVersion(version => version + 1), [])
  return { ...state, refresh }
}
