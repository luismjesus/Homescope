export type NetworkDeviceStatus = 'online' | 'offline'

export type NetworkDeviceSnapshot = {
  id: string
  name: string
  description: string
  ipAddress: string
  macAddress: string | null
  status: NetworkDeviceStatus
  firstSeenAtUtc: string
  lastSeenAtUtc: string
  isNew: boolean
  isIdentified: boolean
  isLocalHost: boolean
}

export type NetworkDeviceMonitoringSnapshot = {
  scannedAtUtc: string
  devices: NetworkDeviceSnapshot[]
}
