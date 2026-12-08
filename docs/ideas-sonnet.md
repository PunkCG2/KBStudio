# Ideas de funciones nuevas para KBStudio (Sonnet, 2026-12-07)

Alcance: solo H83 Pro y AJAZZ AK992. Investigación de solo lectura: no se tocó ningún teclado ni código.
Base: memorias del proyecto, `docs/ak992-protocolo.md`, `docs/analisis-2026-12-06.md`.
Ya existe (no se repite): teclas, iluminación, colores por tecla, macros, probador, firmware y respaldo (H83), idiomas, temas, menús contextuales, copiar/pegar tecla.
Orden: valor/esfuerzo, de mayor a menor. Esfuerzo S/M/L. Riesgo: "ninguno" = solo toca la app o lecturas.

## Tabla resumen

| Id | Título | Disp. | Esf. | Riesgo |
|---|---|---|---|---|
| S1 | Exportar/importar perfil completo | ambos | S | bajo |
| S2 | Deshacer/rehacer y "Revertir cambios" | ambos | S | ninguno |
| S3 | Registro y panel de diagnóstico | app | S | ninguno |
| S4 | Búsqueda global de teclas/códigos | ambos | S | ninguno |
| S5 | Icono de bandeja e inicio con Windows | app | S | ninguno |
| S6 | Perfiles con cambio automático por aplicación | ambos | M | bajo |
| S7 | Ajustes del sistema del AK992 (bytes ya mapeados, sin UI) | AK992 | S | medio |
| S8 | Mapa de calor y estadísticas de escritura | ambos | M | ninguno |
| S9 | Aviso en pantalla (OSD) de capa/modo/Win-Mac | ambos | M | ninguno |
| S10 | Estado en vivo: batería, conexión y perfil (AK992) | AK992 | M | ninguno |
| S11 | Colores en tiempo real: audio, pantalla, reloj | AK992 | M | bajo |
| S12 | Atajo de teclado global para cambiar perfil | app | S | ninguno |
| S13 | Editor de macros: importar/exportar y biblioteca | ambos | S | ninguno |
| S14 | Probar códigos 0xA0, 0x13, 0x14, 0x40 del AK992 | AK992 | M | medio |
| S15 | Mod-tap, layer-tap y teclas de capa en el H83 | H83 | M | medio |
| S16 | Tap dance / combos / key override (firmware) | H83 | L | alto |
| S17 | Editor de capa Fn del AK992 | AK992 | L | alto |
| S18 | Compartir diseños (hoja de atajos imprimible) | ambos | S | ninguno |

---

## S1. Exportar/importar perfil completo
- Dispositivo: ambos.
- Qué hace: un archivo `.kbs` (JSON) con teclas, iluminación, colores por tecla y macros. Importar con vista previa de diferencias. Sirve para pasar la configuración entre PC o a otra persona.
- Por qué: hoy hay copia de seguridad solo en H83 y la copia del AK992 vive en tres JSON sueltos en `%AppData%\KBStudio`. Es la función más pedida en VIA, Vial y Wootility.
- Viabilidad: el AK992 ya guarda `ak992-keymap.json`, `ak992-macros.json` y el almacén de colores. En el H83 existe la pestaña Respaldo (base reutilizable). Solo falta unir y versionar el formato.
- Esfuerzo: S. Riesgo: al importar se escribe en el teclado; reutilizar la ruta de escritura actual, sin EEPROM nueva.

## S2. Deshacer/rehacer y "Revertir cambios"
- Dispositivo: ambos.
- Qué hace: pila de cambios por pestaña (Ctrl+Z / Ctrl+Y) y botón "volver a lo que había al abrir".
- Por qué: las escrituras son en vivo y el AK992 no se puede releer (el comando 07 siempre devuelve fábrica), así que un error en el keymap solo se arregla recordando el valor anterior.
- Viabilidad: la app ya mantiene una copia del keymap del AK992 y la sesión VIA del H83 devuelve el estado. Guardar instantáneas antes de cada escritura.
- Esfuerzo: S. Riesgo: ninguno.

## S3. Registro y panel de diagnóstico
- Dispositivo: app.
- Qué hace: registro en `%AppData%\KBStudio\logs` (rotado) y un botón "Copiar diagnóstico": versión, VID/PID, versión de firmware, comandos enviados/recibidos con errores, tiempos. Opción de modo detallado.
- Por qué: hoy los fallos (dos instancias que corrompen respuestas VIA, WinUSB, reintentos) solo se ven en pruebas manuales. Facilita soporte y revisiones.
- Viabilidad: el análisis 2026-12-06 ya señala que las transacciones fallan de forma silenciosa. `Ak992Protocol` ya tiene lista blanca, un buen punto para registrar. Detectar también una segunda instancia (mutex) y avisar.
- Esfuerzo: S. Riesgo: ninguno (no registrar contenido de macros si hay texto sensible; ofrecerlo como opción).

