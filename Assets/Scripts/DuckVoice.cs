using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;

/// <summary>
/// duck'ın sesi: metni dış bir ses motoruyla wav'a çevirip çalar
/// - SAPI: Windows'un kurulu sesleri (PowerShell üzerinden), dosya gerekmez
/// - Piper: Models/Voice içine bırakılan .onnx ses modeli + piper.exe
/// - sentez arka planda çalışır, yeni cümle gelince eskisi kesilir
/// </summary>
public class DuckVoice : MonoBehaviour
{
    public static DuckVoice Instance;

    public enum VoiceEngine { Off, Sapi, Piper, Http, Command }

    public class VoiceInfo
    {
        public string name = ""; // listede görünen ad
        public string id = ""; // sapi ses adı ya da piper model yolu
        public bool ok;
        public string note = "";
    }

    [System.Serializable]
    private class SpeechRequest
    {
        public string model;
        public string input;
        public string voice;
        public string response_format = "wav";
        public float speed = 1f;
    }

    [System.Serializable]
    private class PiperAudio
    {
        public int sample_rate;
    }

    [System.Serializable]
    private class PiperConfig
    {
        public PiperAudio audio;
        public int num_speakers;
    }

    [Header("Req :")]
    [SerializeField] private DuckSettings settings;

    [Header("Speech")]
    [SerializeField] private int maxChars = 300; // çok uzun metin sentezi uzatmasın
    [SerializeField] private float timeoutSec = 30f;
    [SerializeField] private float piperRateStep = .05f; // hız birimi başına length_scale değişimi
    [SerializeField] private float piperMinScale = .5f;
    [SerializeField] private float piperMaxScale = 2f;
    [SerializeField] private int loudnessSamples = 256; // ağız animasyonu için ses şiddeti ölçümü

    [Header("Http")]
    [SerializeField] private float httpSpeedStep = .05f; // hız birimi başına konuşma hızı değişimi
    [SerializeField] private float httpSpeedMin = .25f;
    [SerializeField] private float httpSpeedMax = 4f;

    [Header("Piper")]
    [SerializeField] private string piperExeName = "piper.exe";
    [SerializeField] private string piperFolderName = "piper";
    [SerializeField] private int minModelBytes = 1000000;

    private const string SapiScript = @"param([string]$TextFile, [string]$OutFile, [int]$Rate = 0, [string]$Voice = '', [switch]$List)
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
Add-Type -AssemblyName System.Speech
$s = New-Object System.Speech.Synthesis.SpeechSynthesizer
if ($List) {
  $s.GetInstalledVoices() | Where-Object { $_.Enabled } | ForEach-Object { $_.VoiceInfo.Name + '|' + $_.VoiceInfo.Culture.Name }
  $s.Dispose()
  exit 0
}
if ($Voice -ne '') { $s.SelectVoice($Voice) }
else {
  $tr = $s.GetInstalledVoices() | Where-Object { $_.Enabled -and $_.VoiceInfo.Culture.Name -like 'tr*' } | Select-Object -First 1
  if ($tr) { $s.SelectVoice($tr.VoiceInfo.Name) }
}
$s.Rate = $Rate
$s.SetOutputToWaveFile($OutFile)
$s.Speak([System.IO.File]::ReadAllText($TextFile, [System.Text.Encoding]::UTF8))
$s.Dispose()";

    private const int WavHeaderSkip = 12; // RIFF + boyut + WAVE
    private const int WavChunkHead = 8; // parça adı + boyut
    private const int WavFmtBitsOffset = 14;
    private const int WavPcm = 1;
    private const int WavExtensible = -2; // 0xFFFE

    private AudioSource source;
    private string tempDir;
    private string scriptPath;
    private float[] samples;
    private int speakId;
    private bool muted;
    private volatile string lastError = "";
    private readonly object procLock = new object();
    private System.Diagnostics.Process current;
    private List<VoiceInfo> sapiCache;

    public bool Active { get => settings != null && settings.Value.voiceEngine != (int)VoiceEngine.Off; }
    public bool Speaking { get => source != null && source.isPlaying; }
    public string LastError { get => lastError; }

