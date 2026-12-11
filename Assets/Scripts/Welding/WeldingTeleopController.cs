using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using FrankaVR.Teleop;
using FrankaVR.V5;

namespace FrankaVR.Welding
{
    /// <summary>
    /// Une ITeleopInput (teclado o guante) con PandaIK.
    /// La cabeza puede mirar libremente: la traslacion del guante usa un marco de CUERPO/rig
    /// separado de la Camera para que mirar a un costado no cambie los ejes de control.
    /// </summary>
    public class WeldingTeleopController : MonoBehaviour
    {
        [Header("Referencias")]
        public MonoBehaviour      InputSource;
        public PandaIK            Ik;
        public WeldingTorch       Torch;
        public WeldingMachine     Machine;
        public WeldingHelmet      Helmet;
        public WeldingTaskManager Task;
        public Camera             ReferenceCamera;
        [Tooltip("Marco horizontal de traslacion. Para Cardboard usar el RigRoot/ViewerRig, NO la Camera.")]
        public Transform          MovementReference;

        [Header("Traslacion")]
        public float MoveSpeed = 0.2f;
        public bool  ReferenceRelative = true;
        [Tooltip("Si falta MovementReference, usa automaticamente el padre de la camara XR.")]
        public bool AutoUseCameraParentAsMovementReference = true;

        [Header("Orientacion")]
        public Vector3 BaseApproach = Vector3.down;
        [Range(0f, 1f)] public float OrientationWeight = 0.5f;
        public float MaxTiltFromVertical = 65f;

        [Header("Proteccion de singularidad")]
        public float MinBaseRadius = 0.22f;
        public float MaxBaseRadius = 0.75f;
        [Tooltip("Alcance ESFERICO maximo del TCP medido desde la base (m). El cilindro de radio solo " +
                 "limitaba en horizontal: un punto a 0.75 de radio y 0.6 de alto queda a 0.96 de la base, " +
                 "fuera del alcance real, y el brazo se estiraba hasta trabarse. 0 = sin limite esferico.")]
        public float MaxBaseReach = 0.85f;

        [Header("Al trabarse: resbalar en vez de bloquear")]
        [Tooltip("Al no poder avanzar, se descarta SOLO la componente que choca y el resto del movimiento " +
                 "sigue (como al rozar una pared en un juego). Antes se apagaba la IK y habia que cambiar " +
                 "de direccion mas de 60 grados para desbloquear. 0 = bloqueo duro como antes.")]
        public float SlideOnStallSec = 0.8f;
        [Tooltip("Tras este numero de atascones seguidos se vuelve al bloqueo duro con aviso: " +
                 "ahi el limite es real y conviene avisar en vez de seguir resbalando.")]
        public int StallsBeforeBlock = 3;

        [Header("Prioridad de la posicion sobre el angulo")]
        [Tooltip("Con la punta mas lejos que esto del objetivo, el angulo pesa menos en el solver: el " +
                 "presupuesto de velocidad va a llevar la punta y no a girar la torcha. Al converger vuelve " +
                 "el peso pleno, asi el angulo pedido se alcanza igual.")]
        public float PositionPriorityMeters = 0.02f;
        [Range(0.05f, 1f)] public float OrientationWeightWhenFar = 0.35f;

        [Header("Limite vertical")]
        public bool ClampHeight = false;
        public float MinHeightOverBase = -0.60f;
        public float MaxHeightOverBase = 0.60f;

        [Header("Ayuda visual")]
        public bool ShowTargetMarker = true;
        public float MarkerRadius = 0.012f;

        [Header("Suavizado")]
        public float PositionSmoothTime = 0.05f;

        [Header("Diagnostico")]
        public bool LogDiagnostics = false;

        [Header("Arranque")]
        public bool AutoStartTask = true;
        [Header("Precision de teclado (Ctrl)")]
        public float FinePositionTolerance = 0.001f;
        public float FineAngleTolerance = 0.5f;
        bool _precisionSolverActive;
        float _normalPositionTolerance, _normalAngleTolerance;

        [Header("Control de punta en PC")]
        public bool ControlPhysicalTip = true;
        public bool TrainingAssistance = true;
        public float AssistedArcGap = 0.00325f;
        public float MaximumManualLead = 0.025f;
        public float ApproachSpeed = 0.08f;
        [Tooltip("Giro maximo de la torcha (grados/s) al inclinarla a mano. 0 = sin limite (la punta se corre mas).")]
        public float MaxTurnRateDeg = 90f;
        [Tooltip("El giro se frena si el TCP se atrasa mas que esto (m): asi la punta queda quieta al inclinar.")]
        public float TurnPacePositionTolerance = 0.015f;
        [Tooltip("El giro se frena si la orientacion se atrasa mas que esto (grados). Es lo que mantiene " +
                 "la punta quieta al inclinar: cada grado de atraso la corre el largo de la varilla.")]
        public float TurnPaceAngleTolerance = 5f;
        [Tooltip("ARRANQUE SUAVE del giro, en segundos. El corrimiento de la punta al inclinar es casi todo " +
                 "del tiron inicial: cuando el angulo pedido salta, la muneca tiene que recorrer de golpe " +
                 "el largo de la varilla por el angulo. Entrando de a poco, el pico baja sin que el giro " +
                 "termine mas tarde. 0 = arranque de golpe.")]
        public float TurnRampSec = 0.2f;
        [Tooltip("Girando a mano, la orden no se adelanta al giro real mas que esto (grados): al soltar, " +
                 "la torcha para enseguida en vez de seguir girando lo acumulado.")]
        public float MaxTurnLeadDeg = 3f;

