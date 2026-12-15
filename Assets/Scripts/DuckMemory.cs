using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;

/// <summary>
/// duck'ın kullanıcı hakkındaki hafızası: sevdiği / sevmediği şeyleri yazılardan toplar,
/// kendiliğinden ve istenince bunlar hakkında konuşur, sohbet promptuna ekler
/// - her şey yalnızca bu bilgisayardaki json dosyasında durur, ağa gitmez
/// - ayıklama kural tabanlıdır (küçük modeller bu işte güvenilmez), llm sadece konuşmayı süslemek için
/// </summary>
public class DuckMemory : MonoBehaviour
{
    [System.Serializable]
    public class Fact
    {
        public string text;
        public bool like;
        public int count = 1; // kaç kez söylendi
        public long learnedTicks;
        public long spokenTicks; // duck bunu en son ne zaman konuştu
    }

    [System.Serializable]
    public class Store
    {
        public List<Fact> facts = new List<Fact>();
    }

    [Header("Req :")]
    [SerializeField] private ChatInterface chat;
    [SerializeField] private CController duck;

    [Header("Memory")]
    [SerializeField] private string fileName = "duck_memory.json";
    [SerializeField] private int maxFacts = 60;
    [SerializeField] private int maxObjWords = 6; // nesne cümlesinin son kaç sözcüğü tutulur
    [SerializeField] private int sameMinLen = 4; // iki ifadeyi aynı saymak için en kısa uzunluk
    [SerializeField] private int sameDiffMax = 4; // ... ve en fazla uzunluk farkı
    [SerializeField] private int promptFactCount = 8;
    [SerializeField] private int recallCount = 3;

    [Header("Talk")]
    [SerializeField] private bool talkFlag = true; // kendiliğinden konuşma
    [SerializeField] private float talkIntervalMin = 120f;
    [SerializeField] private float talkIntervalMax = 300f;
    [SerializeField] private float retrySec = 20f; // meşgulse tekrar deneme
    [SerializeField, Range(0f, 1f)] private float factTalkChance = .7f;
    [SerializeField] private int pickPool = 3; // en uzun süredir konuşulmayan kaç bilgi arasından seçilir
    [SerializeField] private bool useLlmFlag = false; // true: cümleyi llm kurar, olmazsa şablona düşer

    [Header("Lines")]
    [SerializeField] private string likeLine = "Bir ara şunu sevdiğini söylemiştin: \"{0}\". Hâlâ öyle mi vak?";
    [SerializeField] private string dislikeLine = "Şunu sevmediğini söylemiştin: \"{0}\". Fikrin değişti mi?";
    [SerializeField] private string llmLikeQuery = "Kullanıcı daha önce şunu sevdiğini söylemişti: \"{0}\". Bununla ilgili tek cümlelik, kısa ve sevimli bir soru sor.";
    [SerializeField] private string llmDislikeQuery = "Kullanıcı daha önce şunu sevmediğini söylemişti: \"{0}\". Fikrinin değişip değişmediğini tek cümleyle, nazikçe sor.";
    [SerializeField] private string recallLikeFormat = "Şunları sevdiğini biliyorum: {0}.";
    [SerializeField] private string recallDislikeFormat = "Şunları sevmediğini de biliyorum: {0}.";
    [SerializeField] private string noMemoryLine = "Seni daha tanımıyorum. Neleri sevdiğini anlatır mısın vak?";
    [SerializeField] private string[] questionLines =
    {
        "En sevdiğin yemek ne?",
        "Neleri sevmezsin? Bana da söyle vak!",
        "Bugün seni mutlu eden bir şey oldu mu?",
        "Hangi müzikleri seversin?",
        "Hiç sevmediğin bir şey var mı? Merak ettim."
    };

    private static readonly CultureInfo tr = new CultureInfo("tr-TR");
    private static readonly Regex clauseRx = new Regex(@"[,;\n]|\s(?:ama|fakat|ancak|lakin)\s", RegexOptions.Compiled);
    private static readonly Regex negRx = new Regex(@"^(?<obj>.+?)\s+(?:(?:hiç|asla|pek|çok|gerçekten|aslında|hiç de)\s+)*(?:sevmiyorum|sevmem|nefret ediyorum|nefret ederim|hoşlanmıyorum|hoşlanmam|beğenmiyorum|beğenmem|bayılmıyorum|çekemem|sinir oluyorum|hoşuma gitmiyor|hoşuma gitmez|sevmiyom)\b", RegexOptions.Compiled);
    private static readonly Regex posRx = new Regex(@"^(?<obj>.+?)\s+(?:(?:çok|en çok|gerçekten|bayağı|pek|aşırı|fazlasıyla|aslında)\s+)*(?:seviyorum|severim|sevdim|bayılıyorum|bayılırım|hoşlanıyorum|hoşlanırım|beğeniyorum|beğenirim|hoşuma gidiyor|hoşuma gider|bayılıyom|seviyom)\b", RegexOptions.Compiled);
    private static readonly HashSet<string> fillers = new HashSet<string> { "ben", "bence", "ama", "ve", "ayrıca", "açıkçası", "yani", "aslında", "şey", "hem", "de", "da", "ki", "evet", "hayır", "tabi", "tabii", "bir", "ya", "valla", "bak", "işte", "hani", "sen", "ise", "off" };
    private static readonly HashSet<string> vague = new HashSet<string> { "onu", "bunu", "şunu", "seni", "sizi", "bu", "şu", "o", "hepsini", "her şeyi", "hiçbir şeyi", "kendimi", "beni", "bunları", "şunları", "onları" };

