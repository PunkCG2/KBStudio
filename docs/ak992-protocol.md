# AK992 (VID 0x320F / PID 0x50C2) – Protocolo HID de configuración

Fuente: análisis **estático** de `AK992 RGB Keyboard.exe` (x86, MFC + DuiLib, PDB `NeoUsb.pdb`, SHA-256 `4c5977345e38d3a4289d6704cacedf15bf4a4a35289d261db89db97b4cdb8332`) con Ghidra 12.2 (vía REA), más los datos `DefaultData\*.json` y `Skin\XML\*.xml`. No se ejecutó nada ni se envió nada al teclado.

Leyenda de confianza:
- **[O]** observado directamente en código/datos (dirección indicada).
- **[I]** inferido (razonable, pero no verificado; requiere captura o sonda).

Las direcciones son VA del exe (base 0x400000).

---

## 1. Selección de dispositivo e interfaz

### 1.1 Tabla de dispositivos soportados [O]

Inicializada en `FUN_004028b0` (tabla global en `0x71eeb0`, entradas de 0x9c bytes) y comparada en `FUN_0045e830` / `FUN_0045ea60` (VID, PID, MI, COL, UsagePage, Usage). Campos (u16): `VID, PID, MI, COL, tipoDispositivo, ?, ?, UsagePage, Usage, ?, ?`.

| VID | PID | MI | COL | Tipo | UsagePage / Usage | Papel |
|---|---|---|---|---|---|---|
| 0x320F | **0x50C2** | 1 | **4** | 1 (teclado cableado) | **0xFF1C / 0x92** | canal de comandos |
| 0x320F | **0x50C2** | 1 | **3** | 1 | 0x000C / 0x0001 | canal de eventos (notificaciones) |
| 0x320F | 0x50C3 | 1 | 4 / 3 | 9 (receptor 2.4G del teclado) | igual | igual |
| 0x320F | 0x221C / 0x221D | 1 | 4 / 3 | 2 / 6 | igual | ratón cableado / receptor |
| 0x320F | 0x1004 | 1 | 4 / 3 | 3 | igual | alfombrilla (MousePad) |
| 0x0C76 | 0x1630 | 3 | – | 7 | 0x000C / 0x0001 | auriculares ("HD") |

- El MI y el COL se extraen de la ruta del dispositivo con `StrStrIW(path, "&mi_")` y `"&col"` (`FUN_004b7bc0`) [O].
- Para nuestro teclado: **comandos por `MI_01&COL04` (vendor 0xFF1C, usage 0x92)**; **eventos por `MI_01&COL03` (Consumer)**. La colección `COL05` (página 0x0001 usage 0x00, 33 bytes) **no aparece en la tabla**: la app no la usa [O].
- Apertura: `CreateFileW` con GENERIC_READ|GENERIC_WRITE, FILE_SHARE_READ|WRITE, OPEN_EXISTING, `FILE_FLAG_OVERLAPPED` (`FUN_004b8630`) [O]. Enumeración con SetupDi + `HidD_GetHidGuid` (`FUN_004b79c0`), caps con `HidD_GetPreparsedData`/`HidP_GetCaps` (`FUN_004b7bc0`) [O].
- Modo cableado vs inalámbrico (`FUN_0047d770`) [O]:
  - modo 1 (cableado, tipo 1): **tamaño de bloque de datos 0x38 (56)**, timeout 1000 ms.
  - modo 2 (receptor, tipos 6/9): bloque 0x18 (24), timeout 5000 ms, y antes de cada operación se sondea con el comando 0xAA.

### 1.2 Transporte [O]

- **Escritura: `WriteFile` (overlapped) de 64 bytes** en el handle de COL04 (`FUN_004b8840`). No usa `HidD_SetOutputReport` para el teclado.
- **Lectura: `ReadFile` (overlapped) de 64 bytes** (`FUN_004b8780`), `WaitForMultipleObjects` con timeout 1000/5000 ms; si vence → `CancelIo`.
- Transacción (`FUN_0047a0f0`, versión sin log `FUN_0047abd0`): escribe 64 bytes, luego lee hasta **2 veces** hasta que `resp[3] == req[3]` (eco del comando). En modo inalámbrico, `resp[3]==0xAA` aborta con -0x65.
- Hay una variante sin comprobación de eco (`FUN_0047ae00`), usada solo por el comando 0x0D.
- Todas las transacciones se serializan con una `CRITICAL_SECTION` (`FUN_00476c80`).
- `HidD_SetOutputReport` solo se usa en `FUN_00488eb0` (clase genérica `Device`, report ID 0xFF, 17 bytes) — **no pertenece al teclado**.

---

## 2. Formato de trama (64 bytes, report ID 0x04)

Construcción idéntica en todas las funciones `FUN_0047af20 … FUN_0047d4e0` [O]:

| Byte | Contenido |
|---|---|
| 0 | **0x04** = Report ID |
| 1 | checksum, byte bajo |
| 2 | checksum, byte alto |
| 3 | **comando** |
| 4 | longitud de datos de este bloque (≤ 0x38 cableado, ≤ 0x18 inalámbrico) |
| 5 | offset, byte bajo |
| 6 | offset, byte alto |
| 7 | 0x00 (en la petición siempre 0) |
| 8..63 | datos (escritura) o ceros (lectura) |

**Checksum [O]:** suma aritmética sin signo de los bytes **3 a 63 inclusive** (61 bytes), guardada como u16 little-endian en los bytes 1–2. Se calcula después de copiar los datos. No hay XOR ni CRC.