        [Header("Soldadura sobre la costura (teclado)")]
        [Tooltip("Guia forzada: con el gatillo cerca de la costura la punta queda atada a la junta y se centra sola. " +
                 "Apagada (por defecto) la punta va donde la lleve el operario: puede desviarse y el puntaje lo refleja.")]
        public bool GuidedWelding = false;
        [Tooltip("Con la guia activa y Espacio cerca de la costura, las teclas avanzan/desplazan sobre la junta.")]
        public bool SeamLockWhileArcing = true;
        public float SeamLockRadius = 0.03f;
        [Tooltip("Soldadura libre: velocidad de la punta al grabar (m/s): normal, Shift o palanca a fondo, Ctrl. " +
                 "No afecta la nota: al ejecutar, el robot repite la trayectoria a la velocidad del programa.")]
        public float FreeWeldSpeed = 0.008f, FreeWeldFast = 0.016f, FreeWeldFine = 0.003f;
        [Tooltip("Soldadura libre: tiempo (s) en que la punta alcanza la velocidad pedida y frena al soltar. Mas alto = mas suave.")]
        public float FreeWeldSmoothSec = 0.15f;
        [Tooltip("Soldadura libre: ayuda leve. Cerca de la costura la punta tiende suavemente hacia la linea y hacia la " +
                 "distancia de arco ideal, sin avanzar sola y sin impedir alejarse (el operario siempre es mas rapido).")]
        public bool FreeWeldAssist = true;
        public float FreeAssistRadius = 0.015f, FreeAssistGain = 1.5f, FreeAssistMaxSpeed = 0.0025f;
        public float WeldTravelSpeed = 0.004f, WeldTravelFast = 0.007f, WeldTravelFine = 0.002f;
        public float WeldLateralSpeed = 0.003f;
        public float ArcAdjustSpeed = 0.002f, ArcLiftSpeed = 0.02f;
        [Header("Ensenar y ejecutar")]
        [Tooltip("El curso lo apaga mientras se ensena: el gatillo graba en vez de encender el arco.")]
        public bool ArcEnabled = true;
        /// Gatillo de la fuente activa (Espacio o boton del mando), sea para soldar o para grabar.
        public bool TriggerHeld { get; private set; }
        public bool Playing => _playStage >= 0;
        public bool PlaybackArc => _playStage == 2;
        public bool PlaybackDone { get; private set; }
        public float PlaybackProgress => _playLen.Count > 1 ? Mathf.Clamp01(_playS / _playLen[_playLen.Count - 1]) : 0f;
        readonly List<Vector3> _playPos = new List<Vector3>(), _playDir = new List<Vector3>();
        readonly List<float> _playLen = new List<float>();
        int _playStage = -1;
        float _playHeight;
        float _playS, _playSpeed, _playTime, _dwell;
        [Tooltip("Arco quieto al arrancar y llenado de crater al terminar (s)")]
        public float ArcDwellSec = 0.5f;
        public bool SeamLocked { get; private set; }
        public string SeamHelp { get; private set; } = "";
        public bool HasSeamAngles { get; private set; }
        public float TravelAngleDeg { get; private set; }
        public float WorkAngleDeg { get; private set; }
        public float TravelSpeedMmS { get; private set; }
        float _seamTravel, _seamLateral, _seamFeed, _liftHeld;
        Vector3 _seamRightAxis = Vector3.right, _seamForwardAxis = Vector3.forward, _lastTip;
        bool _hasLastTip, _lastTravelOnForward;
        string _lastAdvance;
        Vector3 _physicalTarget, _physicalSmooth, _physicalVelocity;
        bool _physicalInit;
        CourseTrainingManagerV5 _course;
        KeyboardTeleopInput _keyboard;
        HandControllerInput _hand;
        float _nextHandSearch, _analog;
        Renderer _logicalMarker;
        bool _logicalMarkerVisible;
        int _approachStage = -1;
        Vector3 _approachLift, _approachPoint, _approachHand;
        // Volver al inicio (RECENTRAR del mando celular): 0 subir, 1 trasladar en alto, 2 bajar a la pose inicial.
        int _homeStage = -1;
        float _homeTime;
        Vector3 _homeLift, _homeTip;
        bool _hasHome;
        public bool ReturningHome => _homeStage >= 0;
        // Pivote sobre la punta mientras se gira la torcha.
        Vector3 _lastAxis, _slewAxis;
        float _pivotHold, _turnRamp;
        const float MinTurnPace = 0.2f;
        float _approachTime;
        readonly RaycastHit[] _motionHits = new RaycastHit[32];
        readonly Collider[] _nearSurfaces = new Collider[32];
        PandaArm _arm;
        Vector3 _stallStart, _blockedDirection, _retreatDestination, _retreatProbe;
        float _stallTime, _retreatTime, _retreatProbeTime;
        // Resbalon: direccion que no avanza, tiempo que se la sigue descartando y atascones seguidos.
        Vector3 _slideNormal;
        float _slideTime, _stallWindow;
        bool _slideFutile;
        int _stallCount;
        public bool Sliding => _slideTime > 0f;
        public bool MotionBlocked { get; private set; }
        public bool Retracting { get; private set; }
        public bool Approaching => _approachStage >= 0;
        public int ApproachStage => _approachStage;
        public bool UsedTrainingAssistance { get; private set; }
        Vector3 _freeRate;
        public bool AssistanceSuspended { get; private set; }
        public string AssistMessage { get; private set; }
        public Vector3 PhysicalTarget => _physicalSmooth;
        public bool AssistanceAvailable => TrainingAssistance && _course != null &&
            _course.Mode == CourseModeV5.Training && _course.Phase == CoursePhaseV5.Running;
        // ACERCAR (B) tambien en examen: llevar la torcha al inicio es preparacion, no lo que se evalua.
        // Sin esto el carril conservaba el desvio inicial y la nota quedaba en 0.
        public bool ApproachAvailable => _course != null && _course.Phase == CoursePhaseV5.Running;
        // Centrado suave y altura de arco tambien en examen: sin esto unos mm de desvio daban nota 0.
        // En examen sigue sin guia visible, sin colores y sin contar como ayuda.
        public bool CenteringAvailable => TrainingAssistance && ApproachAvailable;
        float DesiredArcGap => Machine != null && Machine.Current != null
            ? Mathf.Clamp(Machine.Current.ArcLenIdealMm * 0.001f, 0.0025f, 0.006f) : AssistedArcGap;

        public void SetPrecisionSolver(bool active)
        {
            if (Ik == null || _precisionSolverActive == active) return;
            if (active)
            {
                _normalPositionTolerance = Ik.toleranceMeters;
                _normalAngleTolerance = Ik.toleranceDegrees;
                Ik.toleranceMeters = Mathf.Min(_normalPositionTolerance, FinePositionTolerance);
                Ik.toleranceDegrees = Mathf.Min(_normalAngleTolerance, FineAngleTolerance);
            }
            else
            {
                Ik.toleranceMeters = _normalPositionTolerance;
                Ik.toleranceDegrees = _normalAngleTolerance;
            }
            _precisionSolverActive = active;
        }

        void OnDisable()
        {
            SetPrecisionSolver(false);
            if (_logicalMarker != null) _logicalMarker.enabled = _logicalMarkerVisible;
        }

        ITeleopInput _in;
        string _targetOrigin = "sin inicializar";
        Vector3 _targetPos;
        Vector3 _smoothedPos;
        Vector3 _smoothVel;
        bool _init;
        Transform _marker;

        void Awake()
        {
            _in = InputSource as ITeleopInput;
            if (_in == null) Debug.LogError("WeldingTeleopController: InputSource no implementa ITeleopInput");

            if (Machine == null && Torch != null) Machine = Torch.Machine;
            _course = FindObjectOfType<CourseTrainingManagerV5>();
            if (Ik != null) _arm = Ik.GetComponent<PandaArm>();
            if (FindObjectOfType<RobotCollisionGuard>() == null) gameObject.AddComponent<RobotCollisionGuard>();
            _keyboard = InputSource is HybridTeleopInput hybrid ? hybrid.Keyboard : InputSource as KeyboardTeleopInput;
            if (Ik != null && Ik.target != null)
            {
                _logicalMarker = Ik.target.GetComponent<Renderer>();
                if (_logicalMarker != null) _logicalMarkerVisible = _logicalMarker.enabled;
            }

            if (ReferenceCamera == null) ReferenceCamera = Camera.main;
            ResolveMovementReference();
        }

        IEnumerator Start()
        {
            ValidateTcpHierarchy();
            if (ShowTargetMarker) CreateMarker();
            // Los generadores preparan pieza y orden en Start. Iniciar despues evita
            // que LoadWorkOrder deje la sesion en Briefing segun el orden de arranque.
            yield return null;
            if (AutoStartTask && Task != null) Task.StartTask();
        }

        void ResolveMovementReference()
        {
            if (MovementReference != null || !AutoUseCameraParentAsMovementReference) return;

            // Preferir el rig explicito del gestor de vistas. Esto evita tomar como referencia
            // un padre interno del plugin XR si la Camera ya viene dentro de otra jerarquia.
            ViewpointManager viewpoints = FindObjectOfType<ViewpointManager>();
            if (viewpoints != null)
            {
                viewpoints.EnsureRigRoot();
                if (viewpoints.rigRoot != null)
                {
                    MovementReference = viewpoints.rigRoot;
                    return;
                }
            }

            if (ReferenceCamera == null) ReferenceCamera = Camera.main;
            if (ReferenceCamera != null && ReferenceCamera.transform.parent != null)
                MovementReference = ReferenceCamera.transform.parent;
        }

        void ValidateTcpHierarchy()
        {
            if (Ik == null || Torch == null || Ik.endEffector == null || Torch.Tip == null) return;
            if (!(Torch.Tip == Ik.endEffector || Torch.Tip.IsChildOf(Ik.endEffector)))
                Debug.LogWarning("[Teleop] WeldingTorch.Tip no es hijo de PandaIK.endEffector. Revisar jerarquia, no se modifica automaticamente.");
        }

        void CreateMarker()
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = "TargetMarker";
            Collider c = go.GetComponent<Collider>();
            if (c != null) { c.enabled = false; Destroy(c); }
            Renderer r = go.GetComponent<Renderer>();
            if (r != null) r.material.color = new Color(0.2f, 1f, 0.4f, 1f);
            go.transform.localScale = Vector3.one * (MarkerRadius * 2f);
            _marker = go.transform;
        }

        /// startPos es la posicion deseada de la PUNTA del electrodo (no del flange).
        public void ResetTo(Vector3 startPos)
        {
            _targetOrigin = "TipStart";
            _homeTip = startPos; _hasHome = true; _homeStage = -1;
            _targetPos = ClampWorkspace(startPos - TipOffset());
            _smoothedPos = _targetPos;
            _smoothVel = Vector3.zero;
            _init = true;
            _physicalInit = false;
            _approachStage = -1;
            _playStage = -1;
            PlaybackDone = false;
            UsedTrainingAssistance = false;
            AssistanceSuspended = false;
            AssistMessage = "";
            MotionBlocked = Retracting = false;
            _stallTime = _slideTime = _stallWindow = 0f;
            _stallCount = 0;
            _slideFutile = false;
        }

