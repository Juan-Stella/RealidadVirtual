# Guía del mando celular (actualizada el 01/12/2026)

Se usan dos celulares: **celular A** con la app FrankaVR en el Cardboard (visualización) y **celular B** como mando del robot, en el navegador. No hace falta hardware, ni PC intermedia, ni instalar una app en B. Reemplaza al mando ESP32 (que sigue funcionando: los dos entran por el mismo camino).

Está escrita para el equipo y para otra IA que retome el trabajo. Antes de tocar nada, leer `AGENTS.md` y `CONTEXTO_FRANKAVR_CODEX.md`.

## 1. Cómo funciona

```
Celular B (Chrome/Safari)                Celular A (app FrankaVR, o el Editor en la PC)
MandoCelular.html  --POST /mando-->  PhoneControllerServer (HTTP, puerto 8080)
   ~22 líneas CTL por segundo              │ misma línea CTL que el ESP32
                                           ▼
                                   GlovePacketBridge.OnBleMessage
                                           ▼
                                   HandControllerInput → HybridTeleopInput
                                   (control de punta, guía de costura, enseñar/ejecutar)
```

- La propia app abre un servidor HTTP mínimo en el puerto **8080**: `GET /` entrega la página del mando y `POST /mando` recibe una línea `CTL`.
- La página arma **exactamente** la línea `CTL` del firmware del ESP32 (`Hardware/FrankaVR_Mando/FrankaVR_Mando.ino`):
  `CTL,jx,jy,gatillo,acercar,retirar,ok,deshacer,borrar,altura,calibrar,vista,imu,qw,qx,qy,qz`
  Por eso Unity no distingue entre el celular y el mando físico, y no se tocaron ni la física, ni la IK, ni la deposición.
- La idea sale del modo "Actuador" del HMI de la CAVE (Drive "Cave Nov 2026" → `2_Servidor_y_HMI/hmi`: `web/index.html` y `puente.py`). De ahí se tomaron el estilo visual, el manejo de toques (pointer capture), el envío serializado con tiempo máximo de espera y el aviso "sin respuesta". El proxy Python y la JoystikApp de la CAVE **no** se usan: Unity sirve la página directamente.

## 2. Archivos

| Archivo | Qué es |
|---|---|
| `Assets/FrankaVR/Input/PhoneControllerServer.cs` | Servidor HTTP (TcpListener, sin paquetes externos). Encola las líneas y las pasa al puente en `Update`. Publica `PhoneControllerServer.CurrentUrl`. |
| `Assets/FrankaVR/Input/Resources/MandoCelularCert.bytes` | Certificado autofirmado (PFX) para servir la página también por HTTPS en el 8443 (GIRO). Es solo de prueba para la red local, no es un secreto. |
| `Assets/FrankaVR/Input/Resources/MandoCelular.html` | La página del mando: HTML/CSS/JS en un solo archivo, sin librerías. Se carga como `TextAsset` con `Resources.Load("MandoCelular")`. |
| `Assets/Input/GlovePacketBridge.cs` | En `Awake` agrega `PhoneControllerServer` junto a `UdpControllerReceiver` (una línea). No hace falta tocar la escena. |
| `Assets/FrankaVR/V6/VR/VRTrainingHUDV6.cs` | Fuera de la práctica, el HUD muestra "Mando celular: abrí http://IP:8080 en el otro celular" (mientras no haya un mando conectado). |
| `Assets/Editor/FrankaVRProjectChecks.cs` | La verificación *Mando Wi-Fi (UDP)* ahora también prueba el mando celular por HTTP: la página, el rechazo de un paquete inválido, que tome el mando, que mueva la torcha y que se libere al cortar. |

## 3. Puesta en marcha

### Red (una de estas)
1. **Hotspot (recomendado para la demo, no depende del Wi-Fi de la facultad):** el celular B comparte internet (zona Wi-Fi) y el celular A se conecta a esa red.
2. **Mismo router Wi-Fi:** los dos celulares en la misma red. Algunas redes de facultad aíslan a los clientes entre sí ("client isolation"): en ese caso usar la opción 1.
3. **Prueba en la PC:** Unity en Play en la PC y el celular B en la misma red que la PC. La primera vez, Windows pregunta por el firewall del Editor de Unity: permitir en **redes privadas**. Si no aparece el cartel o se rechazó, abrir el puerto en PowerShell como administrador:
   `New-NetFirewallRule -DisplayName "FrankaVR mando celular 8080" -Direction Inbound -Protocol TCP -LocalPort 8080 -Action Allow -Profile Private`