```csharp
ushort sum = 0; for (int i = 3; i < 64; i++) sum += buf[i];
buf[1] = (byte)sum; buf[2] = (byte)(sum >> 8);
```

**Respuesta [O]:** 64 bytes por la misma colección (byte 0 = report ID). `resp[3]` = eco del comando; `resp[7]` = estado: **0xFF o 0xFE = error** (se aborta el bucle); datos leídos en `resp[8..]`. La app **no verifica el checksum de la respuesta** [O].

**Transferencias largas [O]:** se trocean en bloques de `chunk` (0x38) bytes; `byte4` = tamaño del bloque, `byte5-6` = offset acumulado (en algunos comandos más un offset base, ver tabla). Se aborta al primer error.

**Envoltura de sesión [O]:** casi todas las operaciones de configuración van entre `0x01` (inicio) y `0x02` (fin). `0x02` va precedido de `Sleep(10)`. Ejemplo de lectura completa (`FUN_00492c20`): `01 → 03 → 07 → 1B → 02`. Escritura de keymap (`FUN_004937c0`): `01 → 09… → 02`. Escritura de iluminación (`FUN_00494a40`): `01 → 06 → 02`. Excepciones: `05` (lectura de iluminación) y `0A/0B/12` se envían sin envoltura.

---

## 3. Comandos

Primitivas en la clase `CEevisionUSBDevice` (rango 0x47a000–0x47d800); llamadas del teclado desde `CEevisionKeyboardDevice` (rango 0x4905f0–0x4a2690).

| Cmd | Primitiva | Dir. | Datos / offset | Uso en el teclado | Conf. |
|---|---|---|---|---|---|
| 0x01 | `FUN_0047af20` | – | sin datos | inicio de sesión de configuración | [O] trama; [I] semántica |
| 0x02 | `FUN_0047b130` | – | sin datos, `Sleep(10)` antes | fin de sesión / aplicar-guardar | [O] trama; [I] semántica |
| 0x03 | `FUN_0047b560` | lectura | 0x22 bytes, offset 0 | info del dispositivo (ver 3.1) | [O] |
| 0x05 | `FUN_0047cf90` | lectura | len, offset = base | lectura del bloque de iluminación/sistema (ver 3.3) | [O] |
| 0x06 | `FUN_0047cd10` | escritura | len, offset = base | escritura del bloque de iluminación/sistema | [O] |
| 0x07 | `FUN_0047bfd0` | lectura | `nTeclas*3` bytes desde 0 | lectura de keymap | [O] |
| 0x09 | `FUN_0047b840` | escritura | `nTeclas*3` bytes desde 0 | escritura de keymap | [O] |
| 0x0A | `FUN_0047c520` | lectura | len, offset = `grupo*0x180 + i` | lectura de colores por tecla (modo custom) | [O] |
| 0x0B | `FUN_0047c7c0` | escritura | len, offset = `grupo*0x180 + i` | escritura de colores por tecla (modo custom) | [O] |
| 0x0D | `FUN_0047d220` | – | sin datos, sin comprobar eco | **restaurar valores de fábrica** | [O] (texto UI "Reset to default settings?") |
| 0x12 | `FUN_0047ca60` | escritura | 0x17A bytes (126×RGB) | colores en tiempo real (modos audio/captura de pantalla) | [O] trama; [I] volátil |
| 0x15 | `FUN_0047bb00` | escritura | blob de macros desde 0 | subida de macros (ver 3.5) | [O] |
| 0x17 | `FUN_0047bd90` | escritura | bloques fijos de 0x38 | solo lo usa el ratón (`FUN_004a77f0`) | [O]; no usar |
| 0x1A | `FUN_0047d2f0` | lectura | 6 bytes, offset 0 | estado (inalámbrico; se envía `resp[8+4]` a la UI con WM 0xD01, ¿batería?). Por cable el 8/12/2026 devolvió `64 02 00 00 00 00`: byte 0 = 0x64 (¿100 % batería?), byte 1 = 2 (¿modo cable?); `resp[8+4]` = 0 | [O] trama; [I] semántica |
| 0x1B | `FUN_0047c270` | lectura | `nTeclas` bytes desde 0 | 1 byte por slot de tecla (¿índice de LED?) | [O] trama; [I] semántica |
| 0x1C | `FUN_0047b350` | – | sin datos | se envía al cambiar el interruptor global de luces / eventos de energía (`FUN_004b6560`, `FUN_0045d640`) | [I] |
| 0xAA | `FUN_0047d4e0` | – | sin datos | solo en modo receptor: "¿teclado conectado?" → OK si `resp[8]==0xFF` | [O] |

### 3.1 Info del dispositivo (cmd 0x03) [O parcial]

Respuesta de 0x22 bytes guardada en `this+0x1534`:
- byte 5 = **número de slots de tecla** (`nTeclas`); el keymap mide `nTeclas*3` bytes (máx. 0x200) (`FUN_0047d740`, `FUN_00492c20`).
- byte 6 = capacidad de macros en unidades de 128 bytes (`FUN_00493dc0`: error si `capacidad*0x80 < tamañoBlob`).
- bytes 0–4, 7–0x21: desconocidos (posible versión de firmware) [I].

Paquete exacto: `04 25 00 03 22 00 00 00` + 56×`00`.

**Resultado real (sonda del 2026-12-06, teclado por cable, sin `01`/`02`):**

