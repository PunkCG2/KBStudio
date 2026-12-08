# KBStudio: ideas de funciones nuevas (Fable, 7/12/2026)

Investigación de solo lectura: memoria del proyecto, `docs/ak992-protocolo.md`, `docs/analisis-2026-12-06.md`, `firmware-src/factory-re-notes.md`, `h83_patch.c` y un repaso de `H83Studio/src`. No se habló con ningún teclado, no se compiló ni se flasheó nada.

Alcance: solo H83 Pro y AK992. Orden: de mayor a menor valor por esfuerzo. Esfuerzo: S = horas, M = 1-3 días, L = más o con RE/firmware.

Lo marcado **[verificar]** no lo comprobé en el código; lo demás lleva la pista en la que se apoya.

## Resumen

| Id | Título | Dispositivo | Esfuerzo | Riesgo |
|---|---|---|---|---|
| F1 | Ajustes de sistema del AK992 (bloqueo Win, NKRO, sondeo, Mac) | AK992 | S | Bajo (flash, cmd 06 ya usado) |
| F2 | Respaldo, exportar e importar del AK992 | AK992 | S | Bajo |
| F3 | Más tipos de tecla en el AK992 (ratón, energía, más multimedia) | AK992 | S | Bajo (hay que probar una vez) |
| F4 | Deshacer / rehacer y «volver a como estaba al abrir» | ambos | S-M | Ninguno nuevo |
| F5 | Icono en la bandeja, instancia única y arranque con Windows | app | S | Ninguno |
| F6 | Aviso en pantalla (OSD) de capa, Win/Mac y perfil | ambos | S-M | Ninguno (solo lecturas) |
| F7 | Constructor visual de teclas tap-hold y combinaciones | H83 | S | Ninguno nuevo |
| F8 | Herramientas de color por tecla: degradados, temas, imagen | ambos | S | Ninguno nuevo |
| F9 | Hoja de referencia: exportar el mapa a PNG / imprimir | ambos | S | Ninguno |
| F10 | Diagnóstico: traza HID y paquete de soporte | ambos | S | Ninguno |
| F11 | Macros: tiempos reales en el AK992 y biblioteca común | ambos | S-M | Bajo |
| F12 | Perfiles con nombre y cambio automático por programa activo | ambos | M | Desgaste de EEPROM/flash si se guarda |
| F13 | Importar / exportar el formato de VIA | H83 | S | Ninguno nuevo |
| F14 | Mapa de calor y estadísticas de uso | ambos | M | Privacidad (solo contadores) |
| F15 | Probador avanzado: rebotes, NKRO, tasa de sondeo | ambos | S-M | Ninguno |
| F16 | Luces dirigidas por el PC (pantalla, audio, avisos) | ambos | M-L | AK992: comando 0x12 nuevo |
| F17 | Atenuar o apagar luces por inactividad, bloqueo u horario | ambos | S-M | AK992: escribe flash |
| F18 | AK992 por 2.4G y nivel de batería | AK992 | M | Requiere sondas nuevas |
| F19 | Efectos propios en el añadido del H83 | H83 | M-L | Reflasheo + migración de store |
| F20 | Tap dance, combos y key overrides en el H83 | H83 | L | Reflasheo + RE de `process_record` |

---

## F1. Ajustes de sistema del AK992

- **Dispositivo:** AK992.
- **Qué hace:** un apartado «Ajustes» con bloqueo de la tecla Win, 6KRO/NKRO, tasa de sondeo, modo Windows/Mac, intercambio WASD/flechas y comportamiento de la perilla.
- **Por qué:** la app oficial lo ofrece y hoy solo se cambia con combinaciones Fn. Es lo que falta para no necesitar la app oficial.
- **Viabilidad:** los campos están en el registro de 29 bytes que ya se lee y se escribe: 0x13 `WFlag`, 0x14 `Key6Flag`, 0x15 `WinFlag`, 0x16 `PollingRate`, 0x1B `MacMode`, 0x1C `Wheel` (`ak992-protocolo.md` §3.3). `Ak992Lighting.cs` los conserva tal cual y solo edita los bytes 1-8. El comando 06 ya está en la lista permitida.
- **Pendiente:** los valores válidos de cada campo. `PollingRate` y `Wheel` hay que sacarlos del exe oficial (análisis estático). En el volcado de fábrica `Key6Flag` vale 0xFF, así que hay que tratar ese valor como «sin definir».
- **Esfuerzo:** S (más un rato de RE estático para los valores).
- **Riesgo:** bajo. Escribe flash con un comando ya probado. Un valor malo de sondeo se recupera con Fn+Espacio 3-5 s.