### Pasos
1. Abrir la app en el celular A (o Play en el Editor). Antes de ponerlo en el visor, leer en el HUD la dirección, por ejemplo `http://192.168.43.120:8080`. También queda en el log: `[Mando celular] Abrir en el otro celular: ...`.
2. En el celular B, abrir esa dirección **escribiendo `http://`** en Chrome o Safari.
3. Tocar **Pantalla completa** (en Android además fija la orientación horizontal). Arriba tiene que decir **"Conectado · Entrada: Mando"** en verde.
4. Poner el celular A en el Cardboard. Al terminar, el operario mira hacia adelante y toca **RECENTRAR** (el robot también vuelve a la pose inicial).

## 4. Controles

Disposición en horizontal: la palanca bajo el pulgar izquierdo y el GATILLO bajo el pulgar derecho (multitáctil: se pueden usar los dos a la vez).

| Botón en el celular | Campo CTL | Qué hace (igual que el mando ESP32) |
|---|---|---|
| Palanca (analógica) | jx, jy | Mueve la torcha (derecha y adelante según la vista). Grabando: avanza sobre la junta, más palanca = más rápido. En MOVERSE: camina. |
| ALTURA (interruptor, amarillo) | altura | Con ALTURA prendida, la palanca arriba/abajo sube y baja la torcha (grabando: distancia a la pieza). Equivale a la palanca apretada del ESP32. |
| GATILLO (mantener) | gatillo | Grabar la trayectoria (como Espacio). Al soltar se corta. |
| ACERCAR | acercar | La torcha va sola al inicio de la junta (B). |
| RETIRAR | retirar | Aleja la torcha (C); durante la ejecución, aborta. |
| OK | ok | Activa el botón que se está mirando; si no se mira ninguno y hay trayectoria, ejecuta (Enter). |
| DESHACER | deshacer | Borra el último tramo (Z). |
| BORRAR (mantener 0,9 s) | borrar | Borra toda la trayectoria (R). Con una pulsación corta no hace nada. |
| VISTA | vista | Cambia el punto de vista. Equivale a ACERCAR largo del ESP32. |
| RECENTRAR | calibrar + `POST /inicio` | El robot **vuelve a la pose inicial del juego** (punta en `TipStart`, torcha vertical): sube 5 cm, se traslada en alto y baja, como ACERCAR. Mover la palanca o apretar el gatillo corta la vuelta. Además recentra el Cardboard y toma la inclinación actual como cero (lo mismo que OK largo del ESP32). |
| Inclinar ▲ ▼ (mantener) | imu + cuaternión | Inclina la torcha hacia adelante/atrás según la vista (ángulo de avance), a 35°/s, hasta 60°. |
| Inclinar ◀ ▶ (mantener) | imu + cuaternión | Inclina la torcha a los lados (ángulo de trabajo). |
| GIRO (interruptor, verde) | imu + cuaternión | La torcha copia la inclinación del celular, igual que la IMU del ESP32. Ver 4.1. |

Las acciones (ACERCAR, OK, etc.) se mandan como un pulso de unos 180 ms y al menos 2 paquetes, igual que el firmware: así un paquete perdido no las borra. Unity actúa en el flanco de subida.

### 4.1 Inclinación (IMU virtual)

La línea CTL trae un cuaternión de IMU (`imu,qw,qx,qy,qz`, en ejes de Unity). La página arma ese cuaternión, así que Unity no cambió: `HandControllerInput.TryOrientation` toma como cero la orientación del primer paquete con `imu=1` (o la del momento de RECENTRAR) y le aplica a la torcha solo el giro desde ahí, sin saltos. Mientras no se toque ninguna flecha ni GIRO, la página manda `imu=0` y la orientación queda como antes (teclado y guía de costura).

