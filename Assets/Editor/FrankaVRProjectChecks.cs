using System;
using System.Collections;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using FrankaVR.Teleop;
using FrankaVR.Welding;
using FrankaVR.V5;
using FrankaVR.V6;

/// <summary>Prueba de integracion en el Editor. No guarda cambios de Play en la escena.</summary>
[InitializeOnLoad]
public static class FrankaVRProjectChecks
{
    const string RunningKey = "FrankaVR.ProjectChecks.Running";
    const string ControlKey = "FrankaVR.ProjectChecks.ControlOnly";
    const string SceneryKey = "FrankaVR.ProjectChecks.SceneryOnly";
    const string SeamKey = "FrankaVR.ProjectChecks.SeamOnly";
    const string HandKey = "FrankaVR.ProjectChecks.HandControllerOnly";
    const string SmoothKey = "FrankaVR.ProjectChecks.SmoothnessOnly";
    static IEnumerator _steps;
    static bool _handRun, _smoothRun;
    static int _lastFrame = -1;
    static double _deadline;

    static FrankaVRProjectChecks()
    {
        if (UnityEditor.SessionState.GetBool(RunningKey, false)) Subscribe();
    }

    // Unity.exe -batchmode -projectPath ... -executeMethod FrankaVRProjectChecks.RunBatch
    [MenuItem("FrankaVR/Verificacion/Integracion N1-N5")]
    public static void RunBatch()
    {
        UnityEditor.SessionState.SetBool(SceneryKey, false);
        UnityEditor.SessionState.SetBool(SeamKey, false);
        UnityEditor.SessionState.SetBool(ControlKey, false);
        EditorSceneManager.OpenScene("Assets/Main.unity", OpenSceneMode.Single);
        ValidateScene();
        UnityEditor.SessionState.SetBool(RunningKey, true);
        Subscribe();
        EditorApplication.EnterPlaymode();
    }

    // Solo capturas del entorno: iteracion visual rapida, sin prueba de control.
    [MenuItem("FrankaVR/Verificacion/Capturas del entorno")]
    public static void RunSceneryBatch()
    {
        EditorSceneManager.OpenScene("Assets/Main.unity", OpenSceneMode.Single);
        UnityEditor.SessionState.SetBool(ControlKey, false);
        UnityEditor.SessionState.SetBool(SceneryKey, true);
        UnityEditor.SessionState.SetBool(SeamKey, false);
        UnityEditor.SessionState.SetBool(RunningKey, true);
        Subscribe();
        EditorApplication.EnterPlaymode();
    }

    const string SeamExamKey = "FrankaVR.SeamExam";

    [MenuItem("FrankaVR/Verificacion/Ensenar y ejecutar M1 (examen)")]
    public static void RunSeamExamBatch()
    {
        RunSeamBatch();
        UnityEditor.SessionState.SetBool(SeamExamKey, true);
    }

    const string SeamP1Key = "FrankaVR.SeamP1Free";

    [MenuItem("FrankaVR/Verificacion/Ensenar y ejecutar P1 (libre)")]
    public static void RunSeamP1Batch() { RunSeamBatch(); UnityEditor.SessionState.SetString(SeamP1Key, "P1"); }

    [MenuItem("FrankaVR/Verificacion/Ensenar y ejecutar E1 (libre)")]
    public static void RunSeamE1Batch() { RunSeamBatch(); UnityEditor.SessionState.SetString(SeamP1Key, "E1"); }

    // Mismo recorrido pero corrido 4 mm de la linea y sin la ayuda: la nota tiene que bajar.
    [MenuItem("FrankaVR/Verificacion/Ensenar y ejecutar P1 (desviado 4 mm)")]
    public static void RunSeamP1OffsetBatch() { RunSeamBatch(); UnityEditor.SessionState.SetString(SeamP1Key, "P1~4"); }

    [MenuItem("FrankaVR/Verificacion/Ensenar y ejecutar M1")]
    public static void RunSeamBatch()
    {
        UnityEditor.SessionState.SetBool(SeamExamKey, false);
        UnityEditor.SessionState.SetString(SeamP1Key, "");
        EditorSceneManager.OpenScene("Assets/Main.unity", OpenSceneMode.Single);
        UnityEditor.SessionState.SetBool(ControlKey, false);
        UnityEditor.SessionState.SetBool(SceneryKey, false);
        UnityEditor.SessionState.SetBool(SeamKey, true);
        UnityEditor.SessionState.SetBool(RunningKey, true);
        Subscribe();
        EditorApplication.EnterPlaymode();
    }

    // Mide arranque/frenado y giro con el servo anterior y con el nuevo (misma escena, mismas ordenes).
    [MenuItem("FrankaVR/Verificacion/Suavidad del movimiento")]
    public static void RunSmoothnessBatch()
    {
        EditorSceneManager.OpenScene("Assets/Main.unity", OpenSceneMode.Single);
        UnityEditor.SessionState.SetBool(ControlKey, false);
        UnityEditor.SessionState.SetBool(SceneryKey, false);
        UnityEditor.SessionState.SetBool(SeamKey, false);
        UnityEditor.SessionState.SetBool(HandKey, false);
        UnityEditor.SessionState.SetBool(SmoothKey, true);
        UnityEditor.SessionState.SetBool(RunningKey, true);
        Subscribe();
        EditorApplication.EnterPlaymode();
    }

    static IEnumerator SmoothnessAudit()
    {
        float until = Time.unscaledTime + 5f;
        while (Time.unscaledTime < until) yield return null;
        var course = One<CourseTrainingManagerV5>();
        var task = One<WeldingTaskManager>();
        var teleop = One<WeldingTeleopController>();
        var torch = One<WeldingTorch>();
        var ik = teleop.Ik;
        var arm = ik.GetComponent<PandaArm>();
        teleop.enabled = false;
        course.BackToMenu(); course.SelectExercise(0); course.StartTraining();
        for (int i = 0; i < 3; i++) yield return null;
        var report = new System.Text.StringBuilder();
        var csv = new System.Text.StringBuilder("modo,t,x_mm,y_mm,z_mm,eje_grados\n");
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        ArticulationBody[] bodies = arm.GetComponentsInChildren<ArticulationBody>(true);
        float fixedNew = Time.fixedDeltaTime;
        for (int mode = 0; mode < 2; mode++)
        {
            bool smooth = mode == 1;
            string label = smooth ? "nuevo" : "anterior";
            ik.smoothServo = smooth;
            var driver = UnityEngine.Object.FindAnyObjectByType<FramePhysicsDriver>();
            if (driver != null) driver.enabled = smooth; // anterior: paso fijo de 50 Hz
            Time.fixedDeltaTime = smooth ? fixedNew : 0.02f;
            foreach (ArticulationBody b in bodies) b.useGravity = !smooth;
            teleop.ReferenceRelative = false;
            Vector3 start = task.Seam.PointAt(0) + Vector3.up * 0.12f + Vector3.back * 0.06f;
            teleop.ResetTo(start);
            var command = TeleopCommand.Neutral;
            command.MoveClutch = true;
            until = Time.unscaledTime + 3f;
            while (Time.unscaledTime < until) { teleop.ApplyMotion(command, true, Time.deltaTime); yield return null; }

            // 1) Avanzar 1 s a velocidad de crucero (como mantener una tecla) y soltar.
            Vector3 dir = Vector3.forward;
            float t0 = Time.unscaledTime, release = t0 + 1.0f, end = t0 + 3.0f;
            Vector3 p0 = torch.ArcOriginPosition, last = p0;
            float lastT = t0, peak = float.NegativeInfinity, finalAlong = 0f, cruiseSum = 0f, cruiseSq = 0f;
            int cruiseN = 0, reversals = 0, lastSign = 0;
            var samples = new System.Collections.Generic.List<Vector2>();
            while (Time.unscaledTime < end)
            {
                command.TranslationRate = Time.unscaledTime < release ? dir * 0.5f : Vector3.zero;
                teleop.ApplyMotion(command, true, Time.deltaTime);
                yield return null;
                Vector3 p = torch.ArcOriginPosition;
                float t = Time.unscaledTime, dt = Mathf.Max(1e-4f, t - lastT);
                float v = Vector3.Dot(p - last, dir) / dt;
                float along = Vector3.Dot(p - p0, dir);
                samples.Add(new Vector2(t - t0, along));
                if (t > t0 + 0.6f && t < release) { cruiseSum += v; cruiseSq += v * v; cruiseN++; }
                if (t > release)
                {
                    peak = Mathf.Max(peak, along);
                    int sign = v > 0.002f ? 1 : v < -0.002f ? -1 : 0;
                    if (sign != 0 && lastSign != 0 && sign != lastSign) reversals++;
                    if (sign != 0) lastSign = sign;
                }
                csv.AppendFormat(inv, "{0},{1:0.000},{2:0.0},{3:0.0},{4:0.0},{5:0.0}\n", label, t - t0,
                    (p.x - p0.x) * 1000f, (p.y - p0.y) * 1000f, (p.z - p0.z) * 1000f, Vector3.Angle(torch.PointingDir, Vector3.down));
                last = p; lastT = t; finalAlong = along;
            }
            float settle = 0f;
            foreach (Vector2 s in samples) if (s.x > 1.0f && Mathf.Abs(s.y - finalAlong) > 0.001f) settle = s.x - 1.0f;
            float mean = cruiseN > 0 ? cruiseSum / cruiseN : 0f;
            float sd = cruiseN > 1 ? Mathf.Sqrt(Mathf.Max(0f, cruiseSq / cruiseN - mean * mean)) : 0f;

            // 2) Girar la torcha 20 grados (como mantener I) y soltar: cuanto se pasa el eje.
            command.TranslationRate = Vector3.zero;
            Vector3 axis0 = torch.PointingDir;
            Quaternion tilt = Quaternion.AngleAxis(20f, Vector3.right);
            float tiltStart = Time.unscaledTime, maxAngle = 0f, angle = 0f;
            while (Time.unscaledTime < tiltStart + 2.0f)
            {
                float k = Mathf.Clamp01((Time.unscaledTime - tiltStart) / 0.7f);
                command.Orientation = Quaternion.Slerp(Quaternion.identity, tilt, k);
                teleop.ApplyMotion(command, true, Time.deltaTime);
                yield return null;
                angle = Vector3.Angle(axis0, torch.PointingDir);
                maxAngle = Mathf.Max(maxAngle, angle);
            }
            report.AppendFormat(inv, "{0}: crucero {1:0} mm/s (desvio entre cuadros {2:0.0}), sobrepaso al frenar {3:0.0} mm, rebotes {4}, quieto en {5:0.00} s, giro 20 -> max {6:0.0} final {7:0.0} grados\n",
                label, mean * 1000f, sd * 1000f, (peak - finalAlong) * 1000f, reversals, settle, maxAngle, angle);
            command.Orientation = Quaternion.identity;
        }
        Time.fixedDeltaTime = fixedNew;
        var frameDriver = UnityEngine.Object.FindAnyObjectByType<FramePhysicsDriver>();
        if (frameDriver != null) frameDriver.enabled = true;
        foreach (ArticulationBody b in bodies) b.useGravity = !arm.gravityCompensation;
        ik.smoothServo = true;
        File.WriteAllText("Verificacion/Suavidad.txt", report.ToString());
        File.WriteAllText("Verificacion/Suavidad.csv", csv.ToString());
        Debug.Log("[Suavidad] " + report);
    }

    // Mando ESP32 simulado: paquetes CTL con el formato del firmware por UDP a 127.0.0.1.
    [MenuItem("FrankaVR/Verificacion/Mando Wi-Fi (UDP)")]
    public static void RunHandControllerBatch()
    {
        EditorSceneManager.OpenScene("Assets/Main.unity", OpenSceneMode.Single);
        UnityEditor.SessionState.SetBool(ControlKey, false);
        UnityEditor.SessionState.SetBool(SceneryKey, false);
        UnityEditor.SessionState.SetBool(SeamKey, false);
        UnityEditor.SessionState.SetBool(HandKey, true);
        UnityEditor.SessionState.SetBool(RunningKey, true);
        Subscribe();
        EditorApplication.EnterPlaymode();
    }

