export function formatBytes(bytes: number | null, decimals = 1): string {
  if (bytes === null || !Number.isFinite(bytes)) return 'N/D'

  const units = ['B', 'KB', 'MB', 'GB', 'TB', 'PB']
  const unitIndex = bytes <= 0 ? 0 : Math.min(Math.floor(Math.log(bytes) / Math.log(1024)), units.length - 1)
  const value = bytes / 1024 ** unitIndex
  return `${value.toLocaleString('pt-PT', { maximumFractionDigits: decimals })} ${units[unitIndex]}`
}

export function formatDuration(totalSeconds: number): string {
  const safeSeconds = Math.max(0, Math.floor(totalSeconds))
  const days = Math.floor(safeSeconds / 86_400)
  const hours = Math.floor((safeSeconds % 86_400) / 3_600)
  const minutes = Math.floor((safeSeconds % 3_600) / 60)

  if (days > 0) return `${days} dias, ${hours}h ${minutes}m`
  if (hours > 0) return `${hours}h ${minutes}m`
  return `${minutes} min`
}

export function formatMetric(value: number | null, suffix = ''): string {
  return value === null || !Number.isFinite(value)
    ? 'N/D'
    : `${value.toLocaleString('pt-PT', { maximumFractionDigits: 1 })}${suffix}`
}

export function buildSparklinePoints(values: Array<number | null | undefined>): string {
  const numericValues = values.filter((value): value is number => value !== null && value !== undefined && Number.isFinite(value))
  if (numericValues.length === 0) return '0,26 140,26'

  const samples = numericValues.length === 1 ? [numericValues[0], numericValues[0]] : numericValues
  const minimum = Math.min(...samples)
  const maximum = Math.max(...samples)
  const range = Math.max(maximum - minimum, 1)

  return samples.map((value, index) => {
    const x = index * (140 / (samples.length - 1))
    const y = 34 - ((value - minimum) / range) * 24
    return `${x.toFixed(1)},${y.toFixed(1)}`
  }).join(' ')
}
