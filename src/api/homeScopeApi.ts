import { appConfig } from '../config'
import type { SystemMetricsSnapshot } from '../types/systemMetrics'

export class HomeScopeApiError extends Error {
  constructor(
    message: string,
    public readonly status?: number,
  ) {
    super(message)
    this.name = 'HomeScopeApiError'
  }
}

export async function getSystemMetrics(signal?: AbortSignal): Promise<SystemMetricsSnapshot> {
  const response = await fetch(`${appConfig.apiBaseUrl}/system/metrics`, {
    headers: { Accept: 'application/json' },
    signal,
  })

  if (!response.ok) {
    throw new HomeScopeApiError(
      response.status === 503
        ? 'A API ainda está a recolher a primeira amostra.'
        : 'Não foi possível obter as métricas do servidor.',
      response.status,
    )
  }

  return response.json() as Promise<SystemMetricsSnapshot>
}
