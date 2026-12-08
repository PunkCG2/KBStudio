# KBStudio: ideas de nuevas funciones (7/12/2026)

Alcance: solo H83 Pro y AJAZZ AK992. Investigación estática (código, memoria y `docs/ak992-protocolo.md`); no se habló con los teclados.
Ordenadas por valor/esfuerzo. Esfuerzo: S (horas), M (1-2 días), L (más).

---

### O1. Ajustes de sistema del AK992 (Win lock, NKRO/6KRO, polling rate, WASD⇄flechas, modo Mac)
- **Dispositivo:** AK992
- **Qué hace:** panel con interruptores para los bytes de sistema del registro de iluminación: 0x13 `WFlag`, 0x14 `Key6Flag`, 0x15 `WinFlag`, 0x16 `PollingRate`, 0x1B `MacMode`.
- **Por qué:** la app oficial los ofrece; hoy KBStudio los conserva "tal como se leen" pero no deja tocarlos.
- **Viabilidad:** alta. Mismo camino 01/06/02 que `Ak992Lighting` ya usa (protocolo §3.3). Falta confirmar en vivo los valores de `PollingRate` y `WFlag`.
- **Esfuerzo:** S. **Riesgo:** bajo (escribe flash del AK992, recuperable con Fn+Espacio o reescribiendo el registro leído).

### O2. Perfiles por aplicación con cambio automático
- **Dispositivo:** ambos (app)
- **Qué hace:** asocia un perfil (keymap/iluminación) a un proceso; al cambiar la ventana en primer plano (`SetWinEventHook EVENT_SYSTEM_FOREGROUND`) aplica el perfil.
- **Por qué:** función estrella de Synapse/Wootility/G Hub; útil para juegos frente a oficina.
- **Viabilidad:** no existe nada hoy (sin `GetForegroundWindow` en el código). H83: cambiar solo valores en RAM vía canal custom sin "save" (no gasta EEPROM). AK992: los 3 grupos de color y el perfil activo (byte 0) son el candidato barato; reescribir keymap entero escribe flash.
- **Esfuerzo:** M. **Riesgo:** medio en AK992 (desgaste de flash si se reescribe el keymap a menudo; limitar a iluminación/perfil o con umbral de frecuencia).

### O3. Icono en bandeja + arranque con Windows
- **Dispositivo:** app
- **Qué hace:** minimizar a bandeja, menú rápido (perfil, brillo, efecto, abrir), opción "iniciar con Windows" minimizado.
- **Por qué:** necesario para O2 y O4; las apps oficiales viven en la bandeja.
- **Viabilidad:** sin NuGet: `Shell_NotifyIcon` por P/Invoke o `System.Windows.Forms.NotifyIcon` (UseWindowsForms en el csproj). Hoy no hay ninguno.
- **Esfuerzo:** S. **Riesgo:** ninguno.

### O4. OSD de capa / modo / Caps
- **Dispositivo:** H83 (principal), AK992 parcial
- **Qué hace:** ventanita transparente que aparece unos segundos al cambiar capa Fn, Win⇄Mac o Caps Lock.
- **Por qué:** el H83 no tiene indicador físico de capa claro; el estado ya se lee.
- **Viabilidad:** H83: el add-on informa Win/Mac y `layer_state` (0x2000104E) está verificado; sondeo ligero o informe en el canal custom. AK992: canal de eventos COL03 (0x10XY/0x11XY = cambio de perfil, §3.6) ya documentado; Fn no envía nada.
- **Esfuerzo:** S-M. **Riesgo:** bajo (solo lectura). Cuidado con el sondeo a la vez que otra instancia (corrompe respuestas VIA).

### O5. Deshacer/rehacer y "cambios pendientes"
- **Dispositivo:** ambos
- **Qué hace:** pila de undo por pestaña (teclas, colores por tecla, macros) y un aviso de diferencias frente a lo guardado.
- **Por qué:** pintar colores o reasignar teclas por error es fácil; no hay undo hoy.
- **Viabilidad:** solo app; el modelo ya está en memoria (keymap leído, `ak992-keymap.json`).
- **Esfuerzo:** M. **Riesgo:** ninguno.

