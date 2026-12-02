using System;
using System.Reflection;
using UnityEngine;

/// <summary>
/// Llama a Google.XR.Cardboard.Api.Recenter() sin dependencia de compilacion.
/// Si el paquete Cardboard no esta instalado, simplemente no hace nada.
/// </summary>
public static class CardboardRecenterProxy
{
    static readonly System.Collections.Generic.List<UnityEngine.XR.XRDisplaySubsystem> Displays =
        new System.Collections.Generic.List<UnityEngine.XR.XRDisplaySubsystem>();

    /// <summary>Hay visor XR andando. Sin esto, Api.Recenter() registra el error
    /// "Please initialize Cardboard XR loader before calling this function", que en el Editor
    /// ensucia la consola y hace fallar las verificaciones.</summary>
    public static bool XRRunning()
    {
        Displays.Clear();
        SubsystemManager.GetSubsystems(Displays);
        for (int i = 0; i < Displays.Count; i++) if (Displays[i].running) return true;
        return false;
    }

    public static bool TryRecenter()
    {
        if (!XRRunning()) return false;
        try
        {
            Type apiType = null;
            foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                apiType = asm.GetType("Google.XR.Cardboard.Api");
                if (apiType != null) break;
            }

            if (apiType == null) return false;
            MethodInfo m = apiType.GetMethod("Recenter", BindingFlags.Public | BindingFlags.Static);
            if (m == null) return false;
            m.Invoke(null, null);
            return true;
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[Cardboard] No se pudo recentrar: " + ex.Message);
            return false;
        }
    }
}