- **Flechas:** mientras se mantienen, giran el cuaternión en ejes de la vista: ▲ = Rx+, ▶ = Rz− (Unity es de mano izquierda).
- **GIRO:** usa `RelativeOrientationSensor` (o `deviceorientation` si no está), lo pasa a ejes de la pantalla según `screen.orientation.angle` (como `DeviceOrientationControls` de three.js) y lo convierte a Unity espejando z: `(w, −x, −y, z)`. Se usa con el celular **parado en horizontal** (pantalla hacia el usuario). Inclinar la parte de arriba hacia adelante = ▲; girarlo como un volante hacia la derecha = ▶. (El 01/12 se probó detectar el celular acostado; se volvió atrás a pedido del usuario.)
- **Página segura (HTTPS):** los navegadores solo dan el giroscopio en páginas seguras. Por eso la app sirve la misma página también en **`https://IP:8443`**, con un certificado propio autofirmado (`Resources/MandoCelularCert.bytes`, contraseña `frankavr`, vence el 02/01/2028). Si se toca GIRO en la versión `http://`, la página muestra el enlace a la segura. La primera vez el navegador avisa que la conexión "no es privada":
  - **iPhone (Safari):** *Mostrar detalles* › *visitar este sitio web* › confirmar. Después, al tocar GIRO, Safari pide permiso para "movimiento y orientación": *Permitir*.
  - **Android (Chrome):** *Configuración avanzada* › *Acceder a … (sitio no seguro)*.
  - Alternativa solo para Android, sin HTTPS: `chrome://flags` › *Insecure origins treated as secure* › agregar `http://IP:8080` › *Relaunch*.
  - Si GIRO no recibe datos en 1,5 s, se apaga solo y muestra un aviso.
  - Para regenerar el certificado (Git Bash): `openssl req -x509 -newkey rsa:2048 -nodes -keyout key.pem -out cert.pem -days 397 -subj "/CN=FrankaVR Mando Celular" -addext "subjectAltName=DNS:frankavr.local" -addext "extendedKeyUsage=serverAuth"` y después `openssl pkcs12 -export -in cert.pem -inkey key.pem -out MandoCelularCert.bytes -passout pass:frankavr -keypbe PBE-SHA1-3DES -certpbe PBE-SHA1-3DES -macalg sha1`. iOS rechaza certificados de más de 825 días, y Mono necesita el PFX en 3DES.


### 4.2 Giro sobre la punta

Al inclinar la torcha (flechas, GIRO, IMU del ESP32 o I/K/J/L), la punta se queda en su lugar y el brazo se acomoda alrededor. Todo está en `WeldingTeleopController.ApplyMotion`; no se tocaron la IK, ni `PandaIK.endEffector`, ni la deposición.

1. **Pivote:** mientras cambia el eje pedido (y medio segundo después), el objetivo del TCP se calcula con la inclinación **pedida**: `FromToRotation(Ik.ToolAxisWorld(), axis) * offset`. Después vuelve a la geometría real, que es exacta aunque la IK no llegue al ángulo.
2. **Ritmo de giro:** el brazo físico tarda en trasladar la muñeca. Por eso, fuera de aproximación, programa y vuelta al inicio, el eje pedido avanza a lo sumo a `MaxTurnRateDeg` (60 °/s), multiplicado por un factor que baja cuando la IK se atrasa (`TurnPacePositionTolerance` 15 mm, `TurnPaceAngleTolerance` 5°), con un mínimo de 0,2 para no congelarse.

Medido en el Editor el 01/12 (inclinar ~14° con la IMU del celular y la punta quieta antes; la torcha mide 177 mm desde el TCP):

| Variante | Tiempo hasta 90 % del giro | Desvío máx. de la punta | Final |
|---|---|---|---|
| Original | 0,8 s | 21–22 mm | 2,5 mm |
| Solo pivote | 0,8 s | 13 mm | 2,4 mm |
| Pivote + aviso de velocidad a la IK | — | 16–19 mm | 2,3 mm |
| Más peso a la orientación durante el giro (0,6–1) | 0,4–0,5 s | 21–26 mm | 2,1 mm |
| Menos peso (0,1–0,15) | 1,1–1,2 s | 18–29 mm | 2,6 mm |
| **Pivote + ritmo 15 mm / 5° (elegido)** | 1,7 s | **7–8,5 mm** | 2,6 mm |
| Pivote + ritmo 10 mm | 2,0 s | 5,5 mm | 3 mm |

Para que la punta se corra menos, hay que girar más lento (bajar `MaxTurnRateDeg` o las tolerancias en el Inspector). La verificación *Mando Wi-Fi (UDP)* exige menos de 12 mm.

## 5. Seguridad y comportamiento ante fallas

