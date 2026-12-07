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
            else UpdateTilt(gamepad);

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

        void UpdateTilt(Gamepad gamepad)
        {
            var dpad = gamepad.dpad;
            int pitch = (dpad.up.isPressed ? 1 : 0) - (dpad.down.isPressed ? 1 : 0);
            int roll = (dpad.left.isPressed ? 1 : 0) - (dpad.right.isPressed ? 1 : 0);
            if (pitch == 0 && roll == 0) return;

            // Igual que pasoBotones: arriba gira en X+ y derecha en Z-.
            // Premultiplicar aplica ambos giros en ejes fijos.
            float step = TiltSpeed * Mathf.Min(Time.unscaledDeltaTime, 0.1f);
            Quaternion next = (Quaternion.AngleAxis(roll * step, Vector3.forward) *
                               Quaternion.AngleAxis(pitch * step, Vector3.right) * _orientation).normalized;
            if (Quaternion.Angle(Quaternion.identity, next) <= TiltLimit) _orientation = next;
        }
    }
}
