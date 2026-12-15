using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;

/// <summary>
/// sohbetten komutlar: yazılan cümle önce burada denenir, bir komuta uyarsa eylem yapılır ve duck kısa bir cevap verir
/// - müzik (aç, durdur, sonraki, ses, parça adıyla çal), dans, okşama, yemek, uyku, ayar pencereleri, hafıza, yeni sohbet, saat ve tarih, ifadeler
/// - kural tabanlıdır (küçük modeller eylem seçmede güvenilmez); metin sadeleştirilip (küçük harf, Türkçe harfler ASCII) kalıplarla eşlenir
/// - soru kelimesi (nasıl, nedir...) ya da olumsuz ek (açma, çalma...) varsa komut sayılmaz, cümle bilgi paketine / modele gider
/// - yıkıcı komut (uygulamayı kapat) onay ister
/// </summary>
public class DuckCommands : MonoBehaviour
{
    public static DuckCommands Instance;

    private delegate string Handler(string f);

    private class Cmd
    {
        public string name;
        public string help;
        public Regex[] all;
        public Handler run;
    }

    [Header("Commands")]
    [SerializeField] private int volumeStep = 20;
    [SerializeField] private float confirmSec = 15f; // kapatma onayı bekleme süresi
    [SerializeField] private float emotionHold = 4f;
    [SerializeField] private string[] petLines = { "Mmm, çok hoşuma gitti vak!", "Biraz daha, lütfen!", "Sen en iyisisin!" };
    [SerializeField] private string[] feedLines = { "Nam nam! Teşekkürler vak.", "Karnım doydu, ruhum mutlu!", "Yem günü bayram günü!" };
    [SerializeField] private string[] waveLines = { "Merhaba! Vak vak!", "Selam sana da!", "Oo, gelen kim!" };

    // kalıp yer tutucuları: {M} müzik sözcüğü, {ON} aç/çal fiilleri, {OFF} durdur/kapat fiilleri
    private const string MusicWord = @"\b(muzi\w*|sark\w*|parca\w*)\b";
    private const string OnVerb = @"\b(ac|acsana|acar|acabilir|acarsan|acmaya|cal|calsana|calar|calabilir|calarsan|calmaya|baslat\w*|oynat\w*)\b";
    private const string OffVerb = @"\b(durdur\w*|dur|kapat\w*|kes|kessene|bitir\w*)\b";

    private static readonly Regex questionRx = new Regex(@"\b(nasil|nedir|neden|niye|nerede|nicin)\b", RegexOptions.Compiled);
    private static readonly Regex denyRx = new Regex(@"\b(acma|calma|durdurma|kapatma|yapma|etme|baslatma|uzulme|sinirlenme)\b", RegexOptions.Compiled);
    private static readonly Regex numberRx = new Regex(@"\b(\d{1,3})\b", RegexOptions.Compiled);
    private static readonly Regex sleepRx = new Regex(@"\b(uyu|uyusana|uyuyabilirsin|uyku vakti|yat|yatsana)\b", RegexOptions.Compiled);
    private static readonly Regex yesRx = new Regex(@"\b(evet|tamam|onayla\w*|kapat)\b", RegexOptions.Compiled);
    private static readonly Regex noRx = new Regex(@"\b(hayir|vazgec\w*|iptal)\b", RegexOptions.Compiled);

    private readonly List<Cmd> cmds = new List<Cmd>();
    private DuckSettings settings;
    private DuckMusic music;
    private MusicPanel musicPanel;
    private SettingsPanel settingsPanel;
    private ChatInterface chat;
    private CController duck;
    private DuckMood mood;
    private DuckMemory memory;
    private DuckFace face;
    private bool pendingQuit;
    private bool justWoke;
    private float quitUntil;

    ////////////////////// unity fonksiyonları

    protected void Awake()
    {
        if (Instance == null) Instance = this;
        else
        {
            Destroy(this);
            return;
        }
        Register();
    }

    private void Start()
    {
        settings = DuckSettings.Instance;
        music = DuckMusic.Instance;
        mood = DuckMood.Instance;
        face = DuckFace.Instance;
        musicPanel = FindFirstObjectByType<MusicPanel>();
        settingsPanel = FindFirstObjectByType<SettingsPanel>();
        chat = FindFirstObjectByType<ChatInterface>();
        duck = FindFirstObjectByType<CController>();
        memory = FindFirstObjectByType<DuckMemory>();
    }

