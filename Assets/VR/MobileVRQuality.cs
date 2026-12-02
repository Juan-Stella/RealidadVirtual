using UnityEngine;

/// <summary>
/// Perfil conservador para Cardboard/mobile: prioriza frame-rate y estabilidad visual.
/// </summary>
public class MobileVRQuality : MonoBehaviour
{
    public int TargetFps = 60;
    public int PixelLights = 2;
    public float ShadowDistance = 7f;
    public float LodBias = 0.85f;
    public bool DisableSoftParticles = true;
    [Tooltip("Escala de la textura de cada ojo en Cardboard. >1 da texto y bordes mas nitidos a costa de GPU.")]
    public float EyeRenderScale = 1.25f;
    [Tooltip("Antialias (MSAA) en el celular: bordes del robot y de los paneles mas limpios.")]
    public int AntiAliasing = 4;
    [Tooltip("NITIDEZ ADAPTATIVA. Mantener los FPS es lo que evita el mareo, mas que la resolucion. " +
             "Si el celular no llega a TargetFps, se baja la escala de ojo de a poco (sin tocar el " +
             "entorno ni las luces) y se vuelve a subir cuando sobra GPU.")]
    public bool AdaptiveEyeScale = true;
    [Tooltip("Piso de la escala de ojo cuando falta GPU.")]
    public float MinEyeRenderScale = 0.9f;
    [Header("Estado (solo lectura)")]
    public float CurrentEyeScale;
    public float SmoothedFps;
    float _eyeScale;
    float _checkTime;

    void Awake()
    {
        Application.targetFrameRate = TargetFps;
        QualitySettings.vSyncCount = 0;
        QualitySettings.pixelLightCount = PixelLights;
        QualitySettings.shadowDistance = ShadowDistance;
        QualitySettings.lodBias = LodBias;
        if (DisableSoftParticles) QualitySettings.softParticles = false;
#if UNITY_ANDROID && !UNITY_EDITOR
        QualitySettings.antiAliasing = AntiAliasing;
        Screen.sleepTimeout = SleepTimeout.NeverSleep;
        Camera camera = Camera.main;
        if (camera != null)
        {
            var pose = camera.GetComponent<UnityEngine.SpatialTracking.TrackedPoseDriver>();
            if (pose == null) pose = camera.gameObject.AddComponent<UnityEngine.SpatialTracking.TrackedPoseDriver>();
            pose.SetPoseSource(UnityEngine.SpatialTracking.TrackedPoseDriver.DeviceType.GenericXRDevice,
                UnityEngine.SpatialTracking.TrackedPoseDriver.TrackedPose.Center);
            pose.trackingType = UnityEngine.SpatialTracking.TrackedPoseDriver.TrackingType.RotationOnly;
            pose.updateType = UnityEngine.SpatialTracking.TrackedPoseDriver.UpdateType.UpdateAndBeforeRender;
        }
#endif
    }

    void Start()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        if (!Google.XR.Cardboard.Api.HasDeviceParams()) Google.XR.Cardboard.Api.ScanDeviceParams();
#endif
    }

    void Update()
    {
        UpdateEyeRenderScale();
#if UNITY_ANDROID && !UNITY_EDITOR
        if (Google.XR.Cardboard.Api.IsGearButtonPressed) Google.XR.Cardboard.Api.ScanDeviceParams();
        if (Google.XR.Cardboard.Api.IsCloseButtonPressed) Application.Quit();
        if (Google.XR.Cardboard.Api.IsTriggerHeldPressed) Google.XR.Cardboard.Api.Recenter();
        if (Google.XR.Cardboard.Api.HasNewDeviceParams()) Google.XR.Cardboard.Api.ReloadDeviceParams();
        Google.XR.Cardboard.Api.UpdateScreenParams();
#endif
    }

    // La pantalla XR aparece cuando el loader de Cardboard termina: se reintenta hasta encontrarla.
    // Fuera de XR (Editor en PC) no hay pantallas y esto no hace nada.
    static readonly System.Collections.Generic.List<UnityEngine.XR.XRDisplaySubsystem> _displays =
        new System.Collections.Generic.List<UnityEngine.XR.XRDisplaySubsystem>();

    void UpdateEyeRenderScale()
    {
        float dt = Time.unscaledDeltaTime;
        if (dt > 1e-5f)
            SmoothedFps = SmoothedFps <= 0f ? 1f / dt : Mathf.Lerp(SmoothedFps, 1f / dt, 1f - Mathf.Exp(-dt / 0.5f));

        _displays.Clear();
        SubsystemManager.GetSubsystems(_displays);
        bool running = false;
        for (int i = 0; i < _displays.Count; i++) if (_displays[i].running) { running = true; break; }
        if (!running) { _checkTime = 0f; return; }

        float top = Mathf.Max(0.5f, EyeRenderScale);
        float floor = Mathf.Clamp(MinEyeRenderScale, 0.5f, top);
        if (_eyeScale <= 0f) _eyeScale = top;

        // Se revisa cada 2 s: no hay que reaccionar a un cuadro lento aislado (una carga, el GC).
        _checkTime += dt;
        if (AdaptiveEyeScale && _checkTime > 2f)
        {
            _checkTime = 0f;
            float goal = Mathf.Max(30, TargetFps);
            if (SmoothedFps < goal * 0.85f) _eyeScale = Mathf.Max(floor, _eyeScale - 0.1f);
            else if (SmoothedFps > goal * 0.97f) _eyeScale = Mathf.Min(top, _eyeScale + 0.05f);
        }
        if (!AdaptiveEyeScale) _eyeScale = top;

        if (!Mathf.Approximately(CurrentEyeScale, _eyeScale))
        {
            CurrentEyeScale = _eyeScale;
            for (int i = 0; i < _displays.Count; i++)
                if (_displays[i].running) _displays[i].scaleOfAllRenderTargets = _eyeScale;
        }
    }
}