    private Store store = new Store();
    private string path;
    private float nextTalk;

    // sohbet ekranı hafıza listesini yenilesin
    public event System.Action Changed;

    public IReadOnlyList<Fact> Facts { get => store.facts; }

    ////////////////////// unity fonksiyonları

    protected void Awake()
    {
        path = Path.Combine(Application.persistentDataPath, fileName);
        Load();
    }

    private void Start()
    {
        if (chat == null) chat = FindFirstObjectByType<ChatInterface>();
        if (duck == null) duck = FindFirstObjectByType<CController>();
        if (DuckSettings.Instance != null) DuckSettings.Instance.Changed += ApplySettings;
        ApplySettings();
        ScheduleNext(Random.Range(talkIntervalMin, talkIntervalMax));
    }

    private void OnDestroy()
    {
        if (DuckSettings.Instance != null) DuckSettings.Instance.Changed -= ApplySettings;
    }

    // oyun içi ayarlar inspector değerlerinin üstüne yazılır
    private void ApplySettings()
    {
        if (DuckSettings.Instance == null) return;
        DuckSettings.Data d = DuckSettings.Instance.Value;
        talkFlag = d.talkFlag;
        talkIntervalMin = d.talkMin;
        talkIntervalMax = d.talkMax;
        useLlmFlag = d.talkLlmFlag;
    }

    private void Update()
    {
        if (!talkFlag || Time.time < nextTalk) return;
        if (!CanTalk)
        {
            ScheduleNext(retrySec);
            return;
        }
        ScheduleNext(Random.Range(talkIntervalMin, talkIntervalMax));
        SpeakNow();
    }

    private void ScheduleNext(float sec) => nextTalk = Time.time + sec;

    // sohbet açıkken, tutulurken ya da balon zaten açıkken konuşmaz
    private bool CanTalk
    {
        get
        {
            if (duck == null || duck.Dragging || duck.Sleeping) return false;
            if (chat != null && (chat.IsOpen || chat.Busy)) return false;
            return SpeechBubble.Instance == null || !SpeechBubble.Instance.Visible;
        }
    }

    ////////////////////// öğrenme

    /// <summary>
    /// yazıdaki "X seviyorum / Y sevmem" kalıplarından bilgi çıkarır, değişen bilgileri döndürür
    /// soru cümleleri ve belirsiz nesneler ("onu", "seni") atlanır
    /// </summary>
    public List<Fact> Learn(string message)
    {
        List<Fact> changed = new List<Fact>();
        if (string.IsNullOrWhiteSpace(message)) return changed;
        foreach (string sentence in Regex.Split(message.ToLower(tr), @"(?<=[.!?;\n])"))
        {
            string s = sentence.Trim();
            if (s.Length == 0 || s.EndsWith("?")) continue;
            foreach (string clause in clauseRx.Split(s)) LearnClause(clause.Trim(' ', '.', '!'), changed);
        }
        if (changed.Count == 0) return changed;
        Save();
        Changed?.Invoke();
        return changed;
    }

    private void LearnClause(string clause, List<Fact> changed)
    {
        bool like = false;
        Match m = negRx.Match(clause);
        if (!m.Success)
        {
            m = posRx.Match(clause);
            like = true;
        }
        if (!m.Success) return;
        foreach (string part in Regex.Split(m.Groups["obj"].Value, @"\s+ve\s+"))
        {
            string obj = CleanObj(part);
            if (obj != null) Upsert(obj, like, changed);
        }
    }

    // baştaki dolgu sözcükleri atar, son birkaç sözcüğü tutar, belirsizse null döner
    private string CleanObj(string raw)
    {
        List<string> words = raw.Trim(' ', '"', '\'', '’', '-', '…').Split(' ').Where(ww => ww.Length > 0).ToList();
        while (words.Count > 0 && fillers.Contains(words[0])) words.RemoveAt(0);
        if (words.Count > maxObjWords) words = words.Skip(words.Count - maxObjWords).ToList();
        string gg = string.Join(" ", words);
        return gg.Length < 2 || vague.Contains(gg) ? null : gg;
    }

    private void Upsert(string obj, bool like, List<Fact> changed)
    {
        Fact f = store.facts.Find(ff => Same(ff.text, obj));
        if (f == null)
        {
            f = new Fact { text = obj, like = like };
            store.facts.Add(f);
            Trim();
        }
        else if (f.like != like)
        {
            f.like = like; // fikir değişti
            f.count = 1;
        }
        else f.count++;
        f.learnedTicks = System.DateTime.UtcNow.Ticks;
        changed.Add(f);
    }

