# KBStudio: documentación detallada

**Español** · [English](DETAILS.md) · [Volver al README](../README.es.md)

Este documento explica cómo funciona KBStudio por dentro, cómo está hecho el añadido de firmware del H83 Pro, qué se
sabe del protocolo del AJAZZ AK992, cómo se prueba el proyecto y qué falta por verificar. Describe la versión 0.11.0
y el añadido v3.4.

- [Arquitectura](#arquitectura)
- [H83 Pro](#h83-pro)
- [AJAZZ AK992](#ajazz-ak992)
- [Funciones de la 0.11.0](#funciones-de-la-0110)
- [Pruebas](#pruebas)
- [Limitaciones conocidas y puntos sin verificar](#limitaciones-conocidas-y-puntos-sin-verificar)
- [Historia del proyecto](#historia-del-proyecto)
- [Otros documentos](#otros-documentos)

---

## Arquitectura

### App y Core

La solución `H83Studio.slnx` tiene dos proyectos y un proyecto de pruebas. Los nombres de carpetas y espacios de
nombres (`H83Studio.*`) vienen del nombre antiguo de la app. El ejecutable es `KBStudio.exe`.

| Proyecto | Destino | Papel |
|---|---|---|
| `src/H83Studio.Core` | `net10.0` (sin WPF) | Todo lo que se puede probar sin ventana: transporte HID, cliente VIA, protocolo del AK992, comprobación de imágenes de firmware y protocolo del bootloader WB32, keycodes, macros, cálculo de colores, respaldos y formatos de archivo, contadores de la prueba de teclas, pila de deshacer, diagnóstico y textos (`L.cs`). |
| `src/H83Studio.App` | `net10.0-windows` (WPF) | La ventana y sus paneles, los almacenes de `%AppData%\KBStudio`, ajustes, temas, Raw Input para la prueba de teclas del AK992 y la interfaz de escritura de firmware. |
| `tests/H83Studio.Core.Tests` | `net10.0` | Pruebas xUnit de Core. |

La app no tiene dependencias NuGet. El proyecto de pruebas usa xUnit, el SDK de pruebas de .NET y coverlet.

Áreas principales de Core:

- `Hid/`: `RawHidDevice` (raw HID asíncrono con tiempos límite), `HidReportChannel` (intercambio de informes de
  tamaño fijo, sustituible en las pruebas), `SupportedKeyboard` (la lista de modelos), `KeyboardLock` (una
  instancia por teclado), `ScanCodes`.
- `Via/`: `ViaClient` (protocolo VIA 12) y `ViaLayoutFile` (formato JSON de VIA).
- `KeyboardSession.cs`: la sesión del H83 (ver abajo).
- `Ajazz/`: `Ak992Protocol`, `Ak992Device`, `Ak992Keymap`, `Ak992Layout`, `Ak992Lighting`, `Ak992CustomColors`,
  `Ak992Macros`, `Ak992Backup`, `Ak992KeyFinder`, `Ak992Status`.
- `Firmware/`: `FirmwareImage` (carga y comprueba `.bin` e Intel `.hex`), `Wb32Bootloader` (protocolo del bootloader
  ROM), `WinUsbDevice`.
- `Lighting/`, `Macros/`, `Keycodes/`, `Tester/`, `Undo/`, `Diagnostics/`, `KbsFile.cs`.

La App divide `MainWindow` en clases parciales por área (`MainWindow.Keymap.cs`, `.Lighting.cs`, `.Macros.cs`,
`.Tester.cs`, `.Backup.cs`, `.Undo.cs`, `.Diagnostics.cs`, `.Settings.cs` y las de `Ak992`). Las pestañas del AK992
son controles aparte en `Controls/` (`Ak992KeysPanel`, `Ak992LightingPanel`, `Ak992ColorsPanel`, `Ak992TesterPanel`,
`Ak992BackupPanel`). El editor de macros (`MacroEditor`) es común a los dos teclados.

### Sesiones y ventana adaptable

`SupportedKeyboard` enumera los dos modelos y la colección HID que identifica a cada uno:

| Modelo | VID:PID | Página / uso |
|---|---|---|
| H83 Pro (Inland V83P) | `FFFE:001B` | `0xFF60` / `0x61` (raw HID de VIA) |
| AJAZZ AK992 | `320F:50C2` | `0xFF1C` / `0x92` (interfaz MI_01) |

Cuando encuentra un teclado, la app abre una sesión: `KeyboardSession` (sobre `ViaClient`) para el H83 y
`Ak992Device` para el AK992. La ventana muestra entonces sus pestañas:

- H83 Pro conectado: todas las pestañas del H83.
- H83 en modo de carga, o con una escritura de firmware pendiente: solo la pestaña Firmware.
- AK992 conectado: las pestañas del AK992.
- Nada conectado: la pantalla «Conecta un teclado compatible».

### Capa HID

Todo el tráfico del H83 pasa por `RawHidDevice.Transact`, y todo el del AK992 por `Ak992Device.Transact`. En esos dos
puntos también se registra el diagnóstico.

Windows entrega cada informe de entrada a todos los handles abiertos. Si otra herramienta habla con el H83 a la vez,
sus respuestas también llegan a KBStudio. Por eso `RawHidDevice` solo acepta una respuesta que repite el byte de
comando (o el `0xFF` «no atendido» de VIA). Descarta hasta 8 informes distintos y después falla con un mensaje que
avisa de que otra aplicación puede estar usando el teclado.

### Una instancia por teclado

`KeyboardLock` toma un mutex con nombre `Local\KBStudio.Device.<VID>-<PID>` mientras hay una sesión abierta con un
teclado. Una segunda ventana de KBStudio que lo encuentra ocupado lo avisa y no toca ese teclado. Puede abrir el otro
teclado. Si el proceso que tiene el mutex muere, el mutex queda abandonado y lo toma la siguiente instancia. El trabajo
con firmware usa otro mutex, `Local\H83Studio.Bootloader` (su nombre se mantuvo tras el cambio de nombre).

### Diagnóstico

- `HidTrace` recibe una entrada por cada transacción con el dispositivo y por cada evento de la app (conexión,
  desconexión, escritura de firmware, errores).
- `RotatingLog` guarda las entradas en `%AppData%\KBStudio\logs`, unos 1 MB por archivo, 5 archivos.
- El menú del engranaje tiene **Traza HID** (ventana en vivo), un informe de diagnóstico que se puede guardar o copiar,
  y el ajuste **Registro detallado**.
- Privacidad: el texto de las macros, la matriz de teclas y los bytes de datos nunca se guardan salvo con
  **Registro detallado** activado. En los mensajes de error, el texto entre comillas se oculta igual.

### Archivos

La app guarda sus archivos en `%AppData%\KBStudio` (`firmware`, `backups`, `ak992-backups`, `ak992-keymap.json`,
`ak992-macros.json`, `macro-library.json`, `settings.json`, `logs`, `error.log`, y `flash-incomplete.json` mientras una
escritura de firmware no ha terminado). Las escrituras pasan por `DurableFile`. En el primer arranque tras el cambio de
nombre, `AppFiles` traslada `%AppData%\H83Studio` a la carpeta nueva, o sigue usando la antigua si el traslado falla.

---

## H83 Pro

### Datos del hardware

- Producto USB «V83P», VID `0xFFFE`, PID `0x001B`. Raw HID de VIA en la página `0xFF60`, protocolo 12. El teclado no
  está en la lista de VIA; `definition/h83pro.json` es una definición de VIA para él.
- MCU WB32FQ95: 256 KB de flash en `0x08000000` y 36 KB de SRAM. Una página de flash borrada se lee como `0x00`.
- Bootloader ROM en USB `342D:DFA0`, usado por WinUSB con el driver de WestberryTech.
- Tres modos: Bluetooth (tres equipos), 2.4G y batería. QMK `inland/v83p` oficial no tiene código inalámbrico, así que
  sustituir el firmware de fábrica por una compilación oficial lo pierde todo. KBStudio solo parchea la imagen de
  fábrica.
- Un interruptor lateral elige Windows o Mac: capa base 0 = Windows, capa base 2 = Mac; Fn da la capa 1 o la 3.

### Cómo usa KBStudio VIA

`ViaClient` implementa los comandos del protocolo VIA 12 que necesita la app: versión del protocolo, keymap dinámico
(teclas y perilla), búfer de macros, matriz de interruptores para la prueba de teclas, iluminación por el canal
propio 3 de VIA (el menú RGB matrix de fábrica) y el canal propio 0 para el añadido. El búfer de macros solo se escribe
hasta el tamaño útil, así que los bytes que siguen (donde el añadido guarda sus ajustes) nunca se tocan.

El firmware de fábrica no hace caso a la orden de VIA para saltar al bootloader (`0x0B`). Para llegar al bootloader,
asigna `QK_BOOT` a una tecla o usa las vías de recuperación de más abajo.

### El añadido de firmware (v3.4)

El añadido es un pequeño programa en C (`firmware/addon/h83_patch.c`) que se ejecuta dentro del firmware de fábrica
sin modificarlo. Se compila con `arm-none-eabi-gcc -mcpu=cortex-m3 -mthumb -Os -ffreestanding -nostdlib` contra
`vendor.ld`, que da las direcciones de las funciones y la RAM de fábrica que usa. No tiene sección `.data` ni libc. El
binario v3.4 ocupa 2698 bytes; el espacio reservado es de 4 KB.

El firmware de fábrica se analizó de forma estática (desensamblado y comparación de secuencias de bytes con una
compilación oficial de QMK con símbolos). No se ejecutó nada para encontrar estas direcciones. Ver
`docs/factory-re-notes.md`.

#### Ubicación y enganches

- Código en `0x08010000` (flash libre; el código de fábrica termina en `0xBDFC`).
- Variables en 512 bytes del heap sin usar en `0x20006C00`, lejos de la palabra mágica del bootloader en
  `0x20006FFC`. Esta RAM no se pone a cero al arrancar, así que un testigo derivado de la dirección del almacén
  demuestra que la copia se cargó en este encendido.
- Se redirigen dos saltos que ya existían:

| Dirección | Original | Redirigido a | Para qué |
|---|---|---|---|
| `0x08005F04` | el stub débil `via_custom_value_command_kb` (`movs r3,#0xff; strb r3,[r0]; bx lr`) | `h83_via` (`b.w` + `nop`) | Canal propio 0 de VIA |
| `0x080056B6` | `b.w indicators_advanced` al final del estado de dibujo RGB | `h83_paint` | Pintar por tecla |

#### Pintar por pasadas

La tarea RGB de fábrica dibuja los 92 LED en 5 pasadas de 19 LED. Tras cada pasada llama a `indicators_advanced`, que
dibuja los indicadores de fábrica de esa pasada. `h83_paint` lee el número de pasada del mismo bloque de parámetros y
pinta solo los LED de esa pasada, en este orden:

1. Colores por tecla y reacción al pulsar (si los colores por tecla están activos), escalados por el brillo global.
2. El esquema de la capa Fn (si se mantiene una capa por encima de la base).
3. El `indicators_advanced` original, para que los indicadores de fábrica (Bloq Mayús, batería, bloqueo de Win,
   inalámbrico) se sigan dibujando encima.
4. Si el usuario eligió otro estilo, se cambia el indicador de Bloq Mayús (LED 44) y el de batería (LED 75, bajo la
   barra espaciadora). El añadido compara el LED antes y después del paso 3. Solo lo cambia si el código de fábrica
   acaba de dibujarlo en rojo puro (o en negro, la mitad apagada de un parpadeo).

El añadido v1 pintaba los 92 LED en cada pasada. Las pasadas siguientes tapaban entonces los indicadores que el código
de fábrica ya había dibujado. Pintar por pasadas lo corrige.

Las reacciones usan el registro del firmware de fábrica de las 8 últimas pulsaciones: el modo 1 da un destello de un
color en la tecla pulsada, el modo 2 desplaza el tono de la tecla (arcoíris) y el modo 3 dibuja un anillo que crece
desde la tecla pulsada (onda).

#### Almacén en la EEPROM

- El almacén versión 3 está en el offset 1736 de la EEPROM y ocupa 307 de los 312 bytes reservados (de 1736 a 2047).
  Ese espacio es el final de la zona de macros de VIA, así que con el añadido la zona de macros tiene 914 bytes (de 822
  a 1735) en lugar de 1226.
- Estructura: firma `H83` y versión (4 bytes), indicador de activado, reacción (modo, tono, saturación, velocidad),
  92 × HSV, indicador de Bloq Mayús (modo, h, s, v), indicador de batería (modo, h, s, v), modo de capa, nivel de
  atenuación y 4 × HSV de capa.
- Los cambios se aplican en vivo en la RAM. Solo se escriben en la EEPROM con el comando «save» propio de VIA en el
  canal 0.
- Migración en la primera carga: un almacén versión 2 (293 bytes en 1752) lo conserva todo y recibe los ajustes de capa
  por defecto. Un almacén versión 1 (285 bytes en 1760) recibe además los ajustes de indicadores por defecto. Sin
  almacén válido (primer arranque, o tras borrar la EEPROM), los colores por tecla quedan desactivados y todas las teclas
  en blanco.

#### Canal propio 0 de VIA

Los comandos son los de VIA para valores propios: set (`0x07`), get (`0x08`) y save (`0x09`) en el canal 0. Cualquier
otro canal se responde como no atendido, igual que hacía el stub de fábrica. La app usa los mismos números
(`PerKeyValue` en Core).

| Id de valor | Nombre | Sentido | Datos |
|---|---|---|---|
| `0x01` | INFO | get | versión del almacén (3), número de LED (92), activado, tipo `'F'` (parche de fábrica), bytes de macros (alto, bajo), funciones |
| `0x02` | COLORS | get / set | inicio, cantidad (hasta 9) y H, S, V por LED |
| `0x03` | FILL | set | H, S, V para todos los LED |
| `0x04` | ENABLE | set | 0 o 1 |
| `0x05` | REACTION | get / set | modo 0-3 (ninguna, destello, arcoíris, onda), H, S, velocidad |
| `0x06` | INDICATORS | get / set | modo de Bloq Mayús, H, S, V y modo de batería, H, S, V; modo 0 = rojo de fábrica, 1 = color propio, 2 = oculto |
| `0x07` | LAYERS | get / set | `layer_mode`, atenuación y H, S, V de las capas 0-3 |
| `0x08` | STATE | get | `layer_state`, `default_layer_state` (capas mantenidas e interruptor Win/Mac) |
| `0x7E` | PEEK | get | lectura de SRAM; solo se compila con `-DH83_DIAG`, no está en el binario publicado |
| `0x7F` | BOOTLOADER | set | la palabra `BOOT`; salta al bootloader (KBStudio 0.11.0 no la envía) |

Las peticiones set mal formadas (LED fuera de rango, modos desconocidos) se rechazan y no cambian nada.

**Byte de funciones de INFO** (byte 6): bit 0 = admite color según la función (`layer_mode` 2). El añadido v3.1 deja
este byte como lo envió el PC (0). La app lo lee para decidir si ofrece el modo «según la función».

**`layer_mode`**:

- 0: desactivado.
- 1: mientras se mantiene una capa por encima de la base, las teclas que hacen algo en esa capa toman el color de la
  capa. Las demás se atenúan.
- 2: esas mismas teclas toman un color fijo según el tipo de función de su keycode (añadido 3.2 y posteriores).

Una tecla «hace algo» cuando su keycode en la capa mantenida no es `KC_NO` ni `KC_TRNS`.

#### Paleta del color según la función (`layer_mode` 2)

El color va con saturación completa y el brillo global. Los tonos están en la escala 0-255 de QMK. La tabla es
`key_type_hs` en el añadido y debe coincidir con `PerKeyEditor.LayerTypeColors` en la app.

| Tipo de keycode | Color | Tono |
|---|---|---|
| Todo lo demás (letras, teclas F, navegación) | blanco | (saturación 0) |
| Multimedia y sistema (volumen, reproducción, brillo de pantalla) | verde | 85 |
| Teclas de ratón | amarillo | 43 |
| Atajos con modificadores, mod-tap, modificadores one-shot | naranja | 21 |
| Teclas de capa (MO, TG, TO, LT, LM, DF, OSL, TT) | violeta | 191 |
| Macros | magenta | 213 |
| Iluminación | cian | 128 |
| Teclas de fábrica (Bluetooth, 2.4G, batería) | azul | 160 |
| Bootloader, reinicio, depuración, borrar EEPROM | rojo | 0 |

### Escritura nativa de firmware por WinUSB

La pestaña Firmware sustituye a la herramienta de línea de comandos de WestberryTech. `Wb32Bootloader` es una
adaptación del protocolo que usa `wb32-dfu-updater` (Apache-2.0). Trabaja en páginas de 256 bytes y nunca toca la
protección de lectura, los option bytes ni el borrado completo del chip. El driver del modo de carga se instala desde
`Drivers\wb32`, junto al ejecutable.

Medidas de seguridad, tal como están en `FirmwarePanel` y `Wb32Bootloader`:

- **Comprobación de la imagen**: solo se escribe una imagen de confianza y compatible: su tamaño cabe, el puntero de
  pila y los vectores son válidos, y se identifica como este teclado (USB `FFFE:001B` y «V83P»). Que falte la interfaz
  raw HID es solo un aviso. El SHA256 de la imagen de fábrica está en la lista de imágenes conocidas.
- **Comprobación del dispositivo**: el chip debe responder como WB32FQ95. Su firmware actual debe identificarse como
  este teclado, o ser una escritura a medias entre el respaldo y el destino del diario. En cualquier otro caso el
  usuario tiene que escribir `H83`.
- **Antes de cambiar nada**: se lee la memoria dos veces y las dos lecturas deben coincidir. Se guarda un respaldo
  duradero de la memoria actual y se vuelve a leer del disco. Una autoprueba borra, programa, verifica y restaura una
  página vacía fuera del firmware. Se escribe un diario con hashes.
- **La escritura**: solo se escriben las páginas que cambian. La página 0 (la tabla de vectores) se borra primero y se
  programa la última. Cada página se borra, se programa y se vuelve a leer, con hasta 3 intentos y resincronización
  entre ellos. Al final se verifica toda la memoria.
- **Escrituras interrumpidas**: mientras existe un diario, la app no ofrece salir del modo de carga. Ofrece reintentar,
  restaurar la copia anterior o comprobar la memoria. El diario solo se borra cuando una lectura demuestra que la
  memoria tiene el destino o el respaldo.
- **Salir del modo de carga**: la app lee antes la memoria y se niega a arrancar nada que no sea un firmware válido para
  este teclado.
- **Entorno**: durante la escritura el PC no entra en suspensión y se retiene el apagado. Solo una instancia puede
  escribir a la vez.
- **Instalación del driver**: el script con permisos de administrador copia el paquete del driver en una carpeta nueva
  en la que solo pueden escribir Administradores y SYSTEM, y comprueba allí su SHA256 antes de instalarlo.
- **Respaldos**: entrar en modo de carga desde la app guarda antes un respaldo de la configuración.

### Recuperación

- **Esc pulsada al conectar**: el bootmagic del firmware de fábrica salta al bootloader y **borra la EEPROM** (teclas,
  macros y el almacén del añadido). Funciona mientras el firmware arranque lo bastante para leer la matriz.
- **Contacto BOOT**: bajo la tecla espaciadora. Quita solo esa tecla (no hace falta abrir la carcasa) y puentea el
  contacto mientras conectas el cable.
- En modo de carga, escribe la imagen de fábrica que guardaste de tu teclado.

---

## AJAZZ AK992

### Resumen del protocolo

El protocolo se obtuvo por análisis estático del programa de configuración del fabricante y de sus archivos de datos,
y después se comprobó con sondas de solo lectura y unas pocas escrituras en un teclado real. Las notas completas están
en `docs/ak992-protocol.md`.

- USB `320F:50C2`, fabricante «Telink». No hay interfaz VIA.
- Los comandos van por la interfaz MI_01, colección COL04 (página de fabricante `0xFF1C`, uso `0x92`), en informes de
  64 bytes con report ID `0x04`.
- **Trama**: byte 0 = report ID; bytes 1-2 = checksum; byte 3 = comando; byte 4 = longitud de los datos de este bloque;
  bytes 5-6 = offset (little-endian); byte 7 = 0; bytes 8-63 = datos.
- **Checksum**: la suma sin signo de 16 bits de los bytes 3 a 63, guardada en little-endian en los bytes 1-2.
- **Respuesta**: repite la cabecera de la petición; los datos empiezan en el byte 8. Un estado `0xFF` o `0xFE` en el
  byte 7 es un error.
- Las transferencias largas van en bloques de 56 bytes. La mayoría de las escrituras van dentro de una sesión: `0x01`
  (inicio) … `0x02` (fin).
- **Info** (`0x03`): 128 posiciones de tecla y 24 × 128 = 3072 bytes de espacio para macros.

### Lista de comandos permitidos

`Ak992Protocol.BuildPacket` rechaza cualquier comando que no esté en `AllowedCommands`:

| Comando | Uso |
|---|---|
| `0x01` / `0x02` | inicio / fin de una sesión de escritura |
| `0x03` | información del dispositivo |
| `0x05` / `0x06` | leer / escribir el registro de iluminación y sistema |
| `0x07` / `0x09` | leer / escribir el keymap |
| `0x0A` / `0x0B` | leer / escribir los colores por tecla |
| `0x15` | escribir el bloque de macros |
| `0x1B` | leer un byte por posición de tecla (significado poco claro) |
| `0x1A` | leer el registro de estado de 6 bytes; solo se permite como lectura de 6 bytes en el offset 0 |

**Nunca se envían**: `0x0D` (restaurar valores de fábrica: borra teclas, luces y macros), `0x17` (el programa del
fabricante solo lo usa para su ratón) y `0x1C` (significado desconocido). Faltan a propósito en la lista. El paquete del
fabricante incluye además un actualizador de firmware cuyo nombre corresponde a otro chip; KBStudio nunca lo ejecuta.

### La app guarda sus propias copias

El teclado no permite leer lo que se escribió:

- El comando `0x07` siempre devuelve el keymap de fábrica, nunca lo que escribió `0x09`.
- Las macros no se pueden leer.

Por eso KBStudio guarda las últimas teclas y macros que escribió en `%AppData%\KBStudio\ak992-keymap.json` y
`ak992-macros.json`. Esos archivos son la única copia de esa configuración en el PC. Haz copia con la pestaña
Respaldo (`.kbs`).

### Keymap

- 3 bytes por posición: `[tipo, b1, b2]`. Se escribe con `0x01`, después `0x09` en bloques de 56 bytes y después
  `0x02`.
- `Ak992Layout` relaciona las 99 teclas físicas con sus posiciones. Se sacó de la skin del programa del fabricante, y
  las posiciones del dibujo siguen el dibujo de líneas del manual. La perilla de volumen no forma parte del keymap.
- Tipos que escribe la app: `0x20` tecla de teclado (b1 = máscara de modificadores, b2 = uso HID), `0x30` multimedia
  (uso Consumer), `0x10` botón del ratón, `0x40` sistema (apagar, suspender, despertar), `0x70` / `0x71` macro.
- Modos de la tecla de macro: `70 i 00` se ejecuta una vez; `70 i 03` se repite mientras se mantiene; `71 i N` se
  ejecuta N veces.
- El protocolo no tiene campo de capa. Las combinaciones con Fn están en el firmware y no se pueden editar.

### Registro de iluminación

- 29 bytes (`0x1D`) por perfil, en el offset `perfil × 0x1D`. El byte 0 de la zona es el perfil activo.
- Se lee con `0x05` (sin sesión). Refleja el estado en vivo, incluidos los cambios hechos con Fn en el teclado.
- Se escribe con `0x01`, `0x06`, `0x02`; la app agrupa las escrituras con una espera de 250 ms.
- La app edita los bytes 1-8 (modo, brillo 0-4, velocidad 0-4 guardada invertida, dirección, arcoíris, R, G, B), el
  byte `0x19` (grupo de colores propio) y los dos indicadores de sistema de más abajo. Los demás bytes se escriben tal
  como se leyeron.
- El selector de color se oculta en los modos que usan sus propios colores. La velocidad y la dirección solo aparecen
  en los modos que las usan.

### Grupos de colores por tecla

- Tres grupos (en el teclado: Fn+1/2/3), cada uno con un RGB por cada posición del keymap. Los grupos están a `0x180`
  bytes uno de otro.
- Se leen con `0x0A` y se escriben con `0x0B`, sin sesión `0x01`/`0x02`, igual que el programa del fabricante.
- Los grupos se ven en el modo propio `0x13`. El teclado carga el grupo solo al **entrar** en ese modo. Para cambiar de
  grupo, la app escribe primero el efecto anterior y después el modo `0x13` con el grupo nuevo.

### Bloque de macros

- Un único bloque, escrito desde el offset 0 con `0x15` dentro de una sesión `0x01`/`0x02`; 16 posiciones de macro en
  KBStudio.
- Cabecera: firma `AA 55`, longitud total, número de macros, bytes reservados y un offset por macro.
- Cada macro: número de eventos, dos bytes reservados (se escriben a 0) y eventos de 4 bytes: retardo de 16 bits en
  ms, tipo (más `0x80` para «pulsar») y código. Tipo `0x0A` = tecla (uso HID), `0x09` = máscara de modificadores.
- `Ak992Macros` compila el texto de la macro: caracteres de la distribución US, teclas y modificadores. La pausa mínima
  entre eventos se puede ajustar de 1 a 255 ms (10 ms por defecto). Los bloques «Esperar» se respetan.
- Los clics de ratón dentro de las macros (0.11.0): tipo 1 (más 0x80 al pulsar) con la máscara del botón como código.
  Verificado en el teclado el 8/12/2026.

### Indicadores de sistema y batería (0.11.0)

- **Bloqueo de la tecla Windows**: byte `0x15` del registro de iluminación (`WinFlag`).
- **Modo Mac**: byte `0x1B` del registro de iluminación (`MacMode`). Es un offset dentro del registro, no el comando
  `0x1B`.
- Los dos usan **0x00 = desactivado y 0xFF = activado** (verificado el 8/12/2026: Fn+Win izquierda y Fn+A/Fn+S los
  cambian, y al escribirlos desde la app la tecla Windows se bloquea al momento y el teclado lo conserva). El byte
  `0x14` vale 0xFF en todos los estados. Si el teclado devuelve otro valor, la app lo muestra como desconocido y no lo
  toca.
- **Batería** (experimental): el comando `0x1A` devuelve un registro de 6 bytes; por cable se leyó `64 02 00 00 00 00`.
  KBStudio muestra el byte 0 (0x64 = 100) como nivel de batería. El byte 1 (2) es probablemente el modo de conexión.
  El indicador de batería del propio teclado (Fn+Retroceso) no muestra nada por cable, así que el nivel aún no está
  contrastado.

---

## Funciones de la 0.11.0

La versión 0.11.0 añadió once mejoras más deshacer. Los códigos remiten a `docs/ideas-consolidado.md`.

| Código | Función | Teclados |
|---|---|---|
| C2 | **Deshacer, rehacer y «Revertir todo»** para teclas (y la perilla del H83), colores por tecla y macros guardadas. `UndoStack` guarda instantáneas completas de un área con una etiqueta por paso. Los cambios rápidos sobre lo mismo (por ejemplo arrastrar un color) se juntan en un paso dentro de 2 s. Un paso pasa al otro historial solo cuando la escritura en el teclado ha salido bien. | ambos |
| C3 | **Una ventana por teclado** (`KeyboardLock`). | ambos |
| C8 | **Diagnóstico**: registro rotativo, informe para guardar o copiar, traza HID en vivo y ajuste «Registro detallado». | ambos |
| C6 | **Pestaña Respaldo del AK992** y el formato común `.kbs`: un sobre JSON con versión (`kbstudio-backup`, versión 1, modelo `h83pro` o `ak992`). Se rechazan los archivos de otro modelo, de versiones más nuevas o con datos mal formados. | ambos |
| C20 | **Importar y exportar JSON de VIA**: capas, perilla y macros. El archivo de VIA no tiene colores por tecla. Las macros importadas se muestran para revisarlas antes de restaurar. | H83 |
| C10 | **Botones del ratón** (tipo `0x10`) y **teclas de sistema** (tipo `0x40`) en el selector de teclas. | AK992 |
| C14 | **Búsqueda en el selector de teclas** (español e inglés, sin importar tildes). | ambos |
| C15 | **Biblioteca de macros** (`.kbmacros`, común a los dos teclados), «Usado X de Y bytes», pausa mínima ajustable y clics de ratón en las macros del AK992. | ambos |
| C1 | **Sección Sistema** en Iluminación: bloqueo de la tecla Windows (`0x15`) y modo Mac (`0x1B`). | AK992 |
| C13 | **Nivel de batería** en la barra de estado, solo lectura con `0x1A` (experimental). | AK992 |
| C21 | **Estadísticas de la prueba de teclas** (`KeyTestSession`): teclas sin probar, rebotes con umbral ajustable (5-100 ms), teclas pulsadas a la vez ahora y como máximo. | ambos |
| — | **Color según la función** para el resaltado con Fn (`layer_mode` 2). Necesita el añadido 3.2 o posterior; se recomienda 3.4. | H83 |

Los respaldos importados de otro PC se revisan antes de restaurarlos: la app enumera cada macro no vacía y cada tecla
que ejecuta una macro, entra en el bootloader o borra los ajustes del teclado.

---

## Pruebas

- **App**: 311 pruebas unitarias en `tests/H83Studio.Core.Tests` (xUnit). Cubren las codificaciones de VIA y del
  AK992, los keycodes y la búsqueda del selector, las macros y su biblioteca, los datos por tecla, los respaldos y los
  formatos de archivo, la comprobación de imágenes de firmware, los contadores de la prueba de teclas, deshacer y el
  diagnóstico. Se ejecutan con `dotnet test tests/H83Studio.Core.Tests`.
- **Añadido**: `firmware/addon/host_test.c` compila `h83_patch.c` en el PC con funciones de fábrica simuladas, un
  driver de LED simulado, un keymap simulado y una EEPROM simulada. Ejecuta 71 comprobaciones, que cubren:
  - pintar por pasadas y los indicadores de fábrica dibujados encima;
  - las reacciones y los estilos de los indicadores;
  - los dos modos de capa y la paleta del color según la función;
  - el protocolo del canal propio 0 y sus rechazos;
  - guardar y volver a cargar, y las migraciones desde los almacenes versión 1 y 2.

  Se compila con cualquier compilador de C del PC, por ejemplo `cc host_test.c -o host_test`.
- **En los teclados**: la mayoría de las funciones se comprobaron también a mano en teclados reales. Las que no, se
  enumeran en la sección siguiente.
- **Integración continua**: GitHub Actions se ejecuta en cada push y pull request.
  - `ci.yml` compila la solución tratando los avisos como errores y pasa las pruebas unitarias en Windows.
  - `firmware.yml` pasa el banco de pruebas en el host y compila el añadido con la toolchain de Arm (14.2.Rel1),
    dentro del límite de 4 KB.
  - `release.yml` publica el paquete win-x64 para una etiqueta `vX.Y.Z` y lo adjunta a la GitHub Release.

---

## Limitaciones conocidas y puntos sin verificar

- **«Crear respaldo» en el AK992**: se informó una vez que no guardaba nada; el 8/12/2026 no se pudo reproducir (el
  respaldo se guarda y aparece en la lista). El panel ahora registra y muestra cualquier excepción. Ojo: «Exportar
  estado actual…» solo escribe un archivo `.kbs` y no añade nada a la lista.
- **AK992, sin probar en el teclado**: los tipos de tecla de sistema (apagar, suspender, despertar) y el nivel de batería
  leído sin cable. Las teclas de ratón y los pasos de ratón en las macros se verificaron el 8/12/2026.
- **Tecla Fn del AK992**: no envía nada por sí sola, así que la prueba de teclas no puede mostrarla, y la capa Fn no se
  puede editar.
- **Rebotes en la prueba de teclas del H83**: la app consulta la matriz por VIA cada 40 ms, así que no puede ver rebotes
  más cortos.
- **Vista del H83 en modo de carga**: la ventana que muestra solo la pestaña Firmware mientras el teclado está en modo
  de carga no se ha comprobado en vivo.
- **Importar JSON de VIA**: se escribió a partir del formato y no se ha probado con un archivo guardado por el propio
  VIA. Huecos conocidos: cómo escapa VIA las llaves literales en las macros, los caracteres fuera del ASCII imprimible y
  los nombres de keycode más nuevos que el catálogo de la app. Si la app no entiende una macro o una tecla, rechaza el
  archivo entero en lugar de descartarla.
- **Comando de bootloader del añadido**: el añadido responde a `0x7F` «BOOT», pero el botón «Entrar en modo de carga»
  de la app envía el `0x0B` de VIA, que el firmware de fábrica ignora. Usa una tecla `QK_BOOT`.
- **Versión del firmware de fábrica**: `make_image.py` solo acepta una imagen de fábrica (SHA256 `1cce12b4…bda6`). Otras
  versiones de fábrica no están soportadas.
- **Dos instancias**: dos copias de la app sobre un mismo H83 se estropeaban las respuestas. La 0.11.0 lo impide con el
  bloqueo por teclado, pero otros programas (VIA web, el programa del fabricante) aún pueden interferir mientras
  KBStudio está abierto.

---

## Historia del proyecto

1. **H83 Studio**: sustituto nativo de VIA en WPF para el H83 Pro: teclas, iluminación, macros con editor por bloques y
   grabador, prueba de teclas, respaldos y escritura nativa de firmware por WinUSB. Después hubo una revisión
   independiente (seguridad, rendimiento, simplificación); el informe es `docs/analysis-2026-12-06.md`.
2. **Añadido v1**: colores por tecla y reacciones al pulsar, sobre el firmware de fábrica. Pintaba todos los LED en cada
   pasada, lo que tapaba los indicadores de fábrica.
3. **Añadido v2**: estilos de los indicadores de Bloq Mayús y batería (almacén trasladado, con migración desde v1).
4. **Añadido v3 / v3.1**: esquema de colores de la capa Fn, aviso del estado Win/Mac y pintar por pasadas (almacén v3 en
   1736, con migración desde v1 y v2).
5. **Añadido v3.2**: color según la función (`layer_mode` 2) y el byte de funciones de INFO. Sin cambios en el almacén.
6. **Añadido v3.3**: teclas de capa en violeta y teclas de iluminación en cian.
7. **Añadido v3.4**: las teclas de iluminación siempre se resaltan. Las versiones 3.2 y 3.3 ocultaban las teclas de
   efecto, tono, saturación y velocidad con los colores por tecla activos; la v3.4 quita esa regla.
8. **Cambio de nombre a KBStudio**: nuevo nombre del ejecutable, título de la ventana y textos. Los datos pasan a
   `%AppData%\KBStudio`.
9. **Soporte del AJAZZ AK992**: la ventana adaptable y después las pestañas Teclas, Iluminación, Colores por tecla y
   Macros, cada una comprobada en el teclado real.
10. **0.10.0**: inglés, temas claro y oscuro, el AK992 dibujado según el manual, la prueba de teclas del AK992, leyenda y
    registro de pulsaciones en la prueba de teclas, y menús del botón derecho en las teclas.
11. **0.11.0**: las once mejoras y deshacer descritos arriba.

---

## Otros documentos

- `docs/factory-re-notes.md`: direcciones encontradas en el firmware de fábrica del H83 y el diseño original del parche
  (en inglés).
- `docs/ak992-protocol.md`: las notas completas del protocolo del AK992.
- `docs/analysis-2026-12-06.md`: el informe de la revisión independiente.
- `docs/ideas-consolidado.md`: la revisión de ideas de funciones con la decisión sobre cada una.
