using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

/// <summary>
/// duck'ın bilgi tabanı: gömülü Windows ipuçları paketi + Models/Bilgi klasörüne bırakılan .md / .txt dosyaları
/// - arama tamamen cihazda: kelime kökleri (ilk 5 harf, Türkçe harfler sadeleşir), ters belge sıklığı ve cümle öbeği bonusuyla puanlanır
/// - kesin eşleşmede kaydın "cevap:" satırı doğrudan verilir (model gerekmez, internet gerekmez)
/// - kesin olmayan eşleşmelerde ilgili kayıtlar modele bağlam olarak eklenir
/// - dosya biçimi: "# Başlık" satırı, ardından "anahtar:", "cevap:", "detay:" satırları; başlıksız dosyalar paragraf parçalarına bölünür
/// </summary>
public class DuckKnowledge : MonoBehaviour
{
    public static DuckKnowledge Instance;

    public class Entry
    {
        public string title = "";
        public string answer = "";
        public string detail = "";
        public string source = "";
        public bool user; // klasörden mi geldi
        public HashSet<string> head = new HashSet<string>(); // başlık ve anahtar kelime kökleri
        public HashSet<string> body = new HashSet<string>(); // cevap ve detay kökleri
        public List<string[]> phrases = new List<string[]>(); // çok kelimeli anahtar öbekleri
    }

    public class Hit
    {
        public Entry entry;
        public float score;
        public float coverage; // sorgu köklerinin (ağırlıklı) ne kadarı eşleşti
    }

    [Header("Library")]
    [SerializeField] private string resourcePath = "Bilgi"; // Assets/Resources/Bilgi içindeki yerleşik dosyalar
    [SerializeField] private string folderName = "Bilgi"; // Models/Bilgi
    [SerializeField] private string[] extensions = { ".md", ".txt" };
    [SerializeField] private int maxFileKb = 512;
    [SerializeField] private int maxChunkChars = 600; // başlıksız dosyalarda parça uzunluğu
    [SerializeField] private int chunkTitleWords = 6;

    [Header("Search")]
    [SerializeField] private int stemLength = 5;
    [SerializeField] private int minTokenLength = 2;
    [SerializeField] private int fuzzyMinLength = 4; // ön ek eşleşmesi için en kısa kök
    [SerializeField] private float headWeight = 3f;
    [SerializeField] private float bodyWeight = 1f;
    [SerializeField] private float phraseBonus = 2f;
    [SerializeField] private float minCoverage = .4f;
    [SerializeField] private float directCoverage = .6f; // doğrudan cevap için en az kapsama
    [SerializeField] private float directMargin = 1.4f; // ... ve ikinci sonuca göre en az üstünlük
    [SerializeField] private int maxHits = 3;
    [SerializeField] private int maxContextChars = 1200;
    [SerializeField] private string[] stopwords =
    {
        "nasıl", "nedir", "ne", "neden", "nerede", "nereden", "nereye", "için", "ile", "ve", "veya", "ama", "bir", "bu", "şu", "o",
        "mi", "mı", "mu", "mü", "ben", "sen", "biz", "siz", "var", "yok", "bana", "beni", "benim", "lütfen", "acaba", "hangi", "kaç",
        "gibi", "daha", "çok", "en", "her", "olarak", "olur", "olsun", "yapılır", "yapabilirim", "yapıyorum", "istiyorum", "istiyor",
        "lazım", "gerek", "yapmak", "da", "de", "ki", "ya", "ise", "sadece", "bile", "bunu", "şunu", "onu", "nasılsın", "merhaba", "selam",
        "yap", "yapar", "yapma", "yapsana", "et", "ediyor", "olabilir", "yapabilir", "söyle"
    };

    private readonly List<Entry> entries = new List<Entry>();
    private readonly Dictionary<string, int> df = new Dictionary<string, int>();
    private readonly HashSet<string> stopSet = new HashSet<string>();
    private int builtinCount;

    // klasör dosyaları yenilenince
    public event Action Changed;

    public int BuiltinCount { get => builtinCount; }
    public int UserCount { get => entries.Count - builtinCount; }

    ////////////////////// unity fonksiyonları

    protected void Awake()
    {
        if (Instance == null) Instance = this;
        else
        {
            Destroy(this);
            return;
        }
        foreach (string w in stopwords) stopSet.Add(Fold(w));
        WriteReadme();
        Refresh();
    }

    private void WriteReadme()
    {
        string path = Path.Combine(DuckModels.Dir(folderName), "OKU.txt");
        if (File.Exists(path)) return;
        File.WriteAllText(path, "Buraya duck'in bilmesini istedigin bilgileri .md ya da .txt dosyasi olarak birak (alt klasorler de taranir).\n\nBicim:\n# Baslik\nanahtar: kelime, baska kelime, soru gibi yazilmis ifade\ncevap: Duck'in dogrudan soyleyecegi kisa cevap.\ndetay: Istersen daha uzun aciklama.\n\nBasliksiz duz metin dosyalari paragraflara bolunur ve model icin baglam olarak kullanilir.\nDosyalari degistirdikten sonra Ayarlar > Genel > Bilgi'den Yenile'ye bas.\n", new UTF8Encoding(true));
    }