        void Update()
        {
            if (_in == null || Ik == null || Ik.target == null || Ik.endEffector == null) return;
            if (!_init)
            {
                _targetPos = FallbackStart();
                _smoothedPos = _targetPos;
                _init = true;
            }

            ResolveMovementReference();
            Ik.solving = true;
            Ik.orientationWeight = OrientationWeight;

            if (_keyboard != null)
            {
                // Sobre la costura, I/K cambian el angulo de avance y J/L el de trabajo.
                if (SeamLocked) { _keyboard.TiltRight = _seamRightAxis; _keyboard.TiltForward = _seamForwardAxis; }
                else { ViewAxes(out Vector3 f, out Vector3 r); _keyboard.TiltRight = r; _keyboard.TiltForward = f; }
            }
            TeleopCommand cmd = _in.Poll(Ik.endEffector.rotation);
            // Modo MOVERSE: la palanca/WASD mueven al operario, no la torcha.
            if (FrankaVR.V6.OperatorMoveV6.Active) { cmd.TranslationRate = Vector3.zero; cmd.AnalogMagnitude = 0f; cmd.SparkHeld = false; }
            bool keyboardMotion = _in is KeyboardTeleopInput ||
                (_in is HybridTeleopInput hybrid && !hybrid.GloveMotionActive);
            // Practica: V cerca de la junta pone el angulo recomendado en vez de la vertical.
            if (keyboardMotion && cmd.ResetOrientation && _keyboard != null && AssistanceAvailable && Torch != null &&
                NearestSeam(Torch.ArcOriginPosition, out Vector3 vp, out Vector3 vn, out Vector3 vt) &&
                Vector3.Distance(vp, Torch.ArcOriginPosition) < 0.08f)
            {
                Quaternion recommended = Quaternion.FromToRotation(BaseApproach.normalized, LimitTilt(-RecommendedHand(vn, vt)));
                _keyboard.SetOrientation(recommended);
                cmd.Orientation = recommended;
                cmd.ResetOrientation = false;
            }
            if (_hand == null && Time.unscaledTime >= _nextHandSearch)
            { _nextHandSearch = Time.unscaledTime + 1f; _hand = FindAnyObjectByType<HandControllerInput>(); }
            bool approachKey = Input.GetKeyDown(KeyCode.B) | (_hand != null && _hand.ConsumeApproach());
            bool retreatKey = Input.GetKeyDown(KeyCode.C) | (_hand != null && _hand.ConsumeRetreat());
            bool homeKey = _hand != null && _hand.ConsumeHome();
            if (keyboardMotion && !Playing && homeKey) BeginReturnHome();
            if (keyboardMotion && !Playing && approachKey)
            {
                if (Approaching) _approachStage = -1;
                else BeginAssistedApproach();
            }
            if (keyboardMotion && retreatKey)
            {
                if (Playing) { StopPlayback(); PlaybackDone = true; AssistMessage = "EJECUCIÓN ABORTADA"; }
                BeginSafeRetreat();
            }
            ApplyMotion(cmd, keyboardMotion, Time.deltaTime);

            if (Machine != null)
            {
                if (cmd.CycleElectrode) { Machine.CycleElectrode(); if (Torch) Torch.LoadNewElectrode(); }
                if (cmd.AmperageStep != 0) Machine.StepAmperage(cmd.AmperageStep);
            }
            // Ejecutando: el arco lo maneja el programa. Ensenando: el gatillo solo graba.
            bool arc = Playing ? PlaybackArc : ArcEnabled && cmd.SparkHeld;
            if (Torch != null)
                Torch.SetSparkRequested(arc && !Approaching && !Retracting && !MotionBlocked && (Task == null || Task.State == SessionState.Running));
            bool wire = Machine != null && Machine.Current != null && Machine.Current.WireFeed;
            if (cmd.ReplaceElectrode && Task != null && !wire && !Playing) Task.ReplaceElectrode();
            if (cmd.ToggleHelmet && Helmet != null) Helmet.ToggleHelmet();

            if (LogDiagnostics) Diagnostics();
        }

