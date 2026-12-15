using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using LLMUnity;

/// <summary>
/// tanılama: unity günlüğünü duck.log dosyasına yazar ve ayarlardaki Tanılama sekmesi için durum raporu üretir
/// - uyarı, hata ve istisnalar yığın izleriyle birlikte dosyaya gider, son hatalar bellekte de tutulur
/// - dosya büyüyünce bir önceki oturum duck.log.1 olarak saklanır, eskisi silinir
/// - rapor sistem, yollar, LLM, ses, müzik, hafıza ve pencere durumunu tek metinde toplar (panoya kopyalanabilir)
/// </summary>
public class DuckDiagnostics : MonoBehaviour
{
    public static DuckDiagnostics Instance;

    [Header("Log")]
    [SerializeField] private string logName = "duck.log";
    [SerializeField] private int maxLogKb = 1024;
    [SerializeField] private int keepErrors = 30;
    [SerializeField] private float flushSec = 2f;

    private readonly object gate = new object();
    private readonly StringBuilder pending = new StringBuilder();
    private readonly List<string> errors = new List<string>();
    private string logPath;
    private float nextFlush;
    private float fps = 60f;
    private float fpsSmooth = .1f; // kare süresi ortalamasının yumuşatma katsayısı
    private ChatInterface chat;

    public string LogPath { get => logPath; }
    public float Fps { get => fps; }

    ////////////////////// unity fonksiyonları

