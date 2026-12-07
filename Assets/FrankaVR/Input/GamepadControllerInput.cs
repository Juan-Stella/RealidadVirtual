using UnityEngine;
using UnityEngine.InputSystem;

namespace FrankaVR.Teleop
{
    public class GamepadControllerInput : MonoBehaviour
    {
        internal const string SourceName = "Gamepad";
        const float TiltSpeed = 35f;
        const float TiltLimit = 60f;

        internal HandControllerInput Controller { get; set; }
        Quaternion _orientation = Quaternion.identity;

        void Update()
        {
            Gamepad gamepad = Gamepad.current;
            if (gamepad == null || Controller == null) return;

            bool calibrate = gamepad.buttonNorth.isPressed;
            if (calibrate) _orientation = Quaternion.identity;
            else UpdateTilt(gamepad.rightStick.ReadValue());

            Vector2 stick = gamepad.leftStick.ReadValue();
            Controller.OnPacket(SourceName, stick.x, stick.y,
                trigger: gamepad.rightTrigger.isPressed,
                approach: gamepad.buttonWest.isPressed,
                retreat: gamepad.buttonEast.isPressed,
                ok: gamepad.buttonSouth.isPressed,
                undo: false,
                clear: false,
                height: gamepad.leftShoulder.isPressed,
                calibrate: calibrate,
                view: gamepad.startButton.isPressed,
                imuValid: true,
                imu: _orientation);
        }

        void UpdateTilt(Vector2 stick)
        {
            if (stick == Vector2.zero) return;

            // Arriba gira en X+ y derecha en Z-, a velocidad proporcional al stick.
            // Premultiplicar aplica ambos giros en ejes fijos.
            float step = TiltSpeed * Mathf.Min(Time.unscaledDeltaTime, 0.1f);
            Quaternion next = (Quaternion.AngleAxis(-stick.x * step, Vector3.forward) *
                               Quaternion.AngleAxis(stick.y * step, Vector3.right) * _orientation).normalized;
            if (Quaternion.Angle(Quaternion.identity, next) <= TiltLimit) _orientation = next;
        }
    }
}