```
TX 04 25 00 03 22 00 00 00 …
RX 04 25 00 03 22 00 00 00 | AA 55 00 00 06 80 18 00 02 00 … 00 0F 32 00 50 00 02 00 00 00 00 01 02 03
```

- La respuesta repite la cabecera de la petición (incluido el checksum) y los datos empiezan en `resp[8]`. Confirmado [O].
- El teclado responde **sin** sesión `01`/`02`. Confirmado [O].
- dato[0..1] = `AA 55`, posiblemente una firma.
- dato[4] = `06`, desconocido; ¿versión?
- dato[5] = `0x80` = **128 slots de tecla**. La tabla de la app tiene 126.
- dato[6] = `0x18` = 24 × 128 = **3072 bytes de macros**.
- dato[8] = `02`, desconocido; ¿número de perfiles o modo?
- dato[21..22] = `0F 32` = VID 0x320F en little-endian. dato[23..24] = `00 50`; ¿PID base 0x5000?
- dato[26] = `02`, dato[31..33] = `01 02 03`: desconocidos.

**Sonda `05` (1 byte en offset 0):** `RX 04 06 00 05 01 00 00 00 | 00 …`. El eco es correcto, y el dato 0 indica perfil activo 0 [I].

### 3.2 Keymap (cmd 0x07 / 0x09) [O]

- 3 bytes por slot: `[tipo, b1, b2]`. En la app se guardan como `Assignment = tipo<<16 | b1<<8 | b2` (`Keyboard.json`).
- Ningún byte de la trama indica capa ni perfil (byte 7 = 0): el keymap se aplica a la configuración activa del firmware [I].
- Codificación (tablas en `0x6c8d98…0x6c9240`, descriptor en `FUN_0049fb60`):

| tipo | significado | b1 | b2 |
|---|---|---|---|
| 0x20 (o 0x00) | tecla de teclado | máscara de modificadores (01 LCtrl, 02 LShift, 04 LAlt, 08 LWin, 10 RCtrl, 20 RShift, 40 RAlt, 80 RWin) | usage HID (página 0x07) |
| 0x30 | multimedia (Consumer) | usage, byte bajo | usage, byte alto |
| 0x40 | sistema | 01 apagar, 02 suspender, 04 despertar | 0 |
| 0x10 | botón de ratón | 01 izq., 02 der., 04 central, 08 atrás, 10 adelante | 0 |
| 0x11 / 0x12 | rueda / desplazamiento del ratón | ? | bit 7 = sentido |
| 0x13 | DPI | 01 +, 02 −, 03 ciclo | 0 |
| 0x14 | disparo ("fire") | 0x50 | 0x02 |
| 0x70 / 0x71 | macro (`'p'` / `'q'`) | índice de macro | modo de repetición [I] |
| 0xA0 | función especial del firmware | 01 = Fn; 1B, 24, 02, 00 vistos | – |
| 0xD0 | 0xA2 + n (1..5) | – | teclas M1..M5 por defecto [I] |
| 0x16, 0x21, 0x22, 0x23, 0x50, 0x60, 0xB0, 0xC0 | existen en el descriptor; semántica no resuelta | | |

Usages Consumer usados (orden del combo "multimedia"): 0x0183 reproductor, 0x00CD play/pausa, 0x00B7 stop, 0x00B6 anterior, 0x00B5 siguiente, 0x00EA vol−, 0x00E9 vol+, 0x00E2 silencio, 0x0223 web inicio, 0x0227 recargar, 0x0226 detener, 0x0224 atrás, 0x0225 adelante, 0x022A favoritos, 0x0221 buscar, 0x0194 Mi PC, 0x0192 calculadora, 0x018A correo [O].

Antes de escribir, la app parte del keymap leído (cmd 0x07, copia en `this+0x1cb8`) y solo sobrescribe los slots mapeados (`FUN_004937c0`) [O]. **Recomendación:** hacer siempre leer→modificar→escribir el buffer completo.

### 3.3 Bloque de iluminación y sistema (cmd 0x05 / 0x06) [O]

Registro de **0x1D (29) bytes por perfil**, offset `perfil*0x1D` (`FUN_00494a40` escritura, `FUN_00492d90` lectura). Lectura de la app: primero lee 1 byte en offset 0 (= **perfil activo**), luego 29 bytes en `perfilActivo*0x1D`.

| off | campo (nombre en JSON) |
|---|---|
| 0x00 | índice de perfil (activo) |
| 0x01 | modo de luz (código de firmware; ver tabla abajo). 0xFE = modo controlado por el host (audio/captura) |
| 0x02 | brillo (`Light`, 0..4) |
| 0x03 | velocidad **invertida**: `4 − Speed` (Speed 0..4) |
| 0x04 | dirección / variante (`Fx`) |
| 0x05 | multicolor (`MultiColor`, 0/1) |
| 0x06..0x08 | R, G, B |
| 0x09..0x0F | 0 |
| 0x10 | 0 |
| 0x11 | (lo reporta el evento 0x11xx; la app escribe 0) [I] |
| 0x12 | `ZZCCLedMode` |
| 0x13 | `WFlag` (¿intercambio WASD/flechas?) |
| 0x14 | `Key6Flag` (6KRO/NKRO); leído 0xFF en todos los estados [O 8/12/2026] |
| 0x15 | `WinFlag` (bloqueo de Win): 0x00 desbloqueada, 0xFF bloqueada; escribible con 06 [verificado 8/12/2026] |
| 0x16 | `PollingRate` |
| 0x17, 0x18, 0x1A | 0 |
| 0x19 | `CustomGroup` (grupo de colores custom activo) |
| 0x1B | `MacMode`: 0x00 Windows, 0xFF Mac (Fn+S / Fn+A); escribible con 06 [verificado 8/12/2026] |
| 0x1C | `Wheel` |

