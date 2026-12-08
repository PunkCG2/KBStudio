# KBStudio: ideas consolidadas (7/12/2026)

Fuentes: [ideas-opus.md](ideas-opus.md) (O), [ideas-sonnet.md](ideas-sonnet.md) (S), [ideas-fable.md](ideas-fable.md) (F).
Alcance: solo H83 Pro y AJAZZ AK992.
Criterio (7/12/2026): fuera las funciones del teclado que solo funcionan con KBStudio en segundo plano. Se mantienen las herramientas de análisis y mantenimiento que se usan desde la app.
Esfuerzo: S pequeño, M medio, L grande. Decisión: a rellenar en la revisión.

## A. Coinciden los tres (prioridad alta)

| # | Idea | Disp. | Fuentes | Esf. | Riesgo / nota | Decisión |
|---|------|-------|---------|------|---------------|----------|
| C1 | Ajustes de sistema AK992: Win lock, NKRO/6KRO, polling rate, modo Mac, WASD⇄flechas, perilla (bytes 0x13-0x1C del registro de luces) | AK992 | O1 S7 F1 | S | Misma ruta de escritura que Iluminación. Falta confirmar valores válidos (exe oficial) y una prueba en vivo con permiso | Sí, solo fase 1: Win lock (0x15) y Mac mode (0x1B). NKRO, polling, WFlag y Wheel aplazados |
| C2 | Deshacer/rehacer y "cambios pendientes / revertir" | ambos | O5 S2 F4 | S-M | Sin riesgo de hardware. Clave en AK992: cmd 07 no devuelve lo escrito | Sí, alcance completo: teclas, perilla, colores por tecla, macros y botón «revertir» |
| C3 | Instancia única por teclado | app | O14 S3 F5 | S | Evita el fallo de dos instancias sobre el H83. Sin bandeja ni arranque con Windows | Sí, por teclado: un mutex por dispositivo, tomado al conectar y soltado al desconectar |
| C6 | Exportar/importar/respaldo completo (teclas, luces, colores, macros) | ambos (urgente AK992) | O8 S1 F2 | S | El JSON local es la única copia del AK992 | Sí, solo base: pestaña Respaldo AK992 + archivo .kbs para ambos. Desincronización aplazada |
| C7 | Mapa de calor y estadísticas de escritura | ambos | O7 S8 F14 | M | Análisis. Registra solo mientras la app está abierta. Privacidad: contar teclas, nunca guardar texto | No: descartado (solo contaría con la app abierta) |
| C8 | Diagnóstico: log, traza HID, "copiar diagnóstico" | app | O13 S3 F10 | S-M | Ninguno | Sí, completo: log rotativo, botón de diagnóstico y traza en vivo. Sin texto de macros ni matriz salvo modo detallado |
| C10 | Más tipos de tecla AK992 (ratón 0x10, energía 0x40, multimedia, modos 0x70 valores 1/2, 0xA0) | AK992 | O11 O12 S14 F3 | S | Codificación vista en el exe, sin probar: prueba con permiso | Sí, solo documentados: ratón 0x10, sistema 0x40, multimedia 0x30 que falta. Laboratorio (A0, 70 i 01/02, resto) aplazado |
| C11 | Mod-tap / layer-tap / one-shot guiados en H83 | H83 | O9 S15 F7 | S-M | Confirmar que la build de fábrica procesa estos keycodes; el catálogo ya los convierte | No: descartado (basta la caja de código manual) |
| C12 | Tap dance / combos / key overrides en H83 | H83 | O10 S16 F20 | L | Cambio de firmware del add-on + store EEPROM nuevo + reflasheo | No: descartado (coste L, riesgo alto) |
| C13 | Batería / conexión (2.4G, PID 0x50C3, cmd 0x1A), mostrado al abrir la app | AK992 (H83 RE) | O16 S10 F18 | M | Hipótesis hasta una prueba de solo lectura | Sí, solo batería AK992 (0x1A, tras prueba de lectura con permiso). 2.4G y H83 fuera |

## B. Dos fuentes