- Si la app no recibe nada durante **0,35 s** (`HandControllerInput.TimeoutSec`), suelta el gatillo y la palanca y vuelve al teclado. Pasa si se cae el Wi-Fi, si se bloquea el celular B o si se cambia de pestaña. Además, la página suelta todo al pasar a segundo plano.
- **Un solo celular manda a la vez.** Si otro celular intenta mandar mientras el primero sigue activo, el servidor lo rechaza durante 2 s (`OwnerTimeoutSec`) y la página muestra "Rechazado: otro celular tiene el mando".
- Cada envío espera como máximo 1,5 s: con Wi-Fi inestable, un pedido colgado no frena a los siguientes. Si pasan 2 s sin respuesta, la página muestra "Sin respuesta de la app · revisá el Wi-Fi" y se recupera sola, sin recargar.
- El teclado sigue funcionando siempre (entrada híbrida): su movimiento se suma al del mando y Espacio se suma al gatillo.
- **Un solo mando físico a la vez (ESP32 o celular).** `HandControllerInput` registra la fuente (`Source`): mientras una manda, la otra se ignora hasta 1 s después de que la activa deje de mandar (`SourceHoldSec`). Al celular rechazado la página le muestra "Rechazado: el mando ESP32 tiene el control". Al cambiar de fuente los flancos arrancan de cero, así un pulso no se repite.
- El servidor valida la línea completa (17 campos, indicadores 0/1, números finitos) **antes** de darle el mando a un celular: un paquete basura no bloquea a otro.
- Líneas con más de 0,5 s de antigüedad se descartan, y al pausar o reanudar la app (bloqueo del celular A, otra app) se vacían las colas del servidor HTTP y del receptor UDP: no se repiten gatillos ni pulsos viejos (un OK viejo podía ejecutar).
- Si se corta la señal, además de soltar gatillo y palanca, se descartan las acciones que no se llegaron a usar.
- Conexiones: máximo 8, cada una se cierra tras 15 s sin pedidos (antes 120 s; los navegadores abren conexiones de más). Al desactivar el componente o cerrar la app se cierran también las conexiones abiertas.
- La página no manda nada en segundo plano (pestaña oculta, pantalla bloqueada) y suelta todo en `blur`, `visibilitychange` y `pagehide`.

## 6. Estado (no exagerar)

| Ítem | Estado |
|---|---|
| Servidor, página, integración en el puente y HUD | **Implementado** |
| Compilación | **Comprobada** el 26/11 con el compilador de Unity 6000.5.10f1 (Roslyn de `Editor/Data/DotNetSdk`) contra las DLL del motor: runtime + Editor, 0 errores. **No** es una compilación dentro del Editor. |
| Servidor + página de punta a punta | **Probado** fuera de Unity: el `.cs` real con stubs mínimos de UnityEngine y la página abierta en Chromium headless. Palanca, gatillo, los 6 pulsos, ALTURA, BORRAR corto (no borra) y largo (borra): llegaron las líneas CTL correctas, a ~22 por segundo. Se ve bien en horizontal y en vertical. |
| Verificación *Mando Wi-Fi (UDP)* con la parte HTTP | **PASS en Unity 6000.5.10f1 el 28/11**, ejecutada por Codex al integrar ambas ramas: 841 paquetes UDP y 20 peticiones HTTP. Este resultado corresponde a esa versión; no valida por sí solo las nuevas flechas ni el giroscopio. |
| Revisión 28/11 (arbitraje ESP32/celular, validación, colas, conexiones, IP en Android) | **Probado en el Editor**: *Mando Wi-Fi (UDP)* PASS, incluye CTL incompleto rechazado y celular rechazado con el ESP32 activo. La dirección en Android se pide a Android (ConnectivityManager / interfaz del punto de acceso): compila en el build Android, **no probada en un celular**. |
| Inclinación con flechas y GIRO (01/12) | **Implementado.** Probado en Chromium headless: ▲ da Rx+ ~35°/s, ▶ da Rz−, tope de 60°, RECENTRAR vuelve a cero en el mismo paquete que calibra, y la cuenta del giroscopio da el mismo sentido que las flechas. **GIRO no está probado en un celular real** (el sentido según `screen.orientation.angle` puede venir invertido: avisar y se corrige en `nuevaOrientacionCelular`). |
| Celular como mando + Unity en PC | Renzo documentó el 01/12 que el usuario probó palanca y botones con Unity en la PC. Esto no equivale a una prueba con dos celulares. |
| Celular A real (build Android/Cardboard) + celular B real | **Pendiente** para esta versión del mando; falta validar el build Android y el giroscopio en dispositivos. |
| Integración en Juan (01/12, Codex) | **PASS en Unity 6000.5.10f1**, `RunHandControllerBatch`, salida 0: 840 paquetes UDP y 21 peticiones HTTP, con las protecciones de Juan y la página de Renzo combinadas. También pasó una prueba del JavaScript real en Node con DOM simulado: CTL de 17 campos, inclinación de 35°/s, límite de 60°, recentrado, liberación de botones y pausa de envíos en segundo plano. No se probaron sensores físicos ni se generó un APK nuevo. Log local: `Verificacion/Unity_sync_20261201_mando.log`. |
| HTTPS en 8443 (01/12) | **Implementado.** Abre dentro del Editor de Unity (log `Version segura`). Probado fuera de Unity (.NET 8): TLS 1.2, página y POST de CTL por HTTPS; en Chromium la versión segura es contexto seguro y GIRO llega a pedir el sensor. Compila contra Unity. **No probado dentro de Unity** (Mono/UnityTLS en el Editor, IL2CPP en Android) ni con un iPhone real. Si falla, el log dice `[Mando celular] Certificado HTTPS invalido` o `No se pudo abrir el puerto HTTPS`, y el HTTP sigue andando. |
| Giro sobre la punta con ritmo, RECENTRAR = inicio, GIRO parado (01/12) | **Probado en el Editor** (Unity en modo batch, copia del proyecto): verificación *Mando Wi-Fi (UDP)* = PASS. Pivote: 13,5° con 8,5 mm máx. y 2,6 mm final; RECENTRAR deja la punta a 4,2 mm de `TipStart`, con la torcha vertical; HTTPS 8443 abre en el Editor (Mono). Falta probarlo en el celular. |
| Celular A real (build Android/Cardboard) + celular B real | Palanca y botones probados por el usuario el 01/12 con Unity en la PC. Falta el build Android. |