## F2. Respaldo, exportar e importar del AK992

- **Dispositivo:** AK992.
- **Qué hace:** pestaña Respaldo también para el AK992: instantánea con nombre de teclas, macros, luces y los 3 grupos de colores; restaurar; exportar e importar a un archivo.
- **Por qué:** el H83 la tiene y el AK992 no. En el AK992 importa más, porque el comando 07 nunca devuelve lo escrito: si se pierde `%AppData%\KBStudio\ak992-keymap.json` o `ak992-macros.json`, la configuración ya no se puede recuperar del teclado.
- **Viabilidad:** todo existe por separado: `Ak992Store`, `Ak992MacroStore`, lectura de colores (0A) y de luces (05). `BackupStore` y la validación `KeyboardBackup.Problem()` sirven de modelo. Los respaldos importados deben mostrar las macros antes de restaurar, como en el H83 (hallazgo 4 del análisis).
- **Extra barato:** detectar desincronización. Si las luces o los colores leídos no coinciden con la copia local (por ejemplo tras un Fn+Espacio), ofrecer «reenviar todo».
- **Esfuerzo:** S.
- **Riesgo:** bajo. Restaurar usa las mismas escrituras que ya hace la app.

## F3. Más tipos de tecla en el AK992

- **Dispositivo:** AK992.
- **Qué hace:** añade al selector botones de ratón (tipo 0x10), apagar / suspender / despertar (0x40) y los usos multimedia que faltan (correo, calculadora, Mi PC, navegador: lista completa en §3.2).
- **Por qué:** son funciones que el firmware ya entiende y que la app oficial ofrece. El selector actual tiene letras, funciones, numérico, modificadores, multimedia, Fn y macros (`Ak992KeysPanel.xaml.cs:140-147`).
- **Viabilidad:** codificación observada en el exe [O], pero sin probar en este teclado. Basta una prueba con permiso del usuario sobre una tecla (por ejemplo F12 → clic central).
- **Fuera de esta idea:** los códigos `A0 xx` (funciones internas: 1B, 24, 30, 31, 44) y los modos de macro `70 i 01/02`. Podrían dar acceso a funciones de la capa Fn, pero la semántica es desconocida: es una exploración aparte, tecla por tecla y con el usuario delante.
- **Esfuerzo:** S.
- **Riesgo:** bajo. Es el mismo comando 09; se vuelve atrás con «de fábrica».

## F4. Deshacer / rehacer

- **Dispositivo:** ambos.
- **Qué hace:** Ctrl+Z / Ctrl+Y para cambios de teclas, perilla, colores por tecla y macros, y un botón «volver a como estaba al abrir la app».
- **Por qué:** en el H83 cada clic se escribe al momento (`SetKey` en `MainWindow.Keymap.cs`), y en el AK992 también. Hoy un clic equivocado solo se arregla recordando qué había, o con un respaldo.
- **Viabilidad:** no hay nada parecido en la app (busqué `undo`). Basta una pila de operaciones (capa, fila, columna, antes, después) en la app; deshacer es otra escritura normal.
- **Esfuerzo:** S para teclas; M si incluye colores y macros.
- **Riesgo:** ninguno nuevo.

## F5. Bandeja, instancia única y arranque con Windows