Códigos de modo (`default_light.json`, grupo 0 = teclado; la UI guarda el índice y la app envía `value`) [O]:
1 wave, 2 cloud, 3 vortex, 4 mix_color, 5 breath, 6 static, 7 reaction, 8 stone, 9 traverse, 10 stars, 11 firework_open, 12 roll, 13 wave_bar, 14 cartoon, 15 rain, 16 scan, 17 zzcc, 18 speed, **19 (0x13) custom** (colores por tecla), 0x1D audio y 0x1E captura de color → se envían como **0xFE** (`FUN_00494a40`). Ocultos: 0, 20–28 (off, 4color_*, etc.).

### 3.4 Colores por tecla (modo 0x13)

**Verificado el 2026-12-06:** se leyeron los 3 grupos con `0A` en los offsets 0, 0x180 y 0x300. Están indexados por **slot del keymap**: en la app oficial, el doble cruce Inicio/Supr con 1B se anula.
- Grupo 0 = FPS: W A S D y flechas.
- Grupo 1 = LOL: Esc, 1–6, Tab, Q W E R, D F G, V B, Ctrl, Alt y Espacio.
- Grupo 2 = oficina: letras, puntuación y flechas.
- `0B` se envía sin la sesión 01/02 (`FUN_0047c7c0`), y `CustomGroup` está en el byte 0x19 del bloque de luces.
- Si el teclado ya está en el modo 0x13, cambiar solo `CustomGroup` con `06` queda guardado, pero no se ve: el firmware carga el grupo al **entrar** en el modo. Por eso H83 Studio escribe antes el efecto anterior y después 0x13 con el grupo nuevo (verificado el 2026-12-06).

- **Persistente (custom):** cmd 0x0B, datos = `nTeclas*3` bytes RGB indexados por slot de protocolo, offset = `CustomGroup*0x180` (`FUN_004a1210`, `FUN_004a0f20`); lectura con 0x0A (`FUN_004972c0`). Solo se envía si el modo es 0x13 [O].
- **Tiempo real:** cmd 0x12, 0x17A bytes = 126 × RGB por slot, cada componente escalado `c*alpha>>8`; solo si el modo es 0x1D/0x1E (en el teclado 0xFE) (`FUN_00494ee0`) [O]. Probablemente volátil [I].

### 3.5 Macros (cmd 0x15) [O formato; I parcial]

Blob único subido desde offset 0 (`FUN_00493dc0`), envuelto en `01 … 02`:

```
u16 0x55AA            ; magia
u16 totalLen          ; 0x10 + 6*N + 4*eventosTotales
u16 N                 ; número de macros
u8  reservado[10]
u16 offset[N]         ; desde el inicio del blob; el primero = 0x10 + 2*N
por macro: u16 nEventos, u8 ?, u8 ?   ; 2 bytes sin inicializar en la app [I]
           evento[nEventos] (4 bytes c/u):
             u16 delay (ms, "Delay")
             u8  Type | 0x80 si Action=="down"
             u8  Button (código de tecla/botón)
```

La tecla que dispara la macro se asigna en el keymap con tipo 0x70/0x71 y `b1 = índice de macro` (`FUN_004937c0`).

**Valores del evento [O]** (`FUN_0044a600` y la tabla de teclas en `0x6c7e88`):
- `Type 0x0A` = tecla, con `Button` = código de uso HID.
- `Type 0x09` = modificador, con `Button` = máscara (01 LCtrl…80 RWin).
- Se suma `0x80` cuando `Action == "down"`.
- Los tipos 1, 4 y 5 son del ratón (archivos `.Shoot`).
- Los 2 bytes que siguen a `nEventos` quedan sin inicializar en la app oficial; aquí se escriben a 0.

**Modos de la tecla de macro (verificados el 2026-12-06 con F12):**

| Asignación | Comportamiento |
|---|---|
| `70 i 00` | una vez por pulsación; mantener la tecla no repite |
| `70 i 03` | se repite **mientras la tecla está pulsada** y se corta al soltar, aunque esté a medias |
| `71 i N` | se ejecuta **N veces** seguidas con una pulsación; mantener no cambia nada |
| `71 i 00` | igual que `70 i 00` |

Los valores 1 y 2 en el tercer byte de `0x70` siguen sin probar (quizá correspondan a «Press Down» o «Release Immediately» de la app oficial).

**Verificado el 2026-12-06:** con el blob `AA 55 36 00 01 00 …` (una macro: h o l a, 30 ms) y F12 = `70 00 00`, pulsar F12 escribe «hola».

### 3.6 Canal de eventos (MI_01 COL03, Consumer) [O]

Hilo `FUN_0049f3a0` lee input reports y extrae un valor con `HidP_GetUsageValue`:
- 0x0401 → refrescar UI; 0x0402 → marca interna.
- 0x10XY / 0x11XY → cambio de perfil desde el teclado: `Y` = perfil activo; con 0x11, `X` = valor guardado en el byte 0x11 del registro (`FUN_004a2050`).

---

## 4. Tabla de posiciones de tecla

