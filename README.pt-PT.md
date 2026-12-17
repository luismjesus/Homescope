# HomeScope

![HomeScope — Home server, under control](docs/assets/banner.svg)

![React](docs/assets/stack-react.svg) ![TypeScript](docs/assets/stack-typescript.svg) ![ASP.NET Core](docs/assets/stack-asp-net-core.svg) ![PostgreSQL](docs/assets/stack-postgresql.svg) ![Docker Compose](docs/assets/stack-docker-compose.svg) ![Caddy](docs/assets/stack-caddy.svg)

[English](README.md) · **Português (Portugal)** · [Caso de estudo](https://luismjesus.com/pt/projects/homescope)

> Home server, under control.

O **HomeScope** é um painel self-hosted para acompanhar o estado de um servidor doméstico, os serviços que nele correm e os dispositivos presentes na rede local.

O projeto inclui um modo de demonstração seguro e integrações reais com o servidor. Em modo `live`, as métricas, os dispositivos, os serviços e o histórico são recolhidos pela API. O histórico funciona em memória sem configuração e pode ser persistido em PostgreSQL.

![Visão geral do HomeScope com dados sintéticos](docs/assets/dashboard-demo.webp)

*Captura do modo de demonstração. Os dados, nomes e endereços apresentados são exemplos fictícios.*

<details>
<summary>Ver mais capturas da demonstração</summary>

![Monitorização de serviços em demonstração](docs/assets/services-demo.webp)

![Histórico de incidentes em demonstração](docs/assets/history-demo.webp)

</details>

## Estado atual

- [x] Dashboard responsivo em React e TypeScript
- [x] Visão geral de CPU, memória, armazenamento e latência
- [x] Estado do servidor e gráfico de download/upload do servidor
- [x] Lista e pesquisa de dispositivos
- [x] Estado dos serviços self-hosted
- [x] Linha temporal de incidentes
- [x] Modo de demonstração sem dados privados
- [x] API em ASP.NET Core
- [x] Persistência opcional do histórico em PostgreSQL
- [x] Recolha de CPU, memória, disco, temperatura, uptime e tráfego de rede
- [x] Monitorização configurável por HTTP, TCP, systemd e Docker
- [x] Descoberta automática de serviços no servidor e na rede, com renomeação na aplicação
- [x] Deteção de dispositivos na rede local com IP, MAC, DNS, mDNS/Bonjour, UPnP/SSDP, NetBIOS, estado e última deteção
- [x] Renomeação persistente de dispositivos diretamente na aplicação
- [x] Serviços agrupados por sistema, aplicações e outros
- [x] Deployment para Debian e Ubuntu com Docker Compose, PostgreSQL e Caddy

## Tecnologias

- React
- TypeScript
- Vite
- Lucide Icons
- CSS responsivo sem frameworks visuais

Stack implementada para o backend:

- ASP.NET Core Web API
- PostgreSQL
- Docker Compose
- Caddy

## Arquitetura atual

```mermaid
flowchart LR
    Browser[Dashboard React] -->|Pedidos HTTP periódicos| Proxy[Caddy / proxy Vite]
    Proxy --> API[API ASP.NET Core]
    API --> Cache[Snapshots e eventos em memória]
    Jobs[Recolha em background] --> Cache
    Jobs --> Host[Métricas e serviços do servidor]
    Jobs --> LAN[Descoberta na rede local]
    API --> Aliases[Nomes personalizados em JSON]
    Cache -. Persistência opcional .-> DB[(PostgreSQL)]
```

A comunicação atual utiliza pedidos HTTP periódicos. SignalR está planeado, mas ainda não implementado. O modo demo utiliza dados sintéticos no frontend, sem necessidade da API. Na instalação Compose, PostgreSQL está ativo por configuração.

## Módulos atuais

### Métricas do sistema

A API expõe um contrato versionado em `GET /api/v1/system/metrics` e recolhe dados sem comandos shell nem permissões de administrador:

- Linux: CPU e memória através de `/proc`; temperatura através de `/sys/class/thermal` e `/sys/class/hwmon`;
- Windows: CPU e memória através das APIs do sistema; temperatura através do LibreHardwareMonitor;
- todas as plataformas: discos através de `DriveInfo` e uptime através do runtime;
- todas as plataformas: download e upload por segundo através dos contadores das interfaces de rede ativas;
- sensores indisponíveis são devolvidos como `null`, nunca substituídos por valores fictícios.

No Windows, alguns sensores só ficam acessíveis quando a API é iniciada num terminal com permissões de administrador. No Linux, a leitura continua nativa e não depende do LibreHardwareMonitor.

O hostname está oculto por predefinição. Não existem IPs, MAC addresses, credenciais ou nomes de redes reais no repositório.

### Serviços e containers

A API descobre serviços automaticamente, verifica alvos adicionais em background e expõe o resultado em `GET /api/v1/services`:

- portas TCP locais e respetivos processos;
- aplicações HTTP, incluindo o título apresentado pela aplicação e a latência;
- aplicações e portas comuns noutros computadores da mesma rede local;
- todos os containers Docker, incluindo containers parados e health checks;
- unidades `systemd` em Linux, incluindo estados ativos, parados ou em falha;
- alvos manuais HTTP, TCP, `systemd` e Docker para health checks específicos.

As verificações usam timeouts, não executam comandos através de uma shell e mantêm em memória o momento da última alteração e há quanto tempo o serviço está disponível. A pesquisa LAN percorre apenas sub-redes IPv4 privadas diretamente ligadas, limita redes grandes ao segmento `/24` da máquina e testa uma lista configurável de portas comuns em vez de fazer um varrimento total. A presença dos dispositivos é verificada a cada 5 segundos; a pesquisa mais pesada de portas é feita a cada 60 segundos.

Os serviços podem ser pesquisados, renomeados e consultados em grupos de sistema, aplicações/containers e outros serviços. Os nomes personalizados são guardados em `data/service-aliases.json`, um ficheiro local ignorado pelo Git. Mudanças de estado geram eventos de falha, aviso e recuperação.

### Dispositivos da rede

A mesma pesquisa expõe os equipamentos em `GET /api/v1/network/devices`. A API combina respostas de rede com a tabela ARP/neighbour do sistema e várias fontes locais de nomes para apresentar:

- estado online ou offline;
- endereço IP e MAC, quando disponibilizado pelo sistema operativo;
- nome anunciado por mDNS/Bonjour ou DNS, quando resolvido;
- primeira e última deteção durante a execução atual.

Os nomes são procurados localmente por mDNS/Bonjour, descrições UPnP/SSDP, DNS inverso e NetBIOS. UPnP/SSDP é especialmente útil para routers, extensores, televisões e dispositivos multimédia; NetBIOS melhora a identificação de computadores e equipamentos mais antigos. As descrições UPnP só são transferidas do mesmo IP privado que respondeu à descoberta, têm tamanho limitado e XML externo desativado. Nenhum IP, MAC ou nome é enviado para serviços externos.

Quando um equipamento deixa de responder, passa a offline na primeira pesquisa em que está ausente e é criado um evento no histórico. Continua visível na lista durante 30 minutos para que seja possível consultar a última deteção; este período não atrasa a mudança para offline. Entradas e regressos também geram eventos.

Os dispositivos podem ser renomeados diretamente no dashboard. O identificador usa o MAC sempre que disponível, por isso o nome acompanha o equipamento mesmo quando o IP muda. Estes nomes ficam em `data/device-aliases.json`, um ficheiro local ignorado pelo Git. IPs, MACs e nomes descobertos também nunca são escritos no código nem enviados para o Git.

### Histórico e PostgreSQL

O endpoint `GET /api/v1/history` reúne eventos reais de dispositivos e serviços. Sem configuração adicional, mantém os 500 eventos mais recentes em memória e a aplicação funciona normalmente. Quando PostgreSQL é ativado, a API cria automaticamente a tabela e o índice necessários, conserva os eventos durante 30 dias e recupera-os depois de reiniciar.

Se a base de dados ficar indisponível, a monitorização não para: os eventos continuam em memória e a ligação é tentada novamente em background.

## Experimentar rapidamente o modo demo

> [!IMPORTANT]
> A aplicação ainda não possui autenticação. Usa o modo demo em deployments públicos e mantém o modo live numa rede privada de confiança ou VPN privada.

Com Node.js 22 (a versão utilizada na imagem de build do projeto) e pnpm:

```bash
git clone https://github.com/luismjesus/Homescope.git
cd Homescope
cp .env.example .env.local
corepack enable
pnpm install --frozen-lockfile
pnpm dev
```

Abre `http://127.0.0.1:4173`. Em Windows PowerShell, usa `Copy-Item .env.example .env.local`. Mantém `VITE_HOMESCOPE_MODE=demo`. A API não é necessária para esta demonstração.

## Instalar com Docker Compose no Debian ou Ubuntu

Esta é a forma recomendada de instalar uma instância privada num servidor Debian ou Ubuntu. Requer Docker Engine e o plugin Docker Compose.

Para a instalação completa, segue o [guia passo a passo para Debian e Ubuntu](docs/INSTALACAO_DEBIAN_UBUNTU.md). Este ficheiro faz parte do repositório e é transferido automaticamente com `git clone`.

```bash
cp deploy/.env.example deploy/.env
nano deploy/.env
```

Substitui obrigatoriamente `HOMESCOPE_DB_PASSWORD` por uma password aleatória. Podes gerar uma com:

```bash
openssl rand -hex 32
```

Depois constrói e inicia a instalação:

```bash
docker compose --env-file deploy/.env up -d --build
```

O dashboard fica disponível em `http://IP-PRIVADO-DO-SERVIDOR:8080`, ou na porta definida em `HOMESCOPE_HTTP_PORT`. O exemplo usa `HOMESCOPE_BIND_ADDRESS=0.0.0.0`; restringe o acesso pela firewall e, quando adequado, associa-o a uma interface privada. Para consultar o estado:

```bash
docker compose --env-file deploy/.env ps
docker compose --env-file deploy/.env logs -f api
```

O Compose foi desenhado especificamente para Docker Engine em Linux. A API usa a rede e o namespace de processos do host para descobrir a LAN e recebe `/proc` e `/sys` em modo somente de leitura. Para medir o disco sem expor os ficheiros pessoais ao container, o Compose cria a pasta vazia `/var/lib/homescope-host` no disco do servidor e monta apenas essa pasta. Assim, CPU, RAM, uptime, temperatura e capacidade do disco representam o servidor Debian ou Ubuntu, não o container.

PostgreSQL só fica acessível através de `127.0.0.1` no servidor, na porta 55432 por predefinição. O histórico e os nomes personalizados sobrevivem a reinícios através de volumes Docker. `docker compose down` remove os containers sem apagar esses volumes; não uses `down -v` se quiseres conservar os dados.

Por segurança, a integração direta com o socket Docker e o controlo de unidades systemd ficam desativados na instalação containerizada. As aplicações expostas continuam a ser descobertas pelas portas HTTP/TCP. Para acesso completo a Docker e systemd, mantém a API instalada diretamente no host até existir um agente dedicado com permissões limitadas.

## Executar localmente

Requisitos:

- Node.js 22 (versão usada na imagem de build Docker)
- npm ou pnpm
- .NET SDK 8

### 1. Iniciar a API

```bash
dotnet run --project backend/HomeScope.Api
```

A API fica disponível em `http://127.0.0.1:5080`. Para confirmar:

```text
http://127.0.0.1:5080/health
http://127.0.0.1:5080/api/v1/system/metrics
http://127.0.0.1:5080/api/v1/services
http://127.0.0.1:5080/api/v1/network/devices
http://127.0.0.1:5080/api/v1/history
```

### 2. Escolher o modo do frontend

Copia `.env.example` para `.env.local`. Para uma instância privada com métricas reais, altera apenas:

```dotenv
VITE_HOMESCOPE_MODE=live
```

Mantém `VITE_HOMESCOPE_MODE=demo` em deployments públicos.

### 3. Iniciar o frontend

```bash
npm install
npm run dev
```

Os comandos equivalentes com `pnpm` também são suportados.

A aplicação fica disponível em `http://127.0.0.1:4173`.

Durante o desenvolvimento, o Vite encaminha `/api` para a API local na porta `5080`.

## Referência da API

| Método | Endpoint | Finalidade |
| --- | --- | --- |
| GET | `/health` | Estado da API |
| GET | `/api/v1/system/metrics` | Métricas do servidor |
| GET | `/api/v1/services` | Estado dos serviços |
| GET | `/api/v1/network/devices` | Dispositivos da LAN |
| GET | `/api/v1/history?limit=100` | Eventos recentes (1–500) |
| PUT | `/api/v1/services/{id}/alias` | Definir nome de serviço |
| DELETE | `/api/v1/services/{id}/alias` | Remover nome de serviço |
| PUT | `/api/v1/network/devices/{id}/alias` | Definir nome de dispositivo |

Os endpoints de métricas, serviços e dispositivos podem devolver HTTP 503 até existir um primeiro snapshot. Os pedidos de renomeação recebem JSON como `{"name":"Servidor"}`. Estes endpoints não possuem autenticação.

## Configuração da API

As opções podem ser definidas em `appsettings.json` ou por variáveis de ambiente, sem editar o código:

```bash
HomeScope__Metrics__CollectionIntervalSeconds=5
HomeScope__Metrics__DiskPaths__0=/
HomeScope__Metrics__ExposeHostName=false
HomeScope__Cors__AllowedOrigins__0=http://127.0.0.1:4173
```

Para monitorizar vários volumes, adiciona `DiskPaths__1`, `DiskPaths__2`, etc. No Linux, o caminho predefinido é `/`; no Windows é usada a unidade onde a API está instalada.

### Ativar a persistência PostgreSQL

Copia primeiro `appsettings.Local.example.json` para `appsettings.Local.json`. Depois altera apenas a configuração local:

```json
{
  "HomeScope": {
    "History": {
      "DatabaseEnabled": true
    }
  },
  "ConnectionStrings": {
    "HomeScope": "Host=127.0.0.1;Port=5432;Database=homescope;Username=homescope;Password=alterar-localmente"
  }
}
```

Também podes usar `HomeScope__History__DatabaseEnabled=true` e `ConnectionStrings__HomeScope` como variáveis de ambiente. A password pertence apenas à instalação privada e nunca deve ser colocada em `appsettings.json`.

### Personalizar a descoberta de rede e serviços

A descoberta automática e a monitorização da própria HomeScope API funcionam sem configuração. O ficheiro local só é necessário para excluir portas, desligar tipos de descoberta ou criar health checks específicos:

```powershell
Copy-Item backend/HomeScope.Api/appsettings.Local.example.json backend/HomeScope.Api/appsettings.Local.json
```

No Debian ou Ubuntu:

```bash
cp backend/HomeScope.Api/appsettings.Local.example.json backend/HomeScope.Api/appsettings.Local.json
```

Edita `appsettings.Local.json`, ativa os alvos pretendidos e ajusta os nomes, endereços, portas ou exclusões. `NetworkScanIntervalSeconds` controla a presença dos dispositivos, `NetworkServiceScanIntervalSeconds` controla a pesquisa de serviços, `MdnsQueryIntervalSeconds` controla as consultas Bonjour, `SsdpQueryIntervalSeconds` controla a pesquisa UPnP e `NetworkPorts` define as portas testadas. `IncludeMdns`, `IncludeSsdp` e `IncludeNetBios` permitem desligar individualmente cada fonte. Este ficheiro está ignorado pelo Git e pode conter a configuração específica de cada casa.

Para uma aplicação noutro portátil aparecer automaticamente, ela tem de escutar no IP da rede ou em `0.0.0.0`, a porta tem de constar de `NetworkPorts` e a firewall desse portátil tem de aceitar ligações da rede privada. Uma aplicação ligada apenas a `127.0.0.1` nunca fica acessível a outras máquinas.

Exemplo de verificação TCP:

```json
{
  "Id": "postgres-tcp",
  "Name": "PostgreSQL",
  "Type": "Tcp",
  "Address": "127.0.0.1",
  "Port": 5432,
  "Enabled": true
}
```

## Build de produção

```bash
npm run build
npm run preview
```

## Testes

Os parsers de descoberta UPnP/SSDP e NetBIOS têm testes automatizados, incluindo validações para rejeitar descrições apontadas para outro IP:

```bash
dotnet test HomeScope.sln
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
│   ├── HomeScope.Api.Tests/ # Testes da descoberta e da API
│   └── HomeScope.Api/
│       ├── Models/   # Contratos públicos da API
│       ├── Options/  # Configuração por ambiente
│       └── Services/ # Recolha e cache das métricas
├── deploy/           # Caddy, imagem web e exemplo de ambiente Docker
├── compose.yaml      # Instalação completa para Debian/Ubuntu
├── index.html
├── package.json
├── pnpm-lock.yaml
└── vite.config.ts
```

## Privacidade e segurança

A instância doméstica não deve ser exposta diretamente à Internet. A demonstração pública utiliza dados sintéticos, enquanto a instalação real deve ficar limitada à rede local ou a uma VPN privada. O modo real nunca é ativado automaticamente e o hostname da máquina está oculto por predefinição. IPs, MACs e hostnames descobertos existem apenas na instância em execução ou na base de dados privada configurada pelo utilizador e não entram em commits.

O Caddy funciona como reverse proxy HTTP, mas não é uma camada de autenticação. O Compose usa a rede e o namespace de processos do host; considera esta fronteira de confiança antes de instalar. A autenticação ainda não está implementada. Não abras a porta do dashboard no router nem exponhas a instância diretamente à Internet. Limita-a à rede doméstica ou configura `HOMESCOPE_BIND_ADDRESS` com o IP privado da VPN Tailscale/WireGuard. A API continua ligada apenas a `127.0.0.1`.

Consulta também [SECURITY.md](SECURITY.md) para as limitações e o processo de comunicação de vulnerabilidades.

## Roadmap

- [ ] Atualizações em tempo real com SignalR
- [ ] Autenticação e controlo de acessos
- [ ] Notificações

## Autor

Desenvolvido por [Luís Jesus](https://github.com/luismjesus).

[Portefólio](https://luismjesus.com) · [Caso de estudo do HomeScope](https://luismjesus.com/pt/projects/homescope)

O repositório não tem uma licença open source declarada. A visibilidade pública não concede, por si só, permissão para reutilizar ou redistribuir o código.
