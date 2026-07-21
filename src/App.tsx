import { useEffect, useMemo, useState, type FormEvent } from 'react'
import {
  Activity,
  Bell,
  Boxes,
  Check,
  ChevronRight,
  CircleHelp,
  Clock3,
  Container,
  Cpu,
  Database,
  HardDrive,
  History,
  House,
  Laptop,
  LayoutDashboard,
  MemoryStick,
  Menu,
  MonitorSmartphone,
  MoreHorizontal,
  Network,
  Pencil,
  Router,
  Search,
  Server,
  Settings,
  ShieldCheck,
  Smartphone,
  Thermometer,
  Tv,
  Wifi,
  WifiOff,
  X,
  type LucideIcon,
} from 'lucide-react'
import { renameMonitoredService, renameNetworkDevice } from './api/homeScopeApi'
import { appConfig } from './config'
import { useHistory } from './hooks/useHistory'
import { useNetworkDevices } from './hooks/useNetworkDevices'
import { useServiceMonitoring } from './hooks/useServiceMonitoring'
import { useSystemMetrics, type MetricsConnectionState } from './hooks/useSystemMetrics'
import type { NetworkDeviceSnapshot } from './types/networkDevices'
import type { HistoryEventSnapshot, HistorySnapshot } from './types/history'
import type { ServiceStatusSnapshot } from './types/serviceMonitoring'
import type { SystemMetricsSnapshot } from './types/systemMetrics'
import { buildSparklinePoints, formatBytes, formatDuration, formatMetric } from './utils/formatMetrics'

type View = 'overview' | 'devices' | 'services' | 'history'
type DeviceStatus = 'online' | 'idle' | 'offline'
type ServiceStatus = 'operational' | 'warning' | 'offline'

type Device = {
  id: string
  name: string
  description: string
  ip: string
  mac: string
  status: DeviceStatus
  lastSeen: string
  icon: LucideIcon
  isNew?: boolean
  isIdentified: boolean
}

type Service = {
  id?: string
  type: ServiceStatusSnapshot['type']
  name: string
  detail: string
  status: ServiceStatus
  latency: string
  uptime: string
  icon: LucideIcon
}

type HistoryEvent = {
  id: string
  title: string
  detail: string
  time: string
  tone: 'success' | 'warning' | 'error' | 'info' | 'neutral'
  eventType: string
}

const navigation: { id: View; label: string; icon: LucideIcon }[] = [
  { id: 'overview', label: 'Visão geral', icon: LayoutDashboard },
  { id: 'devices', label: 'Dispositivos', icon: MonitorSmartphone },
  { id: 'services', label: 'Serviços', icon: Boxes },
  { id: 'history', label: 'Histórico', icon: History },
]

const demoDevices: Device[] = [
  {
    id: 'demo-server',
    name: 'Servidor Ubuntu',
    description: 'Ethernet · Servidor principal',
    ip: '192.168.1.10',
    mac: 'A4:2B:8C:••:••:10',
    status: 'online',
    lastSeen: 'Agora',
    icon: Server,
    isIdentified: true,
  },
  {
    id: 'demo-pc',
    name: 'PC Luís',
    description: 'Ethernet · Windows 11',
    ip: '192.168.1.21',
    mac: '70:85:C2:••:••:21',
    status: 'online',
    lastSeen: 'Agora',
    icon: Laptop,
    isIdentified: true,
  },
  {
    id: 'demo-tv',
    name: 'TV da sala',
    description: 'Wi-Fi · Smart TV',
    ip: '192.168.1.34',
    mac: '38:18:4C:••:••:34',
    status: 'idle',
    lastSeen: 'Há 4 min',
    icon: Tv,
    isIdentified: true,
  },
  {
    id: 'demo-phone',
    name: 'Telemóvel',
    description: 'Wi-Fi · Android',
    ip: '192.168.1.42',
    mac: 'D8:9E:F3:••:••:42',
    status: 'online',
    lastSeen: 'Agora',
    icon: Smartphone,
    isIdentified: true,
  },
  {
    id: 'demo-unknown',
    name: 'Dispositivo desconhecido',
    description: 'Wi-Fi · Fabricante por identificar',
    ip: '192.168.1.67',
    mac: '5C:87:9C:••:••:67',
    status: 'online',
    lastSeen: 'Há 2 min',
    icon: CircleHelp,
    isNew: true,
    isIdentified: false,
  },
  {
    id: 'demo-tablet',
    name: 'Tablet',
    description: 'Wi-Fi · Android',
    ip: '192.168.1.58',
    mac: '18:26:49:••:••:58',
    status: 'offline',
    lastSeen: 'Ontem, 23:14',
    icon: MonitorSmartphone,
    isIdentified: true,
  },
]

const demoServices: Service[] = [
  {
    type: 'http',
    name: 'HomeScope API',
    detail: 'api.homescope.local',
    status: 'operational',
    latency: '18 ms',
    uptime: '99,99%',
    icon: Activity,
  },
  {
    type: 'systemd',
    name: 'OpenSSH Server',
    detail: 'systemd · active/running',
    status: 'operational',
    latency: '—',
    uptime: '99,99%',
    icon: Server,
  },
  {
    type: 'docker',
    name: 'PostgreSQL',
    detail: 'Container · porta 5432',
    status: 'operational',
    latency: '4 ms',
    uptime: '99,98%',
    icon: Database,
  },
  {
    type: 'docker',
    name: 'Plex Media',
    detail: 'Container · porta 32400',
    status: 'operational',
    latency: '31 ms',
    uptime: '99,72%',
    icon: Tv,
  },
  {
    type: 'tcp',
    name: 'Minecraft',
    detail: 'TCP · porta 25565',
    status: 'offline',
    latency: '—',
    uptime: 'Manual',
    icon: Container,
  },
]