        // Conversion externa al solver: Soldador sigue siendo el TCP calibrado.
        // Se conserva la posicion pedida de la punta al inclinar o consumir varilla.
        public void ApplyMotion(TeleopCommand cmd, bool keyboardMotion, float deltaTime)
        {
            float dt = Mathf.Clamp(deltaTime, 0f, 0.05f);
            TriggerHeld = cmd.SparkHeld;
            _analog = cmd.AnalogMagnitude;
            Vector3 axis = LimitTilt(cmd.ResetOrientation ? BaseApproach : cmd.Orientation * BaseApproach);
            bool physical = keyboardMotion && ControlPhysicalTip && Torch != null;
            if (_logicalMarker != null) _logicalMarker.enabled = !physical && _logicalMarkerVisible;
            if (_marker != null) _marker.localScale = Vector3.one * (physical ? 0.006f : MarkerRadius * 2f);
            SetPrecisionSolver(physical);
            Vector3 rate = cmd.MoveClutch ? ToWorldRate(cmd.TranslationRate) * MoveSpeed : Vector3.zero;
            // Resbalar: se quita de la orden solo lo que empuja contra el tope y queda lo tangencial,
            // asi el operario sigue moviendose rozando el limite en vez de quedar trabado. Con el
            // bloqueo anterior habia que cambiar de direccion mas de 60 grados; resbalando, alcanza
            // con unos 10 para que quede algo util.
            if (_slideTime > 0f)
            {
                _slideTime -= dt;
                Vector3 full = rate;
                float into = Vector3.Dot(rate, _slideNormal);
                if (into > 0f) rate -= _slideNormal * into;
                // Si no sobra nada, el operario empuja justo contra el tope: resbalar no sirve y
                // seguir intentando seria empujar en vano. Se frena y se avisa, como antes.
                if (full.sqrMagnitude > 1e-10f && rate.magnitude < 0.15f * full.magnitude)
                { rate = full; _slideTime = 0f; _slideFutile = true; }
            }
            if (_stallWindow > 0f && (_stallWindow -= dt) <= 0f) _stallCount = 0;
            if (!cmd.SparkHeld) AssistanceSuspended = false;
            if (!physical)
            {
                SeamLocked = HasSeamAngles = false;
                _physicalInit = false;
                _approachStage = -1;
                // El bloqueo y la retirada son estados del control de punta: no deben
                // seguir negando el arco al pasar al mando/IMU.
                if (MotionBlocked || Retracting) { MotionBlocked = Retracting = false; AssistMessage = ""; }
                _stallTime = 0f;
                _targetPos = ClampWorkspace(_targetPos + rate * dt);
                _smoothedPos = Vector3.SmoothDamp(_smoothedPos, _targetPos, ref _smoothVel,
                    Mathf.Max(0.001f, PositionSmoothTime), Mathf.Infinity, dt);
                Ik.target.position = _smoothedPos;
                Ik.SetTargetVelocity(_smoothVel);
                ApplyOrientationPriority(rate.sqrMagnitude > 1e-8f);
                Ik.approachDirection = axis;
                if (_marker != null) _marker.position = _smoothedPos;
                return;
            }
            Vector3 actual = Torch.ArcOriginPosition;
            Vector3 offset = actual - Ik.endEffector.position;
            if (_slideFutile) BlockMotion(actual);
            if (MotionBlocked)
            {
                bool changedDirection = rate.sqrMagnitude < 1e-8f || Vector3.Dot(rate.normalized, _blockedDirection) < 0.5f;
                if (!changedDirection)
                {
                    Ik.solving = false;
                    if (_marker != null) _marker.position = actual;
                    return;
                }
                MotionBlocked = false;
                _stallCount = 0;
                _slideTime = 0f;
                _slideFutile = false;
                ResetPhysicalCommand(actual);
                AssistMessage = "";
            }
            Ik.solving = true;
            if (!_physicalInit)
            {
                _physicalTarget = _targetPos + offset;
                _physicalSmooth = _physicalTarget;
                _physicalVelocity = Vector3.zero;
                _physicalInit = true;
            }
            SeamLocked = false;
            bool playing = PlaybackStep(actual, dt, ref axis);
            if (playing) rate = Vector3.zero;
            if (GuidedWelding && SeamLockWhileArcing && cmd.SparkHeld && !playing && !Approaching && !Retracting && Task != null &&
                Task.State == SessionState.Running && NearestSeam(_physicalTarget, out Vector3 sp, out Vector3 sn, out Vector3 st) &&
                Vector3.Distance(sp, _physicalTarget) < SeamLockRadius)
            {
                SeamLocked = true;
                rate = SeamRate(cmd.MoveClutch ? cmd.TranslationRate : Vector3.zero, sn, st, dt);
            }
            else if (cmd.SparkHeld && !playing && !Approaching && !Retracting && Task != null && Task.State == SessionState.Running)
            {
                // Libre: la punta va adonde la lleve el operario (sin atarla ni centrarla en la junta).
                // Solo la direccion de la orden: el teclado ya la achica con Espacio y quedaba casi en cero.
                bool fine = _keyboard != null && _keyboard.Fine, fast = _keyboard != null && _keyboard.Fast;
                float speed = _analog > 0f ? FreeWeldFast * Mathf.Clamp01(_analog) : fine ? FreeWeldFine : fast ? FreeWeldFast : FreeWeldSpeed;
                Vector3 dir = cmd.TranslationRate.sqrMagnitude > 1e-12f ? cmd.TranslationRate.normalized : Vector3.zero;
                // Sobre la pieza (tambien inclinada) WASD se desliza paralelo a la superficie y Q/E acerca o aleja
                // en perpendicular: desplazarse no cambia la altura. ReferenceRelative apagado = ejes de mundo.
                Vector3 world = ReferenceRelative && NearestSeam(_physicalTarget, out _, out Vector3 pn, out _)
                    ? PlaneRate(dir, pn, ToWorldRate(Vector3.forward), ToWorldRate(Vector3.right)) : ToWorldRate(dir);
                Vector3 wanted = cmd.MoveClutch ? world * speed : Vector3.zero;
                // Arranque y frenado graduales: la punta no salta al tocar o soltar una tecla.
                _freeRate = Vector3.Lerp(_freeRate, wanted, 1f - Mathf.Exp(-dt / Mathf.Max(0.01f, FreeWeldSmoothSec)));
                if (wanted == Vector3.zero && _freeRate.sqrMagnitude < 1e-10f) _freeRate = Vector3.zero;
                rate = _freeRate;
            }
            else _freeRate = Vector3.zero;
            if (Retracting)
            {
                _retreatTime += dt;
                if (rate.sqrMagnitude > 0f) Retracting = false;
                else
                {
                    // La retirada conserva la inclinacion y avanza a 40 mm/s.
                    axis = Ik.approachDirection;
                    _physicalTarget = Vector3.MoveTowards(_physicalTarget, _retreatDestination, 0.04f * dt);
                    if (Vector3.Distance(actual, _retreatDestination) < 0.005f) Retracting = false;
                    // Sin avance real (limite de alcance o contacto): terminar ya, no esperar el timeout.
                    if (Retracting && _retreatTime - _retreatProbeTime > 0.8f)
                    {
                        if (Vector3.Distance(actual, _retreatProbe) < 0.002f)
                        {
                            Retracting = false;
                            ResetPhysicalCommand(actual);
                            AssistMessage = NearJointLimit() ? "RETIRADA AL LÍMITE DE ALCANCE" : "RETIRADA LIMITADA — mover en otra dirección";
                        }
                        _retreatProbe = actual; _retreatProbeTime = _retreatTime;
                    }
                    if (_retreatTime > 6f)
                    {
                        Retracting = false;
                        ResetPhysicalCommand(actual);
                        AssistMessage = "RETIRADA LIMITADA — mover en otra direccion";
                    }
                }
            }
            if (ReturningHome && (rate.sqrMagnitude > 0f || cmd.SparkHeld || Approaching || Retracting))
            {
                // El operario toma el control: se corta la vuelta al inicio donde esta.
                _homeStage = -1;
                if (rate.sqrMagnitude > 0f || cmd.SparkHeld) { _physicalTarget = actual; _physicalVelocity = Vector3.zero; }
                AssistMessage = "";
            }
            if (ReturningHome)
            {
                _homeTime += dt;
                axis = LimitTilt(BaseApproach);
                Vector3 destination = _homeStage == 0 ? _homeLift :
                    _homeStage == 1 ? new Vector3(_homeTip.x, _homeLift.y, _homeTip.z) : _homeTip;
                _physicalTarget = Vector3.MoveTowards(_physicalTarget, destination, ApproachSpeed * dt);
                if (Vector3.Distance(actual, destination) < 0.005f)
                {
                    if (++_homeStage > 2) { _homeStage = -1; AssistMessage = ""; }
                    _homeTime = 0f;
                }
                if (_homeTime > 12f)
                {
                    AssistMessage = "NO SE PUDO VOLVER AL INICIO — mover y volver a pulsar RECENTRAR";
                    _physicalTarget = actual;
                    _homeStage = -1;
                }
            }
            if (Approaching && (!ApproachAvailable || rate.sqrMagnitude > 0f || cmd.SparkHeld))
            {
                _approachStage = -1;
                _physicalTarget = actual;
                _physicalVelocity = Vector3.zero;
            }
            if (Approaching)
            {
                _approachTime += dt;
                // 0 subir, 1 trasladar a altura segura (sin cruzar la pieza), 2 bajar sobre el eje, 3 distancia de arco.
                Vector3 above = _approachPoint + _approachHand * 0.08f;
                Vector3 destination = _approachStage == 0 ? _approachLift :
                    _approachStage == 1 ? new Vector3(above.x, _approachLift.y, above.z) :
                    _approachStage == 2 ? above : _approachPoint + _approachHand * DesiredArcGap;
                if (_approachStage > 0)
                {
                    axis = LimitTilt(-_approachHand);
                    if (_keyboard != null) _keyboard.SetOrientation(Quaternion.FromToRotation(BaseApproach.normalized, axis));
                }
                _physicalTarget = Vector3.MoveTowards(_physicalTarget, destination, ApproachSpeed * dt);
                // La ultima etapa termina con la punta a la distancia de arco (no 5 mm arriba).
                float reach = _approachStage == 3 && _approachTime < 2f ? 0.002f : 0.005f;
                if (Vector3.Distance(actual, destination) < reach)
                {
                    if (++_approachStage > 3) _approachStage = -1;
                    _approachTime = 0f;
                }
                if (_approachTime > 12f)
                {
                    Debug.LogWarning("[AyudaPunta] Timeout etapa=" + _approachStage + " punta=" + actual +
                        " destino=" + destination + " objetivo=" + _physicalTarget + " TCP=" + Ik.endEffector.position);
                    AssistMessage = "NO SE PUDO ACERCAR — mover y volver a pulsar B";
                    _physicalTarget = actual;
                    _approachStage = -1;
                }
            }
            else if (rate.sqrMagnitude > 0f)
            {
                // No acumular un destino lejano si el brazo no puede seguirlo.
                _physicalTarget = actual + Vector3.ClampMagnitude(_physicalTarget - actual, MaximumManualLead);
                _physicalTarget = SeamLocked ? SeamStep(_physicalTarget, dt) : _physicalTarget + rate * dt;
            }
            if (!GuidedWelding && FreeWeldAssist && CenteringAvailable && !playing && !Approaching && !Retracting && cmd.SparkHeld &&
                Torch != null && !Torch.Stuck && NearestSeam(_physicalTarget, out Vector3 ap, out Vector3 an, out Vector3 at))
            {
                // Ayuda leve: solo de costado (en el plano de la pieza) y en altura; nunca a lo largo de la junta.
                Vector3 side = Vector3.ProjectOnPlane(Vector3.ProjectOnPlane(_physicalTarget - ap, an), at);
                if (side.magnitude < FreeAssistRadius)
                    _physicalTarget -= Vector3.ClampMagnitude(side * FreeAssistGain * dt, FreeAssistMaxSpeed * dt);
                if (Torch.HasArcSurface && Torch.ArcLenMm < 25f)
                {
                    float error = Torch.ArcLenMm * 0.001f - DesiredArcGap;
                    _physicalTarget += Torch.PointingDir * Mathf.Clamp(error * FreeAssistGain * dt, -FreeAssistMaxSpeed * dt, FreeAssistMaxSpeed * dt);
                }
                if (AssistanceAvailable) UsedTrainingAssistance = true;
            }
            if (GuidedWelding && CenteringAvailable && !playing && !Approaching && !Retracting && cmd.SparkHeld && !Torch.Stuck &&
                NearestSeam(_physicalTarget, out Vector3 point, out Vector3 normal, out Vector3 tangent))
            {
                Vector3 hand = -Torch.PointingDir;
                float dot = Vector3.Dot(hand, normal);
                Vector3 lateral = Vector3.ProjectOnPlane(_physicalTarget - point, normal);
                float height = Vector3.Dot(_physicalTarget - point, normal);
                // La orden del operador tiene prioridad sobre el iman de la guia.
                // Mantener la suspension evita recapturar la punta a mitad de retirada.
                Vector3 sideways = Vector3.ProjectOnPlane(rate, tangent);
                if (Vector3.Dot(rate, normal) > 0.0005f ||
                    (sideways.magnitude > 0.001f && Vector3.Dot(sideways, lateral) > 0.000001f))
                    AssistanceSuspended = true;
                if (!AssistanceSuspended && dot > 0.3f && lateral.magnitude < 0.012f && height > -0.003f && height < 0.025f)
                {
                    // Centrado suave sobre el trazo interpolado, sin avance automatico.
                    // Soltar el arco permite alejarse libremente de la guia.
                    _physicalTarget -= Vector3.ClampMagnitude(lateral, 0.012f * dt);
                    // La guia puede estar elevada sobre la chapa: regular con el
                    // sensor real, no confundir esa altura visual con arco fisico.
                    if (Torch.HasArcSurface && Torch.ArcLenMm < 40f)
                    {
                        float error = Torch.ArcLenMm * 0.001f - DesiredArcGap;
                        _physicalTarget += Torch.PointingDir * Mathf.Clamp(error * 4f * dt, -0.01f * dt, 0.01f * dt);
                    }
                    if (AssistanceAvailable) UsedTrainingAssistance = true;
                }
            }
            // Con la punta quieta (solo reorientar) no tocar el objetivo: el giro mueve la punta real un instante
            // y la proteccion desplazaria para siempre el punto sostenido.
            bool commanded = rate.sqrMagnitude > 0f || cmd.SparkHeld || Approaching || Retracting || playing || ReturningHome;
            if (commanded) _physicalTarget = GuardSurface(actual, _physicalTarget);
            _physicalSmooth = Vector3.SmoothDamp(_physicalSmooth, _physicalTarget, ref _physicalVelocity,
                Mathf.Max(0.08f, PositionSmoothTime), Mathf.Infinity, dt);
            if (commanded) _physicalSmooth = GuardSurface(actual, _physicalSmooth);
            // Al reorientar mucho (aproximacion, programa), pivotar sobre la punta y no sobre el TCP: si no,
            // la punta barre la pieza. Con giros chicos se usa la geometria real, que deja la punta exacta.
            // Mientras el operario gira la torcha (mando, IMU, I/K/J/L), el TCP se ubica con la
            // inclinacion PEDIDA y no con la actual: el brazo se acomoda alrededor de la punta quieta.
            // Medio segundo despues de dejar de girar se vuelve a la geometria real, que es exacta
            // aunque la IK no llegue del todo al angulo.
            // El brazo fisico tarda en trasladar la muneca: si el giro va mas rapido que el brazo, la punta
            // se corre. Fuera de aproximacion/programa/inicio, el giro pedido avanza solo mientras el brazo
            // lo sigue (como el programa). Medido en el Editor con 14 grados: la punta se corria 13 mm en
            // 0,8 s; con este ritmo, 7 mm en 1,7 s. Con un minimo de velocidad para no congelarse.
            if (MaxTurnRateDeg > 0f && !Approaching && !playing && !ReturningHome)
            {
                if (_slewAxis.sqrMagnitude < 0.5f) _slewAxis = Ik.ToolAxisWorld();
                // El ritmo del giro lo frenan los DOS atrasos, el de la punta y el del angulo.
                // Medido: sacando el del angulo, al inclinar 20 grados la punta se corre 16,1 mm
                // (tope 12). Con el electrodo largo, el error de angulo se multiplica por su largo:
                // 2 grados de atraso con 0,35 m de varilla son 12 mm de punta. Por eso el giro tiene
                // que esperar al angulo, no solo a la posicion.
                float pace = Mathf.Clamp01((TurnPacePositionTolerance - Ik.ErrorMeters) / TurnPacePositionTolerance) *
                             Mathf.Clamp01((TurnPaceAngleTolerance - Ik.ErrorDegrees) / TurnPaceAngleTolerance);
                pace = Mathf.Max(MinTurnPace, pace);
                // Arranque suave: el giro entra de a poco y recien despues toma velocidad plena.
                _turnRamp = Vector3.Angle(_slewAxis, axis) > 0.5f
                    ? Mathf.Min(1f, _turnRamp + dt / Mathf.Max(0.01f, TurnRampSec)) : 0f;
                float ramp = TurnRampSec > 0f ? Mathf.SmoothStep(0.15f, 1f, _turnRamp) : 1f;
                _slewAxis = Vector3.RotateTowards(_slewAxis, axis, MaxTurnRateDeg * pace * ramp * Mathf.Deg2Rad * dt, 0f).normalized;
                // Sin acumular: si el brazo va mas lento que las teclas/flechas, la orden queda pegada
                // al giro real. Antes seguia sumando y al soltar la torcha continuaba girando (el "delay").
                // Solo con las teclas de giro: V, acercar o volver al inicio saltan a proposito, y el mando
                // queda afuera porque corregirlo lo recalibra y perderia el giro de la IMU.
                bool turningByHand = _keyboard != null && !cmd.ResetOrientation && _keyboard.Turning;
                if (turningByHand && MaxTurnLeadDeg > 0f)
                {
                    Vector3 asked = cmd.Orientation * BaseApproach;
                    if (Vector3.Angle(_slewAxis, asked) > MaxTurnLeadDeg)
                    {
                        Vector3 held = Vector3.RotateTowards(_slewAxis, asked, MaxTurnLeadDeg * Mathf.Deg2Rad, 0f);
                        _keyboard.SetOrientation(Quaternion.FromToRotation(asked, held) * cmd.Orientation);
                    }
                }
                axis = _slewAxis;
            }
            else _slewAxis = axis;
            // Pivote sobre la punta: se adelanta el TCP a donde tiene que estar con el angulo pedido.
            // Probado al reves (usar solo la geometria real girando a mano): el corrimiento de la
            // punta al inclinar 20 grados sube de 12,4 a 19,9 mm. La correccion es la que lo sostiene.
            _pivotHold = Vector3.Angle(axis, _lastAxis) > 0.05f ? 0.5f : Mathf.Max(0f, _pivotHold - dt);
            _lastAxis = axis;
            if (_pivotHold > 0f)
                offset = Vector3.Slerp(offset, Quaternion.FromToRotation(Ik.ToolAxisWorld(), axis) * offset, Mathf.Clamp01(_pivotHold / 0.25f));
            float turn = Vector3.Angle(offset, axis);
            if (turn > 6f) offset = Vector3.Slerp(offset, axis.normalized * offset.magnitude, Mathf.Clamp01((turn - 6f) / 10f));
            _smoothedPos = ClampWorkspace(_physicalSmooth - offset);
            _targetPos = _smoothedPos;
            _physicalSmooth = _smoothedPos + offset;
            Ik.target.position = _smoothedPos;
            // Prealimentacion del servo: la IK sigue esta velocidad sin esperar a acumular error.
            Ik.SetTargetVelocity(_physicalVelocity);
            ApplyOrientationPriority(rate.sqrMagnitude > 1e-8f);
            Ik.approachDirection = axis;
            if (_marker != null) _marker.position = _physicalSmooth;
            UpdateSeamTelemetry(actual, dt);
            CheckForStall(actual, rate, dt);
        }

