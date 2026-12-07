using UnityEngine;

namespace FrankaVR.Teleop
{
    /// <summary>
    /// Mando fisico ESP32: joystick KY-023, 5 botones y IMU GY-6500 opcional.
    /// Llega por GlovePacketBridge (paquetes CTL, normalmente por UDP Wi-Fi) y
    /// HybridTeleopInput lo mezcla con el teclado: usa el mismo control de punta,
    /// guia de costura, acercar/retirar y ensenar/ejecutar.
    ///
    /// CTL,jx,jy,gatillo,acercar,retirar,ok,deshacer,borrar,altura,calibrar,vista,imu,qw,qx,qy,qz
    ///   jx,jy  palanca -1..1 (derecha / adelante positivos, zona muerta ya aplicada)
    ///   0/1    gatillo y altura son niveles; el resto son pulsos de accion
    ///   imu    1 si el cuaternion es valido; qw..qz ya en ejes Unity
    /// </summary>
    public class HandControllerInput : MonoBehaviour
    {
        [Tooltip("Sin paquetes durante este tiempo se sueltan gatillo y palanca.")]
        public float TimeoutSec = 0.35f;
        [Range(0f, 0.5f)] public float StickDeadzone = 0.08f;
        [Tooltip("Curva de la palanca: >1 da mas precision cerca del centro.")]
        [Range(1f, 3f)] public float StickExpo = 1.6f;
        [Tooltip("Velocidad libre a fondo, en la escala del teclado (0.5 = ~100 mm/s con MoveSpeed 0.2).")]
        public float FullStickRate = 0.5f;
        [Tooltip("La IMU del mando orienta la torcha. Apagar si el mando no tiene IMU o molesta.")]
        public bool UseImu = true;
        [Range(0f, 30f)] public float OrientationResponse = 12f;
        [Tooltip("Un solo mando a la vez (ESP32 o celular): el otro se ignora hasta que el activo calle este tiempo.")]
        public float SourceHoldSec = 1f;

        [Header("Estado (solo lectura)")]
        public bool Connected;
        public Vector2 Stick;
        public bool Trigger, HeightMode, ImuValid;
        public float PacketAgeSec = 999f;
        public int Packets;
        [Tooltip("Fuente que tiene el mando: ESP32 (UDP) o Celular (HTTP).")]
        public string Source = "";
        public int RejectedPackets;

        float _lastPacket = -999f;
        float _lastGamepadActivity = -999f;
        Quaternion _lastGamepadOrientation = Quaternion.identity;
        bool _pApproach, _pRetreat, _pOk, _pUndo, _pClear, _pCalibrate, _pView;
        bool _approach, _retreat, _ok, _undo, _clear, _view, _calibrateRequest;
        Quaternion _imu = Quaternion.identity, _zero = Quaternion.identity, _heading = Quaternion.identity;
        Quaternion _viewYaw = Quaternion.identity, _base = Quaternion.identity, _smoothed = Quaternion.identity;
        Quaternion _lastOutput = Quaternion.identity;
        bool _calibrated;

        public bool Fresh => Packets > 0 && Time.unscaledTime - _lastPacket <= Mathf.Max(0.05f, TimeoutSec);

        /// Otra fuente tiene el mando: sus paquetes se ignoran (sin mezclar palanca, gatillo ni flancos).
        public bool BusyFor(string source) =>
            Source.Length > 0 && source != Source &&
            Time.unscaledTime - (Source == GamepadControllerInput.SourceName ? _lastGamepadActivity : _lastPacket)
                <= Mathf.Max(TimeoutSec, SourceHoldSec);

        public void OnPacket(float jx, float jy, bool trigger, bool approach, bool retreat, bool ok, bool undo,
                             bool clear, bool height, bool calibrate, bool view, bool imuValid, Quaternion imu) =>
            OnPacket("", jx, jy, trigger, approach, retreat, ok, undo, clear, height, calibrate, view, imuValid, imu);

        public bool OnPacket(string source, float jx, float jy, bool trigger, bool approach, bool retreat, bool ok, bool undo,
                             bool clear, bool height, bool calibrate, bool view, bool imuValid, Quaternion imu)
        {
            source = source ?? "";
            bool gamepadActive = false;
            if (source == GamepadControllerInput.SourceName)
            {
                // Los paquetes de reposo sostienen la orientacion, pero no reservan el mando.
                bool tiltChanged = imuValid && !_lastGamepadOrientation.Equals(imu);
                if (imuValid) _lastGamepadOrientation = imu;
                gamepadActive = tiltChanged || trigger || approach || retreat || ok || undo || clear ||
                    height || calibrate || view || Mathf.Abs(jx) > StickDeadzone || Mathf.Abs(jy) > StickDeadzone;
                if (!gamepadActive && Source != source) return false;
            }
            if (BusyFor(source)) { RejectedPackets++; return false; }
            if (gamepadActive) _lastGamepadActivity = Time.unscaledTime;
            if (source != Source)
            {
                // Cambio de fuente: los flancos arrancan de cero (un pulso viejo no se repite).
                Source = source;
                _pApproach = _pRetreat = _pOk = _pUndo = _pClear = _pCalibrate = _pView = false;
                _calibrated = false;
            }
            _lastPacket = Time.unscaledTime;
            Packets++;
            Stick = new Vector2(Mathf.Clamp(jx, -1f, 1f), Mathf.Clamp(jy, -1f, 1f));
            Trigger = trigger;
            HeightMode = height;
            ImuValid = imuValid;
            if (imuValid) _imu = Normalize(imu);
            // Flancos: el firmware mantiene cada accion ~150 ms para que un paquete perdido no la borre.
            if (approach && !_pApproach) _approach = true;
            if (retreat && !_pRetreat) _retreat = true;
            if (ok && !_pOk) _ok = true;
            if (undo && !_pUndo) _undo = true;
            if (clear && !_pClear) _clear = true;
            if (view && !_pView) _view = true;
            if (calibrate && !_pCalibrate)
            {
                if (source == GamepadControllerInput.SourceName) RequestHome();
                else _calibrateRequest = true;
                CardboardRecenterProxy.TryRecenter();
            }
            _pApproach = approach; _pRetreat = retreat; _pOk = ok; _pUndo = undo;
            _pClear = clear; _pCalibrate = calibrate; _pView = view;
            return true;
        }

