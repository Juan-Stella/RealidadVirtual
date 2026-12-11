using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Collections.Generic;
using UnityEngine;

namespace FrankaVR.Teleop
{
    /// <summary>
    /// Mando en un segundo celular, sin hardware ni PC intermedia (adaptado del modo
    /// "Actuador" del HMI de la CAVE). La app (el celular del Cardboard, o el Editor en la PC)
    /// abre un servidor HTTP minimo en el puerto 8080:
    ///   GET  /       pagina del mando (Resources/MandoCelular.html)
    ///   POST /mando  cuerpo = una linea CTL igual a la del ESP32
    ///                (CTL,jx,jy,gatillo,acercar,retirar,ok,deshacer,borrar,altura,calibrar,vista,imu,qw,qx,qy,qz)
    /// Cada linea pasa por GlovePacketBridge.OnBleMessage, igual que los paquetes UDP del mando
    /// ESP32: HandControllerInput y HybridTeleopInput no distinguen de donde vienen.
    /// Un solo celular manda a la vez; otro queda rechazado mientras el primero siga enviando.
    /// La misma pagina tambien se sirve por HTTPS en el puerto 8443 con un certificado autofirmado
    /// (Resources/MandoCelularCert.bytes): los navegadores solo dan el giroscopio (boton GIRO) en
    /// paginas seguras, y en iPhone no hay otra forma. Si el HTTPS falla, el HTTP sigue igual.
    /// </summary>
    public class PhoneControllerServer : MonoBehaviour
    {
        public int Port = 8080;
        [Tooltip("Puerto HTTPS (para GIRO). 0 = apagado.")]
        public int HttpsPort = 8443;
        public GlovePacketBridge Bridge;
        [Tooltip("Otro celular puede tomar el mando si el actual no manda nada en este tiempo.")]
        public float OwnerTimeoutSec = 2f;

        [Header("Estado (solo lectura)")]
        public bool Listening;
        public string Url = "";
        public bool SecureListening;
        public string SecureUrl = "";
        public int Packets;
        public string ClientAddress = "";
        public string LastError = "";

        /// Direccion para abrir en el celular del mando (vacia si el servidor no esta abierto).
        public static string CurrentUrl { get; private set; } = "";

        const int MaxConnections = 8;
        const int MaxBody = 512;
        const string SourceName = "Celular";
        [Tooltip("Lineas mas viejas que esto se descartan (app pausada o cuadro largo): no repetir pulsos viejos.")]
        public float MaxLineAgeSec = 0.5f;
        public int DroppedStale;

        TcpListener _listener, _secureListener;
        X509Certificate2 _certificate;
        const string CertificatePassword = "frankavr"; // certificado de prueba, solo para la red local
        Thread _acceptThread;
        volatile bool _run;
        int _connections;
        readonly ConcurrentQueue<KeyValuePair<long, string>> _queue = new ConcurrentQueue<KeyValuePair<long, string>>();
        readonly ConcurrentDictionary<TcpClient, byte> _clients = new ConcurrentDictionary<TcpClient, byte>();
        volatile bool _espBusy;
        HandControllerInput _hand;
        byte[] _page = Encoding.UTF8.GetBytes("<h1>FrankaVR</h1><p>Falta Resources/MandoCelular.html</p>");
        readonly object _ownerLock = new object();
        string _owner = "";
        DateTime _ownerSeen = DateTime.MinValue;
        volatile string _status = "Esperando";
        string _statusSource = "";
        float _nextRefSearch;
        volatile string _client = "";
        float _nextUrlCheck;

        void OnEnable()
        {
            TextAsset page = Resources.Load<TextAsset>("MandoCelular");
            if (page != null) _page = Encoding.UTF8.GetBytes(page.text);
            if (_certificate == null)
            {
                TextAsset cert = Resources.Load<TextAsset>("MandoCelularCert");
                try { if (cert != null) _certificate = new X509Certificate2(cert.bytes, CertificatePassword); }
                catch (Exception e) { Debug.LogWarning("[Mando celular] Certificado HTTPS invalido, solo HTTP: " + e.Message); }
            }
            Open();
        }

        void OnDisable() => Close();
        void OnDestroy() => Close();
        void OnApplicationQuit() => Close();