    public bool Muted
    {
        get => muted;
        set
        {
            muted = value;
            if (value) Stop();
        }
    }

    // ağız animasyonu için o anki ses şiddeti (0-1 arası, çalmıyorsa 0)
    public float Loudness
    {
        get
        {
            if (!Speaking) return 0f;
            source.GetOutputData(samples, 0);
            float sum = 0f;
            foreach (float ss in samples) sum += ss * ss;
            return Mathf.Sqrt(sum / samples.Length);
        }
    }

    // piper klasörü bulunamazsa null
    public string PiperExe
    {
        get
        {
            string gg = Path.Combine(DuckModels.Dir("Voice"), piperFolderName, piperExeName);
            if (File.Exists(gg)) return gg;
            gg = Path.Combine(DuckModels.Dir("Voice"), piperExeName);
            return File.Exists(gg) ? gg : null;
        }
    }

    ////////////////////// unity fonksiyonları

    protected void Awake()
    {
        if (Instance == null) Instance = this;
        else
        {
            Destroy(this);
            return;
        }
        source = gameObject.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.spatialBlend = 0f;
        samples = new float[Mathf.Max(loudnessSamples, 1)];
        tempDir = Path.Combine(Application.temporaryCachePath, "duckvoice");
        Directory.CreateDirectory(tempDir);
        scriptPath = Path.Combine(Application.persistentDataPath, "duck_sapi.ps1");
        File.WriteAllText(scriptPath, SapiScript, new UTF8Encoding(true));
    }

    private void Start()
    {
        if (settings == null) settings = DuckSettings.Instance;
        if (settings == null) return;
        settings.Changed += ApplySettings;
        ApplySettings();
    }

    private void OnDestroy()
    {
        if (settings != null) settings.Changed -= ApplySettings;
        Stop();
    }

    private void ApplySettings()
    {
        source.volume = Mathf.Clamp01(settings.Value.voiceVolume / 100f);
        if (!Active) Stop();
    }

    ////////////////////// konuşma

    /// <summary>
    /// balondaki cümleyi, ayar açıksa seslendirir
    /// </summary>
    public void SpeakBubble(string text)
    {
        if (settings != null && settings.Value.speakBubbleFlag) Speak(text);
    }

    /// <summary>
    /// metni seslendirir; önceki sesi keser, sentez bitince çalar
    /// </summary>
    public async void Speak(string text)
    {
        Stop();
        if (!Active || muted) return;
        string clean = Clean(text);
        if (clean.Length == 0) return;
        int id = ++speakId;
        int engine = settings.Value.voiceEngine;
        string voice = settings.Value.voiceName ?? "";
        int rate = settings.Value.voiceRate;
        string piperExe = PiperExe;
        string cmd = settings.Value.voiceCmd ?? "";
        if (engine == (int)VoiceEngine.Http)
        {
            StartCoroutine(SpeakHttp(clean, id, settings.Value));
            return;
        }
        string wav = await Task.Run(() => Synthesize(engine, clean, voice, rate, piperExe, cmd, id));
        if (id != speakId || wav == null) return;
        AudioClip clip = ReadWav(wav);
        TryDelete(wav);
        PlayClip(clip);
    }

    // çalınabilir klip yoksa hatayı kaydeder
    private void PlayClip(AudioClip clip)
    {
        if (clip == null)
        {
            lastError = "ses dosyası okunamadı";
            return;
        }
        lastError = "";
        source.clip = clip;
        source.Play();
    }

