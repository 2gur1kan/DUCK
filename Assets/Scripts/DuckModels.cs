using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;
using LLMUnity;

/// <summary>
/// model dosyalarını bulur, uyumluluğunu denetler ve çalışırken modeli değiştirir
/// - dosyalar oyunun yanındaki Models/LLM (gguf) ve Models/Voice klasörlerine bırakılır, build'e gömülü olması gerekmez
/// - değiştirme: yeni bir LLM bileşeni kurulur, hazır olunca sohbet ajanı ona bağlanır, eskisi yok edilir
///   (yeni model açılamazsa eskisi çalışmaya devam eder)
/// </summary>
public class DuckModels : MonoBehaviour
{
    public static DuckModels Instance;

    public class Info
    {
        public string path = ""; // yerleşik modelde boş
        public string name = "";
        public bool builtin;
        public bool ok; // sohbet için kullanılabilir
        public bool known; // mimari bilinen listede
        public string arch = "";
        public int ctx;
        public long mb;
        public string note = "";
    }

    [Header("Req :")]
    [SerializeField] private ChatInterface chat; // ajan buradan alınır

    [Header("Models")]
    [SerializeField] private string[] knownArchs = { "llama", "qwen2", "qwen3", "gemma", "gemma2", "gemma3", "phi3", "smollm3", "granite", "olmo2" };
    [SerializeField] private string[] blockedArchs = { "bert", "nomic-bert", "jina-bert-v2", "t5", "t5encoder", "gemma-embedding", "clip" }; // sohbet modeli olmayanlar
    [SerializeField] private float swapTimeoutSec = 20f; // ajanın yeni modele bağlanması için bekleme sınırı
    [SerializeField] private int settleFrames = 10; // bağlandıktan sonra ajanın geçmiş kurulumunu bitirmesi için bekleme

    private const string RootName = "Models";
    private const string GgufMagic = "GGUF";
    private const string SwapName = "DuckLLM";

    private string builtinModel = "";
    private string currentPath = ""; // "" yerleşik
    private string status = "";
    private bool loadingFlag;

    public bool Loading { get => loadingFlag; }
    public string Status { get => status; }
    public string CurrentPath { get => currentPath; }

    // model değişince sohbet geçmişini yeniden kurmak, panel yenilemek için
    public event Action Changed;

    /// <summary>
    /// oyunun yanındaki Models klasörü (editörde proje kökü), yoksa oluşturur
    /// </summary>
    public static string Dir(string sub = "")
    {
        string gg = Path.GetFullPath(Path.Combine(Application.dataPath, "..", RootName, sub));
        Directory.CreateDirectory(gg);
        return gg;
    }

    ////////////////////// unity fonksiyonları

    protected void Awake()
    {
        if (Instance == null) Instance = this;
        else Destroy(this);
    }

    private void Start()
    {
        if (chat == null) chat = FindFirstObjectByType<ChatInterface>();
        WriteReadme(Dir("LLM"), "Buraya .gguf model dosyalarını bırak, oyunda Ayarlar > Model sekmesinden seç ve yükle.\nSohbet modeli olmalı (embedding modelleri çalışmaz). Parçalı dosyalarda yalnızca 00001 dosyasını seç.");
        WriteReadme(Dir("Music"), "Buraya mp3, wav ya da ogg müzik dosyalarını bırak (alt klasörler de taranır). Duck'ın sağ tık menüsünden Müzik çalar'ı aç; çalarken duck dans eder.");
        WriteReadme(Dir("Voice"), "SAPI: dosya gerekmez, Windows'un kurulu sesleri kullanılır.\nPiper: piper klasörünü (piper.exe, espeak-ng-data ...) buraya 'piper' adıyla koy, ses modelini (.onnx) ve yanındaki .onnx.json dosyasını bu klasöre bırak.");
        _ = StartupLoad();
    }

    private void WriteReadme(string dir, string text)
    {
        string gg = Path.Combine(dir, "OKU.txt");
        if (!File.Exists(gg)) File.WriteAllText(gg, text, new UTF8Encoding(true));
    }