## S4. Búsqueda global de teclas y códigos
- Dispositivo: ambos.
- Qué hace: cuadro Ctrl+K: escribe "volumen", "F12" o "macro 3" y salta a la tecla/slot que lo tiene asignado, o al código en el selector.
- Por qué: el análisis ya anotó que el selector se reconstruye por letra (P5); una búsqueda unificada mejora la experiencia sin tocar el teclado. Es lo que añade Vial frente a VIA.
- Viabilidad: toda la información está en el keymap en memoria y en las tablas de nombres existentes.
- Esfuerzo: S. Riesgo: ninguno.

## S5. Icono de bandeja e inicio con Windows
- Dispositivo: app.
- Qué hace: minimizar a la bandeja, menú con perfil activo, "abrir", "salir", y opción "iniciar con Windows" (clave `HKCU\...\Run`).
- Por qué: es la base para S6, S8, S9 y S12 (funciones que necesitan que la app siga viva). Hoy no hay ningún `NotifyIcon` en el código.
- Viabilidad: WPF sin NuGet no trae `NotifyIcon`; usar `Shell_NotifyIcon` por P/Invoke (la app ya usa Raw Input y P/Invoke).
- Esfuerzo: S. Riesgo: ninguno. Cuidado: la app no debe mantener abierto el HID del H83 si el usuario quiere otra instancia (ver nota sobre dos instancias).

## S6. Perfiles con cambio automático por aplicación
- Dispositivo: ambos.
- Qué hace: asociar perfil (iluminación, grupo de colores, quizá teclas) a un proceso en primer plano (juego, editor, navegador). Al cambiar el foco, la app aplica el perfil.
- Por qué: es la función estrella de Razer Synapse y de las apps de Corsair. Con el AK992 ya hay tres grupos de colores por tecla (FPS, LOL, oficina), pensados justo para esto.
- Viabilidad: AK992: cambiar `CustomGroup` + modo 0x13 ya funciona (verificado). Para no gastar escrituras de flash, aplicar solo luces y grupo, no el keymap, y con anti-rebote. H83: los colores por tecla y los esquemas de capa se escriben en vivo con VIA; guardar en EEPROM solo a petición. Detección con `SetWinEventHook(EVENT_SYSTEM_FOREGROUND)` y el nombre del proceso.
- Esfuerzo: M. Riesgo: bajo en luces; no guardar en EEPROM del H83 de forma automática (desgaste). Depende de S5.

## S7. Ajustes del sistema del AK992 (ya mapeados, sin interfaz)
- Dispositivo: AK992.
- Qué hace: controles para los bytes del bloque de luces/sistema que el doc ya identifica por el nombre de la app oficial: `Key6Flag` (6KRO/NKRO, 0x14), `WinFlag` (bloqueo Win, 0x15), `PollingRate` (0x16), `MacMode` (0x1B), `WFlag` (¿WASD/flechas?, 0x13), `Wheel` (0x1C, perilla).
- Por qué: hoy la app los conserva "tal como se leyeron" y solo edita los bytes 1-8. NKRO, tasa de sondeo y bloqueo de Win son los ajustes que la gente busca primero en la app oficial.
- Viabilidad: `docs/ak992-protocolo.md` sección 3.3 da los offsets. Falta confirmar el significado de cada valor (p. ej. qué número es 1000 Hz, qué hace `WFlag`). Se prueba con lectura 05 tras pulsar la combinación Fn equivalente (Fn+tecla de Win ya existe, el estado se puede leer).
- Esfuerzo: S (escritura) + sondeo de valores. Riesgo: medio. Un valor erróneo de polling o de modo puede dejar el teclado raro; recuperable con Fn+Espacio 3-5 s (restablece luces) o el comando 0D. Pedir permiso antes de cada prueba de escritura.

## S8. Mapa de calor y estadísticas de escritura
- Dispositivo: ambos.
- Qué hace: cuenta pulsaciones por tecla (local, sin red), muestra un mapa de calor sobre el dibujo del teclado, teclas más usadas, pulsaciones por día y velocidad media. Opción de borrar y de pausar en contraseñas (no registrar el texto, solo el conteo por tecla).
- Por qué: es lo que ofrece Wootility y lo que usa la gente para decidir qué reasignar (S1/S2 de tipo "teclas muertas").
- Viabilidad: ya existe `RawInputWatcher` filtrado por VID/PID (probador del AK992) y el probador del H83 con capa resuelta. Falta persistir contadores y pintar con `KeyboardView`. Fn del AK992 no envía nada (limitación conocida).
- Esfuerzo: M. Riesgo: privacidad (aviso claro, solo contadores, nunca secuencias). Depende de S5 para registrar en segundo plano.