const demoEvents: HistoryEvent[] = [
  {
    id: 'demo-device-joined',
    title: 'Dispositivo desconhecido detetado',
    detail: '192.168.1.67 entrou na rede',
    time: 'Há 2 min',
    tone: 'warning',
    eventType: 'device.joined',
  },
  {
    id: 'demo-service-recovered',
    title: 'Plex Media recuperou',
    detail: 'Indisponível durante 2 min e 14 s',
    time: 'Hoje, 18:42',
    tone: 'success',
    eventType: 'service.recovered',
  },
  {
    id: 'demo-disk-warning',
    title: 'Utilização de disco acima de 70%',
    detail: 'Volume /media está com 72% de utilização',
    time: 'Hoje, 15:10',
    tone: 'info',
    eventType: 'system.disk-warning',
  },
  {
    id: 'demo-device-left',
    title: 'Tablet saiu da rede',
    detail: 'Última atividade em 192.168.1.58',
    time: 'Ontem, 23:14',
    tone: 'neutral',
    eventType: 'device.left',
  },
]

const viewCopy: Record<View, { eyebrow: string; title: string; description: string }> = {
  overview: {
    eyebrow: 'Estado da casa',
    title: 'Tudo sob controlo.',
    description: 'O servidor e os serviços principais estão a funcionar normalmente.',
  },
  devices: {
    eyebrow: 'Rede local',
    title: 'Dispositivos',
    description: 'Equipamentos conhecidos e novas presenças detetadas na tua rede.',
  },
  services: {
    eyebrow: 'Infraestrutura',
    title: 'Serviços',
    description: 'Disponibilidade, latência e uptime dos serviços self-hosted.',
  },
  history: {
    eyebrow: 'Linha temporal',
    title: 'Histórico',
    description: 'Incidentes, recuperações e alterações importantes num único lugar.',
  },
}

const liveViewCopy: Record<View, { eyebrow: string; title: string; description: string }> = {
  overview: {
    eyebrow: 'Servidor real',
    title: 'Métricas do sistema',
    description: 'Métricas do sistema e serviços configurados recolhidos pela HomeScope API.',
  },
  devices: {
    eyebrow: 'Descoberta automática',
    title: 'Dispositivos',
    description: 'Equipamentos ativos detetados automaticamente na rede local, com IP, MAC e última deteção.',
  },
  services: {
    eyebrow: 'Monitorização real',
    title: 'Serviços',
    description: 'Serviços do servidor e de outros equipamentos da rede local detetados automaticamente.',
  },
  history: {
    eyebrow: 'Eventos reais',
    title: 'Histórico',
    description: 'Entradas e saídas de dispositivos, falhas e recuperações registadas pela HomeScope API.',
  },
}

function StatusDot({ status }: { status: DeviceStatus | ServiceStatus }) {
  return <span className={`status-dot status-dot--${status}`} aria-hidden="true" />
}

function Sparkline({ points, color = 'var(--mint)' }: { points: string; color?: string }) {
  return (
    <svg className="sparkline" viewBox="0 0 140 42" role="img" aria-label="Tendência recente">
      <defs>
        <linearGradient id={`area-${color.replace(/\W/g, '')}`} x1="0" y1="0" x2="0" y2="1">
          <stop offset="0%" stopColor={color} stopOpacity="0.28" />
          <stop offset="100%" stopColor={color} stopOpacity="0" />
        </linearGradient>
      </defs>
      <polyline className="sparkline__grid" points="0,34 140,34" />
      <polygon points={`0,42 ${points} 140,42`} fill={`url(#area-${color.replace(/\W/g, '')})`} />
      <polyline points={points} fill="none" stroke={color} strokeWidth="2.5" strokeLinecap="round" strokeLinejoin="round" />
    </svg>
  )
}

function MetricCard({
  label,
  value,
  unit,
  note,
  icon: Icon,
  points,
  tone = 'mint',
}: {
  label: string
  value: string
  unit: string
  note: string
  icon: LucideIcon
  points: string
  tone?: 'mint' | 'blue' | 'amber' | 'purple'
}) {
  return (
    <article className={`metric-card metric-card--${tone}`}>
      <div className="metric-card__top">
        <span className="icon-box"><Icon size={18} /></span>
        <span className="metric-card__note">{note}</span>
      </div>
      <div className="metric-card__content">
        <div>
          <span className="metric-card__label">{label}</span>
          <strong>{value}<small>{unit}</small></strong>
        </div>
        <Sparkline points={points} color={`var(--${tone})`} />
      </div>
    </article>
  )
}

function SectionHeading({ title, action }: { title: string; action?: string }) {
  return (
    <div className="section-heading">
      <h2>{title}</h2>
      {action && (
        <button className="text-button" type="button">
          {action}<ChevronRight size={15} />
        </button>
      )}
    </div>
  )
}

