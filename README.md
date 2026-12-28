# FrankaVR

Simulador de soldadura con un brazo robótico Franka Panda, hecho en Unity. Trabajo final grupal de la materia Realidad Virtual, Ingeniería Mecatrónica, Universidad Nacional de Cuyo (2026).

## Qué hace

1. **Enseñar:** el operario mueve el robot a lo largo de la junta y el sistema graba la trayectoria.
2. **Ejecutar:** el robot repite esa trayectoria con el arco encendido.
3. **Evaluar:** se muestran una nota, la cobertura de la junta y los errores. Los datos se guardan en JSON y CSV.

La trayectoria grabada sirve para practicar. También podría usarse más adelante como datos para que el robot aprenda la tarea.

## Ejercicios

| Código | Pieza |
| --- | --- |
| M1, M2 y M3 | Soldaduras de filete MIG/MAG en una ménsula con cartelas |
| P1 | Puerta de auto |
| E1 | Estrella UNCUYO, práctica sobre chapa plana |

## Cómo se controla

- Teclado y ratón en la PC.
- Un segundo celular como mando, desde el navegador ([guía](GUIA_MANDO_CELULAR.md)).
- Joystick DualShock 4.
- Mando propio con ESP32 ([firmware y guía](Hardware/)).

La visualización en realidad virtual está pensada para Android con Google Cardboard.

## Cómo probarlo

1. Instalar Git y Unity **6000.5.10f1**.
2. Clonar el repositorio y abrir la carpeta desde Unity Hub.
3. Esperar a que se descarguen los paquetes.
4. Abrir `Assets/Main.unity` y darle a Play.

La [guía de instalación](GUIA_INSTALACION_Y_COLABORACION.md) tiene el paso a paso, incluida la preparación para Android.

## Tecnologías

Unity 6, C#, Google Cardboard XR Plugin, URDF Importer y ESP32.