### O6. Iluminación en tiempo real del AK992: visualizador de audio y color de pantalla
- **Dispositivo:** AK992
- **Qué hace:** modos "audio" y "captura de pantalla" como la app oficial: la app calcula 126 RGB y los envía en bucle.
- **Por qué:** efectos que el firmware no tiene; muy visibles.
- **Viabilidad:** cmd 0x12 (0x17A bytes = 126×RGB) con modo 0xFE (§3.4), [I] volátil. Audio por WASAPI loopback (P/Invoke COM), pantalla por DXGI/GDI. Hay que añadir 0x12 a `AllowedCommands` y verificar que no escribe flash.
- **Esfuerzo:** M-L. **Riesgo:** bajo si se confirma que 0x12 es volátil; probar primero con un único envío.

### O7. Mapa de calor y estadísticas de escritura
- **Dispositivo:** ambos (app)
- **Qué hace:** cuenta pulsaciones por tecla (local, opcional, sin guardar texto) y lo pinta sobre `KeyboardView`; opcional: mandarlo como colores por tecla.
- **Por qué:** ayuda a decidir remapeos; típico de Wootility.
- **Viabilidad:** `RawInputWatcher` (filtrado por VID/PID) y `Ak992KeyFinder` ya resuelven tecla física; H83 con la matriz VIA (`GetSwitchMatrixState`) o raw input.
- **Esfuerzo:** M. **Riesgo:** privacidad (registrar solo contadores, desactivado por defecto).

### O8. Exportar/importar y compartir configuraciones del AK992
- **Dispositivo:** AK992 (H83 ya tiene respaldo)
- **Qué hace:** pestaña Respaldo para AK992: un archivo con keymap, iluminación de los perfiles, 3 grupos de color y macros; importar = aplicar todo.
- **Por qué:** el AK992 no devuelve keymap ni macros (07 siempre da fábrica), así que la copia de la app es la única fuente; si se pierde `%AppData%` se pierde la config.
- **Viabilidad:** todo el material ya existe (`Ak992Store`, `Ak992MacroStore`, lectura 05/0A).
- **Esfuerzo:** S. **Riesgo:** bajo (escrituras ya probadas).

### O9. Capa Fn editable en H83 con teclas avanzadas guiadas (layer-tap, mod-tap, one-shot)
- **Dispositivo:** H83
- **Qué hace:** asistente "tecla doble función": elegir "pulsar = X / mantener = Ctrl o capa N", con explicación del tapping term.
- **Por qué:** VIA lo permite con códigos crudos, pero es poco descubrible. El catálogo ya tiene LT/MT.
- **Viabilidad:** keycodes QMK estándar en el keymap dinámico VIA; no requiere firmware. Comprobar que el firmware de fábrica compila `ACTION_LAYER/MODS_TAP` (valor de retorno del keymap tras escribir).
- **Esfuerzo:** S-M. **Riesgo:** bajo (EEPROM del keymap, reversible).

### O10. Combos / tap-dance / key overrides en H83 vía add-on
- **Dispositivo:** H83
- **Qué hace:** como Vial: combos (J+K = Esc), tap-dance (1 toque/2 toques/mantener), overrides (Shift+Retroceso = Supr).
- **Por qué:** lo más pedido que VIA no tiene.
- **Viabilidad:** requiere firmware: el de fábrica no trae Vial. Habría que añadir un hook en el procesado de teclas al add-on (0x08010000) y una tabla en el store v3 (hay que sacar espacio a macros o subir a store v4). Mucho RE de `process_record`.
- **Esfuerzo:** L. **Riesgo:** alto (flasheo y migración de EEPROM; mantener per-pass painting y la migración v1/v2/v3).

### O11. Modos 0x70 con valores 1 y 2, y tipos 0xA0 del AK992
- **Dispositivo:** AK992
- **Qué hace:** exponer en Teclas › Macros los modos que falten ("al soltar", etc.) y funciones de firmware asignables (Fn en otra tecla, bloqueo Win, cambio de grupo de color…).
- **Por qué:** amplía el remapeo sin firmware.
- **Viabilidad:** requiere RE ligero en vivo: `70 i 01/02` sin probar; `A0 1B/24/02/00` vistos pero sin semántica (§3.2). Probar con F12 como en los tests previos.
- **Esfuerzo:** S (pruebas) + S (UI). **Riesgo:** bajo (keymap recuperable con la copia de fábrica en `firmware/ak992-respaldo-20261206/`).

