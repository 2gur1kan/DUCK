using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

/// <summary>
/// duck'ın oyun içinden değiştirilen tüm ayarları (model, kişilik, ses, konuşma) tek dosyada tutar
/// - değişince Changed olayı çalışır, dosyaya kısa bir gecikmeyle yazılır (kaydırıcı çekerken sürekli yazmasın)
/// - kişilik: ana tarif (persona) + uzunluk, ton, hitap, "vak" sıklığı seçenekleri sistem promptuna çevrilir
/// </summary>
public class DuckSettings : MonoBehaviour
{
    public static DuckSettings Instance;

    [System.Serializable]
    public class Data
    {
        // model
        public string llmPath = ""; // boş: yerleşik model
        public float temperature = .75f;
        public int maxTokens = 40;
        public int gpuLayers = -1; // -1: model yüklenirken mevcut değer korunur
        public int contextSize = 0; // 0: mevcut değer korunur

        // kişilik
        public int personaPreset = 0;
        public string persona = ""; // boş: sahnedeki sistem promptu
        public int lengthIndex = 1;
        public int toneIndex = 0;
        public int vakIndex = 1;
        public bool formalFlag = false;
        public bool memoryFlag = true; // sohbet promptuna hafızadaki bilgileri ekle

        // ses
        public int voiceEngine = 1; // 0 kapalı, 1 windows sapi, 2 piper
        public string voiceName = "";
        public int voiceRate = 0;
        public string voiceUrl = "http://127.0.0.1:8000/v1/audio/speech"; // http motoru: OpenAI uyumlu konuşma sunucusu
        public string voiceModel = "tts-1";
        public string voiceKey = "";
        public string voiceCmd = ""; // komut motoru: örn. pocket-tts-turkish generate --text {line} --voice {voice} -o {out}
        public int voiceVolume = 100;
        public bool speakBubbleFlag = true;
        public bool speakChatFlag = true;

        // görünüm (humanoid modeli olan duck için)
        public int avatarMode = 1; // 0 sprite, 1 humanoid 3D (model atanmamışsa sprite kalır)
        public string poseName = ""; // boş: veritabanındaki ilk duruş
        public bool lookFlag = true; // başı fareye çevir

        // müzik ve dans
        public int musicVolume = 60;
        public bool danceFlag = true; // müzik çalarken dans et
        public bool shuffleFlag = false;
        public int repeatMode = 1; // 0 kapalı, 1 liste, 2 tek parça
        public float manualBpm = 110f; // elle dans ve analiz yapılamayan müzik için tempo

        // sohbetten komutlar ve yüz ifadeleri
        public bool commandsFlag = true; // "müzik aç", "dans et" gibi cümleler komut sayılır
        public bool faceFlag = true; // yüz sinyallerini (duygu, düşünme, ağız) dış yüz modülüne gönder

        // bilgi tabanı
        public bool knowledgeFlag = true; // gömülü ve klasördeki bilgileri sohbette kullan
        public bool knowledgeDirectFlag = true; // kesin eşleşmede kayıttaki cevabı doğrudan ver (model gerekmez)

        // sohbet portresi
        public bool portraitFlag = true;

        // sistem
        public int perfMode = 0; // 0 otomatik, 1 yüksek sabit, 2 tasarruf sabit
        public int activeFps = 60;
        public int idleFps = 30;
        public float uiScale = 1f; // otomatik ölçeğin üstüne çarpan
        public int monitor = 0;
        public bool workAreaFlag = true; // görev çubuğunun üstünde yürü

        // ruh hali ve ihtiyaçlar
        public bool moodFlag = true;
        public bool autoPoseFlag = true; // ruh haline göre duruş seç
        public float sleepMinutes = 10f; // bilgisayarda boş kalınca uykuya dalma süresi (0 kapalı)
        public float hunger = .3f;
        public float affection = .6f;
        public float energy = 1f;
        public long moodTicks = 0;

        // kendiliğinden konuşma
        public bool talkFlag = true;
        public float talkMin = 120f;
        public float talkMax = 300f;
        public bool talkLlmFlag = false;
    }

    [System.Serializable]
    public class Preset
    {
        public string name;
        [TextArea(3, 8)] public string text;
    }

    [System.Serializable]
    public class Choice
    {
        public string label;
        public string rule; // modele giden İngilizce kural cümlesi
    }

    [Header("File")]
    [SerializeField] private string fileName = "duck_settings.json";
    [SerializeField] private float saveDelaySec = 1f;