## S9. Aviso en pantalla (OSD) de capa, modo y Win/Mac
- Dispositivo: ambos.
- Qué hace: ventanita transparente al pulsar Fn, al cambiar Win/Mac, al cambiar perfil o grupo de colores, al bloquear la tecla Win.
- Por qué: el H83 ya informa del estado Win/Mac y de la capa; el AK992 envía eventos de cambio de perfil. La retroalimentación visual evita errores de modo.
- Viabilidad: H83: `layer_state` en 0x2000104E verificado, pero esa lectura es solo con la compilación `H83_DIAG` (PEEK), no se puede usar en el firmware normal; sin PEEK, usar el informe Win/Mac de la extensión y la detección de teclas (como el probador). AK992: canal de eventos MI_01 COL03 (0x10XY/0x11XY = perfil) descrito en 3.6.
- Esfuerzo: M. Riesgo: ninguno si no se usa PEEK. Poner `WS_EX_NOACTIVATE`/transparente al clic para no robar el foco de los juegos.

## S10. Estado en vivo del AK992: batería, conexión y perfil
- Dispositivo: AK992.
- Qué hace: indicador de batería/modo de conexión (cable, 2.4G, Bluetooth), perfil activo y alertas de batería baja.
- Por qué: el AK992 es inalámbrico y la app oficial lo muestra; en KBStudio no hay nada.
- Viabilidad: el comando 0x1A (6 bytes) devuelve un estado cuyo `resp[8+4]` se envía a la interfaz con WM 0xD01 (¿batería?) y 0xAA detecta el receptor (VID/PID 0x50C3, receptor 2.4G). Es lectura pura. Requiere sonda de solo lectura para confirmar la semántica; antes de eso, es hipótesis.
- Esfuerzo: M. Riesgo: ninguno (solo lecturas, 0x1A está en la lista de "no peligrosos", pero añadirlo a la lista blanca de `Ak992Protocol` solo para lectura).

## S11. Colores en tiempo real: audio, pantalla, reloj
- Dispositivo: AK992.
- Qué hace: efectos controlados por el PC: ecualizador de audio, color del borde de la pantalla (ambilight), temperatura de CPU, indicador de notificaciones, reloj/cuenta atrás.
- Por qué: la app oficial lo ofrece (modos 0x1D audio, 0x1E captura de pantalla); es un efecto visible de alto impacto.
- Viabilidad: comando 0x12, 0x17A bytes = 126×RGB por slot, volátil, con el modo 0xFE del host (sección 3.4). Ya hay un mapa de slots a posición (`Ak992Layout`). Para audio hay que capturar el bucle WASAPI sin NuGet (P/Invoke o `NAudio` no disponible; WASAPI loopback por COM es posible pero laborioso). La captura de pantalla puede usar `Graphics.CopyFromScreen`. Reloj/CPU son triviales.
- Esfuerzo: M (reloj/CPU/pantalla) a L (audio). Riesgo: bajo; el modo 0xFE se escribe con 06, que ya se usa. Salir restaurando el efecto anterior.

## S12. Atajo global para cambiar perfil
- Dispositivo: app.
- Qué hace: `RegisterHotKey` configurable (p. ej. Ctrl+Alt+1..3) para cambiar grupo de colores o perfil sin abrir la ventana.
- Por qué: en el AK992 ya existe Fn+1/2/3, pero no en el H83; en ambos permite cambiar sin tocar el teclado en sí.
- Viabilidad: sencillo con P/Invoke. Es la contrapartida manual de S6.
- Esfuerzo: S. Riesgo: ninguno. Depende de S5 (app residente).

## S13. Editor de macros: importar/exportar y biblioteca
- Dispositivo: ambos.
- Qué hace: guardar cada macro como archivo `.txt/.json`, biblioteca de plantillas (firma de correo, atajos de IDE), importar los `.Shoot` de la app oficial de AJAZZ, vista previa del tiempo total.
- Por qué: las macros del AK992 no se pueden leer del teclado (solo hay copia local); sin biblioteca se pierden al reinstalar. `MacroEditor` ya es compartido.
- Viabilidad: `Ak992Macros` tiene el formato exacto (3.5). El formato `.Shoot` es de RE parcial; marcar como "requiere RE" solo la importación de ese formato.
- Esfuerzo: S. Riesgo: ninguno.