    ////////////////////// yükleme

    /// <summary>
    /// yerleşik paketi ve Models/Bilgi klasörünü yeniden okur
    /// </summary>
    public void Refresh()
    {
        entries.Clear();
        foreach (TextAsset ta in Resources.LoadAll<TextAsset>(resourcePath)) ParseFile(ta.text, ta.name, false);
        builtinCount = entries.Count;
        LoadUserFiles();
        Reindex();
        Changed?.Invoke();
    }

    private void LoadUserFiles()
    {
        foreach (string f in Directory.GetFiles(DuckModels.Dir(folderName), "*.*", SearchOption.AllDirectories))
        {
            string name = Path.GetFileName(f);
            if (name.Equals("OKU.txt", StringComparison.OrdinalIgnoreCase)) continue;
            if (Array.IndexOf(extensions, Path.GetExtension(f).ToLowerInvariant()) < 0) continue;
            try
            {
                if (new FileInfo(f).Length > maxFileKb * 1024L) continue;
                ParseFile(File.ReadAllText(f, Encoding.UTF8), name, true);
            }
            catch (Exception e)
            {
                Debug.LogWarning("bilgi dosyası okunamadı (" + name + "): " + e.Message);
            }
        }
    }

    private void ParseFile(string text, string source, bool user)
    {
        string[] lines = text.Replace("\r", "").Split('\n');
        if (lines.Any(ll => ll.TrimStart().StartsWith("# ", StringComparison.Ordinal))) ParseHeadings(lines, source, user);
        else ParseChunks(text, source, user);
    }

    /// <summary>
    /// "# Başlık" ile başlayan kayıtlar; anahtar, cevap ve detay satırları ayrılır, diğer satırlar detaya eklenir
    /// </summary>
    private void ParseHeadings(string[] lines, string source, bool user)
    {
        Entry cur = null;
        StringBuilder keys = new StringBuilder();
        StringBuilder detail = new StringBuilder();
        foreach (string raw in lines)
        {
            string t = raw.Trim();
            if (t.StartsWith("# ", StringComparison.Ordinal))
            {
                Finish(cur, keys, detail);
                cur = new Entry { title = t.Substring(2).Trim(), source = source, user = user };
                keys.Length = 0;
                detail.Length = 0;
                continue;
            }
            if (cur == null || t.Length == 0) continue;
            if (HasLabel(t, "anahtar:", out string v) || HasLabel(t, "etiket:", out v)) keys.Append(' ').Append(v);
            else if (HasLabel(t, "cevap:", out v)) cur.answer = v;
            else if (HasLabel(t, "detay:", out v)) detail.Append(' ').Append(v);
            else detail.Append(' ').Append(t);
        }
        Finish(cur, keys, detail);
    }

    private bool HasLabel(string line, string label, out string value)
    {
        bool ok = line.StartsWith(label, StringComparison.OrdinalIgnoreCase);
        value = ok ? line.Substring(label.Length).Trim() : "";
        return ok;
    }

    private void Finish(Entry e, StringBuilder keys, StringBuilder detail)
    {
        if (e == null) return;
        e.detail = detail.ToString().Trim();
        if (e.answer.Length == 0 && e.detail.Length == 0) return;
        Index(e, keys.ToString(), false);
        entries.Add(e);
    }

    // başlıksız dosya: boş satırlarla paragraflara bölünür, parçalar sınıra kadar birleştirilir
    private void ParseChunks(string text, string source, bool user)
    {
        StringBuilder chunk = new StringBuilder();
        foreach (string para in text.Replace("\r", "").Split(new[] { "\n\n" }, StringSplitOptions.RemoveEmptyEntries))
        {
            if (chunk.Length > 0 && chunk.Length + para.Length > maxChunkChars)
            {
                AddChunk(chunk.ToString().Trim(), source, user);
                chunk.Length = 0;
            }
            chunk.Append(para.Trim()).Append(' ');
        }
        AddChunk(chunk.ToString().Trim(), source, user);
    }

    private void AddChunk(string text, string source, bool user)
    {
        if (text.Length == 0) return;
        Entry e = new Entry { title = string.Join(" ", text.Split(' ').Take(chunkTitleWords)), detail = text, source = source, user = user };
        Index(e, "", true);
        entries.Add(e);
    }

    ////////////////////// dizinleme

    // allHead: anahtarı olmayan parçalarda tüm metin "başlık" sayılır, yoksa hiçbir kelime başlık eşleşmesi vermez
    private void Index(Entry e, string keys, bool allHead)
    {
        e.head.UnionWith(Stems(e.title));
        e.head.UnionWith(Stems(keys));
        e.body.UnionWith(Stems(e.answer + " " + e.detail));
        if (allHead) e.head.UnionWith(e.body);
        foreach (string p in keys.Split(',').Concat(new[] { e.title }))
        {
            string[] st = Stems(p).ToArray();
            if (st.Length >= 2) e.phrases.Add(st);
        }
    }