        /// Ejecucion automatica de una trayectoria ensenada: acercarse 30 mm atras sobre el eje,
        /// bajar al primer punto, recorrerla a velocidad constante con arco y retirarse.
        public bool BeginPlayback(IList<Vector3> positions, IList<Vector3> directions, float speed)
        {
            if (positions == null || directions == null || positions.Count < 2 || positions.Count != directions.Count || Torch == null) return false;
            _playPos.Clear(); _playDir.Clear(); _playLen.Clear();
            float length = 0f;
            for (int i = 0; i < positions.Count; i++)
            {
                if (i > 0) length += Vector3.Distance(positions[i - 1], positions[i]);
                _playPos.Add(positions[i]); _playDir.Add(directions[i].normalized); _playLen.Add(length);
            }
            if (length < 0.005f) return false;
            _approachStage = -1;
            Retracting = MotionBlocked = false;
            AssistMessage = "";
            ResetPhysicalCommand(Torch.ArcOriginPosition);
            _playSpeed = Mathf.Max(0.0005f, speed);
            _playS = _playTime = _dwell = _playHeight = 0f;
            _playStage = 0;
            PlaybackDone = false;
            return true;
        }

        public void StopPlayback()
        {
            if (!Playing) return;
            _playStage = -1;
            if (Torch != null) { Torch.SetSparkRequested(false); ResetPhysicalCommand(Torch.ArcOriginPosition); }
        }