function ServerHealth({
  metrics,
  connection,
}: {
  metrics: SystemMetricsSnapshot | null
  connection: MetricsConnectionState
}) {
  const isLive = appConfig.mode === 'live'
  const healthStatus: DeviceStatus | ServiceStatus = connection === 'online' ? 'online' : connection === 'offline' ? 'offline' : 'warning'
  const healthLabel = connection === 'online' ? 'Ligado' : connection === 'offline' ? 'Indisponível' : 'A ligar'
  const uptime = isLive ? (metrics ? formatDuration(metrics.uptimeSeconds) : 'A recolher…') : '18 dias, 7h 24m'
  const uptimeDays = isLive && metrics ? Math.floor(metrics.uptimeSeconds / 86_400) : 18
  const lastBoot = isLive && metrics
    ? new Date(new Date(metrics.collectedAtUtc).getTime() - metrics.uptimeSeconds * 1000).toLocaleString('pt-PT', { dateStyle: 'medium', timeStyle: 'short' })
    : '30 de junho, às 11:42'
  const temperature = isLive
    ? formatMetric(metrics?.temperature.celsius ?? null, '°C')
    : '52°C'
  const serverName = isLive ? (metrics?.hostName || 'Servidor monitorizado') : 'ubuntu-home-01'
  const platform = isLive ? (metrics?.platform || 'Sistema') : 'Servidor principal'

  return (
    <article className="panel server-health">
      <div className="server-health__title">
        <span className="icon-box icon-box--large"><Server size={21} /></span>
        <div>
          <span className="panel-kicker">{platform}</span>
          <h3>{serverName}</h3>
        </div>
        <span className="health-badge"><StatusDot status={isLive ? healthStatus : 'online'} /> {isLive ? healthLabel : 'Saudável'}</span>
      </div>

      <div className="server-health__hero">
        <div className="uptime-ring">
          <div>
            <strong>{uptimeDays}</strong>
            <span>dias</span>
          </div>
        </div>
        <div>
          <span className="panel-kicker">Uptime atual</span>
          <h3>{uptime}</h3>
          <p>{metrics || !isLive ? `Último arranque em ${lastBoot}` : 'A aguardar a primeira amostra da API.'}</p>
        </div>
      </div>

      <div className="server-health__stats">
        <div><Thermometer size={16} /><span>Temperatura</span><strong>{temperature}</strong></div>
        <div><Cpu size={16} /><span>CPU lógicas</span><strong>{isLive ? (metrics?.cpu.logicalProcessorCount ?? 'N/D') : 8}</strong></div>
        <div><Network size={16} /><span>Plataforma</span><strong>{isLive ? (metrics?.platform ?? 'N/D') : 'Linux'}</strong></div>
      </div>
    </article>
  )
}

function buildNetworkChartPoints(values: number[], maximum: number): string {
  const samples = values.length === 1 ? [values[0], values[0]] : values
  return samples.map((value, index) => {
    const x = index * (600 / Math.max(samples.length - 1, 1))
    const y = 200 - (value / maximum) * 180
    return `${x.toFixed(1)},${y.toFixed(1)}`
  }).join(' ')
}

function NetworkChart({ isLive, history }: { isLive: boolean; history: SystemMetricsSnapshot[] }) {
  if (isLive) {
    const samples = history.filter(sample => sample.network?.downloadBytesPerSecond !== null
      && sample.network?.downloadBytesPerSecond !== undefined
      && sample.network?.uploadBytesPerSecond !== null
      && sample.network?.uploadBytesPerSecond !== undefined)
    const downloadValues = samples.map(sample => sample.network.downloadBytesPerSecond ?? 0)
    const uploadValues = samples.map(sample => sample.network.uploadBytesPerSecond ?? 0)
    const maximum = Math.max(1, ...downloadValues, ...uploadValues)
    const downloadPoints = buildNetworkChartPoints(downloadValues, maximum)
    const uploadPoints = buildNetworkChartPoints(uploadValues, maximum)
    const latest = samples[samples.length - 1]

    if (!latest) {
      return (
        <article className="panel network-chart network-chart--pending">
          <span className="icon-box icon-box--large"><Network size={21} /></span>
          <span className="panel-kicker">A recolher</span>
          <h3>Tráfego do servidor</h3>
          <p>A velocidade aparece depois da segunda amostra dos contadores da interface ativa.</p>
        </article>
      )
    }

    return (
      <article className="panel network-chart">
        <div className="network-chart__head">
          <div><span className="panel-kicker">Amostras recentes</span><h3>Tráfego do servidor</h3></div>
          <div className="chart-legend">
            <span><i className="legend-dot legend-dot--download" /> {formatBytes(latest.network.downloadBytesPerSecond)}/s</span>
            <span><i className="legend-dot legend-dot--upload" /> {formatBytes(latest.network.uploadBytesPerSecond)}/s</span>
          </div>
        </div>
        <div className="chart-wrap">
          <div className="chart-axis"><span>{formatBytes(maximum)}/s</span><span>{formatBytes(maximum * 0.75)}/s</span><span>{formatBytes(maximum * 0.5)}/s</span><span>{formatBytes(maximum * 0.25)}/s</span><span>0</span></div>
          <svg className="main-chart" viewBox="0 0 600 210" preserveAspectRatio="none" role="img" aria-label="Gráfico da atividade real da rede">
            <defs><linearGradient id="live-download-area" x1="0" y1="0" x2="0" y2="1"><stop offset="0%" stopColor="#6ee7b7" stopOpacity="0.32" /><stop offset="100%" stopColor="#6ee7b7" stopOpacity="0" /></linearGradient></defs>
            {[20, 65, 110, 155, 200].map((y) => <line key={y} x1="0" y1={y} x2="600" y2={y} className="chart-grid" />)}
            <path d={`M ${downloadPoints.split(' ').join(' L ')} L 600,210 L 0,210 Z`} fill="url(#live-download-area)" />
            <polyline points={downloadPoints} className="chart-line chart-line--download" fill="none" />
            <polyline points={uploadPoints} className="chart-line chart-line--upload" fill="none" />
          </svg>
        </div>
        <div className="chart-labels"><span>{new Date(samples[0].collectedAtUtc).toLocaleTimeString('pt-PT', { hour: '2-digit', minute: '2-digit' })}</span><span>{samples.length} amostras</span><span>Agora</span></div>
      </article>
    )
  }

  return (
    <article className="panel network-chart">
      <div className="network-chart__head">
        <div>
          <span className="panel-kicker">Últimas 24 horas</span>
          <h3>Atividade da rede</h3>
        </div>
        <div className="chart-legend">
          <span><i className="legend-dot legend-dot--download" /> Download</span>
          <span><i className="legend-dot legend-dot--upload" /> Upload</span>
        </div>
      </div>
      <div className="chart-wrap">
        <div className="chart-axis"><span>100</span><span>75</span><span>50</span><span>25</span><span>0</span></div>
        <svg className="main-chart" viewBox="0 0 600 210" preserveAspectRatio="none" role="img" aria-label="Gráfico da atividade de rede nas últimas 24 horas">
          <defs>
            <linearGradient id="download-area" x1="0" y1="0" x2="0" y2="1">
              <stop offset="0%" stopColor="#6ee7b7" stopOpacity="0.32" />
              <stop offset="100%" stopColor="#6ee7b7" stopOpacity="0" />
            </linearGradient>
          </defs>
          {[20, 65, 110, 155, 200].map((y) => <line key={y} x1="0" y1={y} x2="600" y2={y} className="chart-grid" />)}
          <path d="M0 175 C45 165 62 140 105 151 S178 115 221 126 S289 56 332 88 S401 105 445 66 S518 73 600 38 L600 210 L0 210 Z" fill="url(#download-area)" />
          <path d="M0 175 C45 165 62 140 105 151 S178 115 221 126 S289 56 332 88 S401 105 445 66 S518 73 600 38" className="chart-line chart-line--download" />
          <path d="M0 190 C61 184 89 171 135 177 S201 156 249 168 S322 133 370 149 S443 125 489 140 S545 119 600 128" className="chart-line chart-line--upload" />
        </svg>
      </div>
      <div className="chart-labels"><span>00:00</span><span>06:00</span><span>12:00</span><span>18:00</span><span>Agora</span></div>
    </article>
  )
}