    private void Reindex()
    {
        df.Clear();
        foreach (Entry e in entries)
        {
            foreach (string s in e.head.Union(e.body)) df[s] = df.TryGetValue(s, out int n) ? n + 1 : 1;
        }
    }

    private float Idf(string s) => Mathf.Log(1f + entries.Count / (1f + (df.TryGetValue(s, out int n) ? n : 0)));

    ////////////////////// metin hazırlama

    // küçük harfe çevirir (Türkçe I/İ doğru), Türkçe harfleri sadeleştirir
    public static string Fold(string s)
    {
        s = s.Replace('İ', 'i').Replace('I', 'ı').ToLowerInvariant();
        StringBuilder sb = new StringBuilder(s.Length);
        foreach (char c in s) sb.Append(c == 'ç' ? 'c' : c == 'ğ' ? 'g' : c == 'ı' ? 'i' : c == 'ö' ? 'o' : c == 'ş' ? 's' : c == 'ü' ? 'u' : c == 'â' ? 'a' : c == 'î' ? 'i' : c == 'û' ? 'u' : c);
        return sb.ToString();
    }

    // kelimeleri keser: dur kelimeler atılır, kalanlar ilk stemLength harfe indirilir
    private List<string> Stems(string text)
    {
        List<string> list = new List<string>();
        StringBuilder sb = new StringBuilder();
        foreach (char c in Fold(text) + " ")
        {
            if (char.IsLetterOrDigit(c))
            {
                sb.Append(c);
                continue;
            }
            string tok = sb.ToString();
            sb.Length = 0;
            if (tok.Length < minTokenLength || stopSet.Contains(tok)) continue;
            list.Add(tok.Length > stemLength ? tok.Substring(0, stemLength) : tok);
        }
        return list;
    }

    // "ekleni" ile "ekle" gibi ek farklarını ön ek ilişkisiyle eşler
    private bool Fuzzy(string q, string e) => q == e || (Mathf.Min(q.Length, e.Length) >= fuzzyMinLength && (q.StartsWith(e, StringComparison.Ordinal) || e.StartsWith(q, StringComparison.Ordinal)));

    private bool Has(string q, HashSet<string> set)
    {
        if (set.Contains(q)) return true;
        foreach (string e in set) if (Fuzzy(q, e)) return true;
        return false;
    }

    ////////////////////// arama

    /// <summary>
    /// sorguya en uygun kayıtlar: başlık ya da anahtar eşleşmesi şart, kapsama minCoverage altındaysa elenir
    /// </summary>
    public List<Hit> Find(string query)
    {
        List<Hit> hits = new List<Hit>();
        List<string> qs = Stems(query).Distinct().ToList();
        if (qs.Count == 0 || entries.Count == 0) return hits;
        float total = qs.Sum(ss => Idf(ss));
        foreach (Entry e in entries)
        {
            float score = 0f;
            float matched = 0f;
            bool headHit = false;
            foreach (string s in qs)
            {
                float w = Has(s, e.head) ? headWeight : Has(s, e.body) ? bodyWeight : 0f;
                if (w <= 0f) continue;
                if (w == headWeight) headHit = true;
                float weight = Idf(s);
                score += weight * w;
                matched += weight;
            }
            foreach (string[] p in e.phrases) if (p.All(x => qs.Contains(x))) score += p.Sum(x => Idf(x)) * phraseBonus;
            float cov = matched / total;
            if (headHit && cov >= minCoverage) hits.Add(new Hit { entry = e, score = score, coverage = cov });
        }
        hits.Sort((a, b) => b.score.CompareTo(a.score));
        if (hits.Count > maxHits) hits.RemoveRange(maxHits, hits.Count - maxHits);
        return hits;
    }

    /// <summary>
    /// kesin eşleşme varsa kaydı döndürür (cevabı doğrudan verilir), yoksa null
    /// kesin: cevabı olan, kapsaması yüksek ve ikinci sonuçtan belirgin üstün kayıt
    /// </summary>
    public Entry Direct(string query)
    {
        List<Hit> hits = Find(query);
        if (hits.Count == 0 || hits[0].entry.answer.Length == 0 || hits[0].coverage < directCoverage) return null;
        bool clear = hits.Count < 2 || hits[0].score >= directMargin * hits[1].score;
        return clear ? hits[0].entry : null;
    }

    /// <summary>
    /// kesin olmayan eşleşmeler için modele eklenecek bağlam bloğu, eşleşme yoksa boş
    /// </summary>
    public string Context(string query)
    {
        List<Hit> hits = Find(query);
        if (hits.Count == 0) return "";
        StringBuilder sb = new StringBuilder("\n\n# REFERENCE NOTES (verified facts; use them when relevant, never invent, answer in Turkish)\n");
        int header = sb.Length;
        foreach (Hit h in hits)
        {
            string note = "- " + h.entry.title + ": " + (h.entry.answer + " " + h.entry.detail).Trim() + "\n";
            if (sb.Length > header && sb.Length + note.Length > maxContextChars) break;
            sb.Append(note);
        }
        return sb.ToString();
    }
}