        // Android: al pausar la app (bloqueo, otra app) no se procesan paquetes; al volver
        // se descarta lo encolado para no repetir gatillo ni pulsos viejos.
        void OnApplicationPause(bool paused)
        {
            while (_queue.TryDequeue(out _)) { }
            if (!paused && Listening) RefreshUrl();
        }

        void Open()
        {
            Close();
            try
            {
                _listener = new TcpListener(IPAddress.Any, Port);
                _listener.Start();
                _run = true;
                TcpListener listener = _listener;
                _acceptThread = new Thread(() => AcceptLoop(listener, false)) { IsBackground = true, Name = "FrankaVR mando celular" };
                _acceptThread.Start();
                Listening = true;
                LastError = "";
                RefreshUrl();
                Debug.Log("[Mando celular] Abrir en el otro celular: " + Url);
            }
            catch (Exception e)
            {
                Listening = false;
                LastError = e.Message;
                CurrentUrl = Url = "";
                Debug.LogWarning("[Mando celular] No se pudo abrir el puerto " + Port + ": " + e.Message);
            }
            if (!Listening || _certificate == null || HttpsPort <= 0) return;
            try
            {
                _secureListener = new TcpListener(IPAddress.Any, HttpsPort);
                _secureListener.Start();
                TcpListener secure = _secureListener;
                new Thread(() => AcceptLoop(secure, true)) { IsBackground = true, Name = "FrankaVR mando celular HTTPS" }.Start();
                SecureListening = true;
                RefreshUrl();
                Debug.Log("[Mando celular] Version segura (GIRO): " + SecureUrl);
            }
            catch (Exception e)
            {
                SecureListening = false;
                Debug.LogWarning("[Mando celular] No se pudo abrir el puerto HTTPS " + HttpsPort + ": " + e.Message);
            }
        }

        void Close()
        {
            _run = false;
            Listening = SecureListening = false;
            CurrentUrl = "";
            try { _listener?.Stop(); } catch (Exception) { }
            try { _secureListener?.Stop(); } catch (Exception) { }
            _listener = _secureListener = null;
            _acceptThread = null;
            // Cerrar tambien las conexiones abiertas: liberan sus hilos y el puerto queda libre.
            foreach (TcpClient c in _clients.Keys) { try { c.Close(); } catch (Exception) { } }
            _clients.Clear();
            while (_queue.TryDequeue(out _)) { }
        }

        void Update()
        {
            // Busquedas en escena a lo sumo una vez por segundo si falta algo (antes, en cada cuadro).
            if ((Bridge == null || _hand == null) && Time.unscaledTime >= _nextRefSearch)
            {
                _nextRefSearch = Time.unscaledTime + 1f;
                if (Bridge == null) Bridge = GetComponent<GlovePacketBridge>();
                if (Bridge == null) Bridge = FindAnyObjectByType<GlovePacketBridge>();
                if (_hand == null) _hand = Bridge != null && Bridge.Controller != null ? Bridge.Controller : FindAnyObjectByType<HandControllerInput>();
            }
            while (_queue.Count > 32) _queue.TryDequeue(out _);
            long oldest = DateTime.UtcNow.Ticks - (long)(MaxLineAgeSec * TimeSpan.TicksPerSecond);
            while (_queue.TryDequeue(out KeyValuePair<long, string> item))
            {
                if (item.Key < oldest) { DroppedStale++; continue; }
                if (item.Value == HomeCommand)
                {
                    // RECENTRAR: robot a la pose inicial del juego (WeldingTeleopController.BeginReturnHome).
                    HandControllerInput hand = Bridge != null ? Bridge.Controller : null;
                    if (hand == null) hand = FindAnyObjectByType<HandControllerInput>();
                    if (hand != null) hand.RequestHome();
                    continue;
                }
                Packets++;
                if (Bridge != null) Bridge.OnControllerMessage(item.Value, SourceName);
            }
            _espBusy = _hand != null && _hand.BusyFor(SourceName);
            ClientAddress = _client;
            // La IP puede cambiar (otra red, hotspot): se vuelve a calcular cada 3 s.
            if (Listening && Time.unscaledTime >= _nextUrlCheck) { _nextUrlCheck = Time.unscaledTime + 3f; RefreshUrl(); }
            if (_hybrid == null && Time.unscaledTime >= _nextHybridSearch)
            {
                _nextHybridSearch = Time.unscaledTime + 1f;
                _hybrid = FindAnyObjectByType<HybridTeleopInput>();
            }
            // Armar el texto solo cuando cambia: antes se creaba un string nuevo en cada cuadro (basura para el GC).
            string source = _hybrid != null ? _hybrid.ActiveMotionSource : null;
            if (source != _statusSource) { _statusSource = source; _status = source != null ? "Entrada: " + source : ""; }
        }