function formatLastSeen(value: string, now: Date): string {
  const detectedAt = new Date(value)
  const seconds = Math.max(0, Math.floor((now.getTime() - detectedAt.getTime()) / 1000))
  if (seconds < 90) return 'Agora'
  if (seconds < 3_600) return `Há ${Math.floor(seconds / 60)} min`
  if (seconds < 86_400) return `Há ${Math.floor(seconds / 3_600)} h`
  return detectedAt.toLocaleString('pt-PT', { dateStyle: 'short', timeStyle: 'short' })
}

function toDeviceViewModel(device: NetworkDeviceSnapshot, now: Date): Device {
  const searchableName = `${device.name} ${device.description}`.toLowerCase()
  const icon = device.isLocalHost
    ? Server
    : searchableName.includes('tv') || searchableName.includes('jellyfin')
      ? Tv
      : searchableName.includes('phone') || searchableName.includes('android') || searchableName.includes('iphone')
        ? Smartphone
        : searchableName.includes('laptop') || searchableName.includes('desktop') || searchableName.includes('pc')
          ? Laptop
          : device.isIdentified
            ? MonitorSmartphone
            : CircleHelp

  return {
    id: device.id,
    name: device.name,
    description: device.description,
    ip: device.ipAddress,
    mac: device.macAddress ?? 'MAC indisponível',
    status: device.status,
    lastSeen: formatLastSeen(device.lastSeenAtUtc, now),
    icon,
    isNew: device.isNew,
    isIdentified: device.isIdentified,
  }
}

function DeviceRows({ items, limit }: { items: Device[]; limit?: number }) {
  const visibleDevices = limit ? items.slice(0, limit) : items

  if (visibleDevices.length === 0) {
    return <div className="empty-state"><Wifi size={24} /><strong>A pesquisar a rede</strong><span>Os equipamentos aparecem depois da primeira pesquisa.</span></div>
  }

  return (
    <div className="device-list">
      {visibleDevices.map((device) => {
        const Icon = device.icon
        return (
          <div className="device-row" key={device.id}>
            <span className="device-icon"><Icon size={19} /></span>
            <div className="device-main">
              <div><strong>{device.name}</strong>{device.isNew && <span className="new-badge">Novo</span>}</div>
              <span>{device.description}</span>
            </div>
            <div className="device-address"><strong>{device.ip}</strong><span>{device.mac}</span></div>
            <div className="device-seen"><span className={`status-label status-label--${device.status}`}><StatusDot status={device.status} />{device.status === 'online' ? 'Online' : device.status === 'idle' ? 'Inativo' : 'Offline'}</span><small>{device.lastSeen}</small></div>
            <button className="icon-button icon-button--quiet" type="button" aria-label={`Mais opções para ${device.name}`}><MoreHorizontal size={18} /></button>
          </div>
        )
      })}
    </div>
  )
}

function toServiceViewModel(service: ServiceStatusSnapshot, now: Date): Service {
  const availableSince = service.availableSinceUtc ? new Date(service.availableSinceUtc) : null
  const availableSeconds = availableSince
    ? Math.max(0, Math.floor((now.getTime() - availableSince.getTime()) / 1000))
    : null
  const iconByType: Record<ServiceStatusSnapshot['type'], LucideIcon> = {
    http: Activity,
    tcp: Network,
    systemd: Server,
    docker: Container,
  }

  return {
    id: service.id,
    type: service.type,
    name: service.name,
    detail: service.detail,
    status: service.status,
    latency: service.latencyMs === null ? '—' : `${service.latencyMs.toLocaleString('pt-PT', { maximumFractionDigits: 1 })} ms`,
    uptime: availableSeconds === null ? '—' : formatDuration(availableSeconds),
    icon: iconByType[service.type] ?? Boxes,
  }
}

function ServiceCards({
  compact = false,
  items = demoServices,
  emptyMessage = 'Não existem serviços configurados.',
  onRename,
}: {
  compact?: boolean
  items?: Service[]
  emptyMessage?: string
  onRename?: (service: Service) => void
}) {
  const visibleServices = compact ? items.slice(0, 3) : items

  if (visibleServices.length === 0) {
    return <div className={`service-empty ${compact ? 'service-empty--compact' : ''}`}><Boxes size={24} /><strong>Sem serviços</strong><span>{emptyMessage}</span></div>
  }

  return (
    <div className={compact ? 'service-list' : 'service-grid'}>
      {visibleServices.map((service) => {
        const Icon = service.icon
        return (
          <article className={`service-card ${compact ? 'service-card--compact' : ''}`} key={service.id || service.name}>
            <div className="service-card__icon"><Icon size={19} /></div>
            <div className="service-card__main">
              <div className="service-card__title"><strong>{service.name}</strong>{!compact && service.id && onRename && <button className="service-rename" type="button" onClick={() => onRename(service)} aria-label={`Renomear ${service.name}`}><Pencil size={13} /></button>}</div>
              <span>{service.detail}</span>
            </div>
            {!compact && <div className="service-card__metric"><span>Latência</span><strong>{service.latency}</strong></div>}
            {!compact && <div className="service-card__metric"><span>Uptime</span><strong>{service.uptime}</strong></div>}
            <span className={`service-state service-state--${service.status}`}><StatusDot status={service.status} />{service.status === 'operational' ? 'Operacional' : service.status === 'warning' ? 'Atenção' : 'Parado'}</span>
          </article>
        )
      })}
    </div>
  )
}

