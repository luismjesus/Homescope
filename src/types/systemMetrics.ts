export type CpuMetrics = {
  usagePercent: number | null
  logicalProcessorCount: number
}

export type MemoryMetrics = {
  totalBytes: number | null
  usedBytes: number | null
  availableBytes: number | null
  usagePercent: number | null
}

export type DiskMetrics = {
  name: string
  mountPoint: string
  fileSystem: string | null
  totalBytes: number
  usedBytes: number
  availableBytes: number
  usagePercent: number
}

export type TemperatureMetrics = {
  celsius: number | null
  sensor: string | null
}

export type SystemMetricsSnapshot = {
  collectedAtUtc: string
  platform: string
  hostName: string | null
  cpu: CpuMetrics
  memory: MemoryMetrics
  disks: DiskMetrics[]
  temperature: TemperatureMetrics
  uptimeSeconds: number
}