    [MenuItem("FrankaVR/Verificacion/Control de punta")]
    public static void RunControlBatch()
    {
        UnityEditor.SessionState.SetBool(SceneryKey, false);
        UnityEditor.SessionState.SetBool(SeamKey, false);
        EditorSceneManager.OpenScene("Assets/Main.unity", OpenSceneMode.Single);
        ValidateScene();
        UnityEditor.SessionState.SetBool(ControlKey, true);
        UnityEditor.SessionState.SetBool(RunningKey, true);
        Subscribe();
        EditorApplication.EnterPlaymode();
    }

    public static void BuildDesktop()
    {
        EditorSceneManager.OpenScene("Assets/Main.unity", OpenSceneMode.Single);
        ValidateScene();
        var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = new[] { "Assets/Main.unity" },
            locationPathName = "Builds/FrankaVR_PC/FrankaVR.exe",
            target = BuildTarget.StandaloneWindows64,
            options = BuildOptions.None
        });
        bool success = report.summary.result == UnityEditor.Build.Reporting.BuildResult.Succeeded;
        Directory.CreateDirectory("Verificacion");
        File.WriteAllText("Verificacion/Resultado_Build_PC.txt", report.summary.result + "\n" +
            "Errores: " + report.summary.totalErrors + "\nBytes: " + report.summary.totalSize);
        EditorApplication.Exit(success ? 0 : 1);
    }

    static void Subscribe()
    {
        _deadline = EditorApplication.timeSinceStartup + 300;
        EditorApplication.update -= Tick;
        EditorApplication.update += Tick;
        Application.logMessageReceived -= OnLog;
        Application.logMessageReceived += OnLog;
    }

    static void OnLog(string message, string trace, LogType type)
    {
        // El indexador de busqueda del Editor falla al arrancar en batchmode cuando el
        // proyecto no tiene indice (clon nuevo): no es codigo del proyecto.
        // Solo si la traza no pasa por codigo del proyecto (Assets/): no ocultar errores propios.
        if (trace != null && trace.Contains("UnityEditor.Search.") && !trace.Contains("Assets/") && !trace.Contains("Assets\\")) return;
        if (type == LogType.Exception || type == LogType.Error || type == LogType.Assert)
            Complete(false, message + "\n" + trace);
    }

    static void Tick()
    {
        if (EditorApplication.timeSinceStartup > _deadline)
        { Complete(false, "Timeout al entrar o ejecutar Play"); return; }
        if (!EditorApplication.isPlaying || EditorApplication.isPaused || Time.frameCount == _lastFrame) return;
        _lastFrame = Time.frameCount;
        try
        {
            bool controlOnly = UnityEditor.SessionState.GetBool(ControlKey, false);
            bool sceneryOnly = UnityEditor.SessionState.GetBool(SceneryKey, false);
            bool seamOnly = UnityEditor.SessionState.GetBool(SeamKey, false);
            bool handOnly = UnityEditor.SessionState.GetBool(HandKey, false);
            if (_steps == null) { _handRun = handOnly; _smoothRun = UnityEditor.SessionState.GetBool(SmoothKey, false); UnityEditor.SessionState.SetBool(SmoothKey, false); }
            handOnly = _handRun;
            if (_steps == null && _smoothRun) _steps = SmoothnessAudit();
            if (_steps == null) _steps = handOnly ? HandControllerSmoke() : seamOnly ? SeamSmoke() : sceneryOnly ? ScenerySmoke() : controlOnly ? ControlSmoke() : Smoke();
            if (!_steps.MoveNext()) Complete(true, _smoothRun ? File.ReadAllText("Verificacion/Suavidad.txt") : handOnly ? "Mando Wi-Fi: conexion, palanca, altura, IMU, acercar, ensenar, deshacer, borrar, OK/ejecutar, retirar y timeout verificados." : seamOnly ? "M1 ensenado con teclas y ejecutado por el robot." : sceneryOnly ? "Capturas del entorno generadas." : controlOnly ? "Control de punta N1: aproximacion, avance, arco, orientacion, superficies y exclusion de examen verificados." :
                "Referencias, curso N1-N5, superficies, CSV, timeouts, cierre, deposicion y control de punta N1 verificados.");
        }
        catch (Exception ex) { Complete(false, ex.ToString()); }
    }

    static T One<T>() where T : MonoBehaviour
    {
        T[] components = UnityEngine.Object.FindObjectsByType<T>();
        Require(components.Length == 1, "Se esperaba exactamente un " + typeof(T).Name);
        return components[0];
    }

    static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    static void ValidateScene()
    {
        var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
        foreach (GameObject root in scene.GetRootGameObjects())
            foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
                Require(GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(child.gameObject) == 0,
                    "Missing script en " + child.name);
        var teleop = One<WeldingTeleopController>();
        var hybrid = One<HybridTeleopInput>();
        var views = One<ViewpointManager>();
        Require(teleop.InputSource == hybrid && hybrid.Keyboard != null && hybrid.Glove != null, "Entrada hibrida incompleta");
        Require(teleop.Ik.endEffector.name == "Soldador" && !teleop.ClampHeight, "Restriccion de IK modificada");
        Require(teleop.Machine == teleop.Torch.Machine && teleop.Machine != null, "Maquina no enlazada");
        Require(teleop.MovementReference == views.rigRoot && views.rigRoot != views.playerCamera.transform, "La cabeza no esta separada del cuerpo");
        Require(!teleop.AutoStartTask && One<CourseTrainingManagerV5>().PrepareOnStart, "Arranque del curso ambiguo");
        Require(One<DesktopNavigatorV6>().RigRoot == views.rigRoot, "Navegador desconectado del rig");
        Require(One<VRTrainingHUDV6>().enabled && One<CourseWorldMenuV6>().enabled, "UI principal incompleta");
    }

    static IEnumerator Smoke()
    {
        for (int i = 0; i < 12; i++) yield return null;
        ValidateScene();
        var course = One<CourseTrainingManagerV5>();
        var task = One<WeldingTaskManager>();
        var torch = One<WeldingTorch>();
        var teleop = One<WeldingTeleopController>();
        var hybrid = One<HybridTeleopInput>();
        var bridge = One<GlovePacketBridge>();
        var factory = One<TrainingWorkpieceFactoryV5>();
        course.ResultsDirectoryOverride = "Verificacion/Resultados_prueba";
        Require(course.Phase == CoursePhaseV5.Selection && task.State == FrankaVR.Welding.SessionState.Briefing,
            "La sesion arranco sin seleccionar modo");
        Require(!hybrid.GloveMotionActive, "El guante toma control sin paquetes");
        Require(GameObject.Find("VRTrainingHUDV6_Runtime") != null && GameObject.Find("CourseWorldMenuV6_Runtime") != null, "UI no construida");
        CheckPanels();
        Capture("01_seleccion");
        One<GazeInteractor>();
        GazeButton selector = null;
        foreach (GazeButton button in UnityEngine.Object.FindObjectsByType<GazeButton>())
            if (button.label == WorkOrder.Catalog[1].Id + " · " + WorkOrder.Catalog[1].Title.ToUpperInvariant()) selector = button;
        Require(selector != null && selector.GetComponent<Collider>().isTrigger, "Seleccion por puntero no preparada");
        Physics.SyncTransforms();
        Require(Physics.Raycast(Camera.main.transform.position, (selector.transform.position - Camera.main.transform.position).normalized,
            out RaycastHit uiHit, 5f, 1 << 5, QueryTriggerInteraction.Collide) && uiHit.collider.GetComponent<GazeButton>() == selector,
            "El puntero no alcanza el boton de ejercicio");
        selector.Activate();
        Require(course.SelectedExercise == 1 && course.Phase == CoursePhaseV5.Briefing, "Boton no selecciona el segundo trabajo");
        course.BackToMenu();
        for (int i = 0; i < 3; i++) yield return null;
        GazeButton doorSelector = null;
        foreach (GazeButton button in UnityEngine.Object.FindObjectsByType<GazeButton>())
            if (button.label == "P1 · PUERTA DE AUTO") doorSelector = button;
        Require(doorSelector != null && doorSelector.GetComponent<Collider>().isTrigger, "Falta el botón de puerta de auto");
        Physics.SyncTransforms();
        Require(Physics.Raycast(Camera.main.transform.position, (doorSelector.transform.position - Camera.main.transform.position).normalized,
            out RaycastHit doorHit, 5f, 1 << 5, QueryTriggerInteraction.Collide) &&
            doorHit.collider.GetComponent<GazeButton>() == doorSelector, "El puntero no alcanza el botón de puerta");
        doorSelector.Activate();
        Require(course.Phase == CoursePhaseV5.Briefing && task.WorkOrderId == "P1" &&
            factory.CurrentRoot.Find("Door_Skin") != null, "El botón no carga el ejercicio de puerta");
        Transform doorRoot = factory.CurrentRoot;
        course.BackToMenu(); course.SelectExercise(0); course.BackToMenu();
        Require(task.WorkOrderId == "M1" && factory.CurrentRoot.Find("Bracket_Base") != null &&
            !doorRoot.gameObject.activeInHierarchy, "Volver a la ménsula deja la puerta superpuesta");
        var navigator = One<DesktopNavigatorV6>();
        float originalFov = Camera.main.fieldOfView;
        Vector3 rigPosition = navigator.RigRoot.position;
        navigator.ZoomBy(100f);
        Require(Mathf.Approximately(Camera.main.fieldOfView, navigator.MinFieldOfView), "Zoom no respeta limite");
        for (int i = 0; i < 3; i++) yield return null;
        Require(navigator.RigRoot.position == rigPosition, "Zoom movio el cuerpo");
        CheckPanels();
        Capture("05_zoom");
        navigator.ResetZoom();
        Require(Mathf.Approximately(Camera.main.fieldOfView, originalFov), "Zoom no vuelve al valor inicial");
        bridge.OnBleMessage("IMU,NaN,0,0,0,1");
        bridge.OnBleMessage("IMU,0,0,0,0,1");
        Require(!hybrid.Glove.HasImuPacket, "Un paquete invalido tomo el control");
        bridge.OnBleMessage("IMU,1,0,0,0,1");
        hybrid.Poll(teleop.Ik.endEffector.rotation);
        Require(hybrid.GloveMotionActive && hybrid.Glove.IsCalibrated, "CSV IMU no llega a la entrada hibrida");
        float amps = teleop.Machine.Amperage;
        bridge.OnBleMessage("BTN,0,1,0,0,0,0,0");
        for (int i = 0; i < 3; i++) yield return null;
        Require(Mathf.Approximately(teleop.Machine.Amperage, amps + teleop.Machine.AmpStep), "Amperaje no responde al comando");
        int electrode = teleop.Machine.ElectrodeIndex;
        bridge.OnBleMessage("BTN,0,0,0,1,0,0,0");
        for (int i = 0; i < 3; i++) yield return null;
        Require(teleop.Machine.ElectrodeIndex == (electrode + 1) % teleop.Machine.ElectrodeCount, "Electrodo no cambia");
        float timeout = Time.unscaledTime + Mathf.Max(hybrid.Glove.PrimaryTimeoutSec, hybrid.Glove.ButtonsTimeoutSec) + 0.1f;
        while (Time.unscaledTime < timeout) yield return null;
        Require(!hybrid.GloveMotionActive && !hybrid.Glove.ClutchHeld && !hybrid.Glove.SparkHeld, "Timeout no libera el mando");
        Debug.Log("[FrankaVR Checks] CSV, comandos y retorno al teclado OK");

        for (int exercise = 0; exercise < WorkOrder.Catalog.Length; exercise++)
        {
            course.SelectExercise(exercise);
            for (int i = 0; i < 3; i++) yield return null;
            Require(task.WorkOrderId == WorkOrder.Catalog[exercise].Id && task.Seam.Count >= 60, "Orden o costura incorrecta");
            Require(!factory.LegacyChapa.gameObject.activeSelf, "Chapa antigua solapada");
            Physics.SyncTransforms();
            int surfaceHits = 0;
            for (int i = 0; i < task.Seam.Count; i++)
            {
                Vector3 point = task.Seam.PointAt(i);
                Vector3 normal = task.Seam.NormalAt(i);
                if (Physics.Raycast(point + normal * 0.03f, -normal, out RaycastHit hit, 0.06f, 1 << 6))
                {
                    Require(Vector3.Distance(hit.point, point) < 0.005f, "Superficie separada de la costura " + task.WorkOrderId);
                    surfaceHits++;
                }
            }
            Require(surfaceHits == task.Seam.Count, "Costura sin superficie soldable: " + task.WorkOrderId + " " + surfaceHits + "/" + task.Seam.Count);
            if (task.Order.Joint == JointType.FilletT || task.Order.Joint == JointType.BracketFillet)
            {
                int sample = task.Seam.Count / 2;
                Vector3 normal = task.Seam.NormalAt(sample);
                Vector3 side = Vector3.Cross(normal, task.Seam.TangentAt(sample)).normalized;
                float angle = task.Seam.IdealWorkAngle * Mathf.Deg2Rad; // con el signo de la costura real
                Vector3 handDirection = normal * Mathf.Cos(angle) + side * Mathf.Sin(angle);
                Vector3 point = task.Seam.PointAt(sample);
                Require(Physics.Raycast(point + handDirection * 0.06f, -handDirection, out RaycastHit hit, 0.08f, 1 << 6)
                    && Vector3.Distance(hit.point, point) < 0.005f, "La pieza bloquea el angulo recomendado de " + task.WorkOrderId);
            }
            CheckPanels();
            Debug.Log("[FrankaVR Checks] " + task.WorkOrderId + " superficie OK: " + surfaceHits + " puntos");
        }
        Capture("02_instrucciones");

        course.SelectExercise(0);
        Require(task.Seam.Count == factory.LineSamples, "Densidad de muestras de la costura incorrecta");
        course.StartExam();
        for (int i = 0; i < 3; i++) yield return null;
        Require(!GameObject.Find("SeamPathGuide").GetComponent<LineRenderer>().enabled, "El examen muestra la guia");
        course.FinishExercise();
        bridge.OnBleMessage("BTN,1,0,0,0,0,0,0");
        for (int i = 0; i < 3; i++) yield return null;
        Require(!torch.SparkRequested, "El arco se reactiva despues de finalizar");
        course.BackToMenu();
        course.StartTraining();
        for (int i = 0; i < 3; i++) yield return null;
        Require(task.State == FrankaVR.Welding.SessionState.Running && GameObject.Find("SeamPathGuide").GetComponent<LineRenderer>().enabled, "La practica no muestra su guia");
        var menu = One<CourseWorldMenuV6>();
        menu.SetControlsOpen(true);
        for (int i = 0; i < 3; i++) yield return null;
        GameObject controls = GameObject.Find("ControlesV6_Runtime");
        Require(controls != null && controls.activeInHierarchy && GameObject.Find("VRTrainingHUDV6_Runtime") == null,
            "El documento de CONTROLES no aparece (o el HUD queda encima)");
        CheckPanels();
        Capture("06_controles");
        menu.SetControlsOpen(false);
        for (int i = 0; i < 3; i++) yield return null;
        Require(GameObject.Find("ControlesV6_Runtime") == null && GameObject.Find("VRTrainingHUDV6_Runtime") != null,
            "CERRAR no oculta el documento de CONTROLES");

        IEnumerator reachAudit = AuditReach(course, task, teleop, torch);
        while (reachAudit.MoveNext()) yield return reachAudit.Current;
        Require(Mathf.Approximately(teleop.Ik.toleranceMeters, 0.005f) && Mathf.Approximately(teleop.Ik.toleranceDegrees, 3f),
            "Precision no restaura las tolerancias de la escena");
        IEnumerator controlAudit = AuditTipControl(course, task, teleop, torch);
        while (controlAudit.MoveNext()) yield return controlAudit.Current;
        course.BackToMenu();
        course.SelectExercise(0);
        course.StartTraining();

        // Colocacion controlada para probar arco/deposicion; no valida alcance del IK.
        teleop.enabled = false;
        teleop.Ik.enabled = false;
        // Aislar la herramienta de los ArticulationBody, que siguen asentandose
        // aunque el solver este detenido. La prueba no cambia el robot guardado.
        torch.transform.SetParent(null, true);
        int midpoint = task.Seam.Count / 2;
        Vector3 weldPoint = task.Seam.PointAt(midpoint);
        Vector3 weldNormal = task.Seam.NormalAt(midpoint);
        torch.transform.rotation = Quaternion.FromToRotation(torch.PointingDir, -weldNormal) * torch.transform.rotation;
        torch.transform.position += weldPoint + weldNormal * 0.00325f - torch.ArcOriginPosition;
        Physics.SyncTransforms();
        torch.SetSparkRequested(true);
        float weldUntil = Time.unscaledTime + 0.9f;
        while (Time.unscaledTime < weldUntil) yield return null;
        Capture("03_practica");
        Require(torch.Arcing && task.Seam.Get(midpoint).Energy > 0f,
            "No hay deposicion N1: estado=" + torch.State + ", arco=" + torch.ArcLenMm +
            ", superficie=" + torch.HasArcSurface + ", chispa=" + torch.SparkRequested +
            ", energia=" + task.Seam.Get(midpoint).Energy);
        Debug.Log("[FrankaVR Checks] Deposicion N1 OK; energia=" + task.Seam.Get(midpoint).Energy + "; arco=" + torch.ArcLenMm);
        course.FinishExercise();
        for (int i = 0; i < 3; i++) yield return null;
        Require(task.State == FrankaVR.Welding.SessionState.Finished && !torch.SparkRequested, "Finalizacion incorrecta");
        CheckPanels();
        Capture("04_resultados");
        Require(File.Exists(course.LastResultPath) && File.Exists(Path.ChangeExtension(course.LastResultPath, ".csv")), "No se exportaron JSON/CSV");
        var saved = JsonUtility.FromJson<WeldingSessionReport.Result>(File.ReadAllText(course.LastResultPath));
        Require(saved.exercise == WorkOrder.Catalog[0].Id && Mathf.Approximately(saved.score, task.FinalScore), "Resultado exportado no coincide con la sesion");
    }

    static IEnumerator ControlSmoke()
    {
        float until = Time.unscaledTime + 5f;
        while (Time.unscaledTime < until) yield return null;
        var course = One<CourseTrainingManagerV5>();
        course.ResultsDirectoryOverride = "Verificacion/Resultados_prueba";
        IEnumerator audit = AuditTipControl(course, One<WeldingTaskManager>(),
            One<WeldingTeleopController>(), One<WeldingTorch>());
        while (audit.MoveNext()) yield return audit.Current;
        IEnumerator seam = AuditFullSeam(course, One<WeldingTaskManager>(),
            One<WeldingTeleopController>(), One<WeldingTorch>());
        while (seam.MoveNext()) yield return seam.Current;
        CheckPanels();
        GameObject scenery = GameObject.Find("IndustrialWorkshopDetails");
        Require(scenery != null, "No se genera el taller industrial");
        foreach (Collider collider in scenery.GetComponentsInChildren<Collider>())
            Require(!collider.enabled, "Un adorno industrial altera la fisica");
        Require(GameObject.Find("WorkshopOperator") != null, "No aparece el operario");
        var camera = Camera.main;
        Vector3 cameraPosition = camera.transform.position;
        Quaternion cameraRotation = camera.transform.rotation;
        camera.transform.position = new Vector3(-2.5f, 1.85f, -3.1f);
        camera.transform.LookAt(new Vector3(0f, 1.35f, 1.3f));
        for (int i = 0; i < 3; i++) yield return null;
        Capture("10_taller_industrial");
        camera.transform.position = new Vector3(0.65f,1.55f,0.5f);
        camera.transform.LookAt(new Vector3(2.25f,1.05f,2.65f));
        for (int i = 0; i < 3; i++) yield return null;
        Capture("11_operario");
        camera.transform.SetPositionAndRotation(cameraPosition, cameraRotation);
        IEnumerator line = LineCaptures();
        while (line.MoveNext()) yield return line.Current;
    }

    const bool DiagnoseFirstContact = false;

    static string Geometry(WeldingTeleopController teleop, WeldingTorch torch)
    {
        var sb = new System.Text.StringBuilder("geometria (m, mundo):\n");
        Transform ee = teleop.Ik.endEffector;
        void Row(string label, Vector3 p) => sb.Append(label).Append(' ').Append(p.ToString("F3"))
            .Append(" rel_EE=").Append(ee.InverseTransformPoint(p).ToString("F3")).Append('\n');
        Row("EE", ee.position);
        Row("hand", teleop.Ik.toolReference != null ? teleop.Ik.toolReference.position : ee.position);
        Row("Tip", torch.Tip.position);
        Row("ArcOrigin", torch.ArcOriginPosition);
        sb.Append("PointingDir ").Append(torch.PointingDir.ToString("F3")).Append(" Remaining ").Append(torch.RemainingMm.ToString("0")).Append('\n');
        foreach (Collider c in ee.GetComponentsInChildren<Collider>(true))
            sb.Append("col ").Append(c.name).Append(" enabled=").Append(c.enabled).Append(" min=").Append(c.bounds.min.ToString("F3"))
              .Append(" max=").Append(c.bounds.max.ToString("F3")).Append('\n');
        GameObject plate = GameObject.Find("Plate_N1");
        if (plate != null) sb.Append("Plate_N1 max=").Append(plate.GetComponent<Collider>().bounds.max.ToString("F3")).Append('\n');
        return sb.ToString();
    }

    // Penetraciones reales de los colliders del robot contra cualquier otro collider.
    static string RobotContacts(Transform robot)
    {
        var sb = new System.Text.StringBuilder();
        var others = new Collider[64];
        foreach (Collider mine in robot.GetComponentsInChildren<Collider>())
        {
            if (!mine.enabled || mine.isTrigger) continue;
            Bounds b = mine.bounds;
            int n = Physics.OverlapBoxNonAlloc(b.center, b.extents + Vector3.one * 0.003f, others, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                Collider other = others[i];
                if (other == mine) continue;
                ArticulationBody a = mine.GetComponentInParent<ArticulationBody>(), o = other.GetComponentInParent<ArticulationBody>();
                if (a != null && o != null && (a == o || a.transform.parent == o.transform || o.transform.parent == a.transform)) continue;
                if (Physics.ComputePenetration(mine, mine.transform.position, mine.transform.rotation,
                        other, other.transform.position, other.transform.rotation, out Vector3 dir, out float depth))
                    sb.Append(mine.name).Append(" (").Append(a != null ? a.name : "-").Append(") vs ").Append(other.name)
                      .Append(" (").Append(o != null ? o.name : "-").Append(") ").Append((depth * 1000f).ToString("0.0")).Append(" mm\n");
            }
        }
        return sb.Length > 0 ? sb.ToString() : "(sin penetraciones)";
    }

    static string Ctl(float jx, float jy, string flags, bool imu, Quaternion q)
    {
        // Identico al snprintf de FrankaVR_Mando.ino.
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        return string.Format(inv, "CTL,{0:0.00},{1:0.00},{2},{3},{4:0.0000},{5:0.0000},{6:0.0000},{7:0.0000}\n",
            jx, jy, flags, imu ? 1 : 0, q.w, q.x, q.y, q.z);
    }

    // flags: gatillo,acercar,retirar,ok,deshacer,borrar,altura,calibrar,vista
    static IEnumerator HandControllerSmoke()
    {
        UnityEditor.SessionState.SetBool(HandKey, false);
        float until = Time.unscaledTime + 5f;
        while (Time.unscaledTime < until) yield return null;
        var course = One<CourseTrainingManagerV5>();
        course.ResultsDirectoryOverride = "Verificacion/Resultados_prueba";
        var task = One<WeldingTaskManager>();
        var teleop = One<WeldingTeleopController>();
        var torch = One<WeldingTorch>();
        var hybrid = One<HybridTeleopInput>();
        var udp = One<UdpControllerReceiver>();
        var hand = One<HandControllerInput>();
        Require(udp.Listening, "El receptor UDP no abrio el puerto " + udp.ListenPort + ": " + udp.LastError);
        teleop.enabled = true;
        teleop.GuidedWelding = true; // prueba el cableado del mando con la guia opcional
        course.BackToMenu(); course.SelectExercise(0); course.StartTraining();
        for (int i = 0; i < 5; i++) yield return null;
        WeldPathRecorder recorder = course.Recorder;
        const string none = "0,0,0,0,0,0,0,0,0";
        var sender = new System.Net.Sockets.UdpClient();
        var to = new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, udp.ListenPort);
        string packet = Ctl(0f, 0f, none, false, Quaternion.identity);
        Func<float, IEnumerator> stream = seconds => StreamFor(sender, to, () => packet, seconds);
        try
        {
            packet = Ctl(0f, 0f, none, false, Quaternion.identity);
            for (IEnumerator e = stream(0.6f); e.MoveNext();) yield return null;
            Require(hand.Connected && hybrid.ActiveMotionSource == "Mando", "La app no toma el mando: paquetes=" + hand.Packets + " fuente=" + hybrid.ActiveMotionSource);

            Vector3 p0 = torch.ArcOriginPosition;
            packet = Ctl(0f, 1f, "0,0,0,0,0,0,1,0,0", false, Quaternion.identity); // palanca apretada: altura
            for (IEnumerator e = stream(1.0f); e.MoveNext();) yield return null;
            Require(torch.ArcOriginPosition.y - p0.y > 0.02f, "La palanca con altura no sube la torcha: " + ((torch.ArcOriginPosition.y - p0.y) * 1000f).ToString("0") + " mm");
            p0 = torch.ArcOriginPosition;
            packet = Ctl(1f, 0f, none, false, Quaternion.identity);
            for (IEnumerator e = stream(1.0f); e.MoveNext();) yield return null;
            Require(Vector3.Distance(torch.ArcOriginPosition, p0) > 0.02f, "La palanca no mueve la torcha");

            Vector3 axis0 = torch.PointingDir;
            packet = Ctl(0f, 0f, none, true, Quaternion.identity);
            for (IEnumerator e = stream(0.5f); e.MoveNext();) yield return null;
            packet = Ctl(0f, 0f, none, true, Quaternion.Euler(25f, 0f, 0f));
            for (IEnumerator e = stream(2.0f); e.MoveNext();) yield return null;
            float turned = Vector3.Angle(axis0, torch.PointingDir);
            Require(turned > 15f, "La IMU no orienta la torcha: " + turned.ToString("0") + " grados");
            Capture("18_mando_imu");

            packet = Ctl(0f, 0f, "0,1,0,0,0,0,0,0,0", false, Quaternion.identity); // ACERCAR corto
            for (IEnumerator e = stream(0.15f); e.MoveNext();) yield return null;
            Require(teleop.Approaching, "ACERCAR del mando no inicia la aproximacion");
            packet = Ctl(0f, 0f, none, false, Quaternion.identity);
            until = Time.unscaledTime + 30f;
            while (teleop.Approaching && Time.unscaledTime < until) { Send(sender, to, packet); yield return null; }
            Require(Vector3.Distance(torch.ArcOriginPosition, task.Seam.PointAt(0)) < 0.015f, "La aproximacion con el mando no llego: " + teleop.AssistMessage);

            // ENSENAR: gatillo + palanca hacia el sentido de la costura en la vista.
            Vector3 t = task.Seam.TangentAt(0);
            Camera cam = Camera.main;
            Vector3 f = Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up).normalized;
            Vector3 r = Vector3.ProjectOnPlane(cam.transform.right, Vector3.up).normalized;
            bool onForward = Mathf.Abs(Vector3.Dot(f, t)) >= Mathf.Abs(Vector3.Dot(r, t));
            float jx = onForward ? 0f : Mathf.Sign(Vector3.Dot(r, t)), jy = onForward ? Mathf.Sign(Vector3.Dot(f, t)) : 0f;
            packet = Ctl(jx, jy, "1,0,0,0,0,0,0,0,0", false, Quaternion.identity);
            for (IEnumerator e = stream(3.0f); e.MoveNext();) yield return null;
            Require(recorder.Count > 10, "El gatillo del mando no graba: " + recorder.Count + " puntos " + recorder.Hint);
            Capture("19_mando_ensenando");
            int taught = recorder.Count;
            packet = Ctl(0f, 0f, "0,0,0,0,1,0,0,0,0", false, Quaternion.identity); // DESHACER corto
            for (IEnumerator e = stream(0.15f); e.MoveNext();) yield return null;
            packet = Ctl(0f, 0f, none, false, Quaternion.identity);
            for (IEnumerator e = stream(0.2f); e.MoveNext();) yield return null;
            Require(recorder.Count < taught, "DESHACER del mando no borra el ultimo tramo");
            packet = Ctl(jx, jy, "1,0,0,0,0,0,0,0,0", false, Quaternion.identity);
            for (IEnumerator e = stream(2.0f); e.MoveNext();) yield return null;
            Require(recorder.Count > 10, "No vuelve a grabar despues de deshacer");
            packet = Ctl(0f, 0f, "0,0,0,0,0,1,0,0,0", false, Quaternion.identity); // BORRAR (largo)
            for (IEnumerator e = stream(0.15f); e.MoveNext();) yield return null;
            packet = Ctl(0f, 0f, none, false, Quaternion.identity);
            for (IEnumerator e = stream(0.2f); e.MoveNext();) yield return null;
            Require(recorder.Count == 0, "BORRAR del mando no limpia la trayectoria");
            packet = Ctl(jx, jy, "1,0,0,0,0,0,0,0,0", false, Quaternion.identity);
            for (IEnumerator e = stream(2.5f); e.MoveNext();) yield return null;
            packet = Ctl(0f, 0f, none, false, Quaternion.identity);
            for (IEnumerator e = stream(0.3f); e.MoveNext();) yield return null;

            var gaze = UnityEngine.Object.FindAnyObjectByType<GazeInteractor>();
            bool gazing = gaze != null && gaze.Current != null;
            packet = Ctl(0f, 0f, "0,0,0,1,0,0,0,0,0", false, Quaternion.identity); // OK
            for (IEnumerator e = stream(0.15f); e.MoveNext();) yield return null;
            packet = Ctl(0f, 0f, none, false, Quaternion.identity);
            for (IEnumerator e = stream(0.5f); e.MoveNext();) yield return null;
            Require(gazing || course.Stage == CourseStageV5.Execute, "OK sin boton mirado no ejecuta el programa: " + course.ProgramMessage);
            if (!gazing)
            {
                Require(teleop.Playing || teleop.PlaybackDone, "El programa no arranca");
                packet = Ctl(0f, 0f, "0,0,1,0,0,0,0,0,0", false, Quaternion.identity); // RETIRAR
                for (IEnumerator e = stream(0.15f); e.MoveNext();) yield return null;
                Require(!teleop.Playing, "RETIRAR del mando no aborta la ejecucion");
            }
        }
        finally { sender.Close(); }

        // Sin paquetes: el mando se suelta solo y vuelve el teclado.
        until = Time.unscaledTime + 0.7f;
        while (Time.unscaledTime < until) yield return null;
        Require(!hand.Connected && !hand.Trigger && hybrid.ActiveMotionSource != "Mando", "El timeout no libera el mando");
        Debug.Log("[Mando] paquetes=" + hand.Packets + " recibidos UDP=" + udp.Received);

        // Mando celular: la misma linea CTL por HTTP al servidor de la app (pagina MandoCelular.html).
        var phone = One<PhoneControllerServer>();
        Require(phone.Listening, "El servidor del mando celular no abrio el puerto " + phone.Port + ": " + phone.LastError);
        string page = HttpRequest(phone.Port, "GET", "/", null);
        Require(page.StartsWith("HTTP/1.1 200") && page.Contains("FrankaVR · Mando"), "GET / no devuelve la pagina del mando celular");
        string bad = HttpRequest(phone.Port, "POST", "/mando", "HOLA");
        Require(bad.Contains("\"ok\":false"), "El servidor acepta un paquete invalido");
        string truncated = HttpRequest(phone.Port, "POST", "/mando", "CTL,1.00,0.00,1");
        Require(truncated.Contains("\"ok\":false"), "El servidor acepta un CTL incompleto");
        // Un solo mando a la vez: con el ESP32 activo, el celular queda rechazado y no mezcla ordenes.
        var esp = new System.Net.Sockets.UdpClient();
        try
        {
            string espPacket = Ctl(0f, 0f, "0,0,0,0,0,0,0,0,0", false, Quaternion.identity);
            for (IEnumerator e = StreamFor(esp, new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, udp.ListenPort), () => espPacket, 0.4f); e.MoveNext();) yield return null;
            string busy = HttpRequest(phone.Port, "POST", "/mando", Ctl(1f, 0f, "1,0,0,0,0,0,0,0,0", false, Quaternion.identity).Trim());
            for (int i = 0; i < 3; i++) yield return null;
            Require(busy.Contains("\"ok\":false") && busy.Contains("ESP32") && hand.Source == "ESP32" && !hand.Trigger,
                "El celular se mezcla con el ESP32 activo: " + busy + " fuente=" + hand.Source);
        }
        finally { esp.Close(); }
        until = Time.unscaledTime + 1.3f;
        while (Time.unscaledTime < until) yield return null;
        int before = phone.Packets;
        Vector3 start = torch.ArcOriginPosition;
        string phonePacket = Ctl(1f, 0f, "0,0,0,0,0,0,0,0,0", false, Quaternion.identity).Trim();
        float phoneUntil = Time.unscaledTime + 1.0f, phoneNext = 0f;
        string reply = "";
        bool tookOver = false;
        while (Time.unscaledTime < phoneUntil)
        {
            if (Time.unscaledTime >= phoneNext) { phoneNext = Time.unscaledTime + 0.04f; reply = HttpRequest(phone.Port, "POST", "/mando", phonePacket); }
            tookOver |= hand.Connected && hybrid.ActiveMotionSource == "Mando";
            yield return null;
        }
        Require(reply.Contains("\"ok\":true"), "El servidor rechaza el CTL del celular: " + reply);
        Require(phone.Packets - before > 10 && tookOver, "La app no toma el mando celular: paquetes=" + (phone.Packets - before) + " fuente=" + hybrid.ActiveMotionSource);
        Require(Vector3.Distance(torch.ArcOriginPosition, start) > 0.02f, "La palanca del celular no mueve la torcha");
        until = Time.unscaledTime + 0.7f;
        while (Time.unscaledTime < until) yield return null;
        Require(!hand.Connected, "El timeout no libera el mando celular");
        Debug.Log("[Mando celular] paquetes HTTP=" + (phone.Packets - before) + " url=" + phone.Url);

        // Pivote: con la punta ya quieta, inclinar 20 grados con la IMU virtual del celular.
        // La punta deberia quedarse en su lugar (medido el 01/12: ~7 mm de maximo con el ritmo de giro).
        string level = Ctl(0f, 0f, "0,0,0,0,0,0,0,0,0", true, Quaternion.identity).Trim();
        string tilted = Ctl(0f, 0f, "0,0,0,0,0,0,0,0,0", true, Quaternion.Euler(20f, 0f, 0f)).Trim();
        for (float t0 = Time.unscaledTime, next = 0f; Time.unscaledTime - t0 < 2.5f;)
        { if (Time.unscaledTime >= next) { next = Time.unscaledTime + 0.04f; HttpRequest(phone.Port, "POST", "/mando", level); } yield return null; }
        Vector3 pivot = torch.ArcOriginPosition, dir0 = torch.PointingDir;
        float drift = 0f;
        for (float t0 = Time.unscaledTime, next = 0f; Time.unscaledTime - t0 < 3f;)
        {
            if (Time.unscaledTime >= next) { next = Time.unscaledTime + 0.04f; HttpRequest(phone.Port, "POST", "/mando", tilted); }
            drift = Mathf.Max(drift, Vector3.Distance(torch.ArcOriginPosition, pivot));
            yield return null;
        }
        float tiltDeg = Vector3.Angle(dir0, torch.PointingDir);
        Debug.Log("[Mando celular] pivote: giro " + tiltDeg.ToString("0.0") + " grados, punta se movio max " + (drift * 1000f).ToString("0.0") +
            " mm, al final " + (Vector3.Distance(torch.ArcOriginPosition, pivot) * 1000f).ToString("0.0") + " mm");
        Require(tiltDeg > 8f, "La IMU del celular no inclina la torcha: " + tiltDeg.ToString("0.0") + " grados");
        Require(drift < 0.012f, "Al inclinar, la punta se corre " + (drift * 1000f).ToString("0.0") + " mm (no pivota sobre la punta)");

        // RECENTRAR: vuelta a la pose inicial del juego.
        Require(task.TipStart != null, "Falta TipStart en WeldingTaskManager");
        string home = HttpRequest(phone.Port, "POST", "/inicio", "");
        Require(home.Contains("\"ok\":true"), "El servidor rechaza /inicio: " + home);
        for (int i = 0; i < 3; i++) yield return null;
        Require(teleop.ReturningHome, "RECENTRAR no inicia la vuelta al inicio");
        until = Time.unscaledTime + 25f;
        while (teleop.ReturningHome && Time.unscaledTime < until) yield return null;
        float homeError = Vector3.Distance(torch.ArcOriginPosition, task.TipStart.position);
        Require(homeError < 0.01f, "La vuelta al inicio no llego: " + (homeError * 1000f).ToString("0") + " mm " + teleop.AssistMessage);
        Require(Vector3.Angle(torch.PointingDir, Vector3.down) < 8f, "La torcha no quedo vertical al volver al inicio");
        Debug.Log("[Mando celular] inicio: error " + (homeError * 1000f).ToString("0.0") + " mm");
    }

    // Pedido HTTP sincrono a 127.0.0.1 (respuestas chicas, servidor en otro hilo).
    static string HttpRequest(int port, string method, string path, string body)
    {
        using (var client = new System.Net.Sockets.TcpClient())
        {
            client.Connect(System.Net.IPAddress.Loopback, port);
            client.ReceiveTimeout = 2000;
            var stream = client.GetStream();
            byte[] content = System.Text.Encoding.ASCII.GetBytes(body ?? "");
            string head = method + " " + path + " HTTP/1.1\r\nHost: 127.0.0.1\r\nConnection: close\r\n" +
                          (body != null ? "Content-Type: text/plain\r\nContent-Length: " + content.Length + "\r\n" : "") + "\r\n";
            byte[] h = System.Text.Encoding.ASCII.GetBytes(head);
            stream.Write(h, 0, h.Length);
            if (body != null) stream.Write(content, 0, content.Length);
            var ms = new System.IO.MemoryStream();
            var buffer = new byte[8192];
            int n;
            while ((n = stream.Read(buffer, 0, buffer.Length)) > 0) ms.Write(buffer, 0, n);
            return System.Text.Encoding.UTF8.GetString(ms.ToArray());
        }
    }

    static void Send(System.Net.Sockets.UdpClient sender, System.Net.IPEndPoint to, string packet)
    {
        byte[] bytes = System.Text.Encoding.ASCII.GetBytes(packet);
        sender.Send(bytes, bytes.Length, to);
    }

    // Manda a ~50 Hz como el firmware.
    static IEnumerator StreamFor(System.Net.Sockets.UdpClient sender, System.Net.IPEndPoint to, Func<string> packet, float seconds)
    {
        float until = Time.unscaledTime + seconds, next = 0f;
        while (Time.unscaledTime < until)
        {
            if (Time.unscaledTime >= next) { next = Time.unscaledTime + 0.02f; Send(sender, to, packet()); }
            yield return null;
        }
    }

    // P1 en modo libre (sin guia forzada, con la ayuda leve): un operario que sigue la U con la orientacion
    // recomendada. Registra por que una muestra queda en rojo y exige un cordon ejecutado aceptable.
    static IEnumerator AuditFreeP1(string id, CourseTrainingManagerV5 course, WeldingTaskManager task,
        WeldingTeleopController teleop, WeldingTorch torch)
    {
        float offsetM = 0f;
        if (id.Contains("~")) { offsetM = float.Parse(id.Substring(id.IndexOf('~') + 1)) * 0.001f; id = id.Substring(0, id.IndexOf('~')); }
        bool assist = teleop.FreeWeldAssist;
        teleop.FreeWeldAssist = offsetM == 0f;
        teleop.GuidedWelding = false;
        int index = System.Array.FindIndex(WorkOrder.Catalog, o => o.Id == id);
        course.BackToMenu(); course.SelectExercise(index); course.StartTraining();
        for (int i = 0; i < 3; i++) yield return null;
        Physics.SyncTransforms();
        WeldPathRecorder recorder = course.Recorder;
        Require(task.WorkOrderId == id && recorder != null && course.Stage == CourseStageV5.Teach, "P1 no arranca en ENSENAR");
        bool relative = teleop.ReferenceRelative;
        teleop.ReferenceRelative = false;
        Vector3 start = task.Seam.PointAt(0), end = task.Seam.PointAt(task.Seam.Count - 1);
        teleop.ResetTo(start + task.Seam.NormalAt(0) * 0.06f);
        var command = TeleopCommand.Neutral;
        float until = Time.unscaledTime + 4f;
        while (Time.unscaledTime < until) { teleop.ApplyMotion(command, true, Time.deltaTime); yield return null; }
        Require(teleop.BeginAssistedApproach(), "P1: no inicia la aproximacion");
        until = Time.unscaledTime + 30f;
        while (teleop.Approaching && Time.unscaledTime < until) { teleop.ApplyMotion(command, true, Time.deltaTime); yield return null; }
        Require(Vector3.Distance(torch.ArcOriginPosition, start) < 0.015f, "P1: la aproximacion no llego al inicio " + teleop.AssistMessage);

        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var diag = new System.Text.StringBuilder("t,indice,lateral_mm,arco_mm,superficie,q_arco,q_angulo,q_lateral,colision,ik_err_mm,detalle\n");
        var guard = UnityEngine.Object.FindAnyObjectByType<RobotCollisionGuard>();
        command.SparkHeld = true; command.MoveClutch = true;
        until = Time.unscaledTime + 150f;
        float logAt = 0f, t0 = Time.unscaledTime;
        int reached = 0;
        while (Time.unscaledTime < until && !(reached >= task.Seam.Count - 2 && Vector3.Distance(torch.ArcOriginPosition, end) < 0.005f))
        {
            Vector3 tip = torch.ArcOriginPosition;
            teleop.NearestSeam(tip, out Vector3 p, out Vector3 n, out Vector3 t);
            int k = 0; float best = float.MaxValue;
            for (int i = 0; i < task.Seam.Count; i++)
            { float d = (task.Seam.PointAt(i) - p).sqrMagnitude; if (d < best) { best = d; k = i; } }
            reached = Mathf.Max(reached, k);
            Vector3 hand = (n + t * Mathf.Tan(task.Seam.IdealTravelAngle * Mathf.Deg2Rad)).normalized;
            command.Orientation = Quaternion.FromToRotation(teleop.BaseApproach.normalized, -hand);
            Vector3 sideAxis = Vector3.Cross(n, t).normalized;
            float lat = Vector3.Dot(tip - p, sideAxis);
            command.TranslationRate = offsetM == 0f ? t : (t + sideAxis * Mathf.Clamp((offsetM - lat) * 300f, -1f, 1f)).normalized;
            // Como una persona: palanca a media velocidad y frenando antes de una curva o punta.
            float bend = Vector3.Angle(t, task.Seam.TangentAt(Mathf.Min(task.Seam.Count - 1, k + 4)));
            command.AnalogMagnitude = bend > 10f ? 0.2f : 0.5f;
            teleop.ApplyMotion(command, true, Time.deltaTime);
            if (Time.unscaledTime >= logAt)
            {
                logAt = Time.unscaledTime + 0.25f;
                diag.AppendFormat(inv, "{0:0.0},{1},{2:0.0},{3:0.0},{4},{5:0.00},{6:0.00},{7:0.00},{8},{9:0.0},{10}\n",
                    Time.unscaledTime - t0, k, Vector3.Dot(tip - p, Vector3.Cross(n, t).normalized) * 1000f, torch.ArcLenMm,
                    recorder.LastSurface, recorder.LastArcQ, recorder.LastAngleQ, recorder.LastLateralQ, recorder.LastCollision,
                    teleop.Ik.ErrorMeters * 1000f, guard != null ? guard.CollisionDetail : "");
            }
            yield return null;
        }
        command.SparkHeld = false; command.TranslationRate = Vector3.zero;
        teleop.ApplyMotion(command, true, Time.deltaTime);
        for (int i = 0; i < 5; i++) yield return null;
        File.WriteAllText("Verificacion/" + id + "_libre_diagnostico.csv", diag.ToString());
        teleop.ReferenceRelative = relative;
        Require(reached >= task.Seam.Count - 2, "P1: el recorrido libre no llego al final (indice " + reached + "/" + task.Seam.Count + ")");
        float taughtQuality = recorder.QualityPercent;
        teleop.FreeWeldAssist = assist;

        teleop.enabled = true;
        Require(course.ExecuteProgram(), "P1: no se pudo ejecutar: " + course.ProgramMessage);
        until = Time.unscaledTime + 120f;
        var execLog = new System.Text.StringBuilder("t,indice,dist_mm,arco_mm,estado,ik_mm,ik_deg,progreso\n");
        int frames = 0, arcing = 0; float execStart = Time.unscaledTime, maxProgress = 0f, minArc = 999f;
        string states = "";
        while (course.Phase == CoursePhaseV5.Running && Time.unscaledTime < until)
        {
            frames++; if (torch.Arcing) arcing++;
            if (frames % 10 == 0)
            {
                Vector3 tipE = torch.ArcOriginPosition;
                teleop.NearestSeam(tipE, out Vector3 pe, out Vector3 ne, out Vector3 te);
                int ke = 0; float be = float.MaxValue;
                for (int i = 0; i < task.Seam.Count; i++) { float d = (task.Seam.PointAt(i) - pe).sqrMagnitude; if (d < be) { be = d; ke = i; } }
                execLog.AppendFormat(inv, "{0:0.00},{1},{2:0.0},{3:0.0},{4},{5:0.0},{6:0.0},{7:0.00}\n", Time.unscaledTime - execStart, ke,
                    Vector3.Distance(tipE, pe) * 1000f, torch.ArcLenMm, torch.State, teleop.Ik.ErrorMeters * 1000f, teleop.Ik.ErrorDegrees, teleop.PlaybackProgress);
            }
            maxProgress = Mathf.Max(maxProgress, teleop.PlaybackProgress);
            if (torch.HasArcSurface) minArc = Mathf.Min(minArc, torch.ArcLenMm);
            if (frames % 60 == 1) states += torch.State + "/arco" + torch.ArcLenMm.ToString("0.0") + "/ik" + (teleop.Ik.ErrorMeters * 1000f).ToString("0") +
                "mm," + teleop.Ik.ErrorDegrees.ToString("0") + "deg/obj" + (Vector3.Distance(torch.ArcOriginPosition, teleop.PhysicalTarget) * 1000f).ToString("0") +
                "/ini" + (Vector3.Distance(torch.ArcOriginPosition, task.Seam.PointAt(0)) * 1000f).ToString("0") + (teleop.MotionBlocked ? "/BLOQ" : "") +
                (guard != null && guard.Colliding ? "/COL:" + guard.CollisionDetail : "") + " ";
            yield return null;
        }
        string execInfo = " ejecucion=" + (Time.unscaledTime - execStart).ToString("0") + "s arco=" + (100f * arcing / Mathf.Max(1, frames)).ToString("0") +
            "% progreso=" + (maxProgress * 100f).ToString("0") + "% arco_min=" + minArc.ToString("0.0") + " estados=" + states + " " + teleop.AssistMessage;
        File.WriteAllText("Verificacion/" + id + "_libre_ejecucion.csv", execLog.ToString());
        teleop.enabled = false;
        Require(course.Phase == CoursePhaseV5.Results, "P1: la ejecucion no termino " + (teleop.PlaybackProgress * 100f).ToString("0") + "%");
        task.Seam.Tally(out int good, out int cold, out int burn, out int undercut, out int porosity, out int untouched);
        float goodPct = 100f * good / Mathf.Max(1, task.Seam.Count);
        File.WriteAllText("Verificacion/" + id + "_libre_resumen.txt", "buenos=" + good + "/" + task.Seam.Count + " frios=" + cold +
            " perforacion=" + burn + " socavado=" + undercut + " porosidad=" + porosity + " sin_soldar=" + untouched +
            " calidad_ensenada=" + taughtQuality.ToString("0") + "% colisiones=" + recorder.CollisionSamples +
            " nota=" + task.FinalScore.ToString("0") + execInfo + "\r\nceldas=" + CellMap(task.Seam));
        Capture("20_" + id + "_ejecutado");
        if (offsetM > 0f)
        {
            Require(task.FinalScore < 75f, id + " desviado " + (offsetM * 1000f).ToString("0") + " mm: la nota no baja (" + task.FinalScore.ToString("0") + ")");
            yield break;
        }
        Require(goodPct >= 80f && taughtQuality >= 80f, id + " libre: cordon " + goodPct.ToString("0") + "% correcto, trayectoria " +
            taughtQuality.ToString("0") + "% verde (ver P1_libre_diagnostico.csv)");
    }

    static IEnumerator SeamSmoke()
    {
        float until = Time.unscaledTime + 5f;
        while (Time.unscaledTime < until) yield return null;
        var course = One<CourseTrainingManagerV5>();
        course.ResultsDirectoryOverride = "Verificacion/Resultados_prueba";
        One<WeldingTeleopController>().enabled = false;
        string freeId = UnityEditor.SessionState.GetString(SeamP1Key, "");
        IEnumerator seam = freeId != ""
            ? AuditFreeP1(freeId, course, One<WeldingTaskManager>(), One<WeldingTeleopController>(), One<WeldingTorch>())
            : AuditFullSeam(course, One<WeldingTaskManager>(), One<WeldingTeleopController>(), One<WeldingTorch>());
        while (seam.MoveNext()) yield return seam.Current;
    }

    static IEnumerator ScenerySmoke()
    {
        float until = Time.unscaledTime + 8f;
        while (Time.unscaledTime < until) yield return null;
        Require(GameObject.Find("IndustrialWorkshopDetails") != null, "No se genera el taller industrial");
        Capture("01_seleccion");
        IEnumerator line = LineCaptures();
        while (line.MoveNext()) yield return line.Current;
    }

    static IEnumerator LineCaptures()
    {
        Require(GameObject.Find("LineAGV") != null, "No aparece la linea de fabrica");
        foreach (Collider collider in GameObject.Find("IndustrialWorkshopDetails").GetComponentsInChildren<Collider>())
            Require(!collider.enabled, "La escenografia de la nave altera la fisica");
        var camera = Camera.main;
        Vector3 cameraPosition = camera.transform.position;
        Quaternion cameraRotation = camera.transform.rotation;
        var views = new[] {
            new[] { new Vector3(1.55f, 1.5f, 0.07f), new Vector3(-8f, 1.0f, -1.5f) },
            new[] { new Vector3(2.5f, 3.2f, -10f), new Vector3(-9f, 1.0f, -2f) },
            new[] { new Vector3(-5.3f, 1.7f, -6.5f), new Vector3(-8.6f, 1.0f, -2f) },
            new[] { new Vector3(-2.5f, 1.85f, -3.1f), new Vector3(0f, 1.35f, 1.3f) } };
        string[] names = { "12_linea_desde_puesto", "13_nave", "14_linea_cerca", "10_taller_industrial" };
        for (int v = 0; v < views.Length; v++)
        {
            camera.transform.position = views[v][0];
            camera.transform.LookAt(views[v][1]);
            for (int i = 0; i < 3; i++) yield return null;
            Capture(names[v]);
        }
        camera.transform.SetPositionAndRotation(cameraPosition, cameraRotation);
    }

    static string CellMap(WeldSeam seam)
    {
        WeldingHeatModel.Thresholds(seam.ThicknessMm, out float coldMax, out float burnMin);
        var b = new System.Text.StringBuilder();
        for (int i = 0; i < seam.Count; i++)
            b.Append(seam.QualityAt(i).ToString()[0]).Append((seam.Get(i).Energy / coldMax).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)).Append(' ');
        return b.ToString();
    }

    // Flujo completo del primer trabajo: ENSENAR la trayectoria con gatillo + la tecla de avance
    // (sin arco) y EJECUTARLA con el robot, que suelda solo a la velocidad programada.
    static IEnumerator AuditFullSeam(CourseTrainingManagerV5 course, WeldingTaskManager task,
        WeldingTeleopController teleop, WeldingTorch torch)
    {
        teleop.GuidedWelding = true; // estas auditorias recorren la costura con la guia opcional
        course.BackToMenu(); course.SelectExercise(0);
        if (UnityEditor.SessionState.GetBool(SeamExamKey, false)) course.StartExam(); else course.StartTraining();
        for (int i = 0; i < 3; i++) yield return null;
        Physics.SyncTransforms();
        WeldPathRecorder recorder = course.Recorder;
        Require(recorder != null && course.Stage == CourseStageV5.Teach && !teleop.ArcEnabled, "El trabajo no arranca en ENSENAR");
        bool relative = teleop.ReferenceRelative;
        teleop.ReferenceRelative = false;
        Vector3 start = task.Seam.PointAt(0), t0 = task.Seam.TangentAt(0);
        Vector3 end = task.Seam.PointAt(task.Seam.Count - 1);
        teleop.ResetTo(start + task.Seam.NormalAt(0) * 0.06f);
        var command = TeleopCommand.Neutral;
        float until = Time.unscaledTime + 4f;
        while (Time.unscaledTime < until) { teleop.ApplyMotion(command, true, Time.deltaTime); yield return null; }
        Require(teleop.BeginAssistedApproach(), "No inicia la aproximacion al comienzo de la costura");
        until = Time.unscaledTime + 30f;
        while (teleop.Approaching && Time.unscaledTime < until) { teleop.ApplyMotion(command, true, Time.deltaTime); yield return null; }
        Require(Vector3.Distance(torch.ArcOriginPosition, start) < 0.015f,
            "La aproximacion no llego al inicio de la costura: " + (Vector3.Distance(torch.ArcOriginPosition, start) * 1000f).ToString("0") + " mm " + teleop.AssistMessage);

        // ENSENAR: gatillo + solo la tecla cuyo eje de vista coincide con la tangente.
        command.Orientation = Quaternion.FromToRotation(Vector3.down, teleop.Ik.approachDirection);
        command.SparkHeld = true;
        command.MoveClutch = true;
        command.TranslationRate = Mathf.Abs(t0.x) >= Mathf.Abs(t0.z) ? new Vector3(Mathf.Sign(t0.x), 0f, 0f) : new Vector3(0f, 0f, Mathf.Sign(t0.z));
        until = Time.unscaledTime + 60f;
        float captureAt = Time.unscaledTime + 8f, logAt = 0f, t0Time = Time.unscaledTime;
        var diag = new System.Text.StringBuilder("t,along_mm,lateral_mm,height_mm,arc_mm,estado,costura,grabando,colision,ik_err_mm,ik_err_deg,j1,j2,j3,j4,j5,j6,j7,detalle\n");
        var arm = teleop.Ik.GetComponent<PandaArm>();
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var guard = UnityEngine.Object.FindAnyObjectByType<RobotCollisionGuard>();
        bool arcDuringTeach = false;
        while (Time.unscaledTime < until && Vector3.Distance(torch.ArcOriginPosition, end) > 0.0042f)
        {
            teleop.ApplyMotion(command, true, Time.deltaTime);
            arcDuringTeach |= torch.Arcing;
            if (Time.unscaledTime >= logAt)
            {
                logAt = Time.unscaledTime + 0.5f;
                Vector3 tip = torch.ArcOriginPosition, rel = tip - start;
                Vector3 nrm = task.Seam.NormalAt(0), side = Vector3.Cross(nrm, t0).normalized;
                diag.AppendFormat(inv, "{0:0.0},{1:0.0},{2:0.0},{3:0.0},{4:0.0},{5},{6},{7},{8},{9:0.0},{10:0.0}",
                    Time.unscaledTime - t0Time, Vector3.Dot(rel, t0) * 1000f, Vector3.Dot(rel, side) * 1000f, Vector3.Dot(rel, nrm) * 1000f,
                    torch.ArcLenMm, torch.State, teleop.SeamLocked, recorder.RecordingNow, guard != null && guard.Colliding,
                    teleop.Ik.ErrorMeters * 1000f, teleop.Ik.ErrorDegrees);
                for (int j = 0; j < PandaArm.N; j++) diag.Append(',').Append(arm.CurrentDeg(j).ToString("0", inv));
                diag.Append(',').Append(guard != null ? guard.CollisionDetail : "").Append('\n');
            }
            if (Time.unscaledTime > captureAt) { Capture("15_ensenando"); captureAt = float.PositiveInfinity; }
            yield return null;
        }
        command.SparkHeld = false; command.TranslationRate = Vector3.zero;
        teleop.ApplyMotion(command, true, Time.deltaTime);
        for (int i = 0; i < 5; i++) yield return null;
        File.WriteAllText("Verificacion/Cordon_diagnostico.csv", diag.ToString());
        float energy = 0f;
        for (int i = 0; i < task.Seam.Count; i++) energy += task.Seam.Get(i).Energy;
        Require(!arcDuringTeach && energy == 0f, "Hubo arco mientras se ensenaba");
        Require(recorder.Count > 30 && recorder.CoveragePercent > 80f,
            "Trayectoria ensenada incompleta: " + recorder.Count + " puntos, cobertura " + recorder.CoveragePercent.ToString("0") + "%");
        teleop.ReferenceRelative = relative;

        // EJECUTAR: el Update real del controlador, sin teclas: el arco lo maneja el programa.
        teleop.enabled = true;
        Require(course.ExecuteProgram(), "No se pudo ejecutar el programa: " + course.ProgramMessage);
        until = Time.unscaledTime + 90f;
        captureAt = Time.unscaledTime + 12f;
        int frames = 0, arcing = 0;
        var exec = new System.Text.StringBuilder("t,along_mm,lateral_mm,arc_mm,estado,progreso,ik_err_mm\r\n");
        t0Time = Time.unscaledTime; logAt = 0f;
        while (course.Phase == CoursePhaseV5.Running && Time.unscaledTime < until)
        {
            frames++;
            if (torch.Arcing) arcing++;
            if (Time.unscaledTime >= logAt)
            {
                logAt = Time.unscaledTime + 0.1f;
                Vector3 rel = torch.ArcOriginPosition - start, nrm = task.Seam.NormalAt(0);
                exec.AppendFormat(inv, "{0:0.00},{1:0.0},{2:0.0},{3:0.0},{4},{5:0.000},{6:0.0}\r\n", Time.unscaledTime - t0Time,
                    Vector3.Dot(rel, t0) * 1000f, Vector3.Dot(rel, Vector3.Cross(nrm, t0).normalized) * 1000f, torch.ArcLenMm, torch.State,
                    teleop.PlaybackProgress, teleop.Ik.ErrorMeters * 1000f);
            }
            if (Time.unscaledTime > captureAt) { Capture("16_ejecutando"); captureAt = float.PositiveInfinity; }
            yield return null;
        }
        teleop.enabled = false;
        File.WriteAllText("Verificacion/Ejecucion_diagnostico.csv", exec.ToString());
        Require(course.Phase == CoursePhaseV5.Results, "La ejecucion no termino: progreso " + (teleop.PlaybackProgress * 100f).ToString("0") + "% " + teleop.AssistMessage);
        task.Seam.Tally(out int good, out int cold, out int burn, out int undercut, out int porosity, out int untouched);
        float goodPct = 100f * good / Mathf.Max(1, task.Seam.Count);
        File.WriteAllText("Verificacion/Cordon_resumen.txt", task.WorkOrderId + " buenos=" + good + "/" + task.Seam.Count + " frios=" + cold +
            " perforacion=" + burn + " socavado=" + undercut + " porosidad=" + porosity + " sin_soldar=" + untouched +
            " arco_ejecucion=" + (100f * arcing / Mathf.Max(1, frames)).ToString("0") + "% puntos_ensenados=" + recorder.Count +
            " cobertura=" + recorder.CoveragePercent.ToString("0") + "% calidad_ensenada=" + recorder.QualityPercent.ToString("0") +
            "% colisiones=" + recorder.CollisionSamples + " nota=" + task.FinalScore.ToString("0") + "\r\nceldas=" + CellMap(task.Seam));
        Capture("17_cordon_ejecutado");
        Require(File.Exists(course.LastDatasetPath) && File.Exists(Path.ChangeExtension(course.LastDatasetPath, ".csv")), "No se exporto la trayectoria");
        Require(goodPct >= 80f, "Cordon ejecutado: solo " + goodPct.ToString("0") + "% correcto");
        teleop.SetPrecisionSolver(false);
    }

    static IEnumerator AuditTipControl(CourseTrainingManagerV5 course, WeldingTaskManager task,
        WeldingTeleopController teleop, WeldingTorch torch)
    {
        // Soldadura libre sobre la puerta inclinada 24 grados: desplazarse no cambia la altura y Q/E va por la normal.
        Vector3 tilt = Quaternion.AngleAxis(-24f, Vector3.forward) * Vector3.up;
        Vector3 ahead = WeldingTeleopController.PlaneRate(Vector3.forward, tilt, Vector3.forward, Vector3.right);
        Vector3 aside = WeldingTeleopController.PlaneRate(Vector3.right, tilt, Vector3.forward, Vector3.right);
        Vector3 lift = WeldingTeleopController.PlaneRate(Vector3.up, tilt, Vector3.forward, Vector3.right);
        Require(Mathf.Abs(Vector3.Dot(ahead, tilt)) < 1e-4f && Mathf.Abs(Vector3.Dot(aside, tilt)) < 1e-4f &&
            Vector3.Dot(ahead, Vector3.forward) > 0.99f && Vector3.Dot(aside, Vector3.right) > 0.85f &&
            Vector3.Dot(lift, tilt) > 0.999f, "Soldadura libre: los ejes no siguen el plano de la pieza");
        Vector3 wall = WeldingTeleopController.PlaneRate(Vector3.forward, Vector3.back, Vector3.forward, Vector3.right);
        Require(Vector3.Dot(wall, Vector3.up) > 0.99f, "Soldadura libre: chapa vertical de frente sin eje adelante");
        teleop.GuidedWelding = true; // estas auditorias recorren la costura con la guia opcional
        teleop.enabled = false;
        course.BackToMenu(); course.SelectExercise(0); course.StartTraining();
        for (int i = 0; i < 3; i++) yield return null;
        Physics.SyncTransforms();
        int mid = task.Seam.Count / 2;
        Vector3 point = task.Seam.PointAt(mid);
        Vector3 normal = task.Seam.NormalAt(mid);
        Vector3 guarded = teleop.GuardSurface(point + normal * 0.02f, point - normal * 0.02f);
        Require(Vector3.Dot(guarded - point, normal) > 0f, "Proteccion deja atravesar la chapa");
        Require(teleop.NearestSeam(point + task.Seam.TangentAt(mid) * 0.001f,
            out Vector3 projected, out _, out _) && Vector3.Distance(projected, point) < 0.002f,
            "Guia salta entre muestras en vez de interpolar");
        teleop.ResetTo(torch.ArcOriginPosition);
        Require(teleop.BeginAssistedApproach(), "No inicia aproximacion asistida de practica");
        var command = TeleopCommand.Neutral;
        float until = Time.unscaledTime + 36f;
        while (teleop.Approaching && Time.unscaledTime < until)
        {
            teleop.ApplyMotion(command, true, Time.deltaTime);
            yield return null;
        }
        command.Orientation = Quaternion.FromToRotation(Vector3.down, teleop.Ik.approachDirection);
        float settle = Time.unscaledTime + 4f;
        while (Time.unscaledTime < settle)
        { teleop.ApplyMotion(command, true, Time.deltaTime); yield return null; }
        float arc = torch.MeasureArcLenMm();
        Debug.Log("[ControlPunta] Aproximacion arco=" + arc + " error=" + Vector3.Distance(torch.ArcOriginPosition, teleop.PhysicalTarget));
        Require(arc > 0.4f && arc < 15f, "Aproximacion no deja la punta en rango util: " + arc);
        Vector3 start = torch.ArcOriginPosition;
        command.SparkHeld = true;
        command.MoveClutch = true;
        command.TranslationRate = task.Seam.TangentAt(mid) * (0.006f / teleop.MoveSpeed);
        // Marco mundo para una trayectoria conocida, sin inyectar teclas al usuario.
        bool relative = teleop.ReferenceRelative;
        teleop.ReferenceRelative = false;
        until = Time.unscaledTime + 3f;
        int stableFrames = 0;
        while (Time.unscaledTime < until)
        {
            teleop.ApplyMotion(command, true, Time.deltaTime);
            torch.SetSparkRequested(true);
            if (torch.Arcing) stableFrames++;
            yield return null;
        }
        torch.SetSparkRequested(false);
        teleop.ReferenceRelative = relative;
        Debug.Log("[ControlPunta] Avance=" + Vector3.Distance(start, torch.ArcOriginPosition) * 1000f + "mm arco=" + torch.ArcLenMm);
        Require(torch.ArcLenMm > 0.4f && torch.ArcLenMm < 20f, "Control de avance pierde la superficie");
        Require(stableFrames > 10, "Avance guiado no mantiene arco estable");
        Capture("08_control_punta");
        Require(teleop.UsedTrainingAssistance && WeldingSessionReport.Snapshot(task, "Training", false).assistedControl,
            "El resultado no identifica el uso de asistencia");
        Vector3 held = teleop.PhysicalTarget;
        command.SparkHeld = false; command.TranslationRate = Vector3.zero;
        command.Orientation = Quaternion.AngleAxis(10f, Vector3.up) * command.Orientation;
        until = Time.unscaledTime + 4f;
        while (Time.unscaledTime < until)
        { teleop.ApplyMotion(command, true, Time.deltaTime); yield return null; }
        float rotationError = Vector3.Distance(held, torch.ArcOriginPosition);
        Debug.Log("[ControlPunta] Error al orientar=" + rotationError * 1000f + "mm ik=" + teleop.Ik.ErrorMeters * 1000f + "mm/" + teleop.Ik.ErrorDegrees + "deg objetivo-punta=" + Vector3.Distance(held, teleop.PhysicalTarget) * 1000f + "mm bloqueado=" + teleop.MotionBlocked + " " + teleop.AssistMessage);
        Require(rotationError < 0.006f, "La orientacion desplaza la punta sostenida");
        // Regresion: retirada con Espacio mantenido, antes bloqueada por la ayuda.
        start = torch.ArcOriginPosition;
        command.SparkHeld = true; command.TranslationRate = Vector3.up * (0.006f / teleop.MoveSpeed);
        teleop.ReferenceRelative = false;
        until = Time.unscaledTime + 3f;
        while (Time.unscaledTime < until)
        { teleop.ApplyMotion(command, true, Time.deltaTime); yield return null; }
        float retreat = torch.ArcOriginPosition.y - start.y;
        Debug.Log("[ControlPunta] Retirada con arco pedido=" + retreat * 1000f + "mm");
        Require(teleop.AssistanceSuspended && retreat > 0.012f, "La asistencia impide retirar con Espacio");
        command.SparkHeld = false; command.TranslationRate = Vector3.up * (0.03f / teleop.MoveSpeed);
        start = torch.ArcOriginPosition;
        until = Time.unscaledTime + 2f;
        while (Time.unscaledTime < until)
        { teleop.ApplyMotion(command, true, Time.deltaTime); yield return null; }
        Require(torch.ArcOriginPosition.y - start.y > 0.035f, "No permite retirada libre sin arco");
        teleop.ReferenceRelative = relative;
        Vector3 free = point + normal * 0.05f;
        Require(Vector3.Distance(teleop.GuardSurface(point + normal * 0.002f, free), free) < 0.0001f,
            "El freno de superficies bloquea salir de la chapa");
        Vector3 sliding = teleop.GuardSurface(point + normal*0.002f,
            point + task.Seam.TangentAt(mid)*0.02f - normal*0.02f);
        Require(Vector3.Dot(sliding-point,normal) >= -0.0003f &&
            Vector3.Dot(sliding-point,task.Seam.TangentAt(mid)) > 0.018f,
            "La proteccion cancela el avance tangencial al rozar la chapa");
        command.SparkHeld = false; command.TranslationRate = Vector3.zero;
        // C se usa cerca de la pieza: volver a 20 mm sobre la costura antes de probarla.
        teleop.ResetTo(point + normal * 0.02f);
        until = Time.unscaledTime + 4f;
        while (Time.unscaledTime < until) { teleop.ApplyMotion(command, true, Time.deltaTime); yield return null; }
        start = torch.ArcOriginPosition;
        Require(teleop.BeginSafeRetreat(), "C no inicia retirada");
        until = Time.unscaledTime+5f;
        while (teleop.Retracting && Time.unscaledTime < until)
        { teleop.ApplyMotion(command,true,Time.deltaTime); yield return null; }
        Require(!teleop.Retracting && torch.ArcOriginPosition.y-start.y > 0.06f,
            "C no retira el robot real mas de 60 mm: subida=" + ((torch.ArcOriginPosition.y - start.y) * 1000f).ToString("0") +
            "mm retirando=" + teleop.Retracting + " aviso=" + teleop.AssistMessage);
        Debug.Log("[ControlPunta] Recuperacion C="+(torch.ArcOriginPosition.y-start.y)*1000f+"mm");
        // Bloqueo controlado del servo para verificar que no acumula ordenes.
        teleop.Ik.enabled = false;
        command.TranslationRate = Vector3.right*(0.1f/teleop.MoveSpeed);
        until = Time.unscaledTime+2f;
        while (!teleop.MotionBlocked && Time.unscaledTime < until)
        { teleop.ApplyMotion(command,true,Time.deltaTime); yield return null; }
        Require(teleop.MotionBlocked && !teleop.Ik.solving, "No pausa una orden cuyo brazo no avanza");
        Require(Vector3.Distance(teleop.PhysicalTarget,torch.ArcOriginPosition)<0.002f,
            "La orden bloqueada queda acumulada");
        teleop.Ik.enabled = true;
        command.TranslationRate = Vector3.zero;
        Require(teleop.BeginSafeRetreat(), "No permite recuperar despues de bloqueo");
        until=Time.unscaledTime+5f;
        while (teleop.Retracting && Time.unscaledTime<until)
        { teleop.ApplyMotion(command,true,Time.deltaTime); yield return null; }
        Require(!teleop.MotionBlocked && !teleop.Retracting, "La recuperacion queda bloqueada");
        Capture("09_retirada_taller");
        course.FinishExercise(); course.StartExam();
        // En examen ACERCAR funciona, pero no cuenta como ayuda ni activa el centrado de practica.
        Require(!teleop.AssistanceAvailable && teleop.BeginAssistedApproach() && !teleop.UsedTrainingAssistance,
            "ACERCAR en examen no arranca o activa la asistencia");
        teleop.StopPlayback(); course.FinishExercise();
        teleop.SetPrecisionSolver(false);
    }

    static IEnumerator AuditReach(CourseTrainingManagerV5 course, WeldingTaskManager task,
        WeldingTeleopController teleop, WeldingTorch torch)
    {
        // Robot real y solver existente. No se desconecta ni reposiciona la herramienta.
        bool enabled = teleop.enabled;
        teleop.enabled = false;
        teleop.Ik.solving = true;
        var clamp = typeof(WeldingTeleopController).GetMethod("ClampWorkspace",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        var csv = new System.Text.StringBuilder("ejercicio,precision,punto,error_punta_mm,error_direccion_grados,arco_mm,objetivo_limitado\n");
        var weldCsv = new System.Text.StringBuilder("ejercicio,energia_j,arco_estable,arco_mm\n");
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        for (int exercise = 0; exercise < WorkOrder.Catalog.Length; exercise++)
        {
            course.BackToMenu();
            // Retirar antes de cambiar geometria, como hace el operador al volver
            // al menu. Evita arrancar la aproximacion desde dentro de la nueva junta.
            Vector3 clearance = torch.ArcOriginPosition + Vector3.up * 0.12f;
            float retractUntil = Time.unscaledTime + 3f;
            while (Time.unscaledTime < retractUntil)
            {
                Vector3 desired = teleop.Ik.endEffector.position + clearance - torch.ArcOriginPosition;
                teleop.Ik.target.position = (Vector3)clamp.Invoke(teleop, new object[] { desired });
                yield return null;
            }
            course.SelectExercise(exercise);
            for (int i = 0; i < 3; i++) yield return null;
            Physics.SyncTransforms();
            int sample = task.Seam.Count / 2;
            if (exercise == 4)
                for (int i = 0; i < task.Seam.Count; i++)
                    if (task.Seam.PointAt(i).y > task.Seam.PointAt(sample).y) sample = i;
            Vector3 normal = task.Seam.NormalAt(sample);
            Vector3 tangent = task.Seam.TangentAt(sample);
            Vector3 side = Vector3.Cross(normal, tangent).normalized;
            Vector3 hand = (normal + tangent * Mathf.Tan(task.Order.IdealTravelAngle * Mathf.Deg2Rad) +
                side * Mathf.Tan(task.Seam.IdealWorkAngle * Mathf.Deg2Rad)).normalized;
            Vector3 point = task.Seam.PointAt(sample) + hand * 0.00325f;
            teleop.Ik.approachDirection = -hand;
            for (int precision = 0; precision < 2; precision++)
            {
                teleop.SetPrecisionSolver(precision == 1);
                float until = Time.unscaledTime + (exercise == 0 && precision == 0 ? 12f : 8f);
                bool limited = false;
                while (Time.unscaledTime < until)
                {
                    Vector3 desired = teleop.Ik.endEffector.position + point - torch.ArcOriginPosition;
                    Vector3 bounded = (Vector3)clamp.Invoke(teleop, new object[] { desired });
                    limited |= Vector3.Distance(desired, bounded) > 0.001f;
                    teleop.Ik.target.position = bounded;
                    if (Vector3.Distance(point, torch.ArcOriginPosition) < (precision == 1 ? 0.003f : 0.008f) &&
                        Vector3.Angle(torch.PointingDir, -hand) < (precision == 1 ? 1f : 8f)) break;
                    yield return null;
                }
                float error = Vector3.Distance(point, torch.ArcOriginPosition) * 1000f;
                float direction = Vector3.Angle(torch.PointingDir, -hand);
                csv.Append(task.WorkOrderId).Append(',').Append(precision).Append(',').Append(sample).Append(',')
                    .Append(error.ToString("0.00", culture)).Append(',').Append(direction.ToString("0.00", culture)).Append(',')
                    .Append(torch.MeasureArcLenMm().ToString("0.00", culture)).Append(',').Append(limited).Append('\n');
                Debug.Log("[FrankaVR Reach] " + task.WorkOrderId + " precision=" + precision + " punta=" + error + " mm; direccion=" + direction + "; limite=" + limited);
                if (precision == 1)
                {
                    task.StartTask();
                    course.Phase = CoursePhaseV5.Running;
                    torch.SetSparkRequested(true);
                    float weldUntil = Time.unscaledTime + 1.2f;
                    while (Time.unscaledTime < weldUntil)
                    {
                        Vector3 desired = teleop.Ik.endEffector.position + point - torch.ArcOriginPosition;
                        teleop.Ik.target.position = (Vector3)clamp.Invoke(teleop, new object[] { desired });
                        yield return null;
                    }
                    float energy = task.Seam.Get(sample).Energy;
                    Debug.Log("[FrankaVR RobotWeld] " + task.WorkOrderId + " arco=" + torch.ArcLenMm +
                        "; estado=" + torch.State + "; energia=" + energy);
                    weldCsv.Append(task.WorkOrderId).Append(',').Append(energy.ToString("0.00", culture)).Append(',')
                        .Append(torch.Arcing).Append(',').Append(torch.ArcLenMm.ToString("0.00", culture)).Append('\n');
                    Capture("07_robot_" + task.WorkOrderId);
                    torch.SetSparkRequested(false);
                    task.FinishTask();
                    course.Phase = CoursePhaseV5.Results;
                }
            }
        }
        Directory.CreateDirectory("Verificacion");
        File.WriteAllText("Verificacion/Alcance_IK.csv", csv.ToString());
        File.WriteAllText("Verificacion/Soldadura_IK.csv", weldCsv.ToString());
        teleop.SetPrecisionSolver(false);
        teleop.enabled = enabled;
    }

    public static void BuildAndroid()
    {
        FrankaVRSetupWizard.ConfigureCardboardAndroid();
        EditorSceneManager.OpenScene("Assets/Main.unity", OpenSceneMode.Single);
        ValidateScene();
        var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions {
            scenes = new[] { "Assets/Main.unity" }, locationPathName = "Builds/FrankaVR_Android/FrankaVR.apk",
            target = BuildTarget.Android, options = BuildOptions.Development });
        Directory.CreateDirectory("Verificacion");
        File.WriteAllText("Verificacion/Resultado_Build_Android.txt", report.summary.result + "\nErrores: " + report.summary.totalErrors);
        EditorApplication.Exit(report.summary.result == UnityEditor.Build.Reporting.BuildResult.Succeeded ? 0 : 1);
    }

    static void CheckPanels()
    {
        foreach (TextMesh text in UnityEngine.Object.FindObjectsByType<TextMesh>())
        {
            string root = text.transform.root.name;
            if (root != "VRTrainingHUDV6_Runtime" && root != "CourseWorldMenuV6_Runtime" && root != "ControlesV6_Runtime") continue;
            Vector3 size = text.GetComponent<Renderer>().localBounds.size * text.transform.localScale.x;
            float limit = root.StartsWith("VRTraining") ? 1.18f : root.StartsWith("Controles") ? 1.62f : 0.90f;
            Require(size.x <= limit + 0.01f, "Texto fuera del panel: " + root + "/" + text.name);
        }
    }

    // Primer plano de la torcha en modo edicion: lateral y tres cuartos, sin entrar en Play.
    [MenuItem("FrankaVR/Verificacion/Captura de la torcha")]
    public static void CaptureTorch()
    {
        WeldingTorch torch = UnityEngine.Object.FindAnyObjectByType<WeldingTorch>();
        Require(torch != null, "No hay WeldingTorch en la escena");
        Transform tool = torch.transform;
        Vector3 flange = tool.TransformPoint(0f, -0.154f, 0f), tip = torch.Tip.position;
        Vector3 center = (flange + tip) * 0.5f, axis = (tip - flange).normalized;
        Vector3 side = Vector3.Cross(axis, Vector3.up);
        if (side.sqrMagnitude < 1e-4f) side = Vector3.right;
        side.Normalize();
        var go = new GameObject("CamaraTorcha");
        try
        {
            Camera cam = go.AddComponent<Camera>();
            cam.fieldOfView = 35f; cam.nearClipPlane = 0.02f;
            Vector3[] views = { side * 0.62f + Vector3.up * 0.10f, (side + Vector3.Cross(side, Vector3.up)).normalized * 0.75f + Vector3.up * 0.30f };
            for (int i = 0; i < views.Length; i++)
            {
                go.transform.position = center + views[i];
                go.transform.rotation = Quaternion.LookRotation(center - go.transform.position, Vector3.up);
                CaptureFrom(cam, "20_torcha_" + i);
            }
        }
        finally { UnityEngine.Object.DestroyImmediate(go); }
        Debug.Log("[FrankaVR Checks] Capturas de la torcha en Verificacion/Capturas/20_torcha_*.png");
    }

    static void Capture(string name) => CaptureFrom(Camera.main, name);

    static void CaptureFrom(Camera camera, string name)
    {
        if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null) return;
        var target = new RenderTexture(1600, 900, 24);
        var texture = new Texture2D(1600, 900, TextureFormat.RGB24, false);
        RenderTexture previous = RenderTexture.active;
        RenderTexture oldTarget = camera.targetTexture;
        try
        {
            camera.targetTexture = target;
            camera.Render();
            RenderTexture.active = target;
            texture.ReadPixels(new Rect(0, 0, 1600, 900), 0, 0);
            texture.Apply();
            Directory.CreateDirectory("Verificacion/Capturas");
            File.WriteAllBytes("Verificacion/Capturas/" + name + ".png", texture.EncodeToPNG());
        }
        finally
        {
            camera.targetTexture = oldTarget;
            RenderTexture.active = previous;
            UnityEngine.Object.DestroyImmediate(texture);
            UnityEngine.Object.DestroyImmediate(target);
        }
    }

    static void Complete(bool success, string message)
    {
        UnityEditor.SessionState.SetBool(RunningKey, false);
        EditorApplication.update -= Tick;
        Application.logMessageReceived -= OnLog;
        Directory.CreateDirectory("Verificacion");
        File.WriteAllText("Verificacion/Resultado_Unity.txt", (success ? "PASS\n" : "FAIL\n") + message);
        Debug.Log("[FrankaVR Checks] " + (success ? "PASS " : "FAIL ") + message);
        // Desde el menu del Editor no se cierra Unity: solo se sale de Play.
        if (Application.isBatchMode) EditorApplication.Exit(success ? 0 : 1);
        else { _steps = null; EditorApplication.ExitPlaymode(); }
    }
}
