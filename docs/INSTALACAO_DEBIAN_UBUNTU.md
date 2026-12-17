# Instalar o HomeScope num servidor Debian ou Ubuntu

Este guia transfere o projeto através do GitHub e inicia a instalação completa com Docker Compose. É compatível com Debian e Ubuntu. No servidor só é necessário instalar Git e Docker; Node.js, pnpm, .NET, PostgreSQL e Caddy ficam dentro dos containers.

> [!IMPORTANT]
> O HomeScope ainda não possui autenticação. Mantém a instância numa rede privada de confiança ou VPN privada. Não exponhas portas no router. Consulta [SECURITY.md](../SECURITY.md).

## 1. Repositório e pré-requisitos

Se fores o autor de alterações locais que pretendes instalar, publica primeiro essas alterações de forma autorizada. Caso contrário, basta seguir os passos abaixo para obter a versão existente.

Repositório:

```text
https://github.com/luismjesus/Homescope
```

O ficheiro privado `deploy/.env` está ignorado pelo Git e não deve ser publicado.

## 2. Preparar o Debian ou Ubuntu

Confirma primeiro o sistema e a versão:

```bash
cat /etc/os-release
```

O campo `ID` deve ser `debian` ou `ubuntu`. Depois, instala as dependências básicas:

```bash
sudo apt update
sudo apt upgrade -y
sudo apt install -y git ca-certificates curl
```

## 3. Instalar Docker Engine e Docker Compose

Os comandos seguintes detetam automaticamente se o servidor usa Debian ou Ubuntu e configuram o repositório oficial correspondente.

Carrega os dados do sistema e valida a distribuição:

```bash
. /etc/os-release

case "$ID" in
  debian)
    DOCKER_DISTRO="debian"
    DOCKER_CODENAME="$VERSION_CODENAME"
    ;;
  ubuntu)
    DOCKER_DISTRO="ubuntu"
    DOCKER_CODENAME="${UBUNTU_CODENAME:-$VERSION_CODENAME}"
    ;;
  *)
    echo "Distribuição não suportada por este guia: $ID"
    exit 1
    ;;
esac

echo "A configurar Docker para $DOCKER_DISTRO ($DOCKER_CODENAME)"
```

Mantém este terminal aberto durante os comandos seguintes, pois as variáveis acabadas de criar serão reutilizadas.

```bash
sudo install -m 0755 -d /etc/apt/keyrings
sudo curl -fsSL "https://download.docker.com/linux/$DOCKER_DISTRO/gpg" \
  -o /etc/apt/keyrings/docker.asc
sudo chmod a+r /etc/apt/keyrings/docker.asc
```

```bash
sudo tee /etc/apt/sources.list.d/docker.sources > /dev/null <<EOF
Types: deb
URIs: https://download.docker.com/linux/$DOCKER_DISTRO
Suites: $DOCKER_CODENAME
Components: stable
Architectures: $(dpkg --print-architecture)
Signed-By: /etc/apt/keyrings/docker.asc
EOF
```

```bash
sudo apt update
sudo apt install -y \
  docker-ce \
  docker-ce-cli \
  containerd.io \
  docker-buildx-plugin \
  docker-compose-plugin
```

Confirma a instalação:

```bash
sudo systemctl status docker
sudo docker run hello-world
docker compose version
```

Para executar Docker sem `sudo`:

```bash
sudo usermod -aG docker $USER
```

Termina a sessão e volta a entrar no servidor. O grupo `docker` concede permissões administrativas sobre a máquina.

```bash
docker ps
```

## 4. Transferir o HomeScope

```bash
cd ~
git clone https://github.com/luismjesus/Homescope.git
cd Homescope
```

Confirma que recebeste os ficheiros de deployment:

```bash
ls compose.yaml
ls deploy
```

## 5. Criar a configuração privada

```bash
cp deploy/.env.example deploy/.env
```

Gera uma password segura para PostgreSQL:

```bash
openssl rand -hex 32
```

Abre a configuração:

```bash
nano deploy/.env
```

Substitui `HOMESCOPE_DB_PASSWORD` pela password gerada. O resultado deve ser semelhante a:

```dotenv
HOMESCOPE_HTTP_PORT=8080
HOMESCOPE_BIND_ADDRESS=0.0.0.0

HOMESCOPE_DB_PORT=55432
HOMESCOPE_DB_NAME=homescope
HOMESCOPE_DB_USER=homescope
HOMESCOPE_DB_PASSWORD=COLOCAR_A_PASSWORD_GERADA

HOMESCOPE_EXPOSE_HOSTNAME=false
```

No Nano, guarda com `Ctrl+O`, confirma com `Enter` e sai com `Ctrl+X`.

Define a password correta antes do primeiro arranque. PostgreSQL conserva a password inicial no volume de dados.

## 6. Validar e iniciar

Valida primeiro a configuração sem imprimir os valores interpolados (que podem incluir a password):

```bash
docker compose --env-file deploy/.env config --quiet
```

Constrói e inicia todos os containers:

```bash
docker compose --env-file deploy/.env up -d --build
```

O primeiro build pode demorar alguns minutos. Consulta o estado:

```bash
docker compose --env-file deploy/.env ps
```

Os serviços `database` e `api` devem aparecer como `healthy`; o serviço `web` deve aparecer como iniciado (`Up`).

