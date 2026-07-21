export type MonitoredServiceStatus = 'operational' | 'warning' | 'offline'

export type ServiceStatusSnapshot = {
  id: string
  name: string
  type: 'http' | 'tcp' | 'systemd' | 'docker'
  status: MonitoredServiceStatus
  detail: string
  latencyMs: number | null
  checkedAtUtc: string
  lastChangedAtUtc: string
  availableSinceUtc: string | null
}

export type ServiceMonitoringSnapshot = {
  collectedAtUtc: string
  services: ServiceStatusSnapshot[]
}