function toHistoryEventViewModel(historyEvent: HistoryEventSnapshot, now: Date): HistoryEvent {
  return {
    id: historyEvent.id,
    title: historyEvent.title,
    detail: historyEvent.detail,
    time: formatLastSeen(historyEvent.occurredAtUtc, now),
    tone: historyEvent.severity,
    eventType: historyEvent.eventType,
  }
}

function EventList({ items, expanded = false }: { items: HistoryEvent[]; expanded?: boolean }) {
  const visibleEvents = expanded ? items : items.slice(0, 4)
  if (visibleEvents.length === 0) {
    return <div className="empty-state"><History size={24} /><strong>Ainda sem eventos</strong><span>As próximas entradas, saídas, falhas e recuperações aparecem aqui.</span></div>
  }

  return (
    <div className="event-list">
      {visibleEvents.map((event) => (
        <div className="event-row" key={event.id}>
          <span className={`event-marker event-marker--${event.tone}`}>{event.tone === 'success' ? <Check size={14} /> : event.tone === 'warning' || event.tone === 'error' ? <WifiOff size={14} /> : <Activity size={14} />}</span>
          <div><strong>{event.title}</strong><span>{event.detail}</span></div>
          <time>{event.time}</time>
        </div>
      ))}
    </div>
  )
}

function Overview({
  navigate,
  metrics,
  history,
  connection,
  serviceItems,
  serviceConnection,
  deviceItems,
  activityEvents,
}: {
  navigate: (view: View) => void
  metrics: SystemMetricsSnapshot | null
  history: SystemMetricsSnapshot[]
  connection: MetricsConnectionState
  serviceItems: Service[]
  serviceConnection: MetricsConnectionState
  deviceItems: Device[]
  activityEvents: HistoryEvent[]
}) {
  const isLive = appConfig.mode === 'live'
  const primaryDisk = metrics?.disks[0]
  const cpuPoints = isLive ? buildSparklinePoints(history.map(item => item.cpu.usagePercent)) : '0,31 18,28 36,32 54,22 72,25 90,17 108,22 126,13 140,16'
  const memoryPoints = isLive ? buildSparklinePoints(history.map(item => item.memory.usagePercent)) : '0,29 18,28 36,24 54,25 72,20 90,22 108,19 126,18 140,17'
  const diskPoints = isLive ? buildSparklinePoints(history.map(item => item.disks[0]?.usagePercent)) : '0,29 18,28 36,27 54,25 72,23 90,21 108,20 126,17 140,16'
  const temperaturePoints = isLive ? buildSparklinePoints(history.map(item => item.temperature.celsius)) : '0,25 18,23 36,26 54,19 72,21 90,17 108,20 126,16 140,18'

  return (
    <>
      <section className="metrics-grid" aria-label="Métricas do servidor">
        <MetricCard label="CPU" value={isLive ? formatMetric(metrics?.cpu.usagePercent ?? null) : '24'} unit={metrics?.cpu.usagePercent == null && isLive ? '' : '%'} note={isLive ? (connection === 'online' ? 'Tempo real' : 'A ligar') : 'Normal'} icon={Cpu} points={cpuPoints} />
        <MetricCard label="Memória" value={isLive ? formatBytes(metrics?.memory.usedBytes ?? null) : '5,8'} unit={isLive ? (metrics?.memory.totalBytes ? ` / ${formatBytes(metrics.memory.totalBytes)}` : '') : ' / 16 GB'} note={isLive ? formatMetric(metrics?.memory.usagePercent ?? null, '% usada') : '36% usada'} icon={MemoryStick} points={memoryPoints} tone="blue" />
        <MetricCard label="Armazenamento" value={isLive ? formatBytes(primaryDisk?.usedBytes ?? null) : '712'} unit={isLive ? (primaryDisk ? ` / ${formatBytes(primaryDisk.totalBytes)}` : '') : ' / 1 TB'} note={isLive ? formatMetric(primaryDisk?.usagePercent ?? null, '% usado') : '72% usado'} icon={HardDrive} points={diskPoints} tone="amber" />
        <MetricCard label="Temperatura" value={isLive ? formatMetric(metrics?.temperature.celsius ?? null) : '52'} unit={metrics?.temperature.celsius == null && isLive ? '' : '°C'} note={isLive ? (metrics?.temperature.sensor || (metrics?.platform === 'Windows' ? 'Pode exigir administrador' : 'Sensor indisponível')) : 'Normal'} icon={Thermometer} points={temperaturePoints} tone="purple" />
      </section>

      <section className="overview-grid">
        <ServerHealth metrics={metrics} connection={connection} />
        <NetworkChart isLive={isLive} history={history} />
      </section>

      <section className="content-grid">
        <article className="panel devices-panel">
          <SectionHeading title="Dispositivos recentes" action="Ver todos" />
          <DeviceRows items={deviceItems} limit={4} />
          <button className="panel-link" type="button" onClick={() => navigate('devices')}>Ver os {deviceItems.length} dispositivos <ChevronRight size={16} /></button>
        </article>
        <div className="side-stack">
          <article className="panel">
            <SectionHeading title="Serviços" />
            <ServiceCards compact items={serviceItems} emptyMessage={serviceConnection === 'connecting' ? 'A verificar serviços…' : serviceConnection === 'offline' ? 'Reinicia a HomeScope API para carregar este módulo.' : 'Configura um alvo na API.'} />
            <button className="panel-link" type="button" onClick={() => navigate('services')}>Gerir serviços <ChevronRight size={16} /></button>
          </article>
          <article className="panel incident-preview">
            <SectionHeading title="Atividade recente" />
            <EventList items={activityEvents} />
            <button className="panel-link" type="button" onClick={() => navigate('history')}>Abrir histórico <ChevronRight size={16} /></button>
          </article>
        </div>
      </section>
    </>
  )
}