- **Dispositivo:** app.
- **Qué hace:** icono en el área de notificación, minimizar a la bandeja, opción de arrancar con Windows y una sola instancia (la segunda trae la primera al frente).
- **Por qué:** es la base de F6, F12, F14, F16 y F17, que necesitan la app viva en segundo plano. La instancia única además evita un fallo conocido: dos KBStudio sobre el mismo H83 se corrompen las respuestas VIA.
- **Viabilidad:** `Shell_NotifyIcon` por P/Invoke, o `UseWindowsForms` para `NotifyIcon`; ninguna necesita NuGet. Ya existe un mutex para el bootloader (`SystemGuard.cs`), pero no uno de aplicación.
- **A tener en cuenta:** en segundo plano la app debe soltar el teclado o reducir el sondeo, para no molestar a VIA web ni a una build de desarrollo.
- **Esfuerzo:** S.
- **Riesgo:** ninguno para los teclados.

## F6. Aviso en pantalla de capa, modo y perfil

- **Dispositivo:** ambos.
- **Qué hace:** un rótulo pequeño y pasajero al mantener Fn (con las teclas de esa capa), al cambiar Win/Mac o Bloq Mayús, y en el AK992 al cambiar de perfil o de grupo de colores desde el teclado.
- **Por qué:** el H83 tiene 4 capas y dos modos; el aviso enseña qué hace cada tecla sin abrir la app.
- **Viabilidad:**
  - H83: `PK_STATE` (0x08) ya devuelve `layer_state` y Win/Mac, y `KeyboardSession.ReadLayerState()` ya lo usa el probador. Es un sondeo de lectura.
  - AK992: el canal de eventos `MI_01&COL03` manda 0x10XY / 0x11XY al cambiar de perfil y 0x0401 para refrescar (§3.6). La app aún no lo abre. Es de solo lectura.
- **Esfuerzo:** S (H83), M con el AK992.
- **Riesgo:** ninguno; no escribe.

## F7. Constructor visual de tap-hold y combinaciones

- **Dispositivo:** H83.
- **Qué hace:** un asistente «al tocar hace X, al mantener hace Y» para `LT(capa, tecla)`, `MT(mods, tecla)`, `OSM`, `OSL`, `TT` y combinaciones tipo Ctrl+Mayús+tecla, sin escribir el código a mano.
- **Por qué:** es la función más útil de VIA/Vial para escribir cómodo (Espacio/capa, Bloq Mayús como Ctrl/Esc), y no necesita firmware nuevo.
- **Viabilidad:** `KeycodeCatalog` ya convierte en los dos sentidos `LT`, `MT`, `OSM`, `OSL` y modificadores (`KeycodeCatalog.cs:161-236`). Falta la interfaz **[verificar: no vi un constructor en `MainWindow.Keymap.cs`]**. El firmware de fábrica es QMK con VIA, que procesa estos códigos en el núcleo **[verificar con una tecla: que tap-hold no esté desactivado en esa build]**.
- **Esfuerzo:** S.
- **Riesgo:** ninguno nuevo; es un código de tecla más.

## F8. Herramientas de color por tecla

- **Dispositivo:** ambos.
- **Qué hace:** degradado entre dos teclas o por filas/columnas, temas listos (WASD, por zonas, por tipo de tecla), copiar de un grupo a otro en el AK992, pasar un esquema de un teclado al otro y pintar a partir de una imagen.
- **Por qué:** hoy se pinta seleccionando teclas y eligiendo un color. Los temas dan resultado en un clic.
- **Viabilidad:** todo es cálculo en la app sobre `PerKeyEditor` y `Ak992ColorsPanel`. `KeyboardArt` ya tiene las posiciones de las teclas de ambos teclados, que es lo que hace falta para degradados e imágenes.
- **Esfuerzo:** S.
- **Riesgo:** ninguno nuevo.

## F9. Hoja de referencia del mapa de teclas

- **Dispositivo:** ambos.
- **Qué hace:** exporta a PNG (o imprime) el dibujo del teclado con todas las capas y los nombres de las macros.
- **Por qué:** sirve para aprender un mapa nuevo y para compartirlo.
- **Viabilidad:** `KeyboardView` ya dibuja las teclas con sus etiquetas; `RenderTargetBitmap` lo vuelca sin dependencias.
- **Esfuerzo:** S.
- **Riesgo:** ninguno.