        void Update()
        {
            PacketAgeSec = Packets > 0 ? Time.unscaledTime - _lastPacket : 999f;
            Connected = Fresh;
            if (!Connected && (Trigger || HeightMode || Stick != Vector2.zero || _approach || _retreat || _ok || _undo || _clear || _view))
            {
                // Corte de señal: soltar todo y descartar acciones que no se llegaron a usar.
                Stick = Vector2.zero; Trigger = HeightMode = false;
                _approach = _retreat = _ok = _undo = _clear = _view = _calibrateRequest = false;
            }
            if (Consume(ref _view))
            {
                ViewpointManager views = FindAnyObjectByType<ViewpointManager>();
                if (views != null && (Source != GamepadControllerInput.SourceName || views.GamepadControls)) views.Next();
            }
        }

        public bool ConsumeApproach() => Consume(ref _approach);
        public bool ConsumeRetreat() => Consume(ref _retreat);
        public bool ConsumeOk() => Consume(ref _ok);
        public bool ConsumeUndo() => Consume(ref _undo);
        public bool ConsumeClear() => Consume(ref _clear);

        // Volver a la pose inicial (RECENTRAR del mando celular; el ESP32 no lo manda).
        bool _home;
        public void RequestHome() { _home = true; _calibrateRequest = true; }
        public bool ConsumeHome() => Consume(ref _home);

        /// Palanca como teclas WASD/QE: x derecha, y arriba, z adelante. Con la palanca
        /// apretada (altura) el eje adelante/atras sube y baja la torcha.
        public Vector3 StickRate()
        {
            if (!Connected) return Vector3.zero;
            float x = Shape(Stick.x), y = Shape(Stick.y);
            return HeightMode ? new Vector3(x, y, 0f) : new Vector3(x, 0f, y);
        }

        float Shape(float v)
        {
            float a = Mathf.Abs(v);
            if (a <= StickDeadzone) return 0f;
            float t = Mathf.Clamp01((a - StickDeadzone) / (1f - StickDeadzone));
            return Mathf.Sign(v) * Mathf.Pow(t, StickExpo);
        }

        /// Orientacion de la torcha a partir de la IMU. El mando se "engancha" a la
        /// orientacion actual de la torcha: al calibrar (OK largo) o cuando otra parte del
        /// programa cambio la torcha (acercar, teclado), no hay saltos.
        public bool TryOrientation(Quaternion torch, out Quaternion result)
        {
            result = torch;
            if (!UseImu || !Connected || !ImuValid) { _calibrated = false; return false; }
            if (!_calibrated || _calibrateRequest || Quaternion.Angle(torch, _lastOutput) > 0.5f) Calibrate(torch);

            Quaternion delta = Normalize(_imu * Quaternion.Inverse(_zero));        // giro del mando (marco IMU)
            Quaternion local = Quaternion.Inverse(_heading) * delta * _heading;    // adelante = frente del mando al calibrar
            Quaternion target = _viewYaw * local * Quaternion.Inverse(_viewYaw) * _base; // adelante = la vista al calibrar
            float k = OrientationResponse <= 0f ? 1f : 1f - Mathf.Exp(-OrientationResponse * Time.deltaTime);
            _smoothed = Quaternion.Slerp(_smoothed, target, k);
            _lastOutput = result = _smoothed;
            return true;
        }

        void Calibrate(Quaternion torch)
        {
            _calibrateRequest = false;
            _zero = _imu;
            _base = _smoothed = _lastOutput = torch;
            Vector3 f = Vector3.ProjectOnPlane(_zero * Vector3.forward, Vector3.up);
            if (f.sqrMagnitude < 0.09f) f = Vector3.ProjectOnPlane(_zero * Vector3.up, Vector3.up); // mando apuntando abajo
            _heading = f.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(f.normalized, Vector3.up) : Quaternion.identity;
            Camera cam = Camera.main;
            Vector3 v = cam != null ? Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up) : Vector3.forward;
            _viewYaw = v.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(v.normalized, Vector3.up) : Quaternion.identity;
            _calibrated = true;
        }

        static bool Consume(ref bool flag) { bool v = flag; flag = false; return v; }

        static Quaternion Normalize(Quaternion q)
        {
            float m = Mathf.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w);
            return m < 1e-8f ? Quaternion.identity : new Quaternion(q.x / m, q.y / m, q.z / m, q.w / m);
        }
    }
}