function DevicesView({
  items,
  connection,
  onRefresh,
}: {
  items: Device[]
  connection: MetricsConnectionState
  onRefresh: () => void
}) {
  const [query, setQuery] = useState('')
  const [editing, setEditing] = useState<Device | null>(null)
  const [aliasName, setAliasName] = useState('')
  const [renameError, setRenameError] = useState<string | null>(null)
  const [saving, setSaving] = useState(false)
  const filtered = useMemo(() => items.filter((device) => `${device.name} ${device.ip} ${device.mac} ${device.description}`.toLowerCase().includes(query.toLowerCase())), [items, query])
  const onlineCount = items.filter(device => device.status === 'online').length
  const offlineCount = items.filter(device => device.status === 'offline').length
  const unidentifiedCount = items.filter(device => !device.isIdentified).length

  const startRename = (device: Device) => {
    setEditing(device)
    setAliasName(device.name)
    setRenameError(null)
  }

  const submitRename = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault()
    if (!editing || !aliasName.trim()) return

    setSaving(true)
    setRenameError(null)
    try {
      await renameNetworkDevice(editing.id, aliasName.trim())
      setEditing(null)
      onRefresh()
    } catch (error) {
      setRenameError(error instanceof Error ? error.message : 'Não foi possível renomear o dispositivo.')
    } finally {
      setSaving(false)
    }
  }

  return (
    <section className="page-section">
      <div className="summary-strip">
        <div><Wifi size={19} /><span><strong>{onlineCount}</strong> online</span></div>
        <div><WifiOff size={19} /><span><strong>{offlineCount}</strong> offline</span></div>
        <div className="summary-strip__warning"><ShieldCheck size={19} /><span><strong>{unidentifiedCount}</strong> por identificar</span></div>
      </div>
      <article className="panel table-panel">
        <div className="table-toolbar">
          <SectionHeading title="Todos os dispositivos" />
          <label className="search-field"><Search size={17} /><span className="sr-only">Pesquisar dispositivos</span><input value={query} onChange={(event) => setQuery(event.target.value)} placeholder="Pesquisar nome ou IP…" /></label>
        </div>
        {filtered.length ? <div className="device-list">{filtered.map((device) => {
          const Icon = device.icon
          return <div className="device-row" key={device.id}><span className="device-icon"><Icon size={19} /></span><div className="device-main"><div><strong>{device.name}</strong>{device.isNew && <span className="new-badge">Novo</span>}</div><span>{device.description}</span></div><div className="device-address"><strong>{device.ip}</strong><span>{device.mac}</span></div><div className="device-seen"><span className={`status-label status-label--${device.status}`}><StatusDot status={device.status} />{device.status === 'online' ? 'Online' : device.status === 'idle' ? 'Inativo' : 'Offline'}</span><small>{device.lastSeen}</small></div><button className="icon-button icon-button--quiet" type="button" disabled={connection === 'demo'} onClick={() => startRename(device)} aria-label={`Renomear ${device.name}`} title={connection === 'demo' ? 'Disponível no modo real' : 'Renomear dispositivo'}><Pencil size={16} /></button></div>
        })}</div> : <div className="empty-state"><Search size={24} /><strong>{connection === 'connecting' ? 'A pesquisar a rede…' : 'Nenhum dispositivo encontrado'}</strong><span>{connection === 'offline' ? 'Reinicia a HomeScope API para carregar este módulo.' : 'Experimenta pesquisar outro nome, IP ou MAC.'}</span></div>}
      </article>
      {editing && (
        <div className="dialog-backdrop" role="presentation" onMouseDown={(event) => event.target === event.currentTarget && setEditing(null)}>
          <form className="rename-dialog" role="dialog" aria-modal="true" aria-labelledby="rename-device-title" onSubmit={submitRename}>
            <span className="icon-box"><Pencil size={17} /></span>
            <h2 id="rename-device-title">Renomear dispositivo</h2>
            <p>O novo nome fica associado a este equipamento e guardado apenas nesta instalação do HomeScope.</p>
            <label><span>Nome apresentado</span><input autoFocus maxLength={80} value={aliasName} onChange={(event) => setAliasName(event.target.value)} /></label>
            {renameError && <div className="rename-dialog__error">{renameError}</div>}
            <div className="rename-dialog__actions">
              <button type="button" onClick={() => setEditing(null)} disabled={saving}>Cancelar</button>
              <button type="submit" disabled={saving || !aliasName.trim()}>{saving ? 'A guardar…' : 'Guardar nome'}</button>
            </div>
          </form>
        </div>
      )}
    </section>
  )
}