    [Header("Persona")]
    [SerializeField] private Preset[] presets =
    {
        new Preset { name = "Sahnedeki varsayılan", text = "" },
        new Preset { name = "Neşeli ördek", text = "# ROLE & IDENTITY\nYou are Ördek, a cheerful, curious and slightly sassy duck living on your owner's desktop.\nStay in character as a duck at all times.\n\n# LANGUAGE\nSpeak only Turkish." },
        new Preset { name = "Sakin ve sıcak", text = "# ROLE & IDENTITY\nYou are Ördek, a calm, kind and comforting duck friend who lives on your owner's desktop.\nYou listen carefully and answer gently.\n\n# LANGUAGE\nSpeak only Turkish." },
        new Preset { name = "Kısa ve komik", text = "# ROLE & IDENTITY\nYou are Ördek, a witty duck who answers with short jokes and playful remarks.\nNever lecture.\n\n# LANGUAGE\nSpeak only Turkish." }
    };
    [SerializeField] private Choice[] lengthChoices =
    {
        new Choice { label = "Çok kısa", rule = "Answer with one very short sentence." },
        new Choice { label = "Kısa", rule = "Answer with one or two short sentences." },
        new Choice { label = "Orta", rule = "Answer with two or three sentences." },
        new Choice { label = "Uzun", rule = "Answer with a short paragraph." }
    };
    [SerializeField] private Choice[] toneChoices =
    {
        new Choice { label = "Neşeli", rule = "Be cheerful and playful." },
        new Choice { label = "Sakin", rule = "Be calm and warm." },
        new Choice { label = "Esprili", rule = "Be witty and a little sarcastic, never rude." },
        new Choice { label = "Ciddi", rule = "Be serious and polite." }
    };
    [SerializeField] private Choice[] vakChoices =
    {
        new Choice { label = "Hiç", rule = "Never use duck sounds." },
        new Choice { label = "Ara sıra", rule = "Use the duck sound \"vak\" only occasionally." },
        new Choice { label = "Sık", rule = "Use the duck sound \"vak\" often." }
    };
    [SerializeField, TextArea(2, 5)] private string fixedRules = "- Never write explanations or words in English.\n- Never ask how you can help; you are a friend, not an assistant.";

    private Data data = new Data();
    private string path;
    private bool dirty;
    private float saveAt;

    public Data Value { get => data; }
    public Preset[] Presets { get => presets; }
    public string[] LengthLabels { get => Labels(lengthChoices); }
    public string[] ToneLabels { get => Labels(toneChoices); }
    public string[] VakLabels { get => Labels(vakChoices); }

    // ayar değişince bağlı bileşenler kendini günceller
    public event System.Action Changed;

    ////////////////////// unity fonksiyonları

    protected void Awake()
    {
        if (Instance == null) Instance = this;
        else
        {
            Destroy(this);
            return;
        }
        path = Path.Combine(Application.persistentDataPath, fileName);
        Load();
    }

    private void Update()
    {
        if (dirty && Time.unscaledTime >= saveAt) Save();
    }

    private void OnDestroy()
    {
        if (dirty) Save();
    }

    ////////////////////// kaydet yükle

    /// <summary>
    /// ayar değiştirildikten sonra çağrılır: bileşenleri haberdar eder, dosyaya kısa gecikmeyle yazar
    /// </summary>
    public void Apply()
    {
        dirty = true;
        saveAt = Time.unscaledTime + saveDelaySec;
        Changed?.Invoke();
    }

    /// <summary>
    /// bileşenleri uyarmadan yalnızca dosyaya yazılmasını ister (sık değişen değerler için)
    /// </summary>
    public void Touch()
    {
        dirty = true;
        saveAt = Time.unscaledTime + saveDelaySec;
    }

    private void Load()
    {
        try
        {
            if (File.Exists(path)) JsonUtility.FromJsonOverwrite(File.ReadAllText(path), data);
        }
        catch (System.Exception e)
        {
            Debug.LogWarning("ayarlar okunamadı: " + e.Message);
        }
    }

    private void Save()
    {
        dirty = false;
        try
        {
            File.WriteAllText(path, JsonUtility.ToJson(data, true));
        }
        catch (System.Exception e)
        {
            Debug.LogWarning("ayarlar yazılamadı: " + e.Message);
        }
    }

    ////////////////////// prompt

    /// <summary>
    /// kişilik tarifi (boşsa sahnedeki prompt) + seçilen stil kuralları = modelin sistem promptu
    /// </summary>
    public string BuildPrompt(string scenePrompt)
    {
        string core = string.IsNullOrWhiteSpace(data.persona) ? scenePrompt : data.persona;
        StringBuilder sb = new StringBuilder(core);
        sb.Append("\n\n# STYLE (chosen by the owner)\n");
        sb.AppendLine("- " + Rule(lengthChoices, data.lengthIndex));
        sb.AppendLine("- " + Rule(toneChoices, data.toneIndex));
        sb.AppendLine("- " + Rule(vakChoices, data.vakIndex));
        sb.AppendLine(data.formalFlag ? "- Address the owner formally with \"siz\"." : "- Address the owner informally with \"sen\".");
        sb.Append(fixedRules);
        return sb.ToString();
    }

    private string Rule(Choice[] list, int index) => list[Mathf.Clamp(index, 0, list.Length - 1)].rule;

    private string[] Labels(Choice[] list)
    {
        string[] gg = new string[list.Length];
        for (int i = 0; i < list.Length; i++) gg[i] = list[i].label;
        return gg;
    }
}
