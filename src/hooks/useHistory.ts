import { useEffect, useState } from 'react'
import { getHistory } from '../api/homeScopeApi'
import { appConfig } from '../config'
import type { HistorySnapshot } from '../types/history'
import type { MetricsConnectionState } from './useSystemMetrics'

type HistoryState = {
  connection: MetricsConnectionState
  current: HistorySnapshot | null
  error: string | null
}

const initialState: HistoryState = {
  connection: appConfig.mode === 'live' ? 'connecting' : 'demo',
  current: null,
  error: null,
}

export function useHistory(): HistoryState {
  const [state, setState] = useState<HistoryState>(initialState)

  useEffect(() => {
    if (appConfig.mode !== 'live') return

    let disposed = false
    let activeRequest: AbortController | null = null

    const refresh = async () => {
      activeRequest?.abort()
      activeRequest = new AbortController()
      try {
        const snapshot = await getHistory(200, activeRequest.signal)
        if (!disposed) setState({ connection: 'online', current: snapshot, error: null })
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
  }, [])

  return state
}
