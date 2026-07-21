export type HistoryEventSeverity = 'success' | 'warning' | 'error' | 'info' | 'neutral'

export type HistoryEventSnapshot = {
  id: string
  occurredAtUtc: string
  category: 'device' | 'service' | string
  eventType: string
  severity: HistoryEventSeverity
  title: string
  detail: string
  sourceId: string
}

export type HistorySnapshot = {
  collectedAtUtc: string
  persistenceMode: 'memory' | 'postgresql' | 'database-connecting' | 'database-unavailable' | 'database-unconfigured'
  events: HistoryEventSnapshot[]
}