## F10. Diagnóstico: traza HID y paquete de soporte

- **Dispositivo:** ambos.
- **Qué hace:** una vista opcional con los paquetes enviados y recibidos (con nombre de comando) y un botón «guardar diagnóstico» que junta versión de la app, modelo, versión de protocolo VIA, tiempo encendido, versión del añadido, respuesta 03 del AK992, ajustes y `error.log`.
- **Por qué:** los dos protocolos son de ingeniería inversa. Cuando algo falle, la traza es lo que hará falta. Hoy solo existe `error.log` con excepciones (`App.xaml.cs`).
- **Viabilidad:** hay un único punto de paso en cada lado: `ViaClient.Send` y `Ak992Device`. `GetUptimeMs` y `KeyboardValueId.FirmwareVersion` ya existen.
- **A tener en cuenta:** la traza no debe guardar el estado de la matriz ni el texto de las macros sin avisar.
- **Esfuerzo:** S.
- **Riesgo:** ninguno.

## F11. Macros: tiempos reales en el AK992 y biblioteca común

- **Dispositivo:** ambos.
- **Qué hace:** (a) en el AK992, respetar las pausas grabadas o un bloque «esperar N ms», en lugar de los 10 ms fijos; (b) eventos de ratón en macros del AK992; (c) una biblioteca de macros con nombre para copiarlas entre los dos teclados y exportarlas.
- **Por qué:** algunas aplicaciones pierden teclas con 10 ms, y otras necesitan pausas largas.
- **Viabilidad:** el formato ya lleva un retardo de 16 bits por evento (§3.5) y `Ak992Macros` lo fija a 10 ms. Los tipos 1, 4 y 5 son de ratón [O], sin probar. `MacroEditor` ya es común a los dos teclados.
- **Límite:** 3072 bytes en total en el AK992 y 914 en el H83. Conviene enseñar el espacio usado.
- **Esfuerzo:** S (pausas), M con ratón y biblioteca.
- **Riesgo:** bajo; mismo comando 0x15 ya verificado.

## F12. Perfiles con nombre y cambio automático por programa

- **Dispositivo:** ambos.
- **Qué hace:** guardar perfiles (teclas + luces + colores + macros), cambiar entre ellos desde la bandeja o con un atajo, y reglas «cuando esté en primer plano X.exe, usa el perfil Y».
- **Por qué:** es lo que distingue a Synapse, Wootility o iCUE de VIA. Ninguno de los dos teclados tiene perfiles propios utilizables (en el AK992 solo el perfil 0 tiene datos).
- **Viabilidad:**
  - Programa activo: `SetWinEventHook(EVENT_SYSTEM_FOREGROUND)` + `GetWindowThreadProcessId`, por P/Invoke.
  - H83, luces: `SetLighting` y los colores por tecla se aplican en vivo sin «guardar», así que cambiar solo la iluminación no gasta EEPROM.
  - H83, teclas: `DynamicKeymapSetBuffer` escribe EEPROM en cada cambio. El almacenamiento reparte el desgaste, pero no conviene hacerlo en cada Alt+Tab.
  - AK992: 06, 09 y 0B escriben flash siempre.
- **Recomendación:** el cambio automático solo de iluminación por defecto; el de teclas, manual o con una espera larga y con aviso.
- **Depende de:** F5. Reutiliza F2 y el respaldo del H83 como formato del perfil.
- **Esfuerzo:** M.
- **Riesgo:** desgaste de EEPROM/flash si se cambian teclas a menudo; hay que limitar la frecuencia.

## F13. Importar / exportar el formato de VIA

