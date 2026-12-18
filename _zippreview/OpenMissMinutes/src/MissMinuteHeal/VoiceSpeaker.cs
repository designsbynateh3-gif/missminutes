using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

// Speaks Miss Minute's chat replies on this PC through the gateway TTS voice.
// The tray app misses streamed final replies, so this watcher also listens on the
// gateway event stream and plays the reply audio itself.
internal static class VoiceSpeaker
{
    private const uint SND_ASYNC = 0x0001;
    private const uint SND_NODEFAULT = 0x0002;
    private const uint SND_FILENAME = 0x00020000;

   private static readonly string VoiceDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MissMinutePet", "voice");
    private static readonly string VoiceLogPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MissMinutePet", "voice.log");
    private static readonly string AppDataDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OpenClawTray");

    private static readonly Regex TtsDirective = new(@"\[\[\s*/?tts(?::[^\]]*)?\]\]", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex MarkdownLink = new(@"\[([^\]]+)\]\((?:[^)]+)\)", RegexOptions.Compiled);
    private static readonly Regex Fence = new(@"```[\s\S]*?```", RegexOptions.Compiled);
    private static readonly object LogLock = new();
    private static readonly object SpeakLock = new();
    private static int _sequence;
    private static string _lastSignature = "";
    private static DateTime _lastSignatureAt = DateTime.MinValue;

    [DllImport("winmm.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool PlaySound(string pszSound, IntPtr hmod, uint fdwSound);

    public static void Start()
    {
        Task.Run(VoiceLoopAsync);
    }

    private static async Task VoiceLoopAsync()
    {
        while (true)
        {
            try
            {
                await VoiceSessionAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                VLog("listener stopped: " + ex.Message);
            }
            await Task.Delay(3000).ConfigureAwait(false);
        }
    }

    private static async Task VoiceSessionAsync()
    {
        string token = ReadToken();
        if (string.IsNullOrEmpty(token)) { VLog("no gateway token yet"); return; }
        string url = ReadGatewayUrl();

        using var ws = new ClientWebSocket();
        await ws.ConnectAsync(new Uri(url), CancellationToken.None).ConfigureAwait(false);
        VLog("listening for chat replies");

        while (ws.State == WebSocketState.Open)
        {
            string message = await ReceiveMessageAsync(ws, CancellationToken.None).ConfigureAwait(false);
            if (message == null) break;
            using var doc = JsonDocument.Parse(message);
            var root = doc.RootElement;
            if (!root.TryGetProperty("type", out var typeProp)) continue;
            string type = typeProp.GetString();
            if (type == "event")
            {
                if (!root.TryGetProperty("event", out var evProp)) continue;
                string ev = evProp.GetString();
                if (ev == "connect.challenge")
                {
                    await SendConnectAsync(ws, token).ConfigureAwait(false);
                }
                else if (ev == "chat")
                {
                    try { OnChatEvent(root.GetProperty("payload")); }
                    catch (Exception ex) { VLog("chat event error: " + ex.Message); }
                }
            }
        }
    }

    private static void OnChatEvent(JsonElement payload)
    {
        if (!payload.TryGetProperty("state", out var stateProp) || stateProp.ValueKind != JsonValueKind.String) return;
        string state = stateProp.GetString() ?? "";
        if (!payload.TryGetProperty("message", out var message) || message.ValueKind != JsonValueKind.Object) return;
        string role = message.TryGetProperty("role", out var roleProp) && roleProp.ValueKind == JsonValueKind.String
            ? roleProp.GetString() ?? "" : "";
        string sessionKey = payload.TryGetProperty("sessionKey", out var skProp) && skProp.ValueKind == JsonValueKind.String
            ? skProp.GetString() ?? "" : "";
        if (sessionKey.Contains(":cron:", StringComparison.OrdinalIgnoreCase)) return;

        // The owner's messages feed the personality observer and put Miss Minutes in
        // an attentive listening pose while the user is composing their turn.
        if (role == "user")
        {
            WriteMascotCommand("listen");
            try
            {
                string userText = ExtractMessageText(message);
                if (!string.IsNullOrWhiteSpace(userText))
                {
                    string userRun = payload.TryGetProperty("runId", out var urProp) && urProp.ValueKind == JsonValueKind.String
                        ? urProp.GetString() ?? "" : "";
                    Personality.ObserveUserMessage(userText, userRun);
                }
            }
            catch (Exception ex) { VLog("personality error: " + ex.Message); }
            return;
        }

        if (!string.Equals(state, "final", StringComparison.OrdinalIgnoreCase)) return;
        if (role != "assistant") return;
        if (payload.TryGetProperty("stopReason", out var stopProp) && stopProp.ValueKind == JsonValueKind.String &&
            string.Equals(stopProp.GetString(), "error", StringComparison.OrdinalIgnoreCase)) return;

        string raw = ExtractMessageText(message);
        if (string.IsNullOrWhiteSpace(raw)) return;
        string spoken = CleanForSpeech(raw);
        if (spoken.Length < 2) return;

        string runId = payload.TryGetProperty("runId", out var runProp) && runProp.ValueKind == JsonValueKind.String
            ? runProp.GetString() ?? "" : "";
        string signature = runId + "|" + spoken.GetHashCode();
        if (signature == _lastSignature && (DateTime.UtcNow - _lastSignatureAt).TotalSeconds < 10) return;
        _lastSignature = signature;
        _lastSignatureAt = DateTime.UtcNow;

        VLog("reply final (" + spoken.Length + " chars): " + (spoken.Length > 60 ? spoken.Substring(0, 60) + "..." : spoken));
        _ = Task.Run(() => SpeakNowAsync(spoken));

        // The gateway does not send the owner's messages on the event stream, so read the
        // message that prompted this reply from the session history and feed the observer.
        if (!string.IsNullOrEmpty(sessionKey) && !sessionKey.Contains(":cron:", StringComparison.OrdinalIgnoreCase))
        {
            string sessionForHistory = sessionKey;
            _ = Task.Run(() => FeedPersonalityFromHistoryAsync(sessionForHistory));
        }
    }

    private static async Task FeedPersonalityFromHistoryAsync(string sessionKey)
    {
        try
        {
            string token = ReadToken();
            if (string.IsNullOrEmpty(token)) return;
            using var ws = new ClientWebSocket();
            await ws.ConnectAsync(new Uri(ReadGatewayUrl()), CancellationToken.None).ConfigureAwait(false);
            string challenge = await ReceiveMessageAsync(ws, CancellationToken.None).ConfigureAwait(false);
            await SendConnectAsync(ws, token).ConfigureAwait(false);
            string req = JsonSerializer.Serialize(new
            {
                type = "req",
                id = "hist-1",
                method = "chat.history",
                @params = new { sessionKey, limit = 3 }
            });
            await ws.SendAsync(Encoding.UTF8.GetBytes(req), WebSocketMessageType.Text, true, CancellationToken.None).ConfigureAwait(false);
            DateTime deadline = DateTime.UtcNow.AddSeconds(20);
            while (DateTime.UtcNow < deadline && ws.State == WebSocketState.Open)
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                string message = await ReceiveMessageAsync(ws, cts.Token).ConfigureAwait(false);
                if (string.IsNullOrEmpty(message)) break;
                using var doc = JsonDocument.Parse(message);
                var root = doc.RootElement;
                if (!root.TryGetProperty("type", out var tp) || tp.GetString() != "res") continue;
                if (!root.TryGetProperty("id", out var idp) || idp.GetString() != "hist-1") continue;
                bool ok = root.TryGetProperty("ok", out var okp) && okp.ValueKind == JsonValueKind.True;
                if (!ok || !root.TryGetProperty("payload", out var payload) || !payload.TryGetProperty("messages", out var msgs) || msgs.ValueKind != JsonValueKind.Array) return;
                string text = "";
                string id = "";
                foreach (var m in msgs.EnumerateArray())
                {
                    if (!m.TryGetProperty("role", out var rp) || rp.ValueKind != JsonValueKind.String) continue;
                    if (rp.GetString() != "user") continue;
                    if (m.TryGetProperty("content", out var content)) text = TextOf(content);
                    if (m.TryGetProperty("__openclaw", out var oc) && oc.ValueKind == JsonValueKind.Object && oc.TryGetProperty("id", out var oid) && oid.ValueKind == JsonValueKind.String)
                        id = oid.GetString() ?? "";
                    if (string.IsNullOrEmpty(id) && m.TryGetProperty("timestamp", out var ts) && ts.ValueKind == JsonValueKind.Number)
                        id = ts.GetRawText();
                }
                if (!string.IsNullOrWhiteSpace(text))
                    Personality.ObserveUserMessage(text, "hist:" + id);
                return;
            }
        }
        catch (Exception ex)
        {
            VLog("personality history read failed: " + ex.Message);
        }
    }

    private static async Task SpeakNowAsync(string spoken)
    {
        if (!VoiceEnabled()) { VLog("voice is off in tray settings; skip"); return; }
        try
        {
            string audioBase64 = null;
            try { audioBase64 = await RequestSpeechAsync(spoken).ConfigureAwait(false); }
            catch (Exception ex) { VLog("gateway speak failed: " + ex.Message); }
            byte[] wav = null;
            if (!string.IsNullOrEmpty(audioBase64)) { try { wav = Convert.FromBase64String(audioBase64); } catch { wav = null; } }
            if (wav == null || wav.Length < 100)
            {
                VLog("gateway returned no audio; trying Google key pool");
                wav = await RequestGooglePoolSpeechAsync(spoken).ConfigureAwait(false);
            }
            if (wav == null || wav.Length < 100)
            {
                VLog("Google key pool returned no audio; trying OmniRoute voice");
                wav = await RequestOmniSpeechAsync(spoken).ConfigureAwait(false);
            }
            if (wav == null || wav.Length < 100)
            {
                VLog("OmniRoute returned no audio; using local Windows voice");
                SpeakLocal(spoken);
                return;
            }



            Directory.CreateDirectory(VoiceDir);
            int n = Interlocked.Increment(ref _sequence);
            string path = Path.Combine(VoiceDir, "say_" + n + ".wav");
            File.WriteAllBytes(path, wav);
            StartSpeakingAnimation(spoken);
            lock (SpeakLock)
            {
                PlaySound(path, IntPtr.Zero, SND_FILENAME | SND_ASYNC | SND_NODEFAULT);
            }
            VLog("playing " + wav.Length + " bytes");
            CleanupOldFiles(n);
        }
        catch (Exception ex)
        {
            VLog("speak failed: " + ex.Message); SpeakLocal(spoken);
        }
    }

    private static void StartSpeakingAnimation(string spoken)
    {
        // Approximately 150 wpm plus a short onset/release; the animator clamps this
        // to a sensible range and loops the authored 25 fps mouth cycle until it expires.
        int durationMs = Math.Max(1200, Math.Min(15000, (int)(spoken.Length * 24.0) + 650));
        WriteMascotCommand("speak:" + durationMs);
    }

    private static void WriteMascotCommand(string command)
    {
        try
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MissMinutePet");
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "pet_command.txt"), command);
        }
        catch (Exception ex) { VLog("mascot animation command failed: " + ex.Message); }
    }

    private static void SpeakLocal(string spoken)
    {
        try
        {
            Directory.CreateDirectory(VoiceDir);
            string scriptPath = Path.Combine(VoiceDir, "local_tts.ps1");
            string script = "param([string]$OutPath,[string]$TextBase64)\r\n" +
                "Add-Type -AssemblyName System.Speech\r\n" +
                "$s = New-Object System.Speech.Synthesis.SpeechSynthesizer\r\n" +
                "try { $s.SelectVoice('Microsoft Zira Desktop') } catch {}\r\n" +
                "$s.Rate = 0\r\n" +
                "$text = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($TextBase64))\r\n" +
                "$s.SetOutputToWaveFile($OutPath)\r\n" +
                "$s.Speak($text)\r\n" +
                "$s.Dispose()\r\n";
            File.WriteAllText(scriptPath, script);
            int n = Interlocked.Increment(ref _sequence);
            string wavPath = Path.Combine(VoiceDir, "say_" + n + ".wav");
            if (spoken.Length > 4000) spoken = spoken.Substring(0, 4000);
            string b64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(spoken));
            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            psi.ArgumentList.Add("-NoProfile");
            psi.ArgumentList.Add("-NonInteractive");
            psi.ArgumentList.Add("-ExecutionPolicy");
            psi.ArgumentList.Add("Bypass");
            psi.ArgumentList.Add("-File");
            psi.ArgumentList.Add(scriptPath);
            psi.ArgumentList.Add(wavPath);
            psi.ArgumentList.Add(b64);
            using (var proc = Process.Start(psi))
            {
                if (proc == null) { VLog("local voice failed to start"); return; }
                if (!proc.WaitForExit(60000))
                {
                    try { proc.Kill(true); } catch { }
                    VLog("local voice timed out");
                    return;
                }
            }
            var info = new FileInfo(wavPath);
            if (!info.Exists || info.Length < 100)
            {
                VLog("local voice produced no audio");
                return;
            }
            StartSpeakingAnimation(spoken);
            lock (SpeakLock)
            {
                PlaySound(wavPath, IntPtr.Zero, SND_FILENAME | SND_ASYNC | SND_NODEFAULT);
            }
            VLog("playing local fallback " + info.Length + " bytes");
            CleanupOldFiles(n);
        }
        catch (Exception ex)
        {
            VLog("local voice failed: " + ex.Message);
        }
    }

    private static int _poolIndex;

    private static async Task<byte[]> RequestGooglePoolSpeechAsync(string text)
    {
        try
        {
            string configPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MissMinutePet", "voice-fallback.json");
            if (!File.Exists(configPath)) { VLog("Google key pool not configured"); return null; }
            using var cfgDoc = JsonDocument.Parse(File.ReadAllText(configPath));
            var cfg = cfgDoc.RootElement;
            var keysList = new List<string>();
            if (cfg.TryGetProperty("googleKeys", out var keysProp) && keysProp.ValueKind == JsonValueKind.Array)
            {
                foreach (var k in keysProp.EnumerateArray())
                    if (k.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(k.GetString())) keysList.Add(k.GetString());
            }
            string envKeys = Environment.GetEnvironmentVariable("GOOGLE_TTS_KEYS");
            if (keysList.Count == 0 && !string.IsNullOrWhiteSpace(envKeys))
            {
                foreach (var k in envKeys.Split(','))
                    if (!string.IsNullOrWhiteSpace(k)) keysList.Add(k.Trim());
            }
            if (keysList.Count == 0) { VLog("Google key pool has no keys"); return null; }
            string model = cfg.TryGetProperty("model", out var mProp) && mProp.ValueKind == JsonValueKind.String ? mProp.GetString() : "gemini-3.8-flash-lite-tts";
            string voice = cfg.TryGetProperty("voice", out var vProp) && vProp.ValueKind == JsonValueKind.String ? vProp.GetString() : "Kore";
            string profile = cfg.TryGetProperty("audioProfile", out var aProp) && aProp.ValueKind == JsonValueKind.String ? aProp.GetString() : null;
            if (string.IsNullOrWhiteSpace(profile))
                profile = "Speak in a warm, friendly Texas country woman accent with a gentle southern drawl. Sound cheerful, cozy, and a little sassy, like a small-town Texas gal.";

            int start = ((Interlocked.Increment(ref _poolIndex) - 1) % keysList.Count + keysList.Count) % keysList.Count;
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(90) };
            for (int offset = 0; offset < keysList.Count; offset++)
            {
                int idx = (start + offset) % keysList.Count;
                try
                {
                    using var req = new HttpRequestMessage(HttpMethod.Post, "https://generativelanguage.googleapis.com/v1beta/interactions");
                    req.Headers.TryAddWithoutValidation("x-goog-api-key", keysList[idx]);
                    var payload = new
                    {
                        model,
                        store = false,
                        input = new object[]
                        {
                            new
                            {
                                type = "user_input",
                                content = new object[]
                                {
                                    new
                                    {
                                        type = "text",
                                        text,
                                        annotations = new object[] { new { type = "speech_metadata", style = profile } }
                                    }
                                }
                            }
                        },
                        response_format = new { type = "audio", mime_type = "audio/l16", sample_rate = 24000 },
                        generation_config = new { speech_config = new object[] { new { voice } } }
                    };
                    req.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
                    using var resp = await http.SendAsync(req).ConfigureAwait(false);
                    if (!resp.IsSuccessStatusCode) { VLog("Google key pool key " + (idx + 1) + "/" + keysList.Count + " failed: HTTP " + (int)resp.StatusCode); continue; }
                    string body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                    using var doc = JsonDocument.Parse(body);
                    var root = doc.RootElement;
                    string b64 = null;
                    if (root.TryGetProperty("output_audio", out var oa) && oa.ValueKind == JsonValueKind.Object && oa.TryGetProperty("data", out var oaData) && oaData.ValueKind == JsonValueKind.String)
                        b64 = oaData.GetString();
                    if (string.IsNullOrEmpty(b64) && root.TryGetProperty("steps", out var steps) && steps.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var step in steps.EnumerateArray())
                        {
                            if (!step.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array) continue;
                            foreach (var item in content.EnumerateArray())
                            {
                                string mime = item.TryGetProperty("mime_type", out var mt) && mt.ValueKind == JsonValueKind.String ? mt.GetString() : null;
                                if (mime == null && item.TryGetProperty("mimeType", out var mt2) && mt2.ValueKind == JsonValueKind.String) mime = mt2.GetString();
                                bool isAudio = (item.TryGetProperty("type", out var tp) && tp.ValueKind == JsonValueKind.String && tp.GetString() == "audio") || (mime != null && mime.StartsWith("audio/", StringComparison.OrdinalIgnoreCase));
                                if (isAudio && item.TryGetProperty("data", out var dataProp) && dataProp.ValueKind == JsonValueKind.String) { b64 = dataProp.GetString(); break; }
                            }
                            if (!string.IsNullOrEmpty(b64)) break;
                        }
                    }
                    if (string.IsNullOrEmpty(b64)) { VLog("Google key pool key " + (idx + 1) + "/" + keysList.Count + " returned no audio"); continue; }
                    byte[] raw = Convert.FromBase64String(b64);
                    if (raw.Length < 100) { VLog("Google key pool audio too small"); continue; }
                    byte[] wav;
                    if (raw.Length >= 4 && raw[0] == (byte)'R' && raw[1] == (byte)'I' && raw[2] == (byte)'F' && raw[3] == (byte)'F') wav = raw;
                    else wav = WrapPcmAsWav(raw, 24000);
                    VLog("Google key pool returned " + wav.Length + " bytes (key " + (idx + 1) + "/" + keysList.Count + ")");
                    return wav;
                }
                catch (Exception ex)
                {
                    VLog("Google key pool key " + (idx + 1) + "/" + keysList.Count + " error: " + ex.Message);
                }
            }
            return null;
        }
        catch (Exception ex)
        {
            VLog("Google key pool failed: " + ex.Message);
            return null;
        }
    }

    private static byte[] WrapPcmAsWav(byte[] pcm, int sampleRate)
    {
        byte[] wav = new byte[44 + pcm.Length];
        using (var ms = new MemoryStream(wav))
        using (var bw = new BinaryWriter(ms))
        {
            bw.Write(Encoding.ASCII.GetBytes("RIFF"));
            bw.Write(36 + pcm.Length);
            bw.Write(Encoding.ASCII.GetBytes("WAVE"));
            bw.Write(Encoding.ASCII.GetBytes("fmt "));
            bw.Write(16);
            bw.Write((short)1);
            bw.Write((short)1);
            bw.Write(sampleRate);
            bw.Write(sampleRate * 2);
            bw.Write((short)2);
            bw.Write((short)16);
            bw.Write(Encoding.ASCII.GetBytes("data"));
            bw.Write(pcm.Length);
            bw.Write(pcm);
        }
        return wav;
    }

    private static async Task<byte[]> RequestOmniSpeechAsync(string text)
    {
        try
        {
            string configPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MissMinutePet", "voice-fallback.json");
            if (!File.Exists(configPath)) { VLog("OmniRoute not configured"); return null; }
            using var cfgDoc = JsonDocument.Parse(File.ReadAllText(configPath));
            var cfg = cfgDoc.RootElement;
            string url = Environment.GetEnvironmentVariable("OMNIROUTE_TTS_URL");
            if (string.IsNullOrWhiteSpace(url) && cfg.TryGetProperty("url", out var urlProp) && urlProp.ValueKind == JsonValueKind.String) url = urlProp.GetString();
            string apiKey = Environment.GetEnvironmentVariable("OMNIROUTE_API_KEY");
            if (string.IsNullOrWhiteSpace(apiKey) && cfg.TryGetProperty("apiKey", out var keyProp) && keyProp.ValueKind == JsonValueKind.String) apiKey = keyProp.GetString();
            string model = cfg.TryGetProperty("model", out var mProp) && mProp.ValueKind == JsonValueKind.String ? mProp.GetString() : "google/gemini-3.8-flash-lite-tts";
            string voice = cfg.TryGetProperty("voice", out var vProp) && vProp.ValueKind == JsonValueKind.String ? vProp.GetString() : "Kore";
            if (string.IsNullOrWhiteSpace(url)) url = "http://127.0.0.1:20128/v1/audio/speech";
            if (string.IsNullOrWhiteSpace(apiKey)) { VLog("OmniRoute api key missing"); return null; }

            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(90) };
            using var req = new HttpRequestMessage(HttpMethod.Post, url);
            req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + apiKey);
            string body = JsonSerializer.Serialize(new { model, input = text, voice, response_format = "wav" });
            req.Content = new StringContent(body, Encoding.UTF8, "application/json");
            using var resp = await http.SendAsync(req).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                VLog("OmniRoute speech error: HTTP " + (int)resp.StatusCode);
                return null;
            }
            byte[] audio = await resp.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
            if (audio == null || audio.Length < 100) { VLog("OmniRoute audio too small"); return null; }
            VLog("OmniRoute returned " + audio.Length + " bytes");
            return audio;
        }
        catch (Exception ex)
        {
            VLog("OmniRoute speech failed: " + ex.Message);
            return null;
        }
    }

    private static async Task<string> RequestSpeechAsync(string text)
    {
        string token = ReadToken();
        string url = ReadGatewayUrl();
        using var ws = new ClientWebSocket();
        await ws.ConnectAsync(new Uri(url), CancellationToken.None).ConfigureAwait(false);

        string challenge = await ReceiveMessageAsync(ws, CancellationToken.None).ConfigureAwait(false);
        await SendConnectAsync(ws, token).ConfigureAwait(false);

        string speakReq = JsonSerializer.Serialize(new
        {
            type = "req",
            id = "tts-1",
            method = "tts.speak",
            @params = new { text }
        });
        await ws.SendAsync(Encoding.UTF8.GetBytes(speakReq), WebSocketMessageType.Text, true, CancellationToken.None).ConfigureAwait(false);

        DateTime deadline = DateTime.UtcNow.AddSeconds(120);
        while (DateTime.UtcNow < deadline && ws.State == WebSocketState.Open)
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            string message = await ReceiveMessageAsync(ws, cts.Token).ConfigureAwait(false);
            if (message == null) break;
            using var doc = JsonDocument.Parse(message);
            var root = doc.RootElement;
            if (!root.TryGetProperty("type", out var tp) || tp.GetString() != "res") continue;
            if (!root.TryGetProperty("id", out var idp) || idp.GetString() != "tts-1") continue;
            bool ok = root.TryGetProperty("ok", out var okp) && okp.ValueKind == JsonValueKind.True;
            if (!ok)
            {
                VLog("tts.speak error: " + (root.TryGetProperty("error", out var ep) ? ep.ToString() : "unknown"));
                return null;
            }
            if (root.TryGetProperty("payload", out var payload) &&
                payload.TryGetProperty("audioBase64", out var audio) && audio.ValueKind == JsonValueKind.String)
                return audio.GetString();
            return null;
        }
        return null;
    }

    private static async Task SendConnectAsync(ClientWebSocket ws, string token)
    {
        string connect = JsonSerializer.Serialize(new
        {
            type = "req",
            id = "connect-1",
            method = "connect",
            @params = new
            {
                minProtocol = 4,
                maxProtocol = 4,
                client = new { id = "gateway-client", version = "1.2.3", platform = "win32", mode = "backend" },
                role = "operator",
                scopes = new[] { "operator.read", "operator.write", "operator.admin" },
                caps = Array.Empty<string>(),
                commands = Array.Empty<string>(),
                permissions = new { },
                auth = new { token },
                locale = "en-US",
                userAgent = "miss-minute-voice/1.0"
            }
        });
        await ws.SendAsync(Encoding.UTF8.GetBytes(connect), WebSocketMessageType.Text, true, CancellationToken.None).ConfigureAwait(false);
    }

    private static async Task<string> ReceiveMessageAsync(ClientWebSocket ws, CancellationToken token)
    {
        var buffer = new byte[64 * 1024];
        var sb = new StringBuilder();
        while (true)
        {
            WebSocketReceiveResult result;
            try
            {
                result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return "";
            }
            if (result.MessageType == WebSocketMessageType.Close) return null;
            sb.Append(Encoding.UTF8.GetString(buffer, 0, result.Count));
            if (result.EndOfMessage) return sb.ToString();
        }
    }

    private static string ExtractMessageText(JsonElement message)
    {
        if (message.TryGetProperty("content", out var content))
        {
            string text = TextOf(content);
            if (!string.IsNullOrWhiteSpace(text)) return text;
        }
        if (message.TryGetProperty("text", out var textProp) && textProp.ValueKind == JsonValueKind.String)
            return textProp.GetString() ?? "";
        return "";
    }

    private static string TextOf(JsonElement el)
    {
        switch (el.ValueKind)
        {
            case JsonValueKind.String:
                return el.GetString() ?? "";
            case JsonValueKind.Array:
                var parts = new List<string>();
                foreach (var item in el.EnumerateArray())
                {
                    string part = TextOf(item);
                    if (!string.IsNullOrWhiteSpace(part)) parts.Add(part);
                }
                return string.Join("\n", parts);
            case JsonValueKind.Object:
                if (el.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String)
                    return t.GetString() ?? "";
                if (el.TryGetProperty("content", out var c))
                    return TextOf(c);
                return "";
            default:
                return "";
        }
    }

    private static string CleanForSpeech(string text)
    {
        string s = text;
        s = Fence.Replace(s, " ");
        s = TtsDirective.Replace(s, " ");
        s = MarkdownLink.Replace(s, "$1");
        s = s.Replace("**", "").Replace("__", "").Replace("`", "");
        s = Regex.Replace(s, @"(?m)^\s{0,3}#{1,6}\s*", "");
        s = Regex.Replace(s, @"\s+", " ");
        return s.Trim();
    }

    private static bool VoiceEnabled()
    {
        try
        {
            string settingsPath = Path.Combine(AppDataDir, "settings.json");
            using var stream = new FileStream(settingsPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var doc = JsonDocument.Parse(stream);
            var root = doc.RootElement;
            bool tts = root.TryGetProperty("VoiceTtsEnabled", out var a) && a.ValueKind == JsonValueKind.True;
            bool gateway = root.TryGetProperty("UseGatewayVoice", out var b) && b.ValueKind == JsonValueKind.True;
            return tts && gateway;
        }
        catch
        {
            return false;
        }
    }

    private static string ReadToken()
    {
        try
        {
            string path = Path.Combine(AppDataDir, "gateways.json");
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var doc = JsonDocument.Parse(stream);
            if (doc.RootElement.TryGetProperty("gateways", out var list) && list.ValueKind == JsonValueKind.Array)
                foreach (var g in list.EnumerateArray())
                {
                    if (g.TryGetProperty("sharedGatewayToken", out var t) && t.ValueKind == JsonValueKind.String)
                    {
                        string token = t.GetString();
                        if (!string.IsNullOrWhiteSpace(token)) return token;
                    }
                }
        }
        catch { }
        return "";
    }

    private static string ReadGatewayUrl()
    {
        try
        {
            string path = Path.Combine(AppDataDir, "gateways.json");
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var doc = JsonDocument.Parse(stream);
            if (doc.RootElement.TryGetProperty("gateways", out var list) && list.ValueKind == JsonValueKind.Array)
                foreach (var g in list.EnumerateArray())
                {
                    if (g.TryGetProperty("url", out var u) && u.ValueKind == JsonValueKind.String)
                    {
                        string url = u.GetString() ?? "";
                        if (url.StartsWith("ws://", StringComparison.OrdinalIgnoreCase) ||
                            url.StartsWith("wss://", StringComparison.OrdinalIgnoreCase))
                            return url;
                    }
                }
        }
        catch { }
        return "ws://127.0.0.1:18789";
    }

    private static void CleanupOldFiles(int current)
    {
        try
        {
            foreach (var file in Directory.GetFiles(VoiceDir, "say_*.wav"))
            {
                string name = Path.GetFileNameWithoutExtension(file);
                if (name == "say_" + current) continue;
                try { File.Delete(file); } catch { }
            }
        }
        catch { }
    }

    private static void VLog(string message)
    {
        try
        {
            lock (LogLock)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(VoiceLogPath));
                File.AppendAllText(VoiceLogPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + message + Environment.NewLine);
            }
        }
        catch { }
    }
}