    protected void Awake()
    {
        if (Instance == null) Instance = this;
        else
        {
            Destroy(this);
            return;
        }
        logPath = Path.Combine(Application.persistentDataPath, logName);
        Rotate();
        Application.logMessageReceivedThreaded += OnLog;
        Write("--- DUCK başladı " + System.DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  sürüm " + Application.version + "  unity " + Application.unityVersion + " ---\n");
    }

    private void Update()
    {
        fps = Mathf.Lerp(fps, 1f / Mathf.Max(Time.unscaledDeltaTime, Mathf.Epsilon), fpsSmooth);
        if (Time.unscaledTime >= nextFlush) Flush();
    }

    private void OnDestroy()
    {
        Application.logMessageReceivedThreaded -= OnLog;
        Flush();
    }

    private void OnApplicationQuit() => Flush();

    ////////////////////// günlük

    // dosya sınırı aşıldıysa eski oturumu .1 olarak sakla
    private void Rotate()
    {
        try
        {
            FileInfo fi = new FileInfo(logPath);
            if (!fi.Exists || fi.Length < maxLogKb * 1024L) return;
            string old = logPath + ".1";
            if (File.Exists(old)) File.Delete(old);
            File.Move(logPath, old);
        }
        catch (System.Exception)
        {
        }
    }

    // iş parçacığından da çağrılabilir; yalnızca kuyruğa ekler
    private void OnLog(string condition, string stack, LogType type)
    {
        bool bad = type == LogType.Error || type == LogType.Exception || type == LogType.Assert;
        string line = "[" + System.DateTime.Now.ToString("HH:mm:ss") + "] " + type + ": " + condition;
        lock (gate)
        {
            pending.AppendLine(line);
            if (bad && !string.IsNullOrEmpty(stack)) pending.AppendLine(stack);
            if (!bad && type != LogType.Warning) return;
            errors.Add(line);
            if (errors.Count > keepErrors) errors.RemoveAt(0);
        }
    }

    private void Write(string text)
    {
        lock (gate) pending.Append(text);
    }

    private void Flush()
    {
        nextFlush = Time.unscaledTime + flushSec;
        string text;
        lock (gate)
        {
            if (pending.Length == 0) return;
            text = pending.ToString();
            pending.Clear();
        }
        try
        {
            File.AppendAllText(logPath, text, new UTF8Encoding(false));
        }
        catch (System.Exception)
        {
        }
    }

    public List<string> RecentErrors()
    {
        lock (gate) return new List<string>(errors);
    }

    ////////////////////// rapor

    /// <summary>
    /// ayarlardaki Tanılama sekmesinin gösterdiği ve panoya kopyalanan metin
    /// </summary>
    public string Report()
    {
        StringBuilder sb = new StringBuilder();
        sb.AppendLine("DUCK tanılama raporu");
        sb.AppendLine("Sürüm " + Application.version + "   Unity " + Application.unityVersion + "   çalışma " + (int)Time.realtimeSinceStartup + " sn");
        sb.AppendLine("Sistem: " + SystemInfo.operatingSystem);
        sb.AppendLine("CPU: " + SystemInfo.processorType + " (" + SystemInfo.processorCount + " iş parçacığı)   RAM: " + SystemInfo.systemMemorySize + " MB");
        sb.AppendLine("GPU: " + SystemInfo.graphicsDeviceName + " (" + SystemInfo.graphicsDeviceType + ")   VRAM: " + SystemInfo.graphicsMemorySize + " MB");
        sb.AppendLine("Ekran: " + Screen.width + "x" + Screen.height + "   FPS: " + fps.ToString("0") + "   hedef: " + Application.targetFrameRate);
        sb.AppendLine();
        AppendPaths(sb);
        AppendLlm(sb);
        AppendVoice(sb);
        AppendMisc(sb);
        List<string> errs = RecentErrors();
        sb.AppendLine();
        sb.AppendLine("Son uyarı ve hatalar (" + errs.Count + "):");
        for (int i = Mathf.Max(0, errs.Count - 8); i < errs.Count; i++) sb.AppendLine("  " + errs[i]);
        return sb.ToString();
    }

    private void AppendPaths(StringBuilder sb)
    {
        sb.AppendLine("Yollar:");
        sb.AppendLine("  Veri: " + Warn(Application.persistentDataPath));
        sb.AppendLine("  Models: " + Warn(DuckModels.Dir()));
        sb.AppendLine("  Log: " + logPath);
    }

    // yerel kütüphaneler bazen ASCII dışı karakterli yollarda sorun çıkarır
    private string Warn(string path)
    {
        foreach (char c in path) if (c > 127) return path + "   (UYARI: ASCII dışı karakter var)";
        return path;
    }

    private void AppendLlm(StringBuilder sb)
    {
        if (chat == null) chat = FindFirstObjectByType<ChatInterface>();
        LLM llm = chat != null && chat.Agent != null ? chat.Agent.llm : null;
        sb.AppendLine("LLM: " + (llm == null ? "yok" : llm.failed ? "AÇILAMADI" : llm.started ? "hazır" : "yükleniyor"));
        if (llm != null) sb.AppendLine("  model: " + llm.model + "   bağlam: " + llm.contextSize + "   GPU katmanı: " + llm.numGPULayers);
        if (DuckModels.Instance != null && DuckModels.Instance.Status.Length > 0) sb.AppendLine("  durum: " + DuckModels.Instance.Status);
    }

    private void AppendVoice(StringBuilder sb)
    {
        DuckVoice v = DuckVoice.Instance;
        if (v == null)
        {
            sb.AppendLine("Ses: sistem yok");
            return;
        }
        sb.AppendLine("Ses: " + (v.Active ? "açık" : "kapalı") + "   piper.exe: " + (v.PiperExe != null ? "var" : "yok") + (v.LastError.Length > 0 ? "   son hata: " + v.LastError : ""));
    }

    private void AppendMisc(StringBuilder sb)
    {
        DuckMusic m = DuckMusic.Instance;
        if (m != null) sb.AppendLine("Müzik: " + m.Tracks.Count + " parça   " + (m.Playing ? "çalıyor" : "durdu") + "   " + m.Bpm.ToString("0") + " bpm" + (m.Error.Length > 0 ? "   hata: " + m.Error : ""));
        DuckFace fc = DuckFace.Instance;
        if (fc != null) sb.AppendLine("Yüz: " + fc.Summary());
        DuckKnowledge kb = DuckKnowledge.Instance;
        if (kb != null) sb.AppendLine("Bilgi tabanı: " + kb.BuiltinCount + " yerleşik, " + kb.UserCount + " klasörden kayıt");
        DuckMood mood = DuckMood.Instance;
        if (mood != null) sb.AppendLine("Ruh hali: " + mood.Current + "   açlık " + mood.Hunger.ToString("0.00") + "   sevgi " + mood.Affection.ToString("0.00") + "   enerji " + mood.Energy.ToString("0.00") + (mood.Sleeping ? "   (uyuyor)" : ""));
        Kirurobo.UniWindowController uw = Kirurobo.UniWindowController.current;
        if (uw != null) sb.AppendLine("Pencere: şeffaf " + uw.isTransparent + "   tıklama geçirme " + uw.isClickThrough + "   üstte " + uw.isTopmost);
        DuckScreen s = DuckScreen.Instance;
        if (s != null) sb.AppendLine("Ekran alanı: " + s.WorkRect + "   monitör sayısı: " + s.MonitorCount);
    }
}