        void SamplePath(float s, out Vector3 position, out Vector3 direction)
        {
            int i = 1;
            while (i < _playLen.Count - 1 && _playLen[i] < s) i++;
            float span = _playLen[i] - _playLen[i - 1];
            float t = span > 1e-6f ? Mathf.Clamp01((s - _playLen[i - 1]) / span) : 1f;
            position = Vector3.Lerp(_playPos[i - 1], _playPos[i], t);
            direction = Vector3.Slerp(_playDir[i - 1], _playDir[i], t).normalized;
        }

        bool PlaybackStep(Vector3 actual, float dt, ref Vector3 axis)
        {
            if (!Playing) return false;
            _playTime += dt;
            float total = _playLen[_playLen.Count - 1];
            SamplePath(_playStage >= 3 ? total : _playS, out Vector3 point, out Vector3 dir);
            Vector3 destination;
            if (_playStage == 0) destination = point - dir * 0.03f;
            else if (_playStage == 1) destination = point;
            else if (_playStage == 2)
            {
                // El programa avanza solo si el robot lo sigue; si se atrasa, espera.
                // Arranque y crater: el arco queda quieto ArcDwellSec en cada extremo, como en un robot real.
                // La espera cuenta con el arco ya establecido (el cebado no la consume).
                if (Torch == null || Torch.Arcing || _playTime > 1.5f) _dwell += dt;
                if (_dwell > ArcDwellSec && _playS < total && Vector3.Distance(actual, _physicalTarget) < 0.004f)
                {
                    _playS = Mathf.Min(total, _playS + _playSpeed * dt);
                    _playTime = 0f; // el limite de 15 s cuenta solo mientras el robot no avanza
                    if (_playS >= total) _dwell = 0f;
                }
                SamplePath(_playS, out point, out dir);
                // Compensacion de seguimiento (solo con margen: puerta, estrella): en las curvas el robot se
                // atrasa al girar la torcha y la punta queda por encima de lo grabado. Se corrige solo ese
                // atraso, hacia la altura GRABADA (no la ideal): los errores de altura del operario se conservan.
                if (Task != null && Task.Seam != null && Task.Seam.Leniency > 1f && Torch != null && Torch.Arcing)
                {
                    float behind = -Vector3.Dot(actual - point, Torch.PointingDir); // >0: punta por encima de lo grabado
                    _playHeight = Mathf.Clamp(_playHeight + Mathf.Clamp(behind * 3f * dt, -0.004f * dt, 0.004f * dt), -0.006f, 0.006f);
                }
                destination = point + (Torch != null ? Torch.PointingDir : Vector3.zero) * _playHeight;
            }
            else destination = point - dir * 0.05f;
            axis = LimitTilt(dir);
            _physicalTarget = _playStage == 2 ? destination : Vector3.MoveTowards(_physicalTarget, destination, ApproachSpeed * dt);
            // Cebar recien con la punta sobre el primer punto: si no, el arco arranca largo y la chapa queda fria.
            float reach = _playStage == 1 && _playTime < 3f ? 0.002f : 0.004f;
            bool arrived = Vector3.Distance(actual, destination) < reach && (_playStage != 2 || (_playS >= total && _dwell > ArcDwellSec));
            if (arrived) { _playStage++; _playTime = _dwell = 0f; }
            if (_playTime > 15f) { AssistMessage = "EJECUCIÓN DETENIDA — el robot no alcanzó la trayectoria"; _playStage = 4; }
            if (_playStage > 3)
            {
                _playStage = -1;
                PlaybackDone = true;
                if (_keyboard != null) _keyboard.SetOrientation(Quaternion.FromToRotation(BaseApproach.normalized, axis));
            }
            return true;
        }

        // Ejes horizontales de la vista: marco de las teclas y de la inclinacion.
        void ViewAxes(out Vector3 forward, out Vector3 right)
        {
            Transform refT = !ReferenceRelative ? null : MovementReference != null ? MovementReference :
                ReferenceCamera != null ? ReferenceCamera.transform : null;
            forward = refT != null ? Vector3.ProjectOnPlane(refT.forward, Vector3.up) : Vector3.forward;
            right = refT != null ? Vector3.ProjectOnPlane(refT.right, Vector3.up) : Vector3.right;
            forward = forward.sqrMagnitude < 1e-4f ? Vector3.forward : forward.normalized;
            right = right.sqrMagnitude < 1e-4f ? Vector3.right : right.normalized;
        }

        static float Sign(float v) => v >= 0f ? 1f : -1f;
        static float Step(float v) => v > 1e-5f ? 1f : v < -1e-5f ? -1f : 0f;

        /// Orden de la vista (x derecha, y alejar, z adelante) llevada al plano de la pieza de normal n.
        public static Vector3 PlaneRate(Vector3 input, Vector3 n, Vector3 viewForward, Vector3 viewRight)
        {
            n = n.normalized;
            Vector3 f = Vector3.ProjectOnPlane(viewForward, n);
            // Mirando de frente una chapa casi vertical, adelante no existe en su plano: W sube por la chapa.
            if (f.sqrMagnitude < 0.09f) f = Vector3.ProjectOnPlane(Vector3.up, n);
            f.Normalize();
            Vector3 r = Vector3.Cross(n, f).normalized;
            if (Vector3.Dot(r, viewRight) < 0f) r = -r;
            return r * input.x + n * input.y + f * input.z;
        }

        /// Con arco sobre la junta cada tecla queda alineada con un eje de la costura:
        /// la que mas se parece a la tangente avanza, la otra desplaza de costado y Q/E
        /// acercan o alejan la punta sobre el eje del electrodo.
        Vector3 SeamRate(Vector3 keys, Vector3 n, Vector3 t, float dt)
        {
            Vector3 b = Vector3.Cross(n, t).normalized;
            ViewAxes(out Vector3 f, out Vector3 r);
            Vector3 flatTangent = Vector3.ProjectOnPlane(t, Vector3.up);
            bool travelOnForward = Mathf.Abs(Vector3.Dot(f, flatTangent)) >= Mathf.Abs(Vector3.Dot(r, flatTangent));
            _seamForwardAxis = travelOnForward ? t * Sign(Vector3.Dot(f, t)) : b * Sign(Vector3.Dot(f, b));
            _seamRightAxis = travelOnForward ? b * Sign(Vector3.Dot(r, b)) : t * Sign(Vector3.Dot(r, t));
            bool fine = _keyboard != null && _keyboard.Fine, fast = _keyboard != null && _keyboard.Fast;
            Vector3 dir = _seamRightAxis * Step(keys.x) + _seamForwardAxis * Step(keys.z);
            // Palanca analogica: la velocidad de avance la decide el operario (hasta WeldTravelFast).
            float travel = _analog > 0f ? WeldTravelFast * _analog : fine ? WeldTravelFine : fast ? WeldTravelFast : WeldTravelSpeed;
            _seamTravel = Vector3.Dot(dir, t) * travel;
            _seamLateral = Vector3.Dot(dir, b) * WeldLateralSpeed * (fine ? 0.4f : 1f);
            // E sostenida levanta cada vez mas rapido: un toque ajusta el arco, mantener lo corta.
            _liftHeld = keys.y > 1e-5f ? _liftHeld + dt : 0f;
            float lift = Mathf.Lerp(ArcAdjustSpeed, ArcLiftSpeed, Mathf.Clamp01((_liftHeld - 0.5f) / 0.6f));
            _seamFeed = keys.y < -1e-5f ? ArcAdjustSpeed * (fine ? 0.4f : 1f) : keys.y > 1e-5f ? -lift : 0f;
            string advance = travelOnForward ? (Vector3.Dot(f, t) >= 0f ? "W" : "S") : (Vector3.Dot(r, t) >= 0f ? "D" : "A");
            if (advance != _lastAdvance || travelOnForward != _lastTravelOnForward)
            {
                _lastAdvance = advance; _lastTravelOnForward = travelOnForward;
                SeamHelp = advance + ": avanzar · " + (travelOnForward ? "A/D" : "W/S") +
                    ": lateral · Q/E: distancia · I/K/J/L: ángulos";
            }
            return t * _seamTravel + b * _seamLateral + Torch.PointingDir * _seamFeed;
        }

        // Avanza sobre la costura conservando separacion lateral y altura, tambien en el caño.
        Vector3 SeamStep(Vector3 target, float dt)
        {
            if (!NearestSeam(target, out Vector3 p, out Vector3 n, out Vector3 t)) return target;
            Vector3 b = Vector3.Cross(n, t).normalized;
            float lateral = Vector3.Dot(target - p, b) + _seamLateral * dt;
            float height = Vector3.Dot(target - p, n);
            NearestSeam(p + t * (_seamTravel * dt), out Vector3 p2, out Vector3 n2, out Vector3 t2);
            Vector3 b2 = Vector3.Cross(n2, t2).normalized;
            return p2 + b2 * lateral + n2 * height + Torch.PointingDir * (_seamFeed * dt);
        }