    ////////////////////// komut tablosu

    // sıra önemli: önce özel olanlar (çalar penceresi, duraklat, kapat), en sonda genel olanlar (çal, parça adıyla çal)
    private void Register()
    {
        Add("yardım", Help, @"\b(neler yapabilirsin|ne yapabilirsin|komutlar|komut listesi|neler yapiyorsun|yardim)\b");
        Add("saat", TimeNow, @"\b(saat kac\w*|simdi saat)\b");
        Add("tarih", DateNow, @"\b(bugun|tarih)\b", @"\b(gunlerden|kaci|tarih|hangi gun)\b");
        Add("ayarlar", OpenSettings, @"\bayar\w*\b", @"\b(ac|acsana|goster\w*|git)\b");
        Add("hafıza", MemoryShow, @"\bhafiza\w*\b", @"\b(goster\w*|ac|acsana|yonet\w*|bak)\b");
        Add("hafıza özeti", MemorySummary, @"\b(hakkimda|beni)\b", @"\b(biliyorsun|biliyor musun)\b");
        Add("yeni sohbet", NewChat, @"\b(yeni sohbet|yeni konusma)\b");
        Add("sohbeti kapat", CloseChat, @"\b(sohbeti kapat\w*|konusmayi kapat\w*|pencereyi kapat\w*)\b");
        Add("portre", Portrait, @"\bportre\w*\b", @"\b(ac|acsana|goster\w*|kapat\w*|gizle\w*)\b");
        Add("müzik çalar", MusicPanelOpen, @"{M}", @"\b(calari|calarin|player|liste\w*|panel\w*)\b", @"\b(ac|acsana|goster\w*|getir)\b");
        Add("duraklat", Pause, @"\b(duraklat\w*|beklet\w*)\b");
        Add("müziği kapat", StopMusic, @"{M}", @"{OFF}");
        Add("sonraki parça", Next, @"{M}", @"\b(sonraki|siradaki|ileri|atla|gec|degistir\w*)\b");
        Add("önceki parça", Prev, @"{M}", @"\b(onceki|geri)\b");
        Add("müziğe devam", PlayMusic, @"{M}", @"\b(devam\w*)\b");
        Add("karışık çal", Shuffle, @"\b(karistir\w*|karisik)\b");
        Add("sessiz", Mute, @"\b(sessiz\w*|sustur\w*|sesi kapat\w*|sesini kapat\w*)\b");
        Add("sesli", Unmute, @"\b(sessizligi kaldir\w*|susma|konusabilirsin|sesli konus\w*)\b");
        Add("ses", Volume, @"\bses\w*\b", @"\b(kis\w*|azalt\w*|dusur\w*|alcalt\w*|artir\w*|yukselt\w*|ac|acsana|yap\w*|ayarla\w*|\d+)\b");
        Add("dansı bırak", DanceOff, @"\bdans\w*\b", @"\b(durdur\w*|birak\w*|bitir\w*|dur|yeter|kes\w*)\b");
        Add("dans", DanceOn, @"\b(dans\s+(et|etsene|edebilir|edermisin|edersen|yap|yapsana|yapabilir|yapar)|dansini goster\w*|dans\w* baslat\w*|dansa kalk\w*)\b");
        Add("okşa", Pet, @"\b(oksa|oksasana|oksayabilir|oksayayim|sarilsana|sarilabilir|sevgi ver|sevgi verir|seveyim|sevebilir)\b");
        Add("yemek ver", Feed, @"\b(yem ver|yem verir|yem vereyim|yemek ver|yemek vereyim|mama ver|mama vereyim|doyur|doyurayim|besle|beslesem)\b");
        Add("selam", Wave, @"\b(selam ver|selam versene|el salla|el sallasana|selamla)\b");
        Add("uyu", Sleep, sleepRx.ToString());
        Add("uyan", Wake, @"\b(uyan|uyansana|kalk|kalksana)\b");
        Add("durum", Status, @"\b(durumun|ihtiyaclarin|karnin ac mi|ruh halin|acligin|enerjin)\b");
        Add("ortaya gel", Recenter, @"\b(ortaya gel|ortaya getir|merkeze gel|buraya gel|ortala)\b");
        Add("üstte tut", Topmost, @"\b(ustte tut\w*|ustte kal\w*|her zaman ustte|ustte dur\w*)\b");
        Add("kapat", Quit, @"\b(uygulamayi kapat\w*|kendini kapat\w*|programi kapat\w*|cikis yap\w*)\b");
        Add("gülümse", () => Emote(DuckEmotion.Happy, "Hihi! :)"), @"\b(gulumse\w*|mutlu ol\w*|guler misin)\b");
        Add("üzül", () => Emote(DuckEmotion.Sad, "Of... :("), @"\b(uzul\w*|uzgun ol\w*)\b");
        Add("kızgın", () => Emote(DuckEmotion.Angry, "Hmph!"), @"\b(kizgin ol\w*|kizsana|sinirlen\w*)\b");
        Add("şaşır", () => Emote(DuckEmotion.Surprised, "Vay be!"), @"\b(sasir\w*|saskin ol\w*)\b");
        Add("müzik çal", PlayMusic, @"{M}", @"{ON}");
        Add("parça adıyla çal", PlayTitle, @"{ON}");
    }