- **Dispositivo:** H83.
- **Qué hace:** leer y escribir el JSON que guarda VIA («Save + Load»: capas, macros, perilla).
- **Por qué:** permite traer la configuración que el usuario tuviera en VIA y compartirla con otros dueños del H83/V83P.
- **Viabilidad:** `KeyboardBackup` ya guarda capas, perilla y macros como texto de códigos QMK, que es casi el mismo contenido. Es una conversión de formato, con la misma revisión de macros que los respaldos importados.
- **Esfuerzo:** S.
- **Riesgo:** ninguno nuevo.

## F14. Mapa de calor y estadísticas de uso

- **Dispositivo:** ambos.
- **Qué hace:** cuenta pulsaciones por tecla, las pinta como mapa de calor sobre el dibujo y, si se quiere, las manda al teclado como colores por tecla.
- **Por qué:** ayuda a decidir qué teclas mover, y es vistoso.
- **Viabilidad:**
  - AK992: `RawInputWatcher` ya recibe las teclas filtradas por VID/PID. Habría que usar `INPUTSINK` para todas, no solo para Impr Pant.
  - H83: Raw Input por VID/PID igual que en el AK992 (el sondeo de la matriz cada 40 ms pierde pulsaciones y por Bluetooth no sirve).
- **Privacidad:** guardar solo contadores por tecla, nunca el orden ni el texto. Apagado por defecto y con indicador visible, porque técnicamente es escuchar el teclado en segundo plano.
- **Depende de:** F5.
- **Esfuerzo:** M.
- **Riesgo:** ninguno para los teclados; sí de confianza si no se explica bien.

## F15. Probador avanzado

- **Dispositivo:** ambos.
- **Qué hace:** detecta rebotes (dos pulsaciones de la misma tecla en menos de N ms), mide cuántas teclas simultáneas llegan (NKRO), estima la tasa de sondeo real y marca las teclas aún no probadas.
- **Por qué:** sirve para diagnosticar interruptores que fallan y para comprobar F1 (NKRO y sondeo) sin herramientas externas.
- **Viabilidad:** Raw Input da marcas de tiempo suficientes; el probador ya tiene registro de pulsaciones y leyenda (`MainWindow.Tester.cs`, `Ak992TesterPanel`).
- **Esfuerzo:** S-M.
- **Riesgo:** ninguno.

## F16. Luces dirigidas por el PC

- **Dispositivo:** ambos.
- **Qué hace:** el PC pinta el teclado en tiempo real: color medio de la pantalla, visualizador de audio, parpadeo por notificación o temporizador.
- **Por qué:** es la función estrella de la app oficial del AK992 (modos audio y captura de color) y de Synapse/iCUE.
- **Viabilidad:**
  - AK992: comando 0x12, 126 × RGB por slot, con el modo en 0xFE (§3.3 y §3.4). Trama observada [O]; que sea volátil es inferido [I]. Hay que añadir 0x12 a `AllowedCommands` y probarlo con permiso.
  - H83: `PK_COLORS` ya es editable en vivo sin guardar. Son 9 LEDs por paquete, unos 11 paquetes para 92 LEDs: da para unos 10-20 cuadros por segundo.
  - Pantalla: muestreo con GDI. Audio: WASAPI en modo loopback por COM, sin NuGet, que es la parte laboriosa.
- **Esfuerzo:** M (pantalla y avisos), L con audio.
- **Riesgo:** AK992: comando nuevo y un cambio de modo que escribe flash una vez. H83: ninguno nuevo si no se guarda. En ambos, al salir hay que restaurar el efecto anterior.

## F17. Luces según inactividad, bloqueo u horario

- **Dispositivo:** ambos.
- **Qué hace:** baja o apaga la iluminación cuando el PC se bloquea, tras N minutos sin uso o en un horario nocturno, y la restaura después.
- **Por qué:** por cable ninguno de los dos se apaga solo (el AK992 solo lo hace en inalámbrico, a los 5 min).
- **Viabilidad:** `WTSRegisterSessionNotification` y `GetLastInputInfo`. En el H83 el brillo se cambia en vivo sin guardar. En el AK992 cada cambio es un 06 que escribe flash; el comando 0x1C parece ser el apagado global, pero su semántica es inferida y está fuera de la lista permitida.
- **Depende de:** F5.
- **Esfuerzo:** S (H83), M con el AK992.
- **Riesgo:** AK992: desgaste de flash si se dispara a menudo; limitar a bloqueo y horario.