        /// El solver reparte un presupuesto de velocidad entre llevar la punta y girar la torcha.
        /// TRASLADANDO conviene la punta: girar le robaba velocidad al traslado y la punta se
        /// quedaba atras (movimiento tosco). SOLO GIRANDO conviene lo contrario: el angulo tiene
        /// que converger junto con la posicion, porque la punta esta a una varilla de distancia y
        /// cada grado de atraso la corre |varilla| * grado. Medido: bajar el peso del angulo
        /// tambien al girar llevo el corrimiento de 7 a 16 mm.
        void ApplyOrientationPriority(bool moving)
        {
            if (Ik == null) return;
            float far = moving ? Mathf.Clamp01(Ik.ErrorMeters / Mathf.Max(0.005f, PositionPriorityMeters)) : 0f;
            Ik.orientationWeight = OrientationWeight * Mathf.Lerp(1f, Mathf.Clamp01(OrientationWeightWhenFar), far);
        }

        Vector3 TipOffset() => Torch != null && Ik != null && Ik.endEffector != null
            ? Torch.ArcOriginPosition - Ik.endEffector.position : Vector3.zero;

        Vector3 RecommendedHand(Vector3 normal, Vector3 tangent)
        {
            Vector3 side = Vector3.Cross(normal, tangent).normalized;
            return (normal + tangent * Mathf.Tan(Task.Seam.IdealTravelAngle * Mathf.Deg2Rad) +
                side * Mathf.Tan(Task.Seam.IdealWorkAngle * Mathf.Deg2Rad)).normalized;
        }

        void UpdateSeamTelemetry(Vector3 tip, float dt)
        {
            Vector3 p = tip, n = Vector3.up, t = Vector3.right;
            HasSeamAngles = Task != null && NearestSeam(tip, out p, out n, out t) && Vector3.Distance(p, tip) < 0.05f;
            if (!HasSeamAngles) { TravelSpeedMmS = 0f; _hasLastTip = false; return; }
            WeldingHeatModel.ToolAngles(Torch.ElectrodeDir, t, n, out float travel, out float work);
            TravelAngleDeg = travel; WorkAngleDeg = work;
            if (_hasLastTip && dt > 1e-4f)
                TravelSpeedMmS = Mathf.Lerp(TravelSpeedMmS, Vector3.Dot(tip - _lastTip, t) / dt * 1000f, 1f - Mathf.Exp(-dt / 0.4f));
            _lastTip = tip; _hasLastTip = true;
        }

        void ResetPhysicalCommand(Vector3 actual)
        {
            _physicalTarget = _physicalSmooth = actual;
            _physicalVelocity = Vector3.zero;
            _physicalInit = true;
            _stallTime = 0f;
            _targetPos = _smoothedPos = Ik.endEffector.position;
            Ik.target.position = _smoothedPos;
        }

        void CheckForStall(Vector3 actual, Vector3 rate, float dt)
        {
            if (Approaching || Retracting || rate.sqrMagnitude < 1e-8f ||
                Vector3.Distance(actual, _physicalSmooth) < 0.008f)
            { _stallTime = 0f; return; }
            if (_stallTime == 0f) _stallStart = actual;
            _stallTime += dt;
            if (_stallTime < 0.75f) return;
            if (Vector3.Distance(actual, _stallStart) < Mathf.Max(0.00035f, rate.magnitude * _stallTime * 0.15f))
            {
                _blockedDirection = rate.normalized;
                _stallCount++;
                _stallWindow = 3f;
                if (SlideOnStallSec > 0f && _stallCount < Mathf.Max(1, StallsBeforeBlock))
                {
                    // Primera opcion: resbalar. No se tira la orden entera, solo la parte que no avanza.
                    _slideNormal = _blockedDirection;
                    _slideTime = SlideOnStallSec;
                    ResetPhysicalCommand(actual);
                    AssistMessage = NearJointLimit() ? "AL LÍMITE DE ALCANCE — seguí en otra dirección" : "";
                }
                else BlockMotion(actual); // insiste contra el mismo tope: frenar y avisar
            }
            _stallTime = 0f;
        }

        /// Frena de verdad: el brazo sostiene su pose, la orden se descarta (no se acumula) y se avisa.
        void BlockMotion(Vector3 actual)
        {
            _slideFutile = false;
            _slideTime = 0f;
            if (_arm != null) _arm.HoldActualPose();
            ResetPhysicalCommand(actual);
            MotionBlocked = true;
            Ik.solving = false;
            AssistMessage = NearJointLimit() ? "LÍMITE DE ALCANCE — mover en otra dirección" :
                "MOVIMIENTO BLOQUEADO — mover en otra dirección o RETIRAR (C)";
        }

        // Alguna articulacion a menos de 4 grados de su tope: el brazo esta estirado o plegado al maximo.
        bool NearJointLimit()
        {
            if (_arm == null) return false;
            for (int i = 0; i < PandaArm.N; i++)
            {
                float a = _arm.CurrentDeg(i);
                if (a - PandaArm.Limits[i].x < 4f || PandaArm.Limits[i].y - a < 4f) return true;
                if (i == 3 && Ik != null && a > Ik.elbowKeepBentDeg - 4f) return true; // codo estirado al maximo permitido
            }
            return false;
        }

        public bool BeginSafeRetreat()
        {
            if (Torch == null || Ik == null || Ik.endEffector == null) return false;
            MotionBlocked = false;
            _approachStage = -1;
            AssistanceSuspended = true;
            ResetPhysicalCommand(Torch.ArcOriginPosition);
            Vector3 offset = Torch.ArcOriginPosition - Ik.endEffector.position;
            _retreatDestination = ClampWorkspace(Torch.ArcOriginPosition + Vector3.up * 0.08f - offset) + offset;
            _retreatTime = 0f;
            _retreatProbe = Torch.ArcOriginPosition; _retreatProbeTime = 0f;
            Retracting = true;
            AssistMessage = "";
            Ik.solving = true;
            Torch.SetSparkRequested(false);
            return true;
        }

        /// Volver a la pose inicial del juego (punta en TipStart, torcha vertical). Sube primero y
        /// traslada en alto para no cruzar la pieza, igual que la aproximacion asistida.
        public bool BeginReturnHome()
        {
            if (Torch == null || Ik == null || Ik.endEffector == null || Torch.Stuck) return false;
            if (!_hasHome && Task != null && Task.TipStart != null) { _homeTip = Task.TipStart.position; _hasHome = true; }
            if (!_hasHome) return false;
            Torch.SetSparkRequested(false);
            _approachStage = -1;
            MotionBlocked = Retracting = false;
            AssistanceSuspended = true;
            ResetPhysicalCommand(Torch.ArcOriginPosition);
            Vector3 offset = Torch.ArcOriginPosition - Ik.endEffector.position;
            Vector3 lift = Torch.ArcOriginPosition;
            lift.y = Mathf.Max(lift.y + 0.05f, _homeTip.y);
            _homeLift = ClampWorkspace(lift - offset) + offset;
            if (_keyboard != null) _keyboard.SetOrientation(Quaternion.identity); // torcha vertical, como al empezar
            _homeTime = 0f;
            _homeStage = 0;
            AssistMessage = "VOLVIENDO AL INICIO";
            Ik.solving = true;
            return true;
        }

        public bool BeginAssistedApproach()
        {
            if (!ApproachAvailable || Torch == null || Torch.SparkRequested || Torch.Stuck ||
                !NearestSeam(Torch.ArcOriginPosition, out _approachPoint, out Vector3 normal, out Vector3 tangent)) return false;
            // Lejos de la junta: ir al comienzo de la costura, donde arranca la trayectoria.
            if (Vector3.Distance(_approachPoint, Torch.ArcOriginPosition) > 0.03f)
            { _approachPoint = Task.Seam.PointAt(0); normal = Task.Seam.NormalAt(0); tangent = Task.Seam.TangentAt(0); }
            _approachHand = RecommendedHand(normal, tangent);
            if (Vector3.Angle(-_approachHand, Vector3.down) > MaxTiltFromVertical) return false;
            _physicalTarget = _physicalSmooth = Torch.ArcOriginPosition;
            _physicalVelocity = Vector3.zero;
            _physicalInit = true;
            MotionBlocked = Retracting = false;
            // La pose inicial puede estar dentro del radio minimo del TCP.
            // Retirada alcanzable: no esperar indefinidamente un punto limitado.
            // Subir solo hasta la altura de aproximacion: con el electrodo largo el techo de
            // alcance esta ~15 cm sobre la pieza y una subida fija de 80 mm podia no llegar nunca.
            Vector3 offset = Torch.ArcOriginPosition - Ik.endEffector.position;
            Vector3 lift = Torch.ArcOriginPosition;
            lift.y = Mathf.Max(lift.y, _approachPoint.y + 0.13f); // por encima de la placa de la mensula (100 mm)
            _approachLift = ClampWorkspace(lift - offset) + offset;
            AssistMessage = "";
            _approachTime = 0f;
            _approachStage = 0;
            if (AssistanceAvailable) UsedTrainingAssistance = true;
            return true;
        }