### O12. Teclas de ratón y multimedia en el AK992
- **Dispositivo:** AK992
- **Qué hace:** asignar clic izq./der./medio, atrás/adelante, rueda, apagar/suspender a cualquier tecla.
- **Por qué:** la app oficial lo permite; KBStudio solo cubre teclas, modificadores y macros (comprobar multimedia 0x30).
- **Viabilidad:** tipos 0x10, 0x11/0x12, 0x30, 0x40 documentados (§3.2); 0x11/0x12 parcialmente [?].
- **Esfuerzo:** S. **Riesgo:** bajo.

### O13. Diagnóstico y registro exportable
- **Dispositivo:** ambos (app)
- **Qué hace:** log rotativo en `%AppData%\KBStudio\logs` (tramas HID resumidas, errores, flasheos) y botón "Copiar informe de diagnóstico" (versión app, firmware SHA, VID/PID, interfaces, últimas 200 líneas).
- **Por qué:** facilita depurar problemas como el de dos instancias; hoy solo existe `FlashJournal`.
- **Viabilidad:** solo app; envolver `HidReportChannel` y `Ak992Protocol.Send`.
- **Esfuerzo:** S. **Riesgo:** ninguno (no registrar texto tecleado).

### O14. Bloqueo de instancia única por teclado
- **Dispositivo:** ambos
- **Qué hace:** mutex global por dispositivo; una segunda instancia avisa y trae la primera al frente.
- **Por qué:** dos instancias en el H83 corrompen las respuestas VIA (memoria).
- **Viabilidad:** ya existe mutex del bootloader (`Local\H83Studio.Bootloader`); mismo patrón.
- **Esfuerzo:** S. **Riesgo:** ninguno.

### O15. Búsqueda de keycodes y teclas
- **Dispositivo:** ambos
- **Qué hace:** caja de búsqueda ("vol", "print", "LT") que filtra el catálogo; buscar en el dibujo qué tecla tiene asignado X en cualquier capa.
- **Por qué:** el catálogo QMK es enorme.
- **Viabilidad:** `KeycodeCatalog` ya tiene nombres; solo UI.
- **Esfuerzo:** S. **Riesgo:** ninguno.

### O16. Mostrar batería/conexión del H83 y del AK992
- **Dispositivo:** ambos
- **Qué hace:** indicador de batería y modo (cable/BT/2.4G) en la barra de estado y en la bandeja.
- **Viabilidad:** AK992: cmd 0x1A [I] "¿batería?" (solo inalámbrico, §3), requiere probar. H83: el firmware tiene indicador de batería en el add-on, pero falta localizar la variable en RAM (requiere RE + PEEK diag).
- **Esfuerzo:** M. **Riesgo:** bajo (lectura); H83 puede necesitar cambio de add-on (alto).

### O17. Biblioteca de esquemas de colores por tecla
- **Dispositivo:** ambos
- **Qué hace:** presets (WASD, código, degradado, por zonas) y copiar un diseño entre H83 y AK992 por nombre de tecla.
- **Viabilidad:** ambos editores trabajan por tecla física; mapear por etiqueta en `Ak992Layout`/layout H83.
- **Esfuerzo:** M. **Riesgo:** bajo.

### O18. Comparar configuración actual con un respaldo (diff visual)
- **Dispositivo:** H83 (luego AK992)
- **Qué hace:** antes de restaurar, mostrar qué teclas/macros/colores cambiarían, resaltadas en el dibujo.
- **Viabilidad:** `BackupStore` ya guarda todo; diff en memoria.
- **Esfuerzo:** S-M. **Riesgo:** ninguno.

---

## Notas
- No añadir 0x0D, 0x17 ni 0x1C a `AllowedCommands`; 0x12 y 0x1A solo tras verificar en vivo con permiso del usuario.
- Todo lo que toque flash del H83 (O10, O16-H83) sigue el flujo `build.sh` → `host_test.c` → store → flasheo con OK del usuario.
