# Instrucciones de trabajo — proyecto Unity FrankaVR

Lee primero `CONTEXTO_FRANKAVR_CODEX.md`. El proyecto Unity **real en disco** es la fuente de verdad; el contexto recoge decisiones y síntomas históricos.

- Responder en español, de forma directa y relativamente breve.
- Antes de editar, revisar `Assets`, escenas/prefabs, scripts, versiones duplicadas, `Packages/manifest.json` y `.meta`. Enumerar cambios previstos en forma breve.
- Priorizar llegar a un prototipo estable para la evaluación del **26 de octubre de 2026**. Evitar sobreingeniería y paquetes externos salvo necesidad justificada.
- No cambiar `PandaIK.endEffector` de `Soldador` al `Tip` del arco. No volver a activar límite vertical que impedía alcanzar pieza.
- Mantener teclado funcional sin BLE; la entrada debe ser híbrida. PC puede desplazarse con flechas; Cardboard gira cabeza independientemente del movimiento del robot.
- No duplicar clases/archivos (`ViewpointManager`, HUDs, WeldBeadRenderer, etc.) ni introducir otro panel HUD sin retirar/gestionar el anterior.
- Preservar `.meta`/GUID de Unity, escenas y prefabs; crear backup o trabajar bajo control de versiones antes de cambios significativos.
- No modificar física de soldadura, deposición ni IK por motivos meramente estéticos. La deposición debe salir de la punta consumible `ArcOriginPosition`.
- Distinguir claramente implementado, preparado, probado y pendiente. El BLE Android real y el build Cardboard no están confirmados.
- Nunca afirmar compilación o ejecución de Unity/Android salvo haberlo comprobado con herramientas reales.
- Si hay más de un enfoque, elegir el menor cambio seguro y entregar scripts/instrucciones coherentes con rutas actuales del proyecto.

## Cómo trabajar en este proyecto sin quemar tokens

Ruta del repo: `A:\01. Facultad\RV\FrankaVR`. Unity 6000.5.10f1. Ramas `Juan` y `main`
apuntan al mismo commit; trabajar en `Juan` y dejar `main` igual antes de subir.

1. **No mirar la pantalla si un archivo responde lo mismo.** Una captura cuesta como una
   página de texto. Para saber si Unity compiló: comparar la fecha de
   `Library/ScriptAssemblies/Assembly-CSharp.dll` contra el .cs editado, o buscar un símbolo
   nuevo con `strings -a ... | grep`. Para el resultado de una verificación:
   `cat Verificacion/Resultado_Unity.txt` (dice PASS o FAIL con el motivo). Capturar solo
   cuando se espera un diálogo o algo no cierra.
2. **Medir el baseline ANTES de tocar nada.** Correr la verificación relevante y anotar el
   número. Sin eso no se distingue "lo rompí yo" de "en esta máquina siempre dio así", y eso
   costó tres ciclos enteros el 02/12.
3. **Correr solo la verificación que toca el cambio**, no las seis. Las seis juntas, una vez,
   recién antes de subir. Qué cubre cada una: *Suavidad* = velocidad y rebotes del traslado;
   *Control de punta* = acercar/retirar/bloqueo/superficies; *Mando Wi-Fi* = celular, IMU y
   pivote sobre la punta; *Integracion N1-N5* = curso completo; *Ensenar y ejecutar M1* =
   grabar y reproducir trayectoria.
4. **Leer por partes.** `sed -n 'A,Bp'` o `grep -n` en vez del archivo entero, y no releer
   algo ya leído en la misma sesión.
5. **Agrupar llamadas** que no dependen una de otra en un solo mensaje.
6. **Editar con parches** (`python3` con reemplazo exacto, `sed -i`), nunca reescribiendo el
   archivo completo.
7. Ciclo para recompilar: editar en disco -> clic en la ventana de Unity -> `ctrl+r` ->
   esperar ~20 s -> si la escena cambió aparece "modified externally", clic en **Reload**
   (nunca Ignore ni Save: el disco es la versión buena).
8. **Subir**: las terminales de Windows son solo-clic (no se puede tipear), así que el push
   va por **Git GUI** (`Git GUI` en el menú Inicio -> Open Existing Repository ->
   `A:/01. Facultad/RV/FrankaVR` -> Push, con `Juan` y `main` seleccionadas con ctrl+clic).
   Desde la nube el push está bloqueado por red.