    private void Add(string name, Handler run, params string[] patterns)
    {
        Cmd c = new Cmd { name = name, run = run, all = new Regex[patterns.Length] };
        for (int i = 0; i < patterns.Length; i++) c.all[i] = new Regex(Expand(patterns[i]), RegexOptions.Compiled);
        cmds.Add(c);
    }

    private void Add(string name, Func<string> run, params string[] patterns) => Add(name, f => run(), patterns);

    private string Expand(string p) => p.Replace("{M}", MusicWord).Replace("{ON}", OnVerb).Replace("{OFF}", OffVerb);

    ////////////////////// çalıştırma

    /// <summary>
    /// metin bir komutsa eylemi yapar ve cevabı döndürür, değilse null (cümle bilgi paketine / modele gider)
    /// </summary>
    public string Handle(string text, out string name)
    {
        name = "";
        string f = DuckKnowledge.Fold(text);
        justWoke = false;
        string quit = ConfirmQuit(f);
        if (quit != null)
        {
            name = "kapat";
            return quit;
        }
        if (mood != null && mood.Forced && !sleepRx.IsMatch(f))
        {
            mood.Wake(); // uyuyan duck herhangi bir mesajla uyanır
            justWoke = true;
        }
        if (questionRx.IsMatch(f) || denyRx.IsMatch(f)) return null;
        foreach (Cmd c in cmds)
        {
            if (!c.all.All(rx => rx.IsMatch(f))) continue;
            string reply = c.run(f);
            if (reply == null) continue; // işleyici "bana ait değil" dedi
            name = c.name;
            return reply;
        }
        return null;
    }

    // kapatma sorusundan sonra evet / hayır
    private string ConfirmQuit(string f)
    {
        if (!pendingQuit) return null;
        if (Time.unscaledTime > quitUntil)
        {
            pendingQuit = false;
            return null;
        }
        if (noRx.IsMatch(f))
        {
            pendingQuit = false;
            return "Tamam, vazgeçtim, buradayım.";
        }
        if (!yesRx.IsMatch(f)) return null;
        pendingQuit = false;
        Application.Quit();
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#endif
        return "Hoşça kal! Görüşürüz vak.";
    }

    ////////////////////// bilgi

    private string Help(string f) => "Şunları söyleyebilirsin:\n- Müzik: \"müzik aç\", \"parça adı çal\", \"sonraki şarkı\", \"müziği durdur\", \"sesi kıs\"\n- Dans: \"dans et\", \"dansı bırak\"\n- Etkileşim: \"okşa\", \"yemek ver\", \"selam ver\", \"uyu\", \"uyan\", \"gülümse\"\n- Pencereler: \"ayarları aç\", \"ses ayarları\", \"hafızayı göster\", \"yeni sohbet\", \"portreyi kapat\"\n- Diğer: \"saat kaç\", \"bugün günlerden ne\", \"durumun\", \"ortaya gel\", \"sessiz ol\"";

    private string TimeNow(string f) => "Saat " + DateTime.Now.ToString("HH:mm") + ".";

    private string DateNow(string f)
    {
        try
        {
            return "Bugün " + DateTime.Now.ToString("d MMMM yyyy dddd", new CultureInfo("tr-TR")) + ".";
        }
        catch (Exception)
        {
            return "Bugün " + DateTime.Now.ToString("yyyy-MM-dd") + ".";
        }
    }