| # | Idea | Disp. | Fuentes | Esf. | Nota | Decisión |
|---|------|-------|---------|------|------|----------|
| C14 | Búsqueda global de keycodes/teclas | ambos | O15 S4 | S | | Sí, solo filtro en el selector. Ctrl+K sobre lo asignado fuera |
| C15 | Biblioteca de macros (import/export) y tiempos reales en AK992 (hoy 10 ms fijos) | ambos | S13 F11 | S-M | Tiempos reales: verificar formato del blob | Sí, todo menos .Shoot: biblioteca + export/import, espacio usado, pausa mínima AK992 configurable, ratón en macros AK992 (tras prueba con permiso). Nota: los bloques Esperar ya se respetan en AK992 |
| C16 | Hoja de atajos imprimible / exportar mapa a PNG | ambos | S18 F9 | S | | No: descartado (no necesario) |
| C17 | Herramientas y biblioteca de esquemas de color por tecla | ambos | O17 F8 | S | | No: descartado |

## C. Una sola fuente

| # | Idea | Disp. | Fuente | Esf. | Nota | Decisión |
|---|------|-------|--------|------|------|----------|
| C18 | Diff visual: configuración actual frente a un respaldo | ambos | O18 | S-M | Encaja con C6 | Aplazado (extra de C6) |
| C20 | Importar/exportar formato VIA | H83 | F13 | S-M | | Sí: JSON de VIA (capas, macros, perilla), con revisión de macros al importar |
| C21 | Probador avanzado (chatter, tiempos, rollover) | ambos | F15 | S-M | Solo mientras se prueba | Sí, sin sondeo: rebotes, teclas sin probar, rollover |
| C23 | Efectos propios en el add-on del H83 | H83 | F19 | L | Reflasheo, store v4 | No: descartado |

## Iluminación con Fn (hecho)

- Resaltado con Fn del H83 (add-on v3.1, `paint_layer`), hablado el 8/12/2026:
  - L1, color por tipo de función: decidido paleta **fija** en el firmware (`layer_mode = 2`, sin cambio de EEPROM; el store v3 ocupa 307 de 312 bytes). Requiere build + reflasheo con permiso.
  - L2, teclas de iluminación con Fn pulsado: prueba en vivo el 8/12/2026. El brillo funciona y nunca desaparece (el firmware ya tiene mínimo); RGB_TOG funciona. Con colores por tecla activos, MOD/HUI/SAI/SPI (y la perilla = SAD/SAI) no se ven nunca; sin ellos se ven atenuados bajo el resaltado. Decidido: con colores por tecla activos, esas teclas se pintan como «sin función»; sin pausa (opción b descartada); sin brillo mínimo (a innecesaria); con RGB apagado no hay resaltado (c aceptada).
  - Hecho el 8/12/2026: add-on v3.2 flasheado (SHA 764fd15a…, 72 pruebas en `host_test.c`) y selector «Color según la función» en la app (build Debug). El usuario lo verificó en el teclado.

## Descartadas

Funciones del teclado que necesitan la app en segundo plano (7/12/2026):
- C3 (parte): icono en bandeja y arranque con Windows (O3 S5 F5). Solo servía de base a las funciones en segundo plano. Se mantiene la instancia única.
- C4: perfiles con cambio automático por programa (O2 S6 F12). Guardar y aplicar perfiles a mano queda cubierto por C6.
- C5: aviso en pantalla (OSD) de capa, Win/Mac, Caps, perfil (O4 S9 F6).
- C9: luces dirigidas por el PC: audio, color de pantalla, reloj (O6 S11 F16).
- C19: atajo global para cambiar de perfil (S12).
- C22: luces por inactividad, bloqueo u horario desde el PC (F17).

Por los informes:
- Editor de capa Fn del AK992 (S17): no se encontró tabla Fn.

## Orden sugerido (para discutir)

1. C6 respaldo AK992, C3 instancia única, C1 ajustes de sistema AK992.
2. C2 deshacer, C8 diagnóstico, C14 búsqueda.
3. C10 tipos de tecla AK992, C11 mod-tap/layer-tap H83.
4. Resto según interés. C12 y C23 requieren firmware; C1, C10 y C13 requieren pruebas en vivo con permiso.