    /// <summary>
    /// OpenAI uyumlu bir konuşma sunucusuna (genelde yerel) metni gönderir, dönen wav'ı çalar
    /// adres http ya da https olmalı; metin bu adrese gider
    /// </summary>
    private IEnumerator SpeakHttp(string text, int id, DuckSettings.Data d)
    {
        if (!System.Uri.TryCreate(d.voiceUrl, System.UriKind.Absolute, out System.Uri uri) || (uri.Scheme != "http" && uri.Scheme != "https"))
        {
            lastError = "sunucu adresi geçersiz (http://... olmalı)";
            yield break;
        }
        SpeechRequest body = new SpeechRequest { model = d.voiceModel, input = text, voice = d.voiceName, speed = Mathf.Clamp(1f + d.voiceRate * httpSpeedStep, httpSpeedMin, httpSpeedMax) };
        using (UnityWebRequest req = new UnityWebRequest(uri.AbsoluteUri, UnityWebRequest.kHttpVerbPOST))
        {
            req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(JsonUtility.ToJson(body)));
            req.downloadHandler = new DownloadHandlerBuffer();
            req.SetRequestHeader("Content-Type", "application/json");
            if (!string.IsNullOrEmpty(d.voiceKey)) req.SetRequestHeader("Authorization", "Bearer " + d.voiceKey);
            req.timeout = (int)timeoutSec;
            yield return req.SendWebRequest();
            if (id != speakId) yield break;
            if (req.result != UnityWebRequest.Result.Success)
            {
                lastError = "http hatası: " + req.error;
                yield break;
            }
            PlayClip(ReadWav(req.downloadHandler.data));
        }
    }

    public void Stop()
    {
        speakId++; // sentezi süren eski istek sonuçsuz kalsın
        if (source != null) source.Stop();
        lock (procLock)
        {
            try
            {
                if (current != null && !current.HasExited) current.Kill();
            }
            catch (Exception)
            {
            }
        }
    }

    // balonda okunmaması gereken etiket ve işaretleri atar, uzunluğu sınırlar
    private string Clean(string text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        string gg = Regex.Replace(text, "<[^>]+>", " ");
        gg = Regex.Replace(gg, @"[\*#_`~]+", "");
        gg = Regex.Replace(gg, @"\s+", " ").Trim();
        return gg.Length > maxChars ? gg.Substring(0, maxChars) : gg;
    }

    ////////////////////// sentez (arka plan iş parçacığı)

    private string Synthesize(int engine, string text, string voice, int rate, string piperExe, string cmd, int id)
    {
        string outFile = Path.Combine(tempDir, "utt_" + id + ".wav");
        try
        {
            bool ok = engine == (int)VoiceEngine.Piper ? SynthPiper(text, voice, rate, piperExe, outFile) : engine == (int)VoiceEngine.Command ? SynthCommand(text, voice, cmd, outFile) : SynthSapi(text, voice, rate, outFile);
            return ok && File.Exists(outFile) ? outFile : null;
        }
        catch (Exception e)
        {
            lastError = e.Message;
            return null;
        }
    }

    private bool SynthSapi(string text, string voice, int rate, string outFile)
    {
        string textFile = outFile + ".txt";
        File.WriteAllText(textFile, text, new UTF8Encoding(true));
        string args = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File " + Q(scriptPath) + " -TextFile " + Q(textFile) + " -OutFile " + Q(outFile) + " -Rate:" + rate;
        if (voice.Length > 0) args += " -Voice " + Q(voice);
        int code = RunProc("powershell.exe", args, tempDir, null, out string so, out string se);
        TryDelete(textFile);
        if (code == 0) return true;
        lastError = "sapi hatası: " + (se.Trim().Length > 0 ? se.Trim() : "çıkış kodu " + code);
        return false;
    }

    /// <summary>
    /// kullanıcının yazdığı komut şablonunu çalıştırır; {line} metnin kendisi (tırnaklı), {text} metin dosyası, {out} üretilecek wav, {voice} ses adı yerine geçer
    /// </summary>
    private bool SynthCommand(string text, string voice, string cmd, string outFile)
    {
        if (!SplitCommand(cmd, out string exe, out string args))
        {
            lastError = "komut boş (Ayarlar > Ses)";
            return false;
        }
        string textFile = outFile + ".txt";
        File.WriteAllText(textFile, text, new UTF8Encoding(false));
        args = args.Replace("{line}", Q(text)).Replace("{text}", Q(textFile)).Replace("{out}", Q(outFile)).Replace("{voice}", voice.Contains(" ") ? Q(voice) : voice);
        int code = RunProc(exe, args, tempDir, null, out string so, out string se);
        TryDelete(textFile);
        if (code == 0) return true;
        lastError = "komut hatası: " + (se.Trim().Length > 0 ? se.Trim() : "çıkış kodu " + code);
        return false;
    }

    // "exe argümanlar" biçimindeki komutu ayırır, exe tırnaklı olabilir
    private static bool SplitCommand(string cmd, out string exe, out string args)
    {
        exe = "";
        args = "";
        cmd = cmd == null ? "" : cmd.Trim();
        if (cmd.Length == 0) return false;
        int end = cmd[0] == '"' ? cmd.IndexOf('"', 1) : cmd.IndexOf(' ');
        if (end < 0)
        {
            exe = cmd.Trim('"');
            return true;
        }
        exe = cmd.Substring(0, end).Trim('"');
        args = cmd.Substring(end + 1).Trim();
        return true;
    }

    private bool SynthPiper(string text, string model, int rate, string exe, string outFile)
    {
        if (exe == null)
        {
            lastError = "piper.exe bulunamadı (Models/Voice/piper/)";
            return false;
        }
        if (!File.Exists(model))
        {
            lastError = "piper ses modeli seçilmedi ya da dosya yok";
            return false;
        }
        float scale = Mathf.Clamp(1f - rate * piperRateStep, piperMinScale, piperMaxScale); // hızlı konuşma = kısa length_scale
        string args = "--model " + Q(model) + " --output_file " + Q(outFile) + " --length_scale " + scale.ToString("0.00", CultureInfo.InvariantCulture);
        byte[] input = new UTF8Encoding(false).GetBytes(text + "\n");
        int code = RunProc(exe, args, Path.GetDirectoryName(exe), input, out string so, out string se);
        if (code == 0) return true;
        lastError = "piper hatası: " + (se.Trim().Length > 0 ? se.Trim() : "çıkış kodu " + code);
        return false;
    }

    /// <summary>
    /// dış süreci pencere açmadan çalıştırır, zaman aşımında öldürür; çıkış kodunu döner (zaman aşımı: -1)
    /// </summary>
    private int RunProc(string exe, string args, string workDir, byte[] stdin, out string stdout, out string stderr)
    {
        StringBuilder sbOut = new StringBuilder();
        StringBuilder sbErr = new StringBuilder();
        System.Diagnostics.ProcessStartInfo si = new System.Diagnostics.ProcessStartInfo(exe, args)
        {
            WorkingDirectory = workDir,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = stdin != null,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        int code = -1;
        using (System.Diagnostics.Process p = new System.Diagnostics.Process { StartInfo = si })
        {
            p.OutputDataReceived += (s, e) => { if (e.Data != null) sbOut.AppendLine(e.Data); };
            p.ErrorDataReceived += (s, e) => { if (e.Data != null) sbErr.AppendLine(e.Data); };
            p.Start();
            lock (procLock) current = p;
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            if (stdin != null)
            {
                p.StandardInput.BaseStream.Write(stdin, 0, stdin.Length);
                p.StandardInput.Close();
            }
            if (p.WaitForExit((int)(timeoutSec * 1000f)))
            {
                p.WaitForExit(); // okuyucuların kuyruğu boşalsın
                code = p.ExitCode;
            }
            else
            {
                try { p.Kill(); } catch (Exception) { }
                sbErr.AppendLine("zaman aşımı");
            }
            lock (procLock) current = null;
        }
        stdout = sbOut.ToString();
        stderr = sbErr.ToString();
        return code;
    }

    // yol ve ses adı boşluk içerebilir, tırnağa alınır
    private static string Q(string s) => "\"" + s.Replace("\"", "\\\"") + "\"";

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception)
        {
        }
    }

    ////////////////////// wav okuma

    /// <summary>
    /// 16 bit pcm wav dosyasını AudioClip'e çevirir (sapi ve piper bu biçimi üretir), desteklenmiyorsa null
    /// </summary>
    private AudioClip ReadWav(string path) => ReadWav(File.ReadAllBytes(path));

    private AudioClip ReadWav(byte[] b)
    {
        int pos = WavHeaderSkip;
        int channels = 0, rate = 0, bits = 0, fmt = 0, dataPos = -1, dataLen = 0;
        while (pos + WavChunkHead <= b.Length)
        {
            string id = Encoding.ASCII.GetString(b, pos, 4);
            int len = BitConverter.ToInt32(b, pos + 4);
            int body = pos + WavChunkHead;
            if (id == "fmt ")
            {
                fmt = BitConverter.ToInt16(b, body);
                channels = BitConverter.ToInt16(b, body + 2);
                rate = BitConverter.ToInt32(b, body + 4);
                bits = BitConverter.ToInt16(b, body + WavFmtBitsOffset);
            }
            else if (id == "data")
            {
                dataPos = body;
                dataLen = len < 0 || body + len > b.Length ? b.Length - body : len; // akış başlığında boyut 0xFFFFFFFF olabilir
                break;
            }
            if (len < 0) break;
            pos = body + len + (len & 1);
        }
        bool supported = (fmt == WavPcm || fmt == WavExtensible) && bits == 16 && channels > 0 && rate > 0 && dataPos >= 0;
        if (!supported) return null;
        int count = dataLen / 2;
        float[] f = new float[count];
        for (int i = 0; i < count; i++) f[i] = BitConverter.ToInt16(b, dataPos + i * 2) / 32768f;
        AudioClip clip = AudioClip.Create("duck_voice", count / channels, channels, rate, false);
        clip.SetData(f, 0);
        return clip;
    }

    ////////////////////// ses listeleri

    /// <summary>
    /// windows'ta kurulu sapi seslerini listeler (ilk çağrıda PowerShell çalışır, sonra önbellekten gelir)
    /// </summary>
    public async Task<List<VoiceInfo>> ListSapi(bool refresh = false)
    {
        if (sapiCache != null && !refresh) return sapiCache;
        string script = scriptPath;
        string dir = tempDir;
        string output = await Task.Run(() =>
        {
            RunProc("powershell.exe", "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File " + Q(script) + " -List", dir, null, out string so, out string se);
            return so;
        });
        List<VoiceInfo> list = new List<VoiceInfo>();
        foreach (string line in output.Split('\n'))
        {
            string[] part = line.Trim().Split('|');
            if (part[0].Length == 0) continue;
            list.Add(new VoiceInfo { id = part[0], name = part[0] + (part.Length > 1 ? " (" + part[1] + ")" : ""), ok = true, note = "kurulu" });
        }
        sapiCache = list;
        return list;
    }

    /// <summary>
    /// Models/Voice içindeki .onnx ses modellerini, yanındaki .onnx.json ve piper.exe ile birlikte denetleyerek listeler
    /// </summary>
    public List<VoiceInfo> ListPiper()
    {
        List<VoiceInfo> list = new List<VoiceInfo>();
        bool hasExe = PiperExe != null;
        foreach (string f in Directory.GetFiles(DuckModels.Dir("Voice"), "*.onnx"))
        {
            VoiceInfo v = new VoiceInfo { id = f, name = Path.GetFileName(f) };
            v.note = CheckPiperModel(f, hasExe);
            v.ok = v.note.StartsWith("uyumlu");
            list.Add(v);
        }
        return list;
    }

    private string CheckPiperModel(string onnx, bool hasExe)
    {
        if (!hasExe) return "piper.exe bulunamadı";
        if (new FileInfo(onnx).Length < minModelBytes) return "dosya çok küçük, bozuk olabilir";
        string json = onnx + ".json";
        if (!File.Exists(json)) return ".onnx.json yapılandırma dosyası eksik";
        try
        {
            PiperConfig c = JsonUtility.FromJson<PiperConfig>(File.ReadAllText(json));
            if (c == null || c.audio == null || c.audio.sample_rate <= 0) return "yapılandırma geçersiz";
            return "uyumlu, " + c.audio.sample_rate + " Hz" + (c.num_speakers > 1 ? ", " + c.num_speakers + " konuşmacı (ilki)" : "");
        }
        catch (Exception e)
        {
            return "yapılandırma okunamadı: " + e.Message;
        }
    }
}
