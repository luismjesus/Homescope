# Security policy

## Deployment boundary

HomeScope is an early-stage personal homelab monitoring project. The current live implementation does **not** provide authentication or role-based authorisation. It exposes infrastructure information and supports changing local aliases through the API.

- Use the live instance only on a trusted private network or a private VPN. Do not publish or forward its ports to the Internet.
- The supplied Caddy configuration serves HTTP and does not implement authentication or TLS. Restrict its bind address and firewall rules as appropriate.
- The API and database use loopback in the supplied Linux Compose configuration, while the dashboard bind address is configurable and defaults to all interfaces.
- The API container shares the host network and PID namespace, with read-only mounts for selected host interfaces. The direct Docker socket and systemd integration are disabled in this deployment. Review host access and trust boundaries before installing.
- Keep local environment files, private settings, history, device/service aliases and database credentials outside version control.
- Public demonstrations and screenshots must use synthetic data. Do not publish real network identifiers or logs. The hostname is hidden by default, but other live device identifiers remain visible to authorised network users.
- Perform discovery only on networks you own or are authorised to monitor.

## Reporting a vulnerability

Please contact the maintainer privately at **contact@luismjesus.com** (subject: HomeScope security report). Avoid opening public issues containing exploit details, private network data, credentials or sensitive logs.

Include the affected revision, a concise description, impact, safe reproduction steps using synthetic data, and relevant redacted logs. Do not test against systems without permission. There is no guaranteed response time or formal security support commitment.

## Status

Authentication, access control and notifications are planned, not implemented. This policy documents the current deployment constraints; it is not a security certification or assurance that the code has undergone an independent security audit.

[Português — privacidade e segurança](README.pt-PT.md#privacidade-e-segurança) · [Main README](README.md)
