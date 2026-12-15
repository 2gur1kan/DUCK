using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// <summary>
/// yüz sinyalleri yönlendiricisi: duck'ın yüzle ilgili ne olduğunu üretir, dış yüz modülüne (IDuckFaceProvider) ya da static olaylara iletir
/// - bu sınıf yüzü çizmez, blendshape bilmez; ifadeyi dış modül kendi sistemiyle uygular
/// - duck tarafının ürettiği sinyaller: tepki duygusu (olay, komut, cevap metni), taban duygu (ruh hali), düşünme, ağız açıklığı, model hazır / kayıp
/// - sağlayıcı yoksa mutlu ve şaşkın tepkiler duck'ın kısa zıplamasına dönüşür (sprite ve modelsiz durumlar için)
/// - arayüz ve olay sözleşmesi: Docs/YUZ_ARAYUZU.md
/// </summary>
public class DuckFace : MonoBehaviour
{
    public static DuckFace Instance;

    // sağlayıcı yazmadan abone olmak isteyen ara modül için aynı sinyaller (ana iş parçacığı)
    public static event Action<GameObject> ModelReady;
    public static event Action ModelLost;
    public static event Action<DuckEmotion, float, float> EmotionPlayed; // duygu, yoğunluk, süre (sn)
    public static event Action<DuckEmotion, float> BaseEmotionChanged; // duygu, yoğunluk
    public static event Action<bool> ThinkingChanged;
    public static event Action<float, bool> MouthChanged; // açıklık 0-1, konuşuyor mu

    [Header("Req :")]
    [SerializeField] private DuckAvatar avatar; // boşsa sahnede aranır

    [Header("Signals")]
    [SerializeField] private float defaultHold = 3f; // süre verilmeyen tepkilerin süresi
    [SerializeField, Range(0f, 1f)] private float moodIntensity = .5f; // ruh halinden gelen taban duygunun gücü
    [SerializeField] private float mouthGain = 4f; // ses şiddetini ağız açıklığına ölçekler
    [SerializeField] private float flapHz = 7f; // sesi yokken konuşma taklidi hızı
    [SerializeField] private float flapAmount = .5f;
    [SerializeField] private float mouthEpsilon = .01f; // bundan küçük açıklık farkı bildirilmez
    [SerializeField] private float rescanSec = 5f; // sahnedeki yeni sağlayıcıları arama aralığı

    private static readonly string[] happyWords = { "harika", "super", "mutlu", "sevindim", "sevindik", "tesekkur", "haha", "hehe", "yasasin", "bravo", "aferin", "muhtesem", "memnun", ":)", ":d", "😊", "😄", "🙂" };
    private static readonly string[] sadWords = { "uzgun", "uzuldum", "maalesef", "uzucu", "ne yazik", "uzulme", ":(", "😢", "😞" };
    private static readonly string[] angryWords = { "kizgin", "sinir", "kizdim", "ofke", "rezil", "yeter artik", "😠" };
    private static readonly string[] surprisedWords = { "vay", "inanilmaz", "saskin", "sasirdim", "oha", "yok artik", "!?", "😮" };
    private static readonly string[] thinkingWords = { "hmm", "dusun", "galiba", "sanirim", "belki" };

    private readonly List<IDuckFaceProvider> providers = new List<IDuckFaceProvider>();
    private readonly HashSet<string> warned = new HashSet<string>();
    private DuckSettings settings;
    private GameObject bound;
    private DuckEmotion current = DuckEmotion.Neutral;
    private DuckEmotion baseEmotion = DuckEmotion.Neutral;
    private float baseIntensity;
    private bool thinking;
    private bool wasOn = true;
    private float talkUntil;
    private float nextScan;
    private float lastMouth;
    private bool lastSpeaking;

    // son bildirilen duygu (tanılama ve ayar ekranı için)
    public DuckEmotion Current { get => current; }
    public bool HasProvider { get => providers.Count > 0; }