La app **no tiene una tabla fija tecla→índice de protocolo**. La construye en tiempo de ejecución (`FUN_00494c70`):
1. Lee el keymap del teclado (cmd 0x07).
2. Para cada tecla de UI `c` (0..125) toma su asignación por defecto de la tabla en `0x68f000` (126 × 3 dwords) y busca el slot `i` del keymap leído con los mismos 3 bytes → `índice[c] = i`.
3. Lee cmd 0x1B (1 byte por slot) y construye un segundo mapa con `byte1B[índice[c]]` (probablemente índice de LED) [I]; después intercambia las entradas UI 0x24 (Home) y 0x38 (Delete).

Consecuencia: para obtener los índices reales hay que leer el keymap **con el teclado en estado de fábrica** (o antes de cambiar nada) y aplicar el mismo emparejamiento. Tabla de referencia (UI `key_N` de `keyboarddevice.xml` + asignación por defecto `tipo b1 b2`) [O]:

| UI N | Tecla | Defecto (tipo b1 b2) |
|---|---|---|
| 0 | Esc | 20 00 29 |
| 1 | F1 | 20 00 3A |
| 2 | F2 | 20 00 3B |
| 3 | F3 | 20 00 3C |
| 4 | F4 | 20 00 3D |
| 5 | F5 | 20 00 3E |
| 6 | F6 | 20 00 3F |
| 7 | F7 | 20 00 40 |
| 8 | F8 | 20 00 41 |
| 9 | F9 | 20 00 42 |
| 10 | F10 | 20 00 43 |
| 11 | F11 | 20 00 44 |
| 12 | F12 | 20 00 45 |
| 13 | PrintScreen | 20 00 46 |
| 14 | ScrollLock | 20 00 47 |
| 15 | Pause/Break | 20 00 48 |
| 16 | NULL | A0 1B 00 |
| 17 | (sin tecla en la UI) | A0 24 00 |
| 18 | (sin tecla en la UI) | 20 00 00 |
| 19 | (sin tecla en la UI) | 20 00 00 |
| 20 | (sin tecla en la UI) | 20 00 00 |
| 21 | ` | 20 00 35 |
| 22 | 1 | 20 00 1E |
| 23 | 2 | 20 00 1F |
| 24 | 3 | 20 00 20 |
| 25 | 4 | 20 00 21 |
| 26 | 5 | 20 00 22 |
| 27 | 6 | 20 00 23 |
| 28 | 7 | 20 00 24 |
| 29 | 8 | 20 00 25 |
| 30 | 9 | 20 00 26 |
| 31 | 0 | 20 00 27 |
| 32 | - | 20 00 2D |
| 33 | + | 20 00 2E |
| 34 | BackSpace | 20 00 2A |
| 35 | Insert | 20 00 49 |
| 36 | Home | 20 00 4A |
| 37 | PageUp | 20 00 4B |
| 38 | NumLock | 20 00 53 |
| 39 | Num / | 20 00 54 |
| 40 | Num * | 20 00 55 |
| 41 | Num - | 20 00 56 |
| 42 | Tab | 20 00 2B |
| 43 | Q | 20 00 14 |
| 44 | W | 20 00 1A |
| 45 | E | 20 00 08 |
| 46 | R | 20 00 15 |
| 47 | T | 20 00 17 |
| 48 | Y | 20 00 1C |
| 49 | U | 20 00 18 |
| 50 | I | 20 00 0C |
| 51 | O | 20 00 12 |
| 52 | P | 20 00 13 |
| 53 | [ | 20 00 2F |
| 54 | ] | 20 00 30 |
| 55 | \\ | 20 00 31 |
| 56 | Delete | 20 00 4C |
| 57 | End | 20 00 4D |
| 58 | PageDown | 20 00 4E |
| 59 | Num 7 | 20 00 5F |
| 60 | Num 8 | 20 00 60 |
| 61 | Num 9 | 20 00 61 |
| 62 | NULL | 20 00 32 |
| 63 | CapsLock | 20 00 39 |
| 64 | A | 20 00 04 |
| 65 | S | 20 00 16 |
| 66 | D | 20 00 07 |
| 67 | F | 20 00 09 |
| 68 | G | 20 00 0A |
| 69 | H | 20 00 0B |
| 70 | J | 20 00 0D |
| 71 | K | 20 00 0E |
| 72 | L | 20 00 0F |
| 73 | ; | 20 00 33 |
| 74 | ' | 20 00 34 |
| 75 | Enter | 20 00 28 |
| 76 | Num 4 | 20 00 5C |
| 77 | Num 5 | 20 00 5D |
| 78 | Num 6 | 20 00 5E |
| 79 | CHG | 20 00 8A |
| 80 | N | 20 00 8B |
| 81 | KR | 20 00 90 |
| 82 | KL | 20 00 91 |
| 83 | K133 | 20 00 88 |
| 84 | Shift | 20 02 00 |
| 85 | Z | 20 00 1D |
| 86 | X | 20 00 1B |
| 87 | C | 20 00 06 |
| 88 | V | 20 00 19 |
| 89 | B | 20 00 05 |
| 90 | N | 20 00 11 |
| 91 | M | 20 00 10 |
| 92 | , | 20 00 36 |
| 93 | . | 20 00 37 |
| 94 | / | 20 00 38 |
| 95 | Rightshift | 20 20 00 |
| 96 | Up | 20 00 52 |
| 97 | Num 1 | 20 00 59 |
| 98 | Num 2 | 20 00 5A |
| 99 | Num 3 | 20 00 5B |
| 100 | (sin tecla en la UI) | 20 00 87 |
| 101 | (sin tecla en la UI) | 20 00 89 |
| 102 | (sin tecla en la UI) | 20 00 64 |
| 103 | (sin tecla en la UI) | 20 00 85 |
| 104 | (sin tecla en la UI) | 20 00 00 |
| 105 | Ctrl | 20 01 00 |
| 106 | Win | 20 08 00 |
| 107 | Alt | 20 04 00 |
| 108 | Space | 20 00 2C |
| 109 | Right Alt | 20 40 00 |
| 110 | Fn | A0 01 00 |
| 111 | App | 20 00 65 |
| 112 | Right Ctrl | 20 10 00 |
| 113 | Left | 20 00 50 |
| 114 | Down | 20 00 51 |
| 115 | Right | 20 00 4F |
| 116 | Num 0 | 20 00 62 |
| 117 | Num . | 20 00 63 |
| 118 | Num Enter | 20 00 58 |
| 119 | Num + | 20 00 57 |
| 120 | (sin tecla en la UI) | D0 A2 01 |
| 121 | (sin tecla en la UI) | D0 A2 02 |
| 122 | (sin tecla en la UI) | D0 A2 03 |
| 123 | (sin tecla en la UI) | D0 A2 04 |
| 124 | M5 | D0 A2 05 |
| 125 | Rwin | 20 80 00 |

Si el teclado está en fábrica, el slot de protocolo de cada tecla es la posición en el keymap leído donde aparece ese triplete. Las teclas con defecto `20 00 00` (18–20, 79–83, 104, etc.) no se pueden emparejar sin ambigüedad.

---

## 4b. Lecturas reales del teclado (2026-12-06, solo lectura)

Volcados binarios en `scratchpad\ak992_dump\*.bin`, hechos con `ak992_read.ps1`, que solo permite 03/05/07/0A/1B. Las lecturas por trozos funcionaron: 0x38 bytes por paquete, con el offset subiendo en cada uno. No apareció ningún error en byte 7.

**Luces (05, 4×0x1D bytes desde 0):**
- Perfil 0: `00 06 03 03 00 00 FF 00 00 …`, y offset 0x14 = `FF`.
  - Modo 6 = estático, brillo 3, byte de velocidad 3 (Speed = 1), color rojo.
  - El 0x14 (`Key6Flag`) = FF: ¿no inicializado?
- Perfil 1: todo `00`.
- Desde el offset 0x48 hay `FF` (flash sin escribir). Parece que solo se usa 1 perfil, o que el bloque es más corto.

**Keymap (07, 128×3):** son 128 slots y en fábrica todos son de tipo `0x20`, con modificador en b1 y uso HID en b2. Orden observado:
- **Filas principales:**
  - 0 = Esc; 1–12 = F1–F12; 13 = ImprPant (0x46).
  - 14 = \`; 15–24 = 1…0; 25 = -; 26 = =; 27 = Retroceso.
  - 28 = Tab; 29–38 = Q…P; 39 = [; 40 = ]; 41 = \\.
  - 42 = Bloq Mayús; 43–51 = A…L; 52 = ;; 53 = '; 54 = #ISO (0x32); 55 = Enter.
  - 56 = Mayús izq. (`20 02 00`); 57 = \\ISO (0x64); 58–64 = Z…M; 65–67 = , . /; 68 = Ro JIS (0x87); 69 = Mayús der. (`20 20 00`).
- **Fila inferior y teclas especiales:**
  - 70 = Ctrl izq.; 71 = Win (`20 08 00`); 72 = Alt (`20 04 00`).
  - 73 = `30 E2 00`, Silencio (Consumer 0x00E2, b1 = byte bajo).
  - 74 = `30 B6 00`, pista anterior.
  - 75 = Espacio.
  - 76 = `30 B5 00`, pista siguiente.
  - 77 = 0x85, coma JIS.
  - 78 = `A0 44 00`, función Fn sin identificar.
  - 79 = Alt der.
  - 80 = `A0 01 00`, **Fn**.
  - 81 = Menú (0x65); 82 = Ctrl der.
- **Teclado numérico y navegación:**
  - 83 = ←.
  - 84–87 = BloqNum / * −.
  - 88–90 = 7 8 9; 91–93 = 4 5 6; 94 = +; 95–96 = 2 3; 97 = 0.
  - 98 = BloqDespl; 99 = Pausa; 100 = Insert; 101 = Supr; 102 = Inicio; 103 = Fin; 104 = RePág; 105 = AvPág.
  - 106 = ↑; 107 = 1 (numérico); 108 = ↓; 109 = →; 110 = . (numérico); 111 = Enter (numérico).
- **Resto:**
  - 112–123 = vacíos (`20 00 00`).
  - 124 = `A0 31 00`; 125 = `A0 30 00`: funciones Fn sin identificar.
  - 126–127 = `00 00 00`.

Es una matriz universal: tiene sitios para ISO y JIS aunque el teclado físico no tenga esas teclas.

**1B (128 bytes):** es la identidad (slot = LED) de 0 a 0x64, con los slots 0x65 y 0x66 intercambiados. Desde 0x70 hay datos que no son índices (`FF 7C 4A FF 46 20 FF 2B 00 96 20 01 4B 10 01 0A`). Confirmado que es el **índice de LED por slot** [I alto].

**Colores custom grupo 0 (0A, 128×3):** casi todo es negro, con blanco en estos slots:
- 22, que es la tecla 8 en el keymap.
- 43–45: A S D.
- 83, 106, 108 y 109: las flechas.

Parece el patrón WASD con flechas, pero en el slot de la W (30) no hay blanco y sí lo hay en el 22. O los colores no siguen el orden del keymap, o el patrón se guardó así. Queda abierto. No se usa: el modo actual es el estático.

### Escritura de keymap (prueba del 2026-12-06)

- Secuencia: `01` → `09` ×7 (bloques de 0x38 bytes, offset creciente) → esperar 10 ms → `02`. Todos los paquetes recibieron eco y ninguno marcó error.
- Probé a cambiar el slot 12 de F12 (`20 00 45`) a Z (`20 00 1D`): **el cambio funciona**, F12 escribió «z» [O].
- **Pero `07` siguió devolviendo el keymap de fábrica** después de escribir. Entonces `07` no lee lo que escribe `09`; quizá lee la tabla por defecto o una copia que no se actualiza [O].
  - Consecuencia: no se puede leer el keymap actual del teclado. La app debe guardar su propia copia de lo que escribió, y la app oficial probablemente hace lo mismo (`this+0x1cb8`, Keyboard.json).
- Se restauró escribiendo de nuevo el keymap de fábrica (`firmware\ak992-respaldo-20261206\keymap.bin`).
- **El cambio se mantiene al desconectar y volver a conectar el teclado**, así que se guarda en flash. El usuario lo comprobó el 2026-12-06 desde la pestaña Teclas de H83 Studio [O].

## 4b-bis. Capa Fn (exploración del 2026-12-06)

- **La app oficial no edita la capa Fn.** `Keyboard.json` tiene una sola lista de 126 teclas (`KeyList`). Además, la lectura (`FUN_0047bfd0`) y la escritura (`FUN_0047b840`) del keymap solo recorren `nTeclas*3` bytes desde el offset 0, y ninguna trama tiene campo de capa [O].
- **El comando `07` no comprueba límites:** lee cualquier offset de 16 bits de una zona de memoria. Con offsets a partir de 384 devolvió (`ak992_dump\keymap_beyond.bin`):
  - 384–447: un bloque de ajustes: `00 01 04 02 00 FF FF FF FF …`, con `FF` en +0x14.
  - 448–831: **una segunda copia del keymap, idéntica a la de fábrica**.
  - Después: punteros de 32 bits (`0x846FBE`…, en la SRAM de Telink, que empieza en 0x840000) y los **descriptores USB** (cadenas «Telink», «TLSR82xx» y «USB Gaming Keyboard», y el descriptor de dispositivo `12 01 00 02 … 0F 32 C2 50`). El chip es un Telink TLSR82xx, probablemente un TLSR8278.
- No aparece ninguna tabla de 3 bytes con las funciones Fn del manual. Fn+F1…F12 serían reproductor, vol−, vol+, silencio, stop, anterior, play, siguiente, correo, navegador, Mi PC y calculadora. Lo más probable es que estén programadas en el firmware [I].
- Las teclas de tipo `0xA0` son funciones del firmware:
  - `A0 01` = Fn.
  - `A0 44`, `A0 31` y `A0 30` están en los slots 78, 124 y 125, que no tienen tecla física en el AK992.
  - `A0 1B` y `A0 24` son los valores por defecto de las teclas UI 16 y 17 de la app oficial.
  
  Asignar uno de estos códigos a una tecla de la capa base podría dar acceso a funciones del firmware. Está sin probar.

## 4c. Lo que dice el manual y su relación con el protocolo

Fuente: manual del AJAZZ AK992 (versión RGB) publicado en manuals.plus.

- **99 teclas + perilla**, 96%, con interruptor 2.4G / A (cable) / BT. El keymap tiene 128 slots con sitios ISO/JIS y algunas teclas de navegación (ScrLk/Pausa…) que el teclado físico puede no tener; sin confirmar.
- **Perilla:** girar = volumen +/−, pulsar = silencio. Probablemente es el slot 73 (`30 E2 00`, Silencio). Los slots 74/76 (`30 B6`/`30 B5`) quizá también pertenezcan a la perilla o a la fila inferior [I].
- **Fn+1 / Fn+2 / Fn+3:** tres grupos de colores por tecla para juegos. Corresponden a `CustomGroup` (byte 0x19 del bloque de luces) y al offset `grupo*0x180` de 0A/0B [I alto].
  - Grupo 1 = FPS (W A S D, flechas, + −).
  - Grupo 2 = LOL.
  - Grupo 3 = oficina (37 teclas).
  - El volcado del grupo 0 enciende A S D y las flechas. Coincide con FPS, salvo que la W aparece en el slot 22 y no en el 30.
- **Fn+~:** grabar los colores de un grupo desde el propio teclado.
- **Fn+\\:** cambia entre **18 efectos** RGB. Brillo y velocidad tienen 5 niveles, como los campos 0..4 del bloque 05. Fn+→ cambia el color y Fn+← la dirección.
- **Fn+S / Fn+A:** Windows / Mac. Corresponde a `MacMode` (0x1B).
- **Fn+Win izq.:** bloqueo de Win. Corresponde a `WinFlag` (0x15).
- **Fn+X:** apagar toda la retroiluminación. Posiblemente es lo que la app envía con `0x1C` [I].
- **Fn+Espacio mantenido 3–5 s: restaura los valores de fábrica** (efecto de luz y emparejamientos BT). **Es la recuperación sin PC.** Según la versión sin luz, también restaura la configuración.
- **Fn+Retroceso:** nivel de batería en las teclas 1–0. Quizá equivale a la lectura `1A` [I].
- **Bluetooth:** Fn+Q/W/E (mantener 3 s = emparejar). **2.4G:** Fn+R.
- **Suspensión:** se apaga la luz a los 5 min y entra en sueño profundo a los 30 min (solo en modo inalámbrico).
- El manual no habla de perfiles guardados en el teclado. Esto coincide con que solo el perfil 0 del bloque 05 tiene datos.

## 5. Peligroso – no usar

- **0x0D – restaurar valores de fábrica.** Borra keymap, luces y macros de forma persistente. Se envía sin verificar respuesta (`FUN_0047d220`, desde `FUN_00494bd0`, diálogo "Reset to default settings?").
- **Actualización de firmware:** no hay comando de bootloader/DFU en el exe principal. Las actualizaciones se hacen con ejecutables externos (`Update\*.exe`; el exe también referencia `内嵌升级包-…-K83-104KEY-V0101-….exe` en `FUN_004716e0`). **No ejecutarlos.** El nombre del updater incluido (`NRF52833 … TK01-KB`) no coincide con el chip "Telink" reportado → riesgo de brickeo si se ejecutara.
- **Escrituras persistentes** (0x06, 0x09, 0x0B, 0x15, seguidas de 0x02): probablemente escriben flash. Riesgo bajo si los datos son correctos, pero un keymap mal formado puede dejar el teclado sin teclas útiles (recuperable con 0x0D o con la app oficial).
- **0x17, 0x1C y tipos de tecla no resueltos:** semántica desconocida para este modelo → no enviar.
- No enviar comandos al receptor/ratón/alfombrilla (otros PIDs) con este código.

---

## 6. Preguntas abiertas (requieren captura USB o sonda de solo lectura)

1. ¿Responde el teclado a un comando suelto sin `0x01` previo? (la app usa 0x05 suelto; 0x03 siempre tras 0x01).
2. Contenido real de la respuesta de 0x03 (bytes 0–4: ¿versión de firmware?, ¿número de perfiles?).
3. Valor de `nTeclas` (se espera 126 → keymap de 378 bytes en 7 bloques).
4. ¿Qué hace exactamente 0x01/0x02? (¿bloquea el teclado, guarda en flash?).
5. Orden real de los slots de protocolo (leer 0x07 en estado de fábrica) y significado de 0x1B.
6. Número de perfiles y si el keymap es por perfil.
7. Valores de `Type` en eventos de macro y el byte b2 de las teclas macro (modo de repetición).
8. Semántica de 0x1C y del registro de 6 bytes de 0x1A en modo cableado.
9. Si la respuesta lleva checksum válido (la app no lo comprueba).

### 6.1 Sonda más segura propuesta

Basada en un uso observado sin envoltura (`FUN_00492d90`): leer 1 byte del bloque de iluminación (perfil activo). Escribir por `WriteFile` (64 bytes) en `MI_01&COL04`, luego `ReadFile` de 64 bytes con timeout de 1000 ms:

```
04 06 00 05 01 00 00 00 00 00 00 00 00 00 00 00
00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00
00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00
00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00
```
(checksum = 0x05 + 0x01 = 0x0006). Respuesta esperada: `resp[3]=0x05`, `resp[7]` ≠ 0xFF/0xFE, `resp[8]` = perfil activo.

Segunda sonda (info), si la primera funciona: `04 25 00 03 22 00 00 00` + 56×00. Si no responde sin envoltura, repetir como `01` (`04 01 00 01 00…`), `03`, `02` (`04 02 00 02 00…`), igual que la app. Ningún paquete de lectura modifica datos; `0x02` sin cambios previos se considera de bajo riesgo [I].

---

## 7. Funciones de referencia

| Dirección | Papel |
|---|---|
| `0x4028b0` | tabla VID/PID/MI/COL/UsagePage |
| `0x45ea60` | emparejamiento de interfaz |
| `0x4b79c0`, `0x4b8630`, `0x4b7bc0` | enumeración, apertura, caps |
| `0x4b8840` / `0x4b8780` | WriteFile / ReadFile (overlapped) |
| `0x47a0f0`, `0x47abd0`, `0x47ae00` | transacción (con eco / sin log / sin eco) |
| `0x47d770` | tamaño de bloque 0x38/0x18 y timeout |
| `0x47af20`…`0x47d4e0` | primitivas por comando (sección 3) |
| `0x492c20` | lectura inicial del teclado (01,03,07,1B,02) |
| `0x492d90` / `0x494a40` | leer / escribir bloque de luces (05 / 06) |
| `0x4937c0` | escribir keymap (09) |
| `0x493dc0` | subir macros (15) |
| `0x4972c0`, `0x4a1210` | colores custom (0A / 0B) |
| `0x494ee0` | colores en tiempo real (12) |
| `0x494c70` | mapa tecla UI → slot de protocolo |
| `0x49f3a0`, `0x4a2050` | hilo de eventos (COL03) |
| `0x49fb60` | descriptor de tipos de tecla |
| `0x68f000` | asignaciones por defecto (126 × 12 bytes) |
| `0x6c8d98`… | tablas VK→HID, multimedia, sistema, ratón, DPI |