    private string Status(string f) => mood == null ? null : mood.Status();

    private string MemorySummary(string f) => memory == null ? null : memory.Summary();

    ////////////////////// müzik

    private string MusicPanelOpen(string f)
    {
        if (musicPanel == null) return null;
        musicPanel.Show();
        return "Müzik çaları açtım.";
    }

    private string Pause(string f)
    {
        if (music == null || !music.Playing) return "Şu an çalan bir şey yok.";
        music.Pause();
        return "Müziği duraklattım.";
    }

    private string StopMusic(string f)
    {
        if (music == null) return null;
        bool any = music.Playing || music.Paused || music.Loading;
        music.Stop();
        return any ? "Müziği kapattım." : "Zaten müzik çalmıyor.";
    }

    private string Next(string f)
    {
        if (music == null || music.Tracks.Count == 0) return "Çalacak parça yok.";
        music.Next();
        return "Sonraki parçaya geçtim.";
    }

    private string Prev(string f)
    {
        if (music == null || music.Tracks.Count == 0) return "Çalacak parça yok.";
        music.Prev();
        return "Önceki parçaya döndüm.";
    }

    /// <summary>
    /// parça adı geçiyorsa onu, geçmiyorsa duraklatılmış müziği sürdürür ya da seçili parçayı çalar
    /// </summary>
    private string PlayMusic(string f)
    {
        if (music == null) return null;
        if (music.Tracks.Count == 0) return "Müzik klasörü boş. Models/Music klasörüne mp3, wav ya da ogg dosyası bırak.";
        if (music.PlayMatching(f)) return "Çalıyorum: " + music.CurrentName + ".";
        if (music.Playing) return "Müzik zaten çalıyor.";
        if (music.Paused) music.Toggle();
        else music.Play(music.Index);
        return "Müziği açıyorum.";
    }

    // "X çal": yalnızca bir parça adıyla eşleşirse sahiplenir, yoksa null (cümle sohbete gider)
    private string PlayTitle(string f) => music != null && music.Tracks.Count > 0 && music.PlayMatching(f) ? "Çalıyorum: " + music.CurrentName + "." : null;

    private string Shuffle(string f)
    {
        if (settings == null) return null;
        bool on = !Regex.IsMatch(f, @"\b(kapat\w*|iptal)\b");
        settings.Value.shuffleFlag = on;
        settings.Apply();
        return on ? "Karışık çalma açık." : "Karışık çalma kapalı.";
    }

    ////////////////////// ses

    private string Mute(string f)
    {
        if (duck == null) return null;
        duck.Muted = true;
        return "Tamam, sessizim.";
    }

    private string Unmute(string f)
    {
        if (duck == null) return null;
        duck.Muted = false;
        return "Sesim açık!";
    }

    /// <summary>
    /// "sesi kıs / aç / yüzde 50 yap": müzik çalıyorsa ya da "müzik" geçiyorsa müzik sesi, değilse konuşma sesi; sessizdeyse "sesi aç" sessizliği kaldırır
    /// </summary>
    private string Volume(string f)
    {
        if (settings == null) return null;
        DuckSettings.Data d = settings.Value;
        bool wantMusic = Regex.IsMatch(f, MusicWord) || (music != null && music.Playing && !Regex.IsMatch(f, @"\b(konusma|senin|sesin)\b"));
        Match n = numberRx.Match(f);
        bool up = Regex.IsMatch(f, @"\b(artir\w*|yukselt\w*|ac|acsana|yuksek\w*|fazla)\b");
        bool down = Regex.IsMatch(f, @"\b(kis\w*|azalt\w*|dusur\w*|alcalt\w*|az)\b");
        if (up && !n.Success && duck != null && duck.Muted)
        {
            duck.Muted = false;
            return "Sesi açtım.";
        }
        if (!n.Success && !up && !down) return null;
        int cur = wantMusic ? d.musicVolume : d.voiceVolume;
        int next = Mathf.Clamp(n.Success ? int.Parse(n.Value) : up ? cur + volumeStep : cur - volumeStep, 0, 100);
        if (wantMusic) d.musicVolume = next;
        else d.voiceVolume = next;
        settings.Apply();
        return (wantMusic ? "Müzik sesi" : "Konuşma sesi") + " %" + next + ".";
    }

