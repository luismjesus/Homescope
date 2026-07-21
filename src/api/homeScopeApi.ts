import { appConfig } from '../config'
import type { NetworkDeviceMonitoringSnapshot } from '../types/networkDevices'
import type { HistorySnapshot } from '../types/history'
import type { SystemMetricsSnapshot } from '../types/systemMetrics'
import type { ServiceMonitoringSnapshot } from '../types/serviceMonitoring'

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

export async function getMonitoredServices(signal?: AbortSignal): Promise<ServiceMonitoringSnapshot> {
  const response = await fetch(`${appConfig.apiBaseUrl}/services`, {
    headers: { Accept: 'application/json' },
    signal,
  })

  if (!response.ok) {
    throw new HomeScopeApiError(
      response.status === 503
        ? 'A API ainda está a verificar os serviços.'
        : 'Não foi possível obter o estado dos serviços.',
      response.status,
    )
  }

  return response.json() as Promise<ServiceMonitoringSnapshot>
}

export async function getNetworkDevices(signal?: AbortSignal): Promise<NetworkDeviceMonitoringSnapshot> {
  const response = await fetch(`${appConfig.apiBaseUrl}/network/devices`, {
    headers: { Accept: 'application/json' },
    signal,
  })

  if (!response.ok) {
    throw new HomeScopeApiError(
      response.status === 503
        ? 'A API ainda está a pesquisar a rede local.'
        : 'Não foi possível obter os dispositivos da rede.',
      response.status,
    )
  }

  return response.json() as Promise<NetworkDeviceMonitoringSnapshot>
}

export async function getHistory(limit = 100, signal?: AbortSignal): Promise<HistorySnapshot> {
  const response = await fetch(`${appConfig.apiBaseUrl}/history?limit=${limit}`, {
    headers: { Accept: 'application/json' },
    signal,
  })

  if (!response.ok) {
    throw new HomeScopeApiError('Não foi possível obter o histórico de eventos.', response.status)
  }

  return response.json() as Promise<HistorySnapshot>
}

export async function renameMonitoredService(id: string, name: string): Promise<void> {
  const response = await fetch(`${appConfig.apiBaseUrl}/services/${encodeURIComponent(id)}/alias`, {
    method: 'PUT',
    headers: {
      Accept: 'application/json',
      'Content-Type': 'application/json',
    },
    body: JSON.stringify({ name }),
  })

  if (!response.ok) {
    throw new HomeScopeApiError('Não foi possível guardar o novo nome do serviço.', response.status)
  }
}

export async function renameNetworkDevice(id: string, name: string): Promise<void> {
  const response = await fetch(`${appConfig.apiBaseUrl}/network/devices/${encodeURIComponent(id)}/alias`, {
    method: 'PUT',
    headers: {
      Accept: 'application/json',
      'Content-Type': 'application/json',
    },
    body: JSON.stringify({ name }),
  })

  if (!response.ok) {
    throw new HomeScopeApiError('Não foi possível guardar o novo nome do dispositivo.', response.status)
  }
}