    /// <summary>
    /// ilk model hazır (ya da açılamamış) olunca: kayıtlı harici model varsa ona geçer;
    /// yerleşik model hiç açılamadıysa (dosya bulunamadı vb.) kurtarma dener
    /// </summary>
    private async Task StartupLoad()
    {
        while (chat == null || chat.Agent == null || chat.Agent.llm == null) await Task.Yield();
        LLM llm = chat.Agent.llm;
        while (!llm.started && !llm.failed) await Task.Yield();
        builtinModel = llm.model;
        bool broken = llm.failed;
        DuckSettings s = DuckSettings.Instance;
        string want = s != null ? s.Value.llmPath : "";
        if (!string.IsNullOrEmpty(want) && File.Exists(want) && await Load(want)) return;
        if (!string.IsNullOrEmpty(want) && s != null)
        {
            SetStatus("Kayıtlı model açılamadı, yerleşik model kullanılıyor");
            s.Value.llmPath = "";
            s.Apply();
        }
        if (broken) await Recover();
    }

    /// <summary>
    /// yerleşik model açılamadıysa aynı adlı dosyayı bilinen konumlarda, yoksa Models/LLM içindeki ilk uyumlu gguf'u yükler
    /// </summary>
    private async Task Recover()
    {
        string found = FindModel(Path.GetFileName(builtinModel));
        if (found == null)
        {
            SetStatus("Model bulunamadı: " + builtinModel + ". Models/LLM klasörüne bir .gguf koy ve Ayarlar > Model'den seç");
            return;
        }
        SetStatus("Yerleşik model açılamadı, bulundu: " + found);
        await Load(found);
    }

    // proje içindeki olası StreamingAssets konumları (taşınmış klasörler dahil)
    private string[] StreamingDirs() => new[]
    {
        Path.Combine(Application.dataPath, "StreamingAssets"),
        Path.Combine(Application.dataPath, "Ai Agent", "StreamingAssets")
    };

    private string FindModel(string name)
    {
        List<string> dirs = new List<string>(StreamingDirs());
        dirs.Add(Dir("LLM"));
        foreach (string dir in dirs)
        {
            string gg = Path.Combine(dir, name);
            if (name.Length > 0 && File.Exists(gg)) return gg;
        }
        foreach (string dir in dirs)
        {
            if (!Directory.Exists(dir)) continue;
            foreach (string f in Directory.GetFiles(dir, "*.gguf")) if (Inspect(f).ok) return f;
        }
        return null;
    }

    ////////////////////// tarama ve denetim

    /// <summary>
    /// yerleşik model + Models/LLM içindeki gguf dosyaları, her biri denetlenmiş olarak
    /// </summary>
    public List<Info> ScanLlm()
    {
        List<Info> list = new List<Info>();
        if (!string.IsNullOrEmpty(builtinModel))
        {
            Info b = Inspect(LLM.GetLLMManagerAssetRuntime(builtinModel));
            b.builtin = true;
            b.path = "";
            b.name = Path.GetFileName(builtinModel);
            list.Add(b);
        }
        foreach (string f in Directory.GetFiles(Dir("LLM"), "*.gguf")) list.Add(Inspect(f));
        foreach (string dir in StreamingDirs())
        {
            if (!Directory.Exists(dir)) continue;
            foreach (string f in Directory.GetFiles(dir, "*.gguf")) if (!list.Exists(ii => ii.path == f)) list.Add(Inspect(f));
        }
        return list;
    }

    /// <summary>
    /// gguf başlığını okuyup mimari, bağlam uzunluğu ve uyumluluğu çıkarır; dosyanın tamamını belleğe almaz
    /// </summary>
    public Info Inspect(string path)
    {
        Info i = new Info { path = path, name = Path.GetFileName(path) };
        try
        {
            FileInfo fi = new FileInfo(path);
            if (!fi.Exists)
            {
                i.note = "dosya yok";
                return i;
            }
            i.mb = fi.Length >> 20;
            if (!HasMagic(path))
            {
                i.note = "GGUF dosyası değil";
                return i;
            }
            if (IsLaterShard(i.name))
            {
                i.note = "parçalı dosyanın ilk parçası değil";
                return i;
            }
            GGUFReader r = new GGUFReader(path);
            i.arch = r.GetStringField("general.architecture") ?? "";
            if (i.arch.Length == 0)
            {
                i.note = "mimari okunamadı";
                return i;
            }
            i.ctx = r.GetIntField(i.arch + ".context_length");
            if (Array.IndexOf(blockedArchs, i.arch) >= 0)
            {
                i.note = "sohbet modeli değil (" + i.arch + ")";
                return i;
            }
            i.ok = true;
            i.known = Array.IndexOf(knownArchs, i.arch) >= 0;
            i.note = i.known ? "uyumlu" : "mimari listede yok, denenebilir";
        }
        catch (Exception e)
        {
            i.note = "okunamadı: " + e.Message;
        }
        return i;
    }

