# HomeScope

> Home server, under control.

O **HomeScope** é um painel self-hosted para acompanhar o estado de um servidor doméstico, os serviços que nele correm e os dispositivos presentes na rede local.

Esta versão é a base visual do projeto. Todos os equipamentos, endereços e métricas apresentados são fictícios e existem apenas para demonstrar a experiência de utilização.

## Estado atual

- [x] Dashboard responsivo em React e TypeScript
- [x] Visão geral de CPU, memória, armazenamento e latência
- [x] Estado do servidor e gráfico de atividade da rede
- [x] Lista e pesquisa de dispositivos
- [x] Estado dos serviços self-hosted
- [x] Linha temporal de incidentes
- [x] Modo de demonstração sem dados privados
- [ ] API em ASP.NET Core
- [ ] Persistência em PostgreSQL
- [ ] Recolha de métricas reais do Ubuntu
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

## Executar localmente

Requisitos:

- Node.js
- pnpm

```bash
pnpm install
pnpm dev
```

A aplicação fica disponível em `http://127.0.0.1:4173`.

## Build de produção

```bash
pnpm build
pnpm preview
```

## Estrutura

```text
homescope/
├── src/
│   ├── App.tsx       # Dashboard, páginas e dados da demonstração
│   ├── main.tsx      # Entrada da aplicação
│   └── styles.css    # Design system e layout responsivo
├── index.html
├── package.json
├── pnpm-lock.yaml
└── vite.config.ts
```

## Privacidade e segurança

A futura instância doméstica não deverá expor publicamente IPs, endereços MAC ou hábitos de utilização da casa. A demonstração pública continuará a utilizar dados sintéticos, enquanto a instalação real ficará limitada à rede local ou a uma VPN privada.

## Autor

Desenvolvido por [Luís Jesus](https://github.com/luismjesus).