        HybridTeleopInput _hybrid;
        float _nextHybridSearch;

        void RefreshUrl()
        {
            string ip = LocalAddress();
            CurrentUrl = Url = "http://" + ip + ":" + Port;
            SecureUrl = SecureListening ? "https://" + ip + ":" + HttpsPort : "";
        }

        static string LocalAddress()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            // Android 11+ restringe NetworkInterface de .NET: se pregunta a Android.
            string android = AndroidAddress();
            if (!string.IsNullOrEmpty(android)) return android;
#endif
            // Truco UDP: Connect no manda nada, solo elige la interfaz de salida.
            try
            {
                using (var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
                {
                    s.Connect("8.8.8.8", 65530);
                    if (s.LocalEndPoint is IPEndPoint ep && !IPAddress.IsLoopback(ep.Address) && !ep.Address.Equals(IPAddress.Any))
                        return ep.Address.ToString();
                }
            }
            catch (Exception) { }
            // Sin ruta a internet (hotspot sin datos): primera IPv4 privada de las interfaces.
            try
            {
                foreach (var ni in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up) continue;
                    foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                    {
                        IPAddress a = ua.Address;
                        if (a.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(a)) continue;
                        byte[] b = a.GetAddressBytes();
                        if (b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] < 32) || (b[0] == 192 && b[1] == 168))
                            return a.ToString();
                    }
                }
            }
            catch (Exception) { }
            return "IP-DEL-CELULAR";
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        // 1) Red Wi-Fi a la que esta conectado el celular (caso normal: el otro celular comparte la zona Wi-Fi).
        // 2) Si este celular es el que comparte la zona Wi-Fi: la interfaz del punto de acceso (ap*/swlan*/wlan*).
        static string AndroidAddress()
        {
            try
            {
                using (var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (var activity = player.GetStatic<AndroidJavaObject>("currentActivity"))
                using (var cm = activity.Call<AndroidJavaObject>("getSystemService", "connectivity"))
                {
                    AndroidJavaObject[] networks = cm.Call<AndroidJavaObject[]>("getAllNetworks");
                    foreach (AndroidJavaObject network in networks)
                    {
                        using (network)
                        using (var caps = cm.Call<AndroidJavaObject>("getNetworkCapabilities", network))
                        {
                            if (caps == null || !caps.Call<bool>("hasTransport", 1)) continue; // TRANSPORT_WIFI
                            using (var props = cm.Call<AndroidJavaObject>("getLinkProperties", network))
                            {
                                if (props == null) continue;
                                using (var list = props.Call<AndroidJavaObject>("getLinkAddresses"))
                                {
                                    int n = list.Call<int>("size");
                                    for (int i = 0; i < n; i++)
                                        using (var link = list.Call<AndroidJavaObject>("get", i))
                                        using (var address = link.Call<AndroidJavaObject>("getAddress"))
                                        {
                                            string host = address.Call<string>("getHostAddress");
                                            if (IsPrivateIPv4(host)) return host;
                                        }
                                }
                            }
                        }
                    }
                }
            }
            catch (Exception) { }
            try
            {
                using (var nic = new AndroidJavaClass("java.net.NetworkInterface"))
                using (var collections = new AndroidJavaClass("java.util.Collections"))
                using (var all = collections.CallStatic<AndroidJavaObject>("list", nic.CallStatic<AndroidJavaObject>("getNetworkInterfaces")))
                {
                    int n = all.Call<int>("size");
                    for (int i = 0; i < n; i++)
                        using (var ni = all.Call<AndroidJavaObject>("get", i))
                        {
                            string name = ni.Call<string>("getName") ?? "";
                            if (!(name.StartsWith("ap") || name.StartsWith("swlan") || name.StartsWith("wlan") || name.StartsWith("softap"))) continue;
                            if (!ni.Call<bool>("isUp")) continue;
                            using (var addresses = collections.CallStatic<AndroidJavaObject>("list", ni.Call<AndroidJavaObject>("getInetAddresses")))
                            {
                                int m = addresses.Call<int>("size");
                                for (int j = 0; j < m; j++)
                                    using (var address = addresses.Call<AndroidJavaObject>("get", j))
                                    {
                                        string host = address.Call<string>("getHostAddress");
                                        if (IsPrivateIPv4(host)) return host;
                                    }
                            }
                        }
                }
            }
            catch (Exception) { }
            return "";
        }

        static bool IsPrivateIPv4(string host)
        {
            if (!IPAddress.TryParse(host ?? "", out IPAddress a) || a.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(a)) return false;
            byte[] b = a.GetAddressBytes();
            return b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] < 32) || (b[0] == 192 && b[1] == 168);
        }