    private bool HasMagic(string path)
    {
        byte[] gg = new byte[GgufMagic.Length];
        using (FileStream fs = File.OpenRead(path)) return fs.Read(gg, 0, gg.Length) == gg.Length && Encoding.ASCII.GetString(gg) == GgufMagic;
    }

    // "-00002-of-00004.gguf" gibi ilk olmayan parçalar tek başına açılmaz
    private bool IsLaterShard(string name)
    {
        System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(name, @"-(\d+)-of-\d+\.gguf$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return m.Success && int.Parse(m.Groups[1].Value) > 1;
    }

    ////////////////////// model değiştirme

    /// <summary>
    /// path boşsa yerleşik modeli yükler; başarılıysa true döner
    /// sohbet cevap beklerken ya da zaten yükleme sürerken reddeder
    /// </summary>
    public async Task<bool> Load(string path)
    {
        LLMAgent agent = chat != null ? chat.Agent : null;
        if (agent == null || loadingFlag || chat.Busy) return false;
        string target = string.IsNullOrEmpty(path) ? builtinModel : path;
        Info info = Inspect(string.IsNullOrEmpty(path) ? LLM.GetLLMManagerAssetRuntime(target) : path);
        if (!info.ok)
        {
            SetStatus("Yüklenemedi: " + info.note);
            return false;
        }
        loadingFlag = true;
        SetStatus("Yükleniyor: " + info.name + " ...");
        LLM fresh = null;
        try
        {
            fresh = CreateLlm(agent, target, info);
            await fresh.WaitUntilReady(); // açılamazsa istisna atar, eski model dokunulmadan kalır
            await Swap(agent, fresh);
            currentPath = path ?? "";
            SetStatus("Hazır: " + info.name);
            loadingFlag = false;
            Changed?.Invoke();
            return true;
        }
        catch (Exception e)
        {
            if (fresh != null) Destroy(fresh.gameObject);
            SetStatus("Yüklenemedi: " + e.Message);
        }
        loadingFlag = false;
        Changed?.Invoke();
        return false;
    }

    /// <summary>
    /// eski LLM'in ayarlarını (iş parçacığı, katman, bağlam...) kopyalayan, henüz başlamamış yeni LLM kurar
    /// nesne pasif kurulur, ajan kaydedilir, sonra etkinleştirilince servis başlar
    /// </summary>
    private LLM CreateLlm(LLMAgent agent, string model, Info info)
    {
        LLM old = agent.llm;
        DuckSettings.Data d = DuckSettings.Instance != null ? DuckSettings.Instance.Value : new DuckSettings.Data();
        GameObject go = new GameObject(SwapName);
        go.SetActive(false);
        LLM gg = go.AddComponent<LLM>();
        gg.dontDestroyOnLoad = false;
        gg.numThreads = old.numThreads;
        gg.batchSize = old.batchSize;
        gg.flashAttention = old.flashAttention;
        gg.parallelPrompts = old.parallelPrompts;
        gg.numGPULayers = d.gpuLayers >= 0 ? d.gpuLayers : old.numGPULayers;
        gg.model = model;
        int ctx = d.contextSize > 0 ? d.contextSize : old.contextSize;
        gg.contextSize = info.ctx > 0 && ctx > info.ctx ? info.ctx : ctx; // modelin eğitildiği bağlamı aşmasın
        gg.Register(agent); // slot sayısı servis kurulurken hesaplanır
        go.SetActive(true);
        return gg;
    }

    // ajanı yeni LLM'e bağlar, kurulum bitince eski LLM'i yok eder
    private async Task Swap(LLMAgent agent, LLM fresh)
    {
        LLM old = agent.llm;
        object before = agent.llmAgent;
        bool kick = before == null; // ajan hiç kurulmadıysa (ilk model açılamadı) başlangıç kurulumu elle çalıştırılır
        agent.llm = fresh;
        if (kick) agent.Start();
        float limit = Time.realtimeSinceStartup + swapTimeoutSec;
        while (agent.llmAgent == before && Time.realtimeSinceStartup < limit) await Task.Yield();
        if (agent.llmAgent == before) throw new Exception("ajan yeni modele bağlanamadı");
        for (int i = 0; i < settleFrames; i++) await Task.Yield();
        if (old == null) return;
        if (old.gameObject.name == SwapName) Destroy(old.gameObject);
        else Destroy(old);
    }

    private void SetStatus(string text)
    {
        status = text;
        Changed?.Invoke();
    }
}
