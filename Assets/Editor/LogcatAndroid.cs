#if UNITY_ANDROID
using System.Diagnostics;
using System.IO;
using UnityEditor;
using UnityEditor.Android;

public static class LogcatAndroid
{
    [MenuItem("FrankaVR/Guardar log del celular")]
    static void Guardar()
    {
        string adb = Path.Combine(AndroidExternalToolsSettings.sdkRootPath, "platform-tools", "adb.exe");
        string salida = Path.GetFullPath("Verificacion/logcat_android.txt");
        string pkg = PlayerSettings.GetApplicationIdentifier(UnityEditor.Build.NamedBuildTarget.Android);
        // Sin celular, adb logcat espera un dispositivo para siempre y colgaba el Editor.
        string devices = Correr(adb, "devices");
        if (!devices.Contains("\tdevice"))
        {
            EditorUtility.DisplayDialog("Log del celular", "No hay ningun celular conectado y autorizado por USB.\n\n" + devices.Trim(), "OK");
            return;
        }
        Correr(adb, "logcat -c");
        Correr(adb, "shell am force-stop " + pkg);
        Correr(adb, "shell monkey -p " + pkg + " -c android.intent.category.LAUNCHER 1");
        System.Threading.Thread.Sleep(25000);
        string texto = devices + "\n" + Correr(adb, "logcat -d -v time");
        File.WriteAllText(salida, texto);
        UnityEngine.Debug.Log("Log del celular guardado en " + salida);
    }

    static string Correr(string exe, string args)
    {
        var p = Process.Start(new ProcessStartInfo(exe, args)
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true
        });
        // Nunca esperar mas de 20 s a adb (por ejemplo, si el celular se desconecta a mitad).
        var output = p.StandardOutput.ReadToEndAsync();
        var error = p.StandardError.ReadToEndAsync();
        if (!p.WaitForExit(20000)) { try { p.Kill(); } catch (System.Exception) { } return "adb no respondio: " + args; }
        return output.Result + error.Result;
    }
}
#endif