## S14. Probar los códigos de tecla aún sin resolver del AK992
- Dispositivo: AK992.
- Qué hace: modo "laboratorio" que asigna a una tecla un tipo y valor concretos y deja al usuario confirmar qué hace: 0x40 (apagar/suspender/despertar), 0x13 (DPI), 0x14 ("fire"), 0xA0 (funciones de firmware), valores 1 y 2 del tercer byte de la macro 0x70 ("Press Down"/"Release immediately"), 0x16/0x21/0x22/0x23/0x50/0x60/0xB0/0xC0.
- Por qué: el protocolo ya describe el formato pero la app oficial solo expone una parte. Teclas de sistema (suspender, apagar), cambio de perfil por tecla o cambio de modo de luz sin la combinación Fn serían útiles de verdad.
- Viabilidad: la escritura de keymap está verificada (F12→Z→fábrica). Cada prueba es reversible vía keymap de fábrica. Es "requiere prueba" para los códigos, no RE nueva.
- Esfuerzo: M. Riesgo: medio. Un código desconocido en la tecla equivocada no destruye nada, pero puede bloquear una tecla útil; probar solo en F12 u otra tecla de repuesto, con el usuario presente. Evitar 0xA0 con valores desconocidos cerca de Fn.

## S15. Mod-tap, layer-tap y teclas de capa en el H83
- Dispositivo: H83.
- Qué hace: asignar `MT(mod, tecla)`, `LT(capa, tecla)`, `OSM`, `TO/MO/TG/DF`, "Caps/Esc" y atajos con modificador desde el selector de teclas.
- Por qué: es lo más pedido en VIA después de las capas. Convertir la tecla Caps en Ctrl/Esc cambia el uso diario.
- Viabilidad: son códigos de VIA estándar. La aplicación ya trae un selector de teclas y capas Win/Mac. **Verificar** si el firmware de fábrica (QMK antiguo con VIA propietario, hooks 0x08005F04) interpreta los rangos de MT/LT/OSM; si el firmware no los tiene compilados, pulsarlos no hará nada. Requiere una prueba en un teclado con firmware v3.1 (no hay evidencia aún). Si no, "requiere firmware".
- Esfuerzo: M. Riesgo: medio (guarda en EEPROM de keymap; se puede restaurar desde el respaldo, ver S1).

## S16. Tap dance, combos y key override (firmware)
- Dispositivo: H83.
- Qué hace: ampliar la extensión (v3.1) con tap dance, combos y key overrides editables desde la app, guardados en el almacén EEPROM v3 (hay 914 bytes de macros y espacio libre limitado).
- Por qué: es lo que hace Vial por encima de VIA. Para un teclado de 83 teclas con pocas capas, los combos y tap dance liberan teclas.
- Viabilidad: requiere RE/firmware: el firmware de fábrica no tiene QMK completo, solo la ruta de procesamiento de teclas hookeable. Un tap-dance mínimo es viable porque ya hay un hook de VIA y uno de pintura, pero habría que enganchar el procesador de eventos de tecla (no identificado en `factory-re-notes.md`).
- Esfuerzo: L. Riesgo: alto (flashear, v3.2, migración de almacén). Solo con la aprobación del usuario y con la imagen de fábrica a mano; sigue siendo reversible con Esc/BOOT.

## S17. Editor de capa Fn del AK992
- Dispositivo: AK992.
- Qué hace: remapear lo que hace Fn+tecla (Fn+1/2/3, Fn+S/A, Fn+Espacio…).
- Por qué: la app oficial no lo tiene; sería una ventaja sobre la oficial.
- Viabilidad: requiere RE/firmware. Según la memoria, no se encontró tabla Fn en el keymap ni en el protocolo; las combinaciones parecen estar en el firmware. El comando 07 lee más allá de 384 bytes (bloque de ajustes, copia del keymap, descriptores USB) pero no hay tabla Fn. Sin parchear firmware Telink, no hay camino conocido; además el actualizador incluido es de nRF52833 y no debe ejecutarse.
- Esfuerzo: L. Riesgo: alto (firmware). Recomendación: **no hacer** salvo que aparezca evidencia; dejarlo documentado.

## S18. Hoja de atajos imprimible y compartir diseño
- Dispositivo: ambos.
- Qué hace: exportar el diseño actual (teclas, capas, colores) como imagen PNG/SVG o PDF para imprimir o compartir en foros.
- Por qué: barato y vistoso; el dibujo de teclado (`KeyboardArt`, `KeyboardView`) ya existe, también para el AK992 (medido del manual).
- Viabilidad: `RenderTargetBitmap` sobre `KeyboardView`; sin dependencias.
- Esfuerzo: S. Riesgo: ninguno.

---

## Notas
- Dependencias: S5 habilita S6, S8, S9, S12. S1 y S2 son prerrequisito de seguridad de S14, S15 y S7.
- Primeros candidatos (valor/esfuerzo): S1, S2, S3, S5, S6.
- Ideas de la lista que **no** son viables sin nueva información: S17, S16 (grande), S10/S7 (confirmar semántica con lecturas).
- Regla del proyecto a respetar: preguntar antes de escribir en el AK992 y decir cómo recuperar; flashear solo con visto bueno.