function ServicesView({
  items,
  connection,
  onRefresh,
}: {
  items: Service[]
  connection: MetricsConnectionState
  onRefresh: () => void
}) {
  const [query, setQuery] = useState('')
  const [editing, setEditing] = useState<Service | null>(null)
  const [aliasName, setAliasName] = useState('')
  const [renameError, setRenameError] = useState<string | null>(null)
  const [saving, setSaving] = useState(false)
  const operational = items.filter(service => service.status === 'operational').length
  const warnings = items.filter(service => service.status === 'warning').length
  const offline = items.filter(service => service.status === 'offline').length
  const filteredItems = useMemo(() => items.filter(service =>
    `${service.name} ${service.detail} ${service.status}`.toLowerCase().includes(query.toLowerCase())), [items, query])
  const groupedItems = useMemo(() => [
    {
      id: 'system',
      title: 'Serviços do sistema',
      description: 'Unidades e processos essenciais do servidor',
      icon: Server,
      items: filteredItems.filter(service => service.type === 'systemd'),
    },
    {
      id: 'applications',
      title: 'Aplicações e containers',
      description: 'Aplicações web, APIs e workloads Docker',
      icon: Boxes,
      items: filteredItems.filter(service => service.type === 'http' || service.type === 'docker'),
    },
    {
      id: 'other',
      title: 'Outros serviços',
      description: 'Portas TCP e serviços sem uma categoria específica',
      icon: Network,
      items: filteredItems.filter(service => service.type === 'tcp'),
    },
  ].filter(group => group.items.length > 0), [filteredItems])

  const startRename = (service: Service) => {
    setEditing(service)
    setAliasName(service.name)
    setRenameError(null)
  }

  const submitRename = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault()
    if (!editing?.id || !aliasName.trim()) return

    setSaving(true)
    setRenameError(null)
    try {
      await renameMonitoredService(editing.id, aliasName.trim())
      setEditing(null)
      onRefresh()
    } catch (error) {
      setRenameError(error instanceof Error ? error.message : 'Não foi possível renomear o serviço.')
    } finally {
      setSaving(false)
    }
  }

  return (
    <section className="page-section">
      <div className="summary-strip">
        <div><Check size={19} /><span><strong>{operational}</strong> operacionais</span></div>
        <div className={warnings > 0 ? 'summary-strip__warning' : ''}><Clock3 size={19} /><span><strong>{warnings}</strong> em atenção</span></div>
        <div><WifiOff size={19} /><span><strong>{offline}</strong> offline</span></div>
      </div>
      <div className="service-toolbar">
        <span>{items.length} serviços detetados</span>
        <label className="search-field"><Search size={17} /><span className="sr-only">Pesquisar serviços</span><input value={query} onChange={(event) => setQuery(event.target.value)} placeholder="Pesquisar serviço…" /></label>
      </div>
      {groupedItems.length > 0 ? (
        <div className="service-groups">
          {groupedItems.map((group) => {
            const GroupIcon = group.icon
            return (
              <section className="service-group" key={group.id} aria-labelledby={`service-group-${group.id}`}>
                <header className="service-group__header">
                  <span className="service-group__icon"><GroupIcon size={17} /></span>
                  <div><h2 id={`service-group-${group.id}`}>{group.title}</h2><p>{group.description}</p></div>
                  <strong>{group.items.length}</strong>
                </header>
                <ServiceCards items={group.items} onRename={startRename} />
              </section>
            )
          })}
        </div>
      ) : (
        <ServiceCards items={[]} emptyMessage={connection === 'connecting' ? 'A API está a fazer a primeira verificação.' : connection === 'offline' ? 'Não foi possível obter os serviços. Reinicia a HomeScope API.' : query ? 'Nenhum serviço corresponde à pesquisa.' : 'Ainda não foi encontrado nenhum serviço observável.'} />
      )}
      {editing && (
        <div className="dialog-backdrop" role="presentation" onMouseDown={(event) => event.target === event.currentTarget && setEditing(null)}>
          <form className="rename-dialog" role="dialog" aria-modal="true" aria-labelledby="rename-service-title" onSubmit={submitRename}>
            <span className="icon-box"><Pencil size={17} /></span>
            <h2 id="rename-service-title">Renomear serviço</h2>
            <p>O novo nome fica guardado apenas nesta instalação do HomeScope.</p>
            <label><span>Nome apresentado</span><input autoFocus maxLength={80} value={aliasName} onChange={(event) => setAliasName(event.target.value)} /></label>
            {renameError && <div className="rename-dialog__error">{renameError}</div>}
            <div className="rename-dialog__actions">
              <button type="button" onClick={() => setEditing(null)} disabled={saving}>Cancelar</button>
              <button type="submit" disabled={saving || !aliasName.trim()}>{saving ? 'A guardar…' : 'Guardar nome'}</button>
            </div>
          </form>
        </div>
      )}
    </section>
  )
}

function persistenceLabel(mode: HistorySnapshot['persistenceMode'] | undefined): string {
  return mode === 'postgresql'
    ? 'PostgreSQL ativo'
    : mode === 'database-unavailable'
      ? 'PostgreSQL indisponível · memória ativa'
      : mode === 'database-connecting'
        ? 'A ligar ao PostgreSQL'
        : mode === 'database-unconfigured'
          ? 'PostgreSQL por configurar'
          : 'Memória desta execução'
}

function HistoryView({ items, snapshot, connection }: { items: HistoryEvent[]; snapshot: HistorySnapshot | null; connection: MetricsConnectionState }) {
  const failureCount = items.filter(event => event.eventType === 'service.offline' || event.eventType === 'service.warning').length
  const recoveryCount = items.filter(event => event.eventType === 'service.recovered').length
  return (
    <section className="page-section history-layout">
      <article className="panel history-panel">
        <div className="history-date"><span>Atividade recente</span><i /></div>
        <EventList items={items} expanded />
      </article>
      <aside className="panel history-summary">
        <span className="panel-kicker">Estado do registo</span>
        <h3>Resumo de incidentes</h3>
        <div className="history-summary__metric"><span>Eventos carregados</span><strong>{items.length}</strong></div>
        <div className="history-summary__metric"><span>Falhas e avisos</span><strong>{failureCount}</strong></div>
        <div className="history-summary__metric"><span>Recuperações</span><strong>{recoveryCount}</strong></div>
        <div className={`history-persistence history-persistence--${connection}`}><Database size={16} /><span>{connection === 'offline' ? 'API indisponível' : persistenceLabel(snapshot?.persistenceMode)}</span></div>
      </aside>
    </section>
  )
}