## F18. AK992 por 2.4G y nivel de batería

- **Dispositivo:** AK992.
- **Qué hace:** configurar el teclado también a través del receptor 2.4G y mostrar la batería.
- **Por qué:** hoy la app solo ve el teclado por cable.
- **Viabilidad:** el receptor es el PID 0x50C3, con bloques de 0x18 bytes, espera de 5 s y sonda 0xAA antes de cada operación (§1.1). El comando 0x1A lee 6 bytes de estado y la app oficial manda uno a la interfaz, probablemente la batería [I]. Requiere sondas de solo lectura nuevas (0x1A y 0xAA) y ampliar la lista permitida.
- **Esfuerzo:** M.
- **Riesgo:** bajo si se empieza por lecturas. Es el mismo teclado con otro PID, así que no amplía el alcance.

## F19. Efectos propios en el añadido del H83

- **Dispositivo:** H83.
- **Qué hace:** efectos que el firmware de fábrica no trae, dibujados por el añadido: degradado fijo, respiración sobre los colores por tecla, colores distintos por capa base (Win/Mac), temporizador de apagado de luces también por cable.
- **Por qué:** funcionan sin la app abierta y por Bluetooth, cosa que F16 y F17 no pueden.
- **Viabilidad:** el gancho `h83_paint` ya pinta por pasadas de 19 LEDs y hay unos 200 KB de flash libres (`factory-re-notes.md`). Necesita un store v4 con migración desde v3 y pasar por `host_test.c`.
- **Esfuerzo:** M-L.
- **Riesgo:** reflasheo y cambio del formato en EEPROM. Hay que mantener la migración y el pintado por pasadas (nota de `h83-firmware-state`). Recuperación: Esc al conectar + imagen de fábrica.

## F20. Tap dance, combos y key overrides en el H83

- **Dispositivo:** H83.
- **Qué hace:** doble toque para otra función, pulsar dos teclas a la vez para una tercera, y cambiar lo que hace Mayús+tecla.
- **Por qué:** es lo que Vial añade sobre VIA.
- **Viabilidad:** **requiere RE y firmware.** VIA no tiene comandos para esto y el firmware de fábrica no es Vial. Habría que encontrar en el binario un punto de enganche en el procesado de teclas (`process_record_kb/user`), escribir la lógica en el añadido, darle sitio en la EEPROM (hoy 2048 bytes repartidos entre mapa, macros y store) y ampliar el protocolo del canal 0.
- **Alternativa barata:** F7 cubre el caso más habitual (tocar/mantener) sin tocar el firmware.
- **Esfuerzo:** L.
- **Riesgo:** alto en comparación: un fallo en ese camino deja teclas sin responder. Mismo plan de recuperación que F19.

---

## Descartado a propósito

- **Actualizar el firmware del AK992:** el actualizador incluido es para nRF52833 y el chip es Telink. No tocar.
- **Botón de restablecer de fábrica por comando (AK992 0x0D, VIA 0x0A):** ya existe la vía física (Fn+Espacio; Esc al conectar) y los respaldos. No compensa quitarlos de la lista de comandos prohibidos.
- **Editor de la capa Fn del AK992:** el protocolo no tiene campo de capa y no se encontró tabla Fn; está en el firmware.
- **Hilo propio para el dispositivo (P8) y optimización del firmware (P9):** ya se decidió no hacerlos.

## Orden sugerido

1. F1, F2 y F3: dejan el AK992 a la par de su app oficial con comandos ya permitidos.
2. F4, F7, F8 y F9: mejoras de edición sin riesgo.
3. F5 y F10: base para todo lo que corre en segundo plano y para depurar.
4. F6, F12 y F17 sobre esa base.
5. El resto según interés; F19 y F20 solo si se acepta reflashear.