    ////////////////////// unity fonksiyonları

    protected void Awake()
    {
        if (Instance == null) Instance = this;
        else Destroy(this);
    }

    private void Start()
    {
        settings = DuckSettings.Instance;
        if (avatar == null) avatar = FindFirstObjectByType<DuckAvatar>();
        Rescan();
    }

    private void Update()
    {
        if (Time.unscaledTime >= nextScan) Rescan();
        SyncModel();
        bool on = settings == null || settings.Value.faceFlag;
        if (!on)
        {
            if (wasOn) Silence();
            wasOn = false;
            return;
        }
        wasOn = true;
        SyncBase();
        SendMouth();
    }

    ////////////////////// sağlayıcılar

    /// <summary>
    /// dış yüz modülünü kaydeder; model zaten kuruluysa hemen OnModelReady çağrılır
    /// </summary>
    public void Register(IDuckFaceProvider p)
    {
        if (p == null || providers.Contains(p)) return;
        providers.Add(p);
        if (bound != null) Safe(p, x => x.OnModelReady(bound));
    }

    public void Unregister(IDuckFaceProvider p) => providers.Remove(p);

    // sahnedeki IDuckFaceProvider uygulayan bileşenleri bulup kaydeder, yok olanları listeden atar
    private void Rescan()
    {
        nextScan = Time.unscaledTime + rescanSec;
        providers.RemoveAll(p => p is UnityEngine.Object o && o == null);
        foreach (MonoBehaviour mb in FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None))
        {
            if (mb is IDuckFaceProvider p) Register(p);
        }
    }

    // bir sağlayıcının hatası duck'ı ve diğer sağlayıcıları etkilemez, aynı hata bir kez uyarılır
    private void Safe(IDuckFaceProvider p, Action<IDuckFaceProvider> call)
    {
        try
        {
            call(p);
        }
        catch (Exception e)
        {
            string key = p.GetType().Name + ":" + e.GetType().Name;
            if (warned.Add(key)) Debug.LogWarning("yüz sağlayıcısı hata verdi (" + p.GetType().Name + "): " + e.Message);
        }
    }

    private void Each(Action<IDuckFaceProvider> call)
    {
        foreach (IDuckFaceProvider p in providers.ToList()) Safe(p, call);
    }

    ////////////////////// model

    // avatar modeli kurulunca / kalkınca sağlayıcılara ve olaya bildirir
    private void SyncModel()
    {
        GameObject m = avatar != null ? avatar.Model : null;
        if (m == bound) return;
        if (bound != null)
        {
            Each(p => p.OnModelLost());
            ModelLost?.Invoke();
        }
        bound = m;
        if (m == null) return;
        Each(p => p.OnModelReady(m));
        ModelReady?.Invoke(m);
    }

    ////////////////////// duygu sinyalleri

    /// <summary>
    /// kısa süreli duygu tepkisi; sağlayıcı ve dinleyici yoksa mutlu / şaşkın tepkiler avatar'ın zıplamasına dönüşür
    /// </summary>
    public void React(DuckEmotion emotion, float hold = -1f, float intensity = 1f)
    {
        bool on = settings == null || settings.Value.faceFlag;
        if (!on || emotion == DuckEmotion.Neutral) return;
        float sec = hold < 0f ? defaultHold : hold;
        current = emotion;
        Each(p => p.PlayEmotion(emotion, intensity, sec));
        EmotionPlayed?.Invoke(emotion, intensity, sec);
        bool bounce = emotion == DuckEmotion.Happy || emotion == DuckEmotion.Surprised;
        if (providers.Count == 0 && EmotionPlayed == null && bounce && avatar != null) avatar.Poke();
    }

    // cevap beklerken düşünme yüzü (yalnızca değişince bildirilir)
    public void Thinking(bool on)
    {
        if (on == thinking) return;
        thinking = on;
        Each(p => p.SetThinking(on));
        ThinkingChanged?.Invoke(on);
    }

    // ses yokken konuşma taklidi (cevap uzunluğuna göre süre)
    public void Talk(float seconds) => talkUntil = Mathf.Max(talkUntil, Time.time + seconds);

    /// <summary>
    /// metindeki kelimelerden / ifadelerden duyguyu kestirir, belirgin bir şey yoksa Neutral
    /// </summary>
    public static DuckEmotion Detect(string text)
    {
        string f = DuckKnowledge.Fold(text ?? "");
        int[] score =
        {
            0,
            happyWords.Count(w => f.Contains(w)),
            sadWords.Count(w => f.Contains(w)),
            angryWords.Count(w => f.Contains(w)),
            surprisedWords.Count(w => f.Contains(w)),
            0,
            thinkingWords.Count(w => f.Contains(w))
        };
        int best = 0;
        for (int i = 1; i < score.Length; i++) if (score[i] > score[best]) best = i;
        return score[best] == 0 ? DuckEmotion.Neutral : (DuckEmotion)best;
    }

    // ruh halinden taban duygu: değişince bir kez bildirilir
    private void SyncBase()
    {
        DuckMood m = DuckMood.Instance;
        DuckEmotion e = DuckEmotion.Neutral;
        if (m != null)
        {
            if (m.Sleeping || m.Current == DuckMood.Mood.Sleepy) e = DuckEmotion.Sleepy;
            else if (m.Current == DuckMood.Mood.Happy) e = DuckEmotion.Happy;
            else if (m.Current == DuckMood.Mood.Sad || m.Current == DuckMood.Mood.Hungry) e = DuckEmotion.Sad;
        }
        float k = e == DuckEmotion.Sleepy ? 1f : moodIntensity;
        if (e == baseEmotion && Mathf.Approximately(k, baseIntensity)) return;
        baseEmotion = e;
        baseIntensity = k;
        Each(p => p.SetBaseEmotion(e, k));
        BaseEmotionChanged?.Invoke(e, k);
    }

    ////////////////////// ağız

    /// <summary>
    /// ağız açıklığı: konuşma sesi çalıyorsa sesin şiddetinden, sesi yoksa Talk süresince yapay açılıp kapanmadan
    /// konuşma sürerken değişince, bitince bir kez (0, false) bildirilir
    /// </summary>
    private void SendMouth()
    {
        DuckVoice v = DuckVoice.Instance;
        float voice = v != null ? v.Loudness * mouthGain : 0f;
        bool flapOn = Time.time < talkUntil;
        float flap = flapOn ? Mathf.Abs(Mathf.Sin(Time.time * flapHz * Mathf.PI)) * flapAmount : 0f;
        float level = Mathf.Clamp01(Mathf.Max(voice, flap));
        bool speaking = (v != null && v.Speaking) || flapOn;
        if (Mathf.Abs(level - lastMouth) < mouthEpsilon && speaking == lastSpeaking) return;
        lastMouth = level;
        lastSpeaking = speaking;
        Each(p => p.SetMouth(level, speaking));
        MouthChanged?.Invoke(level, speaking);
    }

    // ifadeler kapatılınca her şey nötre ve sessize döner
    private void Silence()
    {
        Each(p => p.SetBaseEmotion(DuckEmotion.Neutral, 0f));
        Each(p => p.SetThinking(false));
        Each(p => p.SetMouth(0f, false));
        BaseEmotionChanged?.Invoke(DuckEmotion.Neutral, 0f);
        ThinkingChanged?.Invoke(false);
        MouthChanged?.Invoke(0f, false);
        baseEmotion = DuckEmotion.Neutral;
        baseIntensity = 0f;
        thinking = false;
        lastMouth = 0f;
        lastSpeaking = false;
    }

    public string Summary() => providers.Count + " sağlayıcı, son duygu: " + current;
}
