# HomeScope

> Home server, under control.

O **HomeScope** é um painel self-hosted para acompanhar o estado de um servidor doméstico, os serviços que nele correm e os dispositivos presentes na rede local.

O projeto inclui um modo de demonstração seguro e uma primeira integração real com o servidor. Em modo `live`, CPU, memória, armazenamento, temperatura e uptime são recolhidos pela API; dispositivos, serviços, rede e histórico continuam identificados como demonstração até os respetivos módulos serem implementados.

## Estado atual

- [x] Dashboard responsivo em React e TypeScript
- [x] Visão geral de CPU, memória, armazenamento e latência
- [x] Estado do servidor e gráfico de atividade da rede
- [x] Lista e pesquisa de dispositivos
- [x] Estado dos serviços self-hosted
- [x] Linha temporal de incidentes
- [x] Modo de demonstração sem dados privados
- [x] API em ASP.NET Core
- [ ] Persistência em PostgreSQL
- [x] Recolha de CPU, memória, disco, temperatura e uptime
- [ ] Deteção de dispositivos na rede local
- [ ] Atualizações em tempo real com SignalR
- [ ] Autenticação e notificações
- [ ] Deployment com Docker Compose

## Tecnologias

- React
- TypeScript
- Vite
- Lucide Icons
- CSS responsivo sem frameworks visuais

Stack planeada para o backend:

- ASP.NET Core Web API
- PostgreSQL
- SignalR
- Docker Compose
- Caddy

## Arquitetura planeada

```mermaid
flowchart LR
    Browser["Dashboard React"] --> API["ASP.NET Core API"]
    API --> DB[(PostgreSQL)]
    API --> SignalR["SignalR"]
    Collector["Linux & Network Collector"] --> API
    Collector --> Server["Servidor Ubuntu"]
    Collector --> Network["Rede doméstica"]
```

## Módulo atual: métricas do sistema

A API expõe um contrato versionado em `GET /api/v1/system/metrics` e recolhe dados sem comandos shell nem permissões de administrador:

- Linux: CPU e memória através de `/proc`; temperatura através de `/sys/class/thermal` e `/sys/class/hwmon`;
- Windows: CPU e memória através das APIs do sistema; temperatura através do LibreHardwareMonitor;
- todas as plataformas: discos através de `DriveInfo` e uptime através do runtime;
- sensores indisponíveis são devolvidos como `null`, nunca substituídos por valores fictícios.

No Windows, alguns sensores só ficam acessíveis quando a API é iniciada num terminal com permissões de administrador. No Linux, a leitura continua nativa e não depende do LibreHardwareMonitor.

O hostname está oculto por predefinição. Não existem IPs, MAC addresses, credenciais ou nomes de redes reais no repositório.

## Executar localmente

Requisitos:

- Node.js
- pnpm
- .NET SDK 8

### 1. Iniciar a API

```bash
dotnet run --project backend/HomeScope.Api
```

A API fica disponível em `http://127.0.0.1:5080`. Para confirmar:

```text
http://127.0.0.1:5080/health
http://127.0.0.1:5080/api/v1/system/metrics
```

### 2. Escolher o modo do frontend

Copia `.env.example` para `.env.local`. Para uma instância privada com métricas reais, altera apenas:

```dotenv
VITE_HOMESCOPE_MODE=live
```

Mantém `VITE_HOMESCOPE_MODE=demo` em deployments públicos.

### 3. Iniciar o frontend

```bash
pnpm install
pnpm dev
```

A aplicação fica disponível em `http://127.0.0.1:4173`.

Durante o desenvolvimento, o Vite encaminha `/api` para a API local na porta `5080`.

## Configuração da API

As opções podem ser definidas em `appsettings.json` ou por variáveis de ambiente, sem editar o código:

```bash
HomeScope__Metrics__CollectionIntervalSeconds=5
HomeScope__Metrics__DiskPaths__0=/
HomeScope__Metrics__ExposeHostName=false
HomeScope__Cors__AllowedOrigins__0=http://127.0.0.1:4173
```

Para monitorizar vários volumes, adiciona `DiskPaths__1`, `DiskPaths__2`, etc. No Ubuntu, o caminho predefinido é `/`; no Windows é usada a unidade onde a API está instalada.

## Build de produção

```bash
pnpm build
pnpm preview
```

## Estrutura

```text
homescope/
├── src/
│   ├── api/          # Cliente HTTP da HomeScope API
│   ├── hooks/        # Recolha periódica e estado da ligação
│   ├── types/        # Contratos TypeScript
│   ├── utils/        # Formatação e gráficos das métricas
│   ├── App.tsx       # Dashboard e páginas
│   ├── main.tsx      # Entrada da aplicação
│   └── styles.css    # Design system e layout responsivo
├── backend/
│   └── HomeScope.Api/
│       ├── Models/   # Contratos públicos da API
│       ├── Options/  # Configuração por ambiente
│       └── Services/ # Recolha e cache das métricas
├── index.html
├── package.json
├── pnpm-lock.yaml
└── vite.config.ts
```

## Privacidade e segurança

A instância doméstica não deve ser exposta diretamente à Internet. A demonstração pública utiliza dados sintéticos, enquanto a instalação real deve ficar limitada à rede local ou a uma VPN privada. O modo real nunca é ativado automaticamente e o hostname da máquina está oculto por predefinição.

Autenticação e reverse proxy ainda não fazem parte deste módulo. Até serem implementados, mantém a API ligada apenas a `127.0.0.1` e não abras a porta `5080` no router ou firewall.

## Autor

Desenvolvido por [Luís Jesus](https://github.com/luismjesus).