## 7. Abrir o dashboard

Descobre o IP do servidor:

```bash
hostname -I
```

Exemplo fictício: se o IP privado do servidor for `192.168.1.66`, abre noutro equipamento autorizado da rede:

```text
http://192.168.1.66:8080
```

Testes locais no servidor:

```bash
curl http://127.0.0.1:8080/healthz
curl http://127.0.0.1:5080/health
```

## 8. Configurar a firewall, se necessário

O Debian pode não ter UFW instalado. Verifica primeiro se o comando existe:

```bash
command -v ufw >/dev/null && sudo ufw status
```

Se o UFW estiver instalado e ativo, permite o dashboard apenas para a rede doméstica. Substitui `192.168.1.0/24` pela sub-rede correta:

```bash
sudo ufw allow from 192.168.1.0/24 to any port 8080 proto tcp
```

Não abras no router as portas `8080`, `5080` ou `55432`. A instância deve ficar limitada à rede doméstica ou a uma VPN privada.

## 9. Consultar estado e erros

```bash
docker compose --env-file deploy/.env ps
```

```bash
docker compose --env-file deploy/.env logs --tail=100 api
docker compose --env-file deploy/.env logs --tail=100 database
docker compose --env-file deploy/.env logs --tail=100 web
```

Todos os logs em tempo real:

```bash
docker compose --env-file deploy/.env logs -f
```

## 10. Parar e voltar a iniciar

Parar sem apagar os dados:

```bash
docker compose --env-file deploy/.env down
```

Voltar a iniciar:

```bash
docker compose --env-file deploy/.env up -d
```

Não uses `docker compose down -v`: a opção `-v` apaga a base de dados, o histórico e os nomes personalizados.

## 11. Atualizar o HomeScope

Depois de publicares novos commits, confirma primeiro que estás na pasta correta e que não existem alterações locais inesperadas:

```bash
cd ~/Homescope
git status
```

O ficheiro privado `deploy/.env` não aparece no estado porque está ignorado pelo Git. Se a árvore estiver limpa, transfere a versão nova:

```bash
git pull --ff-only origin main
```

Reconstrói as imagens alteradas e aplica a atualização sem apagar volumes:

```bash
docker compose --env-file deploy/.env up -d --build
```

Verifica o resultado:

```bash
docker compose --env-file deploy/.env ps
curl http://127.0.0.1:5080/health
curl http://127.0.0.1:8080/healthz
```

Não é necessário voltar a executar a instalação do Docker nem recriar `deploy/.env`. Também não uses `down -v`, porque essa opção apaga a base de dados e os nomes personalizados.

Depois de uma atualização da descoberta de nomes, aguarda até dois minutos e atualiza a página de dispositivos. O HomeScope procura nomes por mDNS/Bonjour, UPnP/SSDP, DNS inverso e NetBIOS; alguns equipamentos só respondem quando estão acordados ou quando o UPnP está ativo na rede local.

### Retomar uma instalação que parou com a API `unhealthy`

Se uma versão anterior falhou durante o primeiro arranque com um erro relacionado com `LibreHardwareMonitorLib`, não apagues o ficheiro `deploy/.env` nem os volumes. Depois de a correção estar publicada no GitHub, executa no servidor:

```bash
cd ~/Homescope
git pull --ff-only origin main
```

Confirma que recebeste a versão mais recente:

```bash
git status
git log -1 --oneline
```

Para os containers atuais sem apagar os dados:

```bash
docker compose --env-file deploy/.env down
```

Reconstrói a API sem reutilizar a imagem antiga e volta a iniciar o conjunto:

```bash
docker compose --env-file deploy/.env build --no-cache api
docker compose --env-file deploy/.env up -d
```

Espera alguns segundos e verifica o estado:

```bash
docker compose --env-file deploy/.env ps
curl http://127.0.0.1:5080/health
curl http://127.0.0.1:8080/healthz
```

Os serviços `database` e `api` devem aparecer como `healthy`, e o serviço `web` como iniciado (`Up`). Se a API continuar `unhealthy`, recolhe o início da exceção sem partilhar o conteúdo do `.env`:

```bash
docker compose --env-file deploy/.env logs --tail=300 api
```

## 12. Verificação final

Confirma no dashboard:

- CPU, RAM, disco e uptime do servidor;
- temperatura, se o sensor estiver disponível;
- dispositivos e nomes mDNS/Bonjour;
- serviços agrupados por categoria;
- histórico com PostgreSQL ativo;
- renomeação persistente de serviços e dispositivos;
- entradas, saídas, falhas e recuperações.

Se a instalação falhar, recolhe:

```bash
docker compose --env-file deploy/.env ps
docker compose --env-file deploy/.env logs --tail=100
```

Partilha o resultado sem incluir passwords ou o conteúdo de `deploy/.env`.

## Documentação oficial

- [Instalar Docker Engine no Debian](https://docs.docker.com/engine/install/debian/)
- [Instalar Docker Engine no Ubuntu](https://docs.docker.com/engine/install/ubuntu/)
- [Passos pós-instalação do Docker no Linux](https://docs.docker.com/engine/install/linux-postinstall/)
- [Instalar o plugin Docker Compose](https://docs.docker.com/compose/install/linux/)
