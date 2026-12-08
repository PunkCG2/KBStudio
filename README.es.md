# KBStudio

[![CI](https://github.com/PunkCG2/KBStudio/actions/workflows/ci.yml/badge.svg)](https://github.com/PunkCG2/KBStudio/actions/workflows/ci.yml)
[![Firmware add-on](https://github.com/PunkCG2/KBStudio/actions/workflows/firmware.yml/badge.svg)](https://github.com/PunkCG2/KBStudio/actions/workflows/firmware.yml)
[![Release](https://img.shields.io/github/v/release/PunkCG2/KBStudio)](https://github.com/PunkCG2/KBStudio/releases/latest)
[![License: GPL-3.0](https://img.shields.io/badge/license-GPL--3.0-blue)](LICENSE)

**Español** · [English](README.md)

KBStudio es una aplicación nativa de Windows que configura dos teclados mecánicos sin VIA y sin el programa del
fabricante. Está escrita en C# con .NET 10 y WPF, y la aplicación no usa paquetes NuGet.

| Teclado | Por dentro | Cómo se comunica KBStudio con él |
|---|---|---|
| **Hina T Susike H83 Pro** (la misma placa que el **Inland V83P**) | MCU WB32FQ95, firmware QMK/VIA, tres modos (USB, Bluetooth, 2.4G) | Protocolo raw HID de VIA, más un añadido de firmware de código abierto para las funciones de iluminación extra |
| **AJAZZ AK992** | MCU Telink, protocolo HID propio «Evision» (sin VIA) | El protocolo del fabricante, obtenido por ingeniería inversa para la interoperabilidad |

La aplicación está en español e inglés, con tema claro y oscuro (menú del engranaje, arriba a la derecha).

![KBStudio, pestaña Teclas con un H83 Pro](docs/images/kbstudio-keys.png)

## Funciones

Los dos teclados tienen las mismas pestañas: **Teclas**, **Iluminación**, **Colores por tecla**, **Macros**,
**Prueba de teclas** y **Respaldo**. El H83 Pro tiene además la pestaña **Firmware**. La ventana se adapta al
teclado conectado.

### Hina T Susike H83 Pro / Inland V83P

- **Teclas**: cambia cualquier tecla y la perilla en las cuatro capas. Las capas se agrupan en Windows y Mac, y se
  detecta el modo activo (interruptor lateral). Con el botón derecho sobre una tecla: transparente / ninguna /
  copiar / pegar. El selector de teclas tiene búsqueda (español e inglés, sin importar tildes).
- **Iluminación**: los 18 efectos RGB de fábrica con color, velocidad y brillo. Se ocultan los controles que el
  efecto no usa.
- **Colores por tecla** *(necesita el añadido de firmware)*: un color por tecla, reacciones al pulsar (destello de
  un color, arcoíris u onda desde la tecla), estilo de los indicadores de Bloq Mayús y batería (rojo de fábrica, tu
  color u oculto) y resaltado al mantener Fn: un color por capa o un color según la función de la tecla.
- **Macros**: editor por bloques y grabador, biblioteca de macros común a los dos teclados (archivos `.kbmacros`)
  y contador «Usado X de Y bytes».
- **Prueba de teclas**: vista en vivo de la matriz, con leyenda y registro de pulsaciones.
- **Respaldo**: respaldos dentro de la app, exportar e importar `.kbs` y el formato JSON de VIA (exportar e importar).
- **Firmware**: lee el firmware del teclado y escribe firmware de forma nativa por WinUSB, con verificación y pasos
  de recuperación incluidos.

### AJAZZ AK992 (por cable USB)

- **Teclas**: cambia las 99 teclas, también a botones del ratón (izquierdo, derecho, central, atrás, adelante) y
  teclas de sistema (apagar, suspender, despertar). Una tecla de macro puede ejecutarse una vez, repetirse mientras
  se mantiene o ejecutarse N veces. La capa Fn está en el firmware del teclado y no se puede cambiar. La perilla de
  volumen la controla el teclado.
- **Iluminación**: efecto, brillo, velocidad, dirección, arcoíris y color. La sección **Sistema** activa el bloqueo
  de la tecla Windows y el modo Mac.
- **Colores por tecla**: los tres grupos de colores propios del teclado. Selecciona teclas y pinta.
- **Macros**: hasta 16 macros, pausa mínima entre eventos ajustable y clics de ratón dentro de las macros.
- **Prueba de teclas**: ilumina cada tecla según lo que envía a Windows, con leyenda y registro de pulsaciones.
  Fn no envía nada por sí sola, así que no se puede probar.
- **Respaldo**: respaldos dentro de la app y exportar e importar `.kbs`.
- **Nivel de batería** en la barra de estado (experimental).

### Para los dos teclados

- **Deshacer y rehacer** (Ctrl+Z / Ctrl+Y o los botones de arriba) para teclas, colores por tecla y macros
  guardadas. **Revertir todo** vuelve a como estaba al conectar.
- **Estadísticas de la prueba de teclas**: teclas que faltan por probar, rebotes con umbral ajustable y número de
  teclas pulsadas a la vez.
- **Una sola ventana por teclado**: si el teclado ya está abierto en otra ventana de KBStudio, la nueva lo avisa y
  no lo toca. Otra ventana puede usar el otro teclado.
- **Diagnóstico** (menú del engranaje): guardar o copiar un informe, ventana **Traza HID** en vivo y registro
  rotativo. El texto de las macros y las teclas pulsadas solo se guardan con **Registro detallado** activado.

Algunas funciones del AK992 aún no se han verificado en un teclado real. Consulta
[Limitaciones conocidas](docs/DETALLES.md#limitaciones-conocidas-y-puntos-sin-verificar).

## Descarga

Descarga `KBStudio-0.11.0-win-x64.zip` desde la página de [GitHub Releases](https://github.com/PunkCG2/KBStudio/releases)
(versión 0.11.0). Descomprímelo y ejecuta `KBStudio.exe`. No hace falta instalar nada: es un único ejecutable
autocontenido para Windows x64, con .NET incluido.

Deja la carpeta `Drivers` junto a `KBStudio.exe`. Solo se usa para instalar el driver WinUSB del modo de carga
del H83 Pro.

## H83 Pro: el añadido de firmware

Las teclas, los efectos de luz, las macros, la prueba de teclas, los respaldos y la lectura y escritura de firmware
funcionan con el firmware de fábrica del H83 Pro. Estas funciones necesitan el **añadido v3.4**, de código abierto,
aplicado a tu propio firmware de fábrica:

- colores por tecla y reacciones al pulsar;
- estilo de los indicadores de Bloq Mayús y batería;
- el resaltado de la capa Fn, incluido el color según la función;
- el aviso del estado Win/Mac.

**Este repositorio no contiene el firmware de fábrica ni ninguna imagen parcheada completa.** Las dos contienen
código del fabricante protegido por derechos de autor. La imagen parcheada la construyes tú a partir del firmware
leído de tu teclado. El añadido coloca su código en `0x08010000` y redirige dos saltos que ya existían. El código de
Bluetooth, 2.4G y batería no se toca.

### Qué necesitas

- Python 3.
- `arm-none-eabi-nm` en el `PATH` (de la toolchain Arm GNU). `make_image.py` lo usa para leer las direcciones de
  los símbolos de `h83_patch.elf`.
- Los archivos de [`firmware/addon/`](firmware/addon/): `make_image.py`, `h83_patch.elf` y `h83_patch.bin`.

### Pasos

1. **Lee tu firmware de fábrica.** El firmware de fábrica no hace caso a la orden de VIA para saltar al bootloader.
   Primero asigna `QK_BOOT` a una tecla en la pestaña Teclas (por ejemplo Fn+B). Pulsa esa tecla para entrar en modo
   de carga. La primera vez, pulsa **Instalar driver del modo de carga** en la pestaña Firmware. Después pulsa
   **Leer firmware del teclado**. La app lee la memoria dos veces, comprueba que las dos lecturas coinciden y guarda
   la imagen. Usa el botón de guardar junto a la entrada para exportarla como archivo `.bin`.
2. **Construye la imagen parcheada.**

   ```
   python make_image.py <fabrica.bin> h83_patch.elf h83_patch.bin <salida.bin>
   ```

   Los argumentos van por posición: la imagen de fábrica, el ELF del añadido (por sus símbolos), el binario del
   añadido y la ruta de salida. El script se detiene sin escribir nada si falla cualquier comprobación:
   - la imagen de fábrica debe tener el SHA256 `1cce12b4b144fa6a7b64859301af0d8aa0cd2bb815ded7899d0ce9fcabaebda6`;
   - el añadido debe ocupar 4 KB como máximo, y la zona de `0x08010000` debe estar vacía en la imagen de fábrica;
   - los dos puntos de enganche deben tener exactamente los bytes originales, y los dos destinos de salto deben
     caer dentro del añadido.

   Si todo va bien, muestra los dos enganches y el SHA256 de la imagen nueva. Con los archivos v3.4 de este
   repositorio el resultado es `2bfc583ad004a33367b44159616976bab59759208ba229dde933c8e6bb7b488b`.
3. **Escríbela.** En la pestaña Firmware, pulsa **Importar firmware…** y elige `<salida.bin>`. Después pulsa
   **Escribir en el teclado** en esa entrada.

Si tu imagen de fábrica tiene otro hash, el script se detiene. El añadido solo se ha construido y comprobado con ese
firmware de fábrica exacto.

## Recuperación

- **H83 Pro**: mantén **Esc** pulsada al conectar el cable. Así entra en el bootloader y **se borra la EEPROM**
  (teclas, macros y ajustes del añadido). Como último recurso, quita solo la tecla espaciadora (no hace falta abrir la
  carcasa) y puentea el contacto **BOOT** que hay debajo mientras conectas el cable. En modo de carga, escribe la
  imagen de fábrica que guardaste en el paso 1.
- **AJAZZ AK992**: mantén **Fn+Espacio** de 3 a 5 segundos para restaurar la configuración de fábrica.

## Compilar desde el código

Requisitos: Windows y el SDK de .NET 10.

```
dotnet build H83Studio.slnx
dotnet test tests/H83Studio.Core.Tests
```

Versión de publicación (un único archivo autocontenido para win-x64):

```
dotnet publish src\H83Studio.App\H83Studio.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o release\KBStudio-<version>-win-x64
```

La versión sale de `<Version>` en `src/H83Studio.App/H83Studio.App.csproj`. Las carpetas de los proyectos y los
espacios de nombres siguen llamándose `H83Studio`, el nombre antiguo de la app. El ejecutable es `KBStudio.exe`.

Añadido de firmware (Linux o WSL, con `gcc` y la toolchain Arm GNU):

```
cd firmware/addon
gcc -std=c11 -Wall -Wextra -Werror -Wno-unused-function -I. host_test.c -o host_test && ./host_test
./build.sh                       # solo el añadido
./build.sh <tu-fabrica.bin>      # además genera out/v83p-factory-perkey.bin
```

### Integración continua

- **CI** (`.github/workflows/ci.yml`): compila la solución tratando los avisos como errores y pasa las pruebas
  unitarias en Windows.
- **Firmware add-on** (`firmware.yml`): pasa el banco de pruebas en el host y compila el añadido con la toolchain de
  Arm. Comprueba el límite de 4 KB y compara el resultado con el `h83_patch.bin` del repositorio.
- **Release** (`release.yml`): con una etiqueta `vX.Y.Z`, pasa las pruebas, publica el paquete win-x64 (con
  `packaging/LEEME.txt`) y adjunta el zip a la GitHub Release.

Las normas y los pasos para publicar una versión están en [CONTRIBUTING.md](CONTRIBUTING.md). Los cambios de cada
versión están en [CHANGELOG.md](CHANGELOG.md).

### Estructura del repositorio

| Ruta | Contenido |
|---|---|
| `H83Studio.slnx`, `src/H83Studio.App`, `src/H83Studio.Core`, `tests/H83Studio.Core.Tests` | La app (interfaz WPF, lógica de dispositivos y formatos, pruebas unitarias) |
| `firmware/addon/` | El añadido de firmware del H83: `h83_patch.c`, `vendor.ld`, `build.sh`, `host_test.c`, `make_image.py` y los compilados `h83_patch.bin` y `h83_patch.elf` (v3.4) |
| `firmware/qmk-keymap/` | Un keymap QMK anterior para `inland/v83p` (GPL, QMK) |
| `definition/h83pro.json` | Una definición de VIA para el H83 Pro |
| `docs/` | Las notas del protocolo del AK992 (en español), `factory-re-notes.md`, el informe de análisis, la revisión de ideas y [DETALLES.md](docs/DETALLES.md) |
| `tools/` | Scripts de ayuda: `probe.ps1` con `ViaProbe.cs`, `select-tab.ps1`, `capture-window.ps1`, `make-icon.ps1` |
| `packaging/` | `LEEME.txt` que va dentro del zip de la release |
| `.github/` | Workflows (CI, añadido de firmware, release), Dependabot y plantillas de issues y pull requests |

## Dónde guarda la app sus datos

Todo está en `%AppData%\KBStudio`:

- firmwares guardados y respaldos (`ak992-backups` para el AK992);
- nombres de efectos y de macros, y la biblioteca de macros;
- la copia de la app de las teclas y macros del AK992 (el teclado no permite leerlas);
- idioma, tema y ajustes (`settings.json`), y el registro (`logs`).

Si usabas la app con su nombre antiguo, la carpeta `%AppData%\H83Studio` se traslada ahí la primera vez.

## Más detalle

[docs/DETALLES.md](docs/DETALLES.md) explica la arquitectura, el diseño del añadido, el protocolo del AK992, las
pruebas, las limitaciones conocidas y la historia del proyecto.

## Seguridad

Cómo informar de un problema en privado: [SECURITY.md](SECURITY.md).

## Licencia y aviso

KBStudio se distribuye bajo la **GNU General Public License v3.0** (GPL-3.0), que cubre todo el repositorio. El
driver WinUSB del WB32 en `src/H83Studio.App/Drivers/wb32` procede sin cambios de `wb32-dfu-updater` de
WestberryTech y tiene licencia Apache-2.0.

Es un proyecto no oficial. No está afiliado a Inland, Hina, Susike, AJAZZ, WestberryTech ni VIA, ni cuenta con su
respaldo. Los nombres de producto pertenecen a sus dueños. **Escribir firmware es bajo tu propia responsabilidad.**
El protocolo del AK992 se obtuvo por ingeniería inversa solo para la interoperabilidad.
