# Security / Seguridad

**Español** · [English](#english)

## Informar de una vulnerabilidad

No abras un *issue* público. Usa **Security → Report a vulnerability** (avisos privados de GitHub) en este repositorio, con la versión de OpenVI y los pasos para reproducirlo.

**Dentro del alcance:** un archivo manipulado (`.rpf`, `.oiv`, textura, modelo, audio) que haga que OpenVI escriba fuera de la carpeta del juego o de la de mods, ejecute código o se cuelgue de forma explotable.

Los paquetes `.oiv` pueden traer plugins (`.asi`, `.dll`) que se ejecutan con el juego, igual que en OpenIV: instala solo paquetes de confianza.

Solo tiene soporte la última versión de *Releases*. Comprueba siempre el SHA-256 de lo que descargues (ver README).

## English

### Reporting a vulnerability

Do not open a public issue. Use **Security → Report a vulnerability** (GitHub private advisories) in this repository, with the OpenVI version and steps to reproduce.

**In scope:** a crafted file (`.rpf`, `.oiv`, texture, model, audio) that makes OpenVI write outside the game or mods folder, run code, or crash in an exploitable way.

`.oiv` packages may contain plugins (`.asi`, `.dll`) that run with the game, as with OpenIV: only install packages you trust.

Only the latest release is supported. Always verify the SHA-256 of what you download (see README).