## 7. Problemas comunes

| Síntoma | Causa probable / solución |
|---|---|
| El celular B no abre la página | Distinta red, o red con aislamiento de clientes → usar hotspot. Escribir `http://` (no `https://`). En la PC: firewall (sección 3). |
| El HUD muestra `http://IP-DEL-CELULAR:8080` | La app no encontró su IPv4. Buscarla en Ajustes → Wi-Fi → red actual del celular A. |
| "Conectado" pero el robot no se mueve | Mirar si arriba dice `Entrada: Mando`. Si dice `Guante BLE`, hay paquetes IMU del guante, que tienen prioridad. Revisar también que la práctica esté iniciada (OK sobre el botón del menú). |
| Se corta a ratos | Wi-Fi débil o ahorro de energía del celular B. Mantener la pantalla encendida (subir el tiempo de bloqueo). |
| "Rechazado: el mando ESP32 tiene el control" | El ESP32 está prendido y mandando. Apagarlo, o esperar 1 s sin que mande. |
| Con el mando ESP32 | El ESP32 arma su propia red (`FrankaVR-Mando`). Para usar los dos, el celular B también se conecta a esa red; igual manda uno solo a la vez. |
| GIRO dice "necesita página segura" | Falta el paso de `chrome://flags` (sección 4.1), o la dirección cargada ahí no coincide con la actual. |
| GIRO dice "necesita la versión segura" | Tocar el enlace `https://…:8443` y aceptar el aviso del certificado (sección 4.1). |
| La versión `https://…:8443` no abre en la PC | Revisar que exista la regla de firewall del Editor de Unity para redes privadas, o agregar el 8443 a la regla del 8080. |
| Un celular no llega a la PC en el Wi-Fi de la facultad ("INGENIERIA …") | La red aísla a los clientes entre sí. Usar la zona Wi-Fi del celular y marcar esa red como privada en la PC. |
| La torcha se inclina al revés con GIRO | Avisar: hay que invertir el signo en `nuevaOrientacionCelular` de la página. Mientras, usar las flechas. |
| Puerto 8080 ocupado (Editor) | Otro programa en la PC usa el 8080. Cambiar `Port` en el componente `PhoneControllerServer` (en Play) o en el código. |

## 8. Para quien siga (reglas)

- **No duplicar** receptores ni puentes: todo entra por `GlovePacketBridge.OnBleMessage` con el protocolo CTL. Si se agrega un campo a CTL, cambiar a la vez el firmware, `GlovePacketBridge.ParseController` (exige 17 campos), `HandControllerInput.OnPacket`, `lineaCTL()` en la página y `Ctl()` en las verificaciones.
- La página se edita en `Resources/MandoCelular.html` (no hace falta recompilar, pero sí un nuevo build para el celular).
- No mover la deposición ni la IK por cuestiones estéticas (`AGENTS.md`).
- **Ideas pendientes (en orden de valor):**
  1. Probar en dos celulares reales y medir la latencia.
  2. Mostrar en la página el estado de la práctica (fase, puntos grabados): el servidor ya responde un JSON con `estado` en cada envío.
  3. GIRO sin aviso de certificado: instalar una CA propia en los celulares, o usar una app nativa que mande la misma línea CTL por UDP al puerto 4211 (`UdpControllerReceiver` ya la acepta de cualquier IP).
  4. QR en el HUD con la dirección (como `qr_hmi.png` del HMI de la CAVE).