    ////////////////////// dans ve etkileşim

    private string DanceOn(string f)
    {
        if (music == null) return null;
        if (music.Playing && settings != null)
        {
            settings.Value.danceFlag = true;
            settings.Apply();
            return "Müzikle birlikte dans ediyorum!";
        }
        music.SetManualDance(true);
        return "Dans ediyorum! Durdurmak için \"dansı bırak\" de.";
    }

    private string DanceOff(string f)
    {
        if (music == null) return null;
        music.SetManualDance(false);
        if (music.Playing && settings != null)
        {
            settings.Value.danceFlag = false;
            settings.Apply();
        }
        return "Tamam, dans etmeyi bırakıyorum.";
    }

    private string Interact(DuckAnim anim, string[] lines)
    {
        if (duck == null) return null;
        duck.Play(anim);
        if (mood != null) mood.Interacted(anim);
        return lines.Length == 0 ? "" : lines[UnityEngine.Random.Range(0, lines.Length)];
    }

    private string Pet(string f) => Interact(DuckAnim.Pet, petLines);

    private string Feed(string f) => Interact(DuckAnim.Eat, feedLines);

    private string Wave(string f) => Interact(DuckAnim.Wave, waveLines);

    private string Sleep(string f)
    {
        if (mood == null) return null;
        mood.ForceSleep();
        return "Zzz... İyi geceler.";
    }

    private string Wake(string f)
    {
        if (mood == null) return null;
        mood.Wake();
        return justWoke ? "Uyandım! Günaydın." : "Zaten uyanığım.";
    }

    private string Emote(DuckEmotion e, string reply)
    {
        if (face == null) return null;
        face.React(e, emotionHold);
        return reply;
    }

    ////////////////////// pencereler ve sistem

    // ayarlar penceresini söylenen sekmede açar (model, kişilik, ses, sistem, tanılama; yoksa genel)
    private string OpenSettings(string f)
    {
        if (settingsPanel == null) return null;
        int tab = 3;
        if (Regex.IsMatch(f, @"\bmodel\w*\b")) tab = 0;
        else if (Regex.IsMatch(f, @"\b(kisilik|karakter|persona)\w*\b")) tab = 1;
        else if (Regex.IsMatch(f, @"\b(ses|konusma|seslendirme)\w*\b")) tab = 2;
        else if (Regex.IsMatch(f, @"\b(sistem|performans|fps|monitor|ekran)\w*\b")) tab = 4;
        else if (Regex.IsMatch(f, @"\b(tanilama|log|hata)\w*\b")) tab = 5;
        settingsPanel.OpenTab(tab);
        return "Ayarları açtım.";
    }

    private string MemoryShow(string f)
    {
        if (chat == null) return null;
        chat.OpenMemory();
        return "Hafıza ekranını açtım.";
    }

    private string NewChat(string f)
    {
        if (chat == null) return null;
        chat.NewChat();
        return "Yeni sohbet açıyorum.";
    }

    private string CloseChat(string f)
    {
        if (chat == null) return null;
        chat.Close();
        return "Sohbeti kapattım.";
    }

    private string Portrait(string f)
    {
        if (settings == null) return null;
        bool on = !Regex.IsMatch(f, @"\b(kapat\w*|gizle\w*)\b");
        settings.Value.portraitFlag = on;
        settings.Apply();
        return on ? "Portreyi açtım." : "Portreyi kapattım.";
    }

    private string Recenter(string f)
    {
        if (duck == null) return null;
        duck.Recenter();
        return "Geldim, buradayım!";
    }

    private string Topmost(string f)
    {
        Kirurobo.UniWindowController uw = Kirurobo.UniWindowController.current;
        if (uw == null) return null;
        bool on = !Regex.IsMatch(f, @"\b(tutma|kalma|kapat\w*|birak\w*)\b");
        uw.isTopmost = on;
        return on ? "Her zaman üstte kalacağım." : "Artık diğer pencerelerin altına girebilirim.";
    }

    private string Quit(string f)
    {
        pendingQuit = true;
        quitUntil = Time.unscaledTime + confirmSec;
        return "Uygulamayı kapatayım mı? Onaylamak için \"evet\" de.";
    }
}
