# OpenVI

[![Build](https://github.com/diego233l/OpenVI/actions/workflows/build.yml/badge.svg)](https://github.com/diego233l/OpenVI/actions/workflows/build.yml)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)

**Español** · [English](#english)

Explorador y editor de archivos de **GTA VI** (y GTA V) para Windows, al estilo de OpenIV. Aplicación nativa (WinForms, .NET 8), un único `.exe`.

> OpenVI es un proyecto independiente de la comunidad. No está afiliado a Rockstar Games, Take-Two Interactive ni a los autores de OpenIV, ni cuenta con su aprobación. No incluye archivos ni claves del juego: hace falta una copia legítima de GTA VI, y las claves se leen del ejecutable del propio usuario.

## Funciones

| Área | Qué hace |
|---|---|
| Archivos `.rpf` | RPF9 (GTA VI) y RPF7 (GTA V): navegar, extraer, propiedades |
| Buscadores | **Por nombre** en todo el juego, dentro de todos los `.rpf` anidados y en los nombres de texturas (comodines `*` `?`). **Texto dentro de los archivos** (Ctrl+Mayús+F), como en VS Code: texto, XML, `.meta`, datos PSO como XML, diálogos; mayúsculas, palabra completa, expresiones regulares, incluir/excluir; doble clic abre el archivo en la línea |
| Modo edición | Importar, reemplazar, renombrar y borrar dentro de los `.rpf` (también anidados), crear carpetas. Los originales nunca se modifican: el `.rpf` editado va a la carpeta de mods |
| Texturas | `.ttpf` (con BCPack) y `.ztd`: visor con mips, exportar a PNG/DDS, **reemplazar** (BC1–BC5, BC7, RGBA, L8, A8) |
| Modelos | `.zdr`, `.zft`, `.zdd`: visor 3D con texturas, exportar a OBJ y glTF (`.glb`), **importar OBJ** editado (mover, escalar o deformar vértices y cambiar UV, con la misma topología); `.zvert` como nube de puntos |
| Colisiones | `.zbn`: geometría de colisión (también compuestos) en el visor 3D, exportable a OBJ/glTF |
| Audio | `.awc`: reproducir, exportar a WAV y Ogg Opus, **sustituir pistas** por un WAV (se codifica a Opus) o un Ogg Opus |
| Datos del juego | Archivos PSIN y `.zmt` (PSO) como **XML editable**, como el editor de *meta* de OpenIV: se cambian los valores y se guardan en el binario. Los nombres de campos se sacan del ejecutable y de los `.xml`/`.meta` del juego, y se pueden cargar listas de nombres |
| Textos | Editor de texto/XML, tablas de textos de GTA VI y GXT2 de GTA V (editables) |
| Paquetes `.oiv` | Instalador compatible con los paquetes de OpenIV |
| Herramientas | Gestor de plugins ASI, generador de hashes (joaat, Murmur de rutas) |

## Instalación

1. Descarga `OpenVI-vX.Y.Z-win-x64.zip` de [Releases](https://github.com/diego233l/OpenVI/releases) y descomprímelo.
2. **Comprueba los hashes** (abajo).
3. Ejecuta `OpenVI.exe`. La primera vez, elige la carpeta del juego (*Archivo → Elegir la carpeta del juego*) si no se detecta sola.

Requisitos: Windows 10/11 de 64 bits. No hace falta instalar .NET.

### Comprobar los hashes (SHA-256)

Cada versión publica `SHA256SUMS.txt` y los mismos hashes en las notas de la versión. En PowerShell:

```powershell
Get-FileHash .\OpenVI.exe -Algorithm SHA256
Get-FileHash .\openvi_mods.dll -Algorithm SHA256
```

El resultado tiene que coincidir con la línea del archivo en `SHA256SUMS.txt`. Si no coincide, no lo ejecutes.

## Mods en el juego (LarpCity)

1. Copia `openvi_mods.dll` a `Documentos\Larp\mods\`. OpenVI también lo hace solo al guardar el primer `.rpf` editado.
2. Edita con OpenVI: los `.rpf` modificados se guardan en `Documentos\Larp\mods\rpf\<ruta original>`.
3. Arranca el juego con Larp. La DLL desactiva en memoria la comprobación de firma de los `.rpf` y hace que el juego abra la copia de `mods\rpf` en lugar del original. Registro: `Documentos\Larp\mods\openvi_mods.log`.

Para desactivar los mods, renombra `openvi_mods.dll` a `openvi_mods.dll.disabled` (o usa *Herramientas → Gestor de plugins ASI*).

## Compilar

```sh
sh Loader/build.sh                                        # openvi_mods.dll (MinGW-w64), opcional
dotnet publish App/OpenVI.csproj -c Release -o publish    # OpenVI.exe
```

Cada *push* se compila en GitHub Actions. Una etiqueta `vX.Y.Z` publica una versión con el `.zip`, los ejecutables y `SHA256SUMS.txt`.

## Créditos y licencia

Licencia [MIT](LICENSE). Código de terceros en [THIRD_PARTY.md](THIRD_PARTY.md). Seguridad: [SECURITY.md](SECURITY.md).

---

## English

File explorer and editor for **GTA VI** (and GTA V) on Windows, in the style of OpenIV. Native app (WinForms, .NET 8), a single `.exe`.

> OpenVI is an independent community project. It is not affiliated with or endorsed by Rockstar Games, Take-Two Interactive or the OpenIV authors. It ships no game files or keys: you need a legitimate copy of GTA VI, and keys are read from your own game executable. The user interface is in Spanish.

### Features

| Area | What it does |
|---|---|
| `.rpf` archives | RPF9 (GTA VI) and RPF7 (GTA V): browse, extract, properties |
| Search | **By name** across the whole game, inside every nested `.rpf` and in texture names (wildcards `*` `?`). **Text inside files** (Ctrl+Shift+F), like VS Code: text, XML, `.meta`, PSO data as XML, dialogue; match case, whole word, regex, include/exclude; double-click opens the file at the line |
| Edit mode | Import, replace, rename and delete inside `.rpf` files (nested too), create folders. Originals are never modified: the edited `.rpf` goes to the mods folder |
| Textures | `.ttpf` (with BCPack) and `.ztd`: viewer with mips, export to PNG/DDS, **replace** (BC1–BC5, BC7, RGBA, L8, A8) |
| Models | `.zdr`, `.zft`, `.zdd`: textured 3D viewer, export to OBJ and glTF (`.glb`), **import an edited OBJ** (move, scale or deform vertices and change UVs, same topology); `.zvert` as point clouds |
| Collisions | `.zbn`: collision geometry (composites too) in the 3D viewer, exportable to OBJ/glTF |
| Audio | `.awc`: play, export to WAV and Ogg Opus, **replace tracks** with a WAV (encoded to Opus) or an Ogg Opus file |
| Game data | PSIN files and `.zmt` (PSO) as **editable XML**, like OpenIV's meta editor: change values and save them back to the binary. Field names are recovered from the executable and the game's `.xml`/`.meta`, and name lists can be loaded |
| Text | Text/XML editor, GTA VI text tables and GTA V GXT2 (editable) |
| `.oiv` packages | Installer compatible with OpenIV packages |
| Tools | ASI plugin manager, hash generator (joaat, path Murmur) |

### Install

1. Download `OpenVI-vX.Y.Z-win-x64.zip` from [Releases](https://github.com/diego233l/OpenVI/releases) and extract it.
2. **Verify the hashes** (below).
3. Run `OpenVI.exe`. On first run, pick the game folder (*Archivo → Elegir la carpeta del juego*) if it is not found automatically.

Requirements: 64-bit Windows 10/11. No .NET install needed.

### Verify the hashes (SHA-256)

Every release publishes `SHA256SUMS.txt` and the same hashes in the release notes. In PowerShell:

```powershell
Get-FileHash .\OpenVI.exe -Algorithm SHA256
Get-FileHash .\openvi_mods.dll -Algorithm SHA256
```

The output must match the file's line in `SHA256SUMS.txt`. If it does not, do not run it.

### In-game mods (LarpCity)

1. Copy `openvi_mods.dll` to `Documents\Larp\mods\`. OpenVI also does this itself the first time it saves an edited `.rpf`.
2. Edit with OpenVI: modified `.rpf` files are saved to `Documents\Larp\mods\rpf\<original path>`.
3. Start the game with Larp. The DLL turns off the `.rpf` signature check in memory and makes the game open the copy in `mods\rpf` instead of the original. Log: `Documents\Larp\mods\openvi_mods.log`.

To turn mods off, rename `openvi_mods.dll` to `openvi_mods.dll.disabled` (or use *Herramientas → Gestor de plugins ASI*).

### Build

```sh
sh Loader/build.sh                                        # openvi_mods.dll (MinGW-w64), optional
dotnet publish App/OpenVI.csproj -c Release -o publish    # OpenVI.exe
```

Every push is built on GitHub Actions. A `vX.Y.Z` tag publishes a release with the `.zip`, the binaries and `SHA256SUMS.txt`.

### Credits and license

[MIT](LICENSE) licensed. Third-party code: [THIRD_PARTY.md](THIRD_PARTY.md). Security: [SECURITY.md](SECURITY.md).