#endif

        void AcceptLoop(TcpListener listener, bool secure)
        {
            while (_run && (listener == _listener || listener == _secureListener))
            {
                try
                {
                    TcpClient client = listener.AcceptTcpClient();
                    if (Interlocked.Increment(ref _connections) > MaxConnections)
                    {
                        Interlocked.Decrement(ref _connections);
                        client.Close();
                        continue;
                    }
                    new Thread(() => Serve(client, secure)) { IsBackground = true, Name = "FrankaVR mando celular (cliente)" }.Start();
                }
                catch (ObjectDisposedException) { break; }
                catch (SocketException) { if (!_run || (listener != _listener && listener != _secureListener)) break; }
                catch (Exception) { }
            }
        }

        void Serve(TcpClient client, bool secure)
        {
            _clients[client] = 0;
            SslStream ssl = null;
            try
            {
                client.NoDelay = true;
                string ip = (client.Client.RemoteEndPoint as IPEndPoint)?.Address.ToString() ?? "?";
                NetworkStream net = client.GetStream();
                // Conexion inactiva 15 s se cierra: los navegadores abren conexiones de mas y
                // con 2 minutos agotaban las 8 permitidas. El mando activo manda cada 40 ms.
                net.ReadTimeout = 15000;
                net.WriteTimeout = 3000;
                Stream stream = net;
                if (secure)
                {
                    net.ReadTimeout = 10000; // el saludo TLS no deberia tardar
                    ssl = new SslStream(net, false);
                    ssl.AuthenticateAsServer(_certificate, false, SslProtocols.Tls12, false);
                    net.ReadTimeout = 120000;
                    stream = ssl;
                }
                var input = new BufferedStream(stream, 2048);
                while (_run)
                {
                    string requestLine = ReadLine(input);
                    if (requestLine == null) break;
                    if (requestLine.Length == 0) continue;
                    int contentLength = 0;
                    bool close = false;
                    string header;
                    while (!string.IsNullOrEmpty(header = ReadLine(input)))
                    {
                        int colon = header.IndexOf(':');
                        if (colon <= 0) continue;
                        string name = header.Substring(0, colon).Trim();
                        string value = header.Substring(colon + 1).Trim();
                        if (name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase)) int.TryParse(value, out contentLength);
                        else if (name.Equals("Connection", StringComparison.OrdinalIgnoreCase) && value.Equals("close", StringComparison.OrdinalIgnoreCase)) close = true;
                    }
                    if (header == null) break;
                    if (contentLength < 0 || contentLength > MaxBody) { Respond(stream, 413, "text/plain", "Demasiado grande", true); break; }
                    byte[] body = new byte[contentLength];
                    int read = 0;
                    while (read < contentLength)
                    {
                        int n = input.Read(body, read, contentLength - read);
                        if (n <= 0) break;
                        read += n;
                    }
                    if (read < contentLength) break;

                    string[] parts = requestLine.Split(' ');
                    string method = parts.Length > 0 ? parts[0] : "";
                    string path = parts.Length > 1 ? parts[1] : "/";
                    int q = path.IndexOf('?');
                    if (q >= 0) path = path.Substring(0, q);

                    if (method == "GET" && (path == "/" || path == "/index.html" || path == "/mando"))
                        Respond(stream, 200, "text/html; charset=utf-8", _page, close);
                    else if (method == "POST" && path == "/mando")
                        Respond(stream, 200, "application/json", HandlePacket(ip, Encoding.ASCII.GetString(body)), close);
                    else if (method == "POST" && path == "/inicio")
                        Respond(stream, 200, "application/json", HandleHome(ip), close);
                    else if (method == "GET" && path == "/estado")
                        Respond(stream, 200, "application/json", StatusJson(true, ""), close);
                    else if (path == "/favicon.ico")
                        Respond(stream, 204, "text/plain", "", close);
                    else
                        Respond(stream, 404, "text/plain", "No existe", close);
                    if (close) break;
                }
            }
            catch (Exception) { /* celular que se fue o corte de Wi-Fi: se cierra la conexion */ }
            finally
            {
                try { ssl?.Dispose(); } catch (Exception) { }
                try { client.Close(); } catch (Exception) { }
                _clients.TryRemove(client, out _);
                Interlocked.Decrement(ref _connections);
            }
        }

        string HandlePacket(string ip, string body)
        {
            string line = body.Trim();
            // Se valida completo antes de tomar el mando: un paquete basura no bloquea a otro celular.
            if (line.Length > 200 || !ValidCtl(line))
                return StatusJson(false, "paquete invalido");
            if (_espBusy)
                return StatusJson(false, "el mando ESP32 tiene el control");
            lock (_ownerLock)
            {
                DateTime now = DateTime.UtcNow;
                if (_owner.Length > 0 && _owner != ip && (now - _ownerSeen).TotalSeconds < OwnerTimeoutSec)
                    return StatusJson(false, "otro celular tiene el mando (" + _owner + ")");
                _owner = ip;
                _ownerSeen = now;
            }
            _client = ip;
            _queue.Enqueue(new KeyValuePair<long, string>(DateTime.UtcNow.Ticks, line));
            return StatusJson(true, "");
        }

        /// CTL,jx,jy + 10 indicadores 0/1 + qw,qx,qy,qz (17 campos, igual que el firmware).
        public static bool ValidCtl(string line)
        {
            if (line == null || !line.StartsWith("CTL,", StringComparison.Ordinal)) return false;
            string[] p = line.Split(',');
            if (p.Length != 17) return false;
            for (int i = 1; i < p.Length; i++)
            {
                if (i >= 3 && i <= 12) { if (p[i] != "0" && p[i] != "1") return false; continue; }
                if (!float.TryParse(p[i], NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ||
                    float.IsNaN(v) || float.IsInfinity(v) || Math.Abs(v) > 2f) return false;
            }
            return true;
        }

        const string HomeCommand = "INICIO";

        string HandleHome(string ip)
        {
            lock (_ownerLock)
            {
                if (_owner.Length > 0 && _owner != ip && (DateTime.UtcNow - _ownerSeen).TotalSeconds < OwnerTimeoutSec)
                    return StatusJson(false, "otro celular tiene el mando (" + _owner + ")");
            }
            _queue.Enqueue(new KeyValuePair<long, string>(DateTime.UtcNow.Ticks, HomeCommand));
            return StatusJson(true, "");
        }

        string StatusJson(bool ok, string reason)
        {
            return "{\"ok\":" + (ok ? "true" : "false") + ",\"estado\":\"" + Escape(_status) + "\",\"motivo\":\"" + Escape(reason) +
                   "\",\"https\":" + (SecureListening ? HttpsPort : 0) + "}";
        }

        static string Escape(string s) => (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"");

        static string ReadLine(Stream s)
        {
            var sb = new StringBuilder(64);
            while (true)
            {
                int b = s.ReadByte();
                if (b < 0) return sb.Length > 0 ? sb.ToString() : null;
                if (b == '\n') break;
                if (b != '\r') sb.Append((char)b);
                if (sb.Length > 4096) throw new IOException("Linea demasiado larga");
            }
            return sb.ToString();
        }

        static void Respond(Stream net, int code, string type, string body, bool close) =>
            Respond(net, code, type, Encoding.UTF8.GetBytes(body), close);

        static void Respond(Stream net, int code, string type, byte[] body, bool close)
        {
            string reason = code == 200 ? "OK" : code == 204 ? "No Content" : code == 404 ? "Not Found" : "Error";
            string head = "HTTP/1.1 " + code + " " + reason + "\r\n" +
                          "Content-Type: " + type + "\r\n" +
                          "Content-Length: " + body.Length + "\r\n" +
                          "Cache-Control: no-store\r\n" +
                          "Connection: " + (close ? "close" : "keep-alive") + "\r\n\r\n";
            byte[] h = Encoding.ASCII.GetBytes(head);
            net.Write(h, 0, h.Length);
            if (body.Length > 0) net.Write(body, 0, body.Length);
            net.Flush();
        }
    }
}