    // "kedi" ile "kedileri" gibi küçük ek farklarını aynı sayar
    private bool Same(string a, string b)
    {
        if (a == b) return true;
        if (Mathf.Min(a.Length, b.Length) < sameMinLen || Mathf.Abs(a.Length - b.Length) > sameDiffMax) return false;
        return a.StartsWith(b) || b.StartsWith(a);
    }

    // sınır aşılınca en az söylenen ve en eski bilgiyi atar
    private void Trim()
    {
        while (store.facts.Count > maxFacts)
        {
            Fact f = store.facts.OrderBy(ff => ff.count).ThenBy(ff => ff.learnedTicks).First();
            store.facts.Remove(f);
        }
    }

    ////////////////////// düzenleme

    public void Remove(Fact f)
    {
        store.facts.Remove(f);
        Save();
        Changed?.Invoke();
    }

    public void Clear()
    {
        store.facts.Clear();
        Save();
        Changed?.Invoke();
    }

    ////////////////////// konuşma

    /// <summary>
    /// sohbet promptuna eklenecek blok, bilgi yoksa boş
    /// </summary>
    public string PromptBlock()
    {
        List<Fact> likes = Top(true, promptFactCount);
        List<Fact> dislikes = Top(false, promptFactCount);
        if (likes.Count + dislikes.Count == 0) return "";
        StringBuilder sb = new StringBuilder("\n\n# WHAT YOU KNOW ABOUT YOUR OWNER\n");
        if (likes.Count > 0) sb.AppendLine("- Likes: " + string.Join(", ", likes.Select(ff => ff.text)));
        if (dislikes.Count > 0) sb.AppendLine("- Dislikes: " + string.Join(", ", dislikes.Select(ff => ff.text)));
        sb.Append("Mention these naturally and only occasionally, never list them all.");
        return sb.ToString();
    }

    private List<Fact> Top(bool like, int n) => store.facts.Where(ff => ff.like == like).OrderByDescending(ff => ff.count).ThenByDescending(ff => ff.learnedTicks).Take(n).ToList();

    /// <summary>
    /// duck şimdi bir bilgi hakkında ya da tanışma sorusu sorarak konuşur
    /// </summary>
    public void SpeakNow()
    {
        if (duck == null) return;
        Fact f = PickFact();
        if (f == null || Random.value >= factTalkChance)
        {
            duck.Say(questionLines.Length == 0 ? "" : questionLines[Random.Range(0, questionLines.Length)]);
            return;
        }
        f.spokenTicks = System.DateTime.UtcNow.Ticks;
        Save();
        if (useLlmFlag && chat != null && !chat.Busy) AskLlm(f);
        else duck.Say(Template(f));
    }

    private string Template(Fact f) => string.Format(f.like ? likeLine : dislikeLine, f.text);

    private Fact PickFact()
    {
        List<Fact> gg = store.facts.OrderBy(ff => ff.spokenTicks).Take(pickPool).ToList();
        return gg.Count == 0 ? null : gg[Random.Range(0, gg.Count)];
    }

    // llm boş ya da bozuk dönerse şablon cümleye düşer
    private void AskLlm(Fact f)
    {
        string q = string.Format(f.like ? llmLikeQuery : llmDislikeQuery, f.text);
        chat.Ask(q, reply => duck.Say(string.IsNullOrEmpty(reply) ? Template(f) : reply));
    }

    /// <summary>
    /// bildiklerinden birkaçını tek metin olarak verir (hiç bilgi yoksa tanışma cümlesi)
    /// </summary>
    public string Summary()
    {
        List<Fact> likes = Top(true, recallCount);
        List<Fact> dislikes = Top(false, recallCount);
        if (likes.Count + dislikes.Count == 0) return noMemoryLine;
        List<string> parts = new List<string>();
        if (likes.Count > 0) parts.Add(string.Format(recallLikeFormat, string.Join(", ", likes.Select(ff => ff.text))));
        if (dislikes.Count > 0) parts.Add(string.Format(recallDislikeFormat, string.Join(", ", dislikes.Select(ff => ff.text))));
        return string.Join(" ", parts);
    }

    /// <summary>
    /// "Hakkımda ne biliyorsun?": özeti balonda söyler
    /// </summary>
    public void Recall()
    {
        if (duck != null) duck.Say(Summary());
    }

    ////////////////////// dosya

    private void Load()
    {
        try
        {
            if (File.Exists(path)) JsonUtility.FromJsonOverwrite(File.ReadAllText(path), store);
        }
        catch (System.Exception e)
        {
            Debug.LogWarning("hafıza okunamadı: " + e.Message);
        }
    }

    private void Save()
    {
        try
        {
            File.WriteAllText(path, JsonUtility.ToJson(store, true));
        }
        catch (System.Exception e)
        {
            Debug.LogWarning("hafıza yazılamadı: " + e.Message);
        }
    }
}