        public bool NearestSeam(Vector3 position, out Vector3 point, out Vector3 normal, out Vector3 tangent)
        {
            point = Vector3.zero; normal = Vector3.up; tangent = Vector3.right;
            WeldSeam seam = Task != null ? Task.Seam : null;
            if (seam == null || seam.Count < 2) return false;
            float best = float.PositiveInfinity;
            int segments = seam.Shape == SeamShape.Circle ? seam.Count : seam.Count - 1;
            for (int i = 0; i < segments; i++)
            {
                int j = (i + 1) % seam.Count;
                Vector3 a = seam.PointAt(i), d = seam.PointAt(j) - a;
                float t = d.sqrMagnitude > 1e-10f ? Mathf.Clamp01(Vector3.Dot(position - a, d) / d.sqrMagnitude) : 0f;
                Vector3 candidate = a + d * t;
                float distance = (candidate - position).sqrMagnitude;
                if (distance >= best) continue;
                best = distance; point = candidate;
                normal = Vector3.Lerp(seam.NormalAt(i), seam.NormalAt(j), t).normalized;
                tangent = Vector3.Lerp(seam.TangentAt(i), seam.TangentAt(j), t).normalized;
            }
            return true;
        }

        public Vector3 GuardSurface(Vector3 origin, Vector3 destination)
        {
            const float margin = 0.0015f; // arco MIG ideal 3 mm: dejar margen para acercarse de mas
            // Limitar solamente la componente que entra en una superficie proxima.
            // Se conserva el avance tangencial aun estando pegado al margen.
            int nearby = Physics.OverlapSphereNonAlloc(origin, 0.012f, _nearSurfaces, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < nearby; i++)
            {
                Collider collider = _nearSurfaces[i];
                if (!IsMotionObstacle(collider)) continue;
                // ClosestPoint no admite MeshCollider no convexo (cano N5): lo cubre el rayo de abajo.
                if (collider is MeshCollider mesh && !mesh.convex) continue;
                Vector3 surface = collider.ClosestPoint(origin), normal = origin - surface;
                float distance = normal.magnitude;
                if (distance < 1e-6f) continue; // Permitir salir de una penetracion inicial.
                normal /= distance;
                float wanted = Vector3.Dot(destination - surface, normal);
                if (wanted < margin && Vector3.Dot(destination - origin, normal) < 0f)
                    destination += normal * (Mathf.Min(distance, margin) - wanted);
            }
            Vector3 cursor = origin;
            for (int pass = 0; pass < 3; pass++)
            {
                Vector3 delta = destination - cursor;
                float length = delta.magnitude;
                if (length < 1e-6f) return destination;
                int count = Physics.RaycastNonAlloc(cursor, delta / length, _motionHits,
                    length + margin, ~0, QueryTriggerInteraction.Ignore);
                float best = float.PositiveInfinity;
                Vector3 normal = Vector3.zero;
                for (int i = 0; i < count; i++)
                {
                    if (!IsMotionObstacle(_motionHits[i].collider) ||
                        Vector3.Dot(delta / length, _motionHits[i].normal) >= -0.001f) continue;
                    if (_motionHits[i].distance >= best) continue;
                    best = _motionHits[i].distance; normal = _motionHits[i].normal;
                }
                if (float.IsPositiveInfinity(best)) return destination;
                Vector3 contact = cursor + delta / length * Mathf.Clamp(best - margin, 0f, length);
                destination = contact + Vector3.ProjectOnPlane(destination - contact, normal);
                cursor = contact;
            }
            return cursor;
        }

        bool IsMotionObstacle(Collider collider)
        {
            if (collider == null || collider.gameObject.layer == 5) return false;
            Transform hit = collider.transform;
            if (Torch != null && Torch.IgnoreRoot != null && hit.IsChildOf(Torch.IgnoreRoot)) return false;
            return hit != Ik.target && hit != _marker;
        }

        Vector3 ToWorldRate(Vector3 rate)
        {
            if (!ReferenceRelative) return rate;

            Transform refT = MovementReference;
            if (refT == null)
            {
                Camera cam = ReferenceCamera != null ? ReferenceCamera : Camera.main;
                refT = cam != null ? cam.transform : null;
            }
            if (refT == null) return rate;

            Vector3 fwd = refT.forward; fwd.y = 0f;
            fwd = fwd.sqrMagnitude < 1e-4f ? Vector3.forward : fwd.normalized;
            Vector3 right = refT.right; right.y = 0f;
            right = right.sqrMagnitude < 1e-4f ? Vector3.right : right.normalized;

            return right * rate.x + Vector3.up * rate.y + fwd * rate.z;
        }

        Vector3 ClampWorkspace(Vector3 p)
        {
            if (Ik == null) return p;
            Vector3 basePos = Ik.transform.position;
            Vector3 d = p - basePos;
            float h = d.y;
            Vector3 flat = new Vector3(d.x, 0f, d.z);
            float r = flat.magnitude;

            if (r < 1e-4f) { flat = Vector3.right * MinBaseRadius; r = MinBaseRadius; }
            if (r < MinBaseRadius) flat = flat.normalized * MinBaseRadius;
            if (r > MaxBaseRadius) flat = flat.normalized * MaxBaseRadius;
            if (ClampHeight) h = Mathf.Clamp(h, MinHeightOverBase, MaxHeightOverBase);

            Vector3 clamped = basePos + new Vector3(flat.x, h, flat.z);
            // Alcance ESFERICO: mantiene el objetivo dentro de lo que el brazo puede alcanzar, asi el codo
            // no se estira hasta la singularidad (de donde el DLS no vuelve) y el servo no queda trabado
            // persiguiendo un punto imposible. Se conserva la direccion, solo se acorta la distancia.
            if (MaxBaseReach > 0f)
            {
                Vector3 fromBase = clamped - basePos;
                float reach = fromBase.magnitude;
                if (reach > MaxBaseReach) clamped = basePos + fromBase * (MaxBaseReach / reach);
            }
            return clamped;
        }

        Vector3 LimitTilt(Vector3 axis)
        {
            Vector3 a = axis.normalized;
            if (a.sqrMagnitude < 1e-4f) return Vector3.down;

            float angleFromDown = Vector3.Angle(a, Vector3.down);
            if (angleFromDown <= MaxTiltFromVertical) return a;

            Vector3 flat = new Vector3(a.x, 0f, a.z);
            if (flat.sqrMagnitude < 1e-6f) return Vector3.down;
            flat.Normalize();

            float rad = MaxTiltFromVertical * Mathf.Deg2Rad;
            return (flat * Mathf.Sin(rad) + Vector3.down * Mathf.Cos(rad)).normalized;
        }

        Vector3 FallbackStart()
        {
            if (Task != null && Task.Seam != null && Task.Seam.Count > 0)
            {
                _targetOrigin = "inicio de costura";
                return ClampWorkspace(Task.Seam.PointAt(0) + Vector3.up * 0.04f - TipOffset());
            }
            _targetOrigin = "punta actual";
            return ClampWorkspace(Ik.endEffector.position);
        }

        float _diagTimer;
        void Diagnostics()
        {
            _diagTimer += Time.deltaTime;
            if (_diagTimer < 0.5f) return;
            _diagTimer = 0f;

            Vector3 basePos = Ik.transform.position;
            Vector3 d = _smoothedPos - basePos;
            float radius = new Vector3(d.x, 0f, d.z).magnitude;
            float tipErr = (Ik.endEffector.position - _smoothedPos).magnitude;
            Debug.Log("[Teleop] radio=" + radius.ToString("0.000") +
                      " err=" + tipErr.ToString("0.000") +
                      " marco=" + (MovementReference != null ? MovementReference.name : "Camera"));
        }
    }
}