export default function App() {
  const [activeView, setActiveView] = useState<View>('overview')
  const [now, setNow] = useState(new Date())
  const [mobileOpen, setMobileOpen] = useState(false)
  const metricsState = useSystemMetrics()
  const serviceState = useServiceMonitoring()
  const deviceState = useNetworkDevices()
  const historyState = useHistory()

  useEffect(() => {
    const timer = window.setInterval(() => setNow(new Date()), 30_000)
    return () => window.clearInterval(timer)
  }, [])

  const isLive = appConfig.mode === 'live'
  const serviceItems = useMemo(
    () => isLive
      ? (serviceState.current?.services.map(service => toServiceViewModel(service, now)) ?? [])
      : demoServices,
    [isLive, now, serviceState.current],
  )
  const deviceItems = useMemo(
    () => isLive
      ? (deviceState.current?.devices.map(device => toDeviceViewModel(device, now)) ?? [])
      : demoDevices,
    [deviceState.current, isLive, now],
  )
  const historyItems = useMemo(
    () => isLive
      ? (historyState.current?.events.map(event => toHistoryEventViewModel(event, now)) ?? [])
      : demoEvents,
    [historyState.current, isLive, now],
  )
  const currentCopy = isLive ? liveViewCopy[activeView] : viewCopy[activeView]
  const connectionStatus: DeviceStatus | ServiceStatus = metricsState.connection === 'online'
    ? 'online'
    : metricsState.connection === 'offline'
      ? 'offline'
      : 'warning'
  const connectionLabel = metricsState.connection === 'online'
    ? 'API ligada'
    : metricsState.connection === 'offline'
      ? 'API indisponível'
      : metricsState.connection === 'connecting'
        ? 'A ligar à API'
        : 'Modo demonstração'
  const displayedTime = isLive && metricsState.current
    ? new Date(metricsState.current.collectedAtUtc)
    : now
  const navigate = (view: View) => {
    setActiveView(view)
    setMobileOpen(false)
    window.scrollTo({ top: 0, behavior: 'smooth' })
  }

  return (
    <div className="app-shell">
      <aside className={`sidebar ${mobileOpen ? 'sidebar--open' : ''}`}>
        <div className="brand">
          <span className="brand__mark"><House size={20} /></span>
          <span><strong>HomeScope</strong><small>control center</small></span>
        </div>
        <button className="mobile-close" type="button" onClick={() => setMobileOpen(false)} aria-label="Fechar menu"><X size={20} /></button>

        <nav className="main-nav" aria-label="Navegação principal">
          <span className="nav-label">Dashboard</span>
          {navigation.map((item) => {
            const Icon = item.icon
            return <button className={activeView === item.id ? 'nav-item nav-item--active' : 'nav-item'} key={item.id} type="button" onClick={() => navigate(item.id)}><Icon size={19} /><span>{item.label}</span>{item.id === 'devices' && <b>{deviceItems.length}</b>}</button>
          })}
        </nav>

        <div className="sidebar-bottom">
          <div className="demo-card">
            <span><ShieldCheck size={18} /></span>
            <div><strong>{isLive ? 'Modo real' : 'Modo demo'}</strong><small>{isLive ? 'Métricas, rede, serviços e histórico' : 'Dados fictícios ativos'}</small></div>
          </div>
          <button className="nav-item" type="button"><Settings size={19} /><span>Definições</span></button>
          <div className="profile-card">
            <span className="avatar">LJ</span>
            <div><strong>Luís Jesus</strong><small>Administrador</small></div>
            <MoreHorizontal size={18} />
          </div>
        </div>
      </aside>

      {mobileOpen && <button className="sidebar-backdrop" type="button" onClick={() => setMobileOpen(false)} aria-label="Fechar menu" />}

      <main className="main-content">
        <header className="topbar">
          <button className="mobile-menu" type="button" onClick={() => setMobileOpen(true)} aria-label="Abrir menu"><Menu size={21} /></button>
          <div className="connection-pill" title={metricsState.error || undefined}><StatusDot status={connectionStatus} /><span>{connectionLabel}</span></div>
          <div className="topbar__actions">
            <span className="last-update">{isLive ? 'Amostra' : 'Hora local'}: {displayedTime.toLocaleTimeString('pt-PT', { hour: '2-digit', minute: '2-digit' })}</span>
            <button className="icon-button" type="button" aria-label="Notificações"><Bell size={18} /><i /></button>
          </div>
        </header>

        <div className="page-content">
          <header className="page-header">
            <div>
              <span className="eyebrow">{currentCopy.eyebrow}</span>
              <h1>{currentCopy.title}</h1>
              <p>{currentCopy.description}</p>
            </div>
            <div className="quick-status"><Router size={20} /><div><span>{isLive ? 'Recolha' : 'Internet'}</span><strong>{isLive ? `A cada ${Math.round(appConfig.metricsRefreshMs / 1000)}s` : '942 Mbps'}</strong></div><span className="quick-status__ping">{isLive ? (metricsState.connection === 'online' ? 'ativa' : '—') : '14 ms'}</span></div>
          </header>

          {activeView === 'overview' && <Overview navigate={navigate} metrics={metricsState.current} history={metricsState.history} connection={metricsState.connection} serviceItems={serviceItems} serviceConnection={serviceState.connection} deviceItems={deviceItems} activityEvents={historyItems} />}
          {activeView === 'devices' && <DevicesView items={deviceItems} connection={deviceState.connection} onRefresh={deviceState.refresh} />}
          {activeView === 'services' && <ServicesView items={serviceItems} connection={serviceState.connection} onRefresh={serviceState.refresh} />}
          {activeView === 'history' && <HistoryView items={historyItems} snapshot={historyState.current} connection={historyState.connection} />}
        </div>
      </main>
    </div>
  )
}
